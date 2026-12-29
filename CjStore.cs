using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
namespace MangaViewer
{
    /// <summary>CJ の保存・読込（原子書き込み含む）。</summary>
    public static class CjStore
    {
        private static readonly object SyncLock = new();

        public static CjRoot? LoadCjFromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;

            try
            {
                var json = File.ReadAllText(path);
                using var doc = JsonDocument.Parse(json);
                var root = new CjRoot();

                if (doc.RootElement.TryGetProperty("parentFolder", out var pf))
                    root.ParentFolder = pf.GetString() ?? "";
                if (doc.RootElement.TryGetProperty("lastWriter", out var lw) && lw.ValueKind == JsonValueKind.String)
                    root.LastWriter = lw.GetString() ?? "";
                if (doc.RootElement.TryGetProperty("savedAtUtcMs", out var sa) && sa.ValueKind == JsonValueKind.Number)
                    root.SavedAtUtcMs = sa.GetInt64();

                var folders = new Dictionary<string, CjFolderEntry>();
                if (doc.RootElement.TryGetProperty("folders", out var fj) && fj.ValueKind == JsonValueKind.Object)
                {
                    foreach (var entry in fj.EnumerateObject())
                    {
                        var cjEntry = new CjFolderEntry();
                        if (entry.Value.TryGetProperty("folderName", out var fn))
                            cjEntry.FolderName = fn.GetString() ?? "";
                        if (entry.Value.TryGetProperty("CbzZipCount", out var cz) && cz.ValueKind == JsonValueKind.Number)
                            cjEntry.CbzZipCount = cz.GetInt32();
                        if (entry.Value.TryGetProperty("imageCount", out var ic) && ic.ValueKind == JsonValueKind.Number)
                            cjEntry.ImageCount = ic.GetInt32();
                        if (entry.Value.TryGetProperty("rating", out var r) && r.ValueKind == JsonValueKind.Number)
                            cjEntry.Rating = r.GetInt32();
                        if (entry.Value.TryGetProperty("updatedAt", out var ua) && ua.ValueKind == JsonValueKind.Number)
                            cjEntry.UpdatedAt = ua.GetInt64();
                        if (entry.Value.TryGetProperty("isNew", out var nw) && nw.ValueKind == JsonValueKind.True)
                            cjEntry.IsNew = true;
                        if (entry.Value.TryGetProperty("maxReadVolIndex", out var mrv) && mrv.ValueKind == JsonValueKind.Number)
                            cjEntry.MaxReadVolIndex = mrv.GetInt32();
                        if (entry.Value.TryGetProperty("maxReadIndex", out var mri) && mri.ValueKind == JsonValueKind.Number)
                            cjEntry.MaxReadIndex = mri.GetInt32();

                        folders[entry.Name] = cjEntry;
                    }
                }

                root.Folders = folders;
                return root;
            }
            catch
            {
                return null;
            }
        }

        public static void SaveCjSynced(string parentFolder, CjRoot cjRoot)
        {
            lock (SyncLock)
            {
                cjRoot.ParentFolder = parentFolder;
                string writerId = CjMerge.GetOrCreateWriterId();
                string localPath = AppPaths.GetCacheFilePath(parentFolder);
                string sharedPath = CjMerge.GetSharedCacheFilePath(parentFolder);

                cjRoot.SavedAtUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                cjRoot.LastWriter = writerId;

                bool localOk = TryWriteAtomic(localPath, cjRoot, makeConflictCopy: false);

                bool sharedOk = false;
                var sharedExisting = CjMerge.TryLoadShared(sharedPath, out bool sharedReadable);
                long sharedBeforeWrite = CjMerge.GetFileLastWriteUtcMs(sharedPath);
                long expectedSharedTs = cjRoot.SharedFileTimestampUtcMs;

                if (sharedReadable)
                {
                    bool canWriteShared = true;
                    if (expectedSharedTs <= 0 && sharedExisting != null)
                    {
                        canWriteShared = false;
                        LogWriter.WriteStartupLog($"[CJ-SYNC] skip shared write: shared appeared after load path={sharedPath}");
                    }
                    else if (expectedSharedTs > 0 && expectedSharedTs != sharedBeforeWrite)
                    {
                        canWriteShared = false;
                        LogWriter.WriteStartupLog($"[CJ-SYNC] skip shared write: shared changed by another writer path={sharedPath} expectedTs={expectedSharedTs} actualTs={sharedBeforeWrite}");
                    }

                    if (canWriteShared)
                    {
                        sharedOk = TryWriteAtomic(sharedPath, cjRoot, makeConflictCopy: false, expectedTimestamp: expectedSharedTs);
                    }
                }

                cjRoot.SharedFileTimestampUtcMs = sharedOk
                    ? CjMerge.GetFileLastWriteUtcMs(sharedPath)
                    : expectedSharedTs;
                cjRoot.LocalFileTimestampUtcMs = localOk ? CjMerge.GetFileLastWriteUtcMs(localPath) : cjRoot.LocalFileTimestampUtcMs;

                LogWriter.WriteStartupLog($"[CJ-SYNC] write local={(localOk ? "ok" : "ng")} shared={(sharedOk ? "ok" : "ng")} localTs={cjRoot.LocalFileTimestampUtcMs} sharedTs={cjRoot.SharedFileTimestampUtcMs}");
            }
        }

        internal static bool TryWriteAtomic(string path, CjRoot data, bool makeConflictCopy, long? expectedTimestamp = null)
        {
            string? tmpPath = null;
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (string.IsNullOrWhiteSpace(dir))
                    return false;

                Directory.CreateDirectory(dir);

                using var writeLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                if (expectedTimestamp.HasValue && CjMerge.GetFileLastWriteUtcMs(path) != expectedTimestamp.Value)
                    throw new IOException("CJ file changed before it could be saved.");

                tmpPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
                string bakPath = path + ".bak";
                string conflictPath = path + ".conflict";

                string json = BuildCjJson(data);
                File.WriteAllText(tmpPath, json);

                if (File.Exists(path))
                {
                    if (makeConflictCopy)
                    {
                        File.Copy(path, conflictPath, overwrite: true);
                    }
                    File.Replace(tmpPath, path, bakPath);
                }
                else
                    File.Move(tmpPath, path);
                return true;
            }
            catch (Exception ex)
            {
                LogWriter.WriteErrorLog($"[CJ-SYNC] write failed: {path}: {ex}");
                return false;
            }
            finally
            {
                if (tmpPath != null)
                {
                    try { File.Delete(tmpPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static string BuildCjJson(CjRoot data)
        {
            var obj = new Dictionary<string, object>
            {
                ["parentFolder"] = data.ParentFolder,
                ["lastWriter"] = data.LastWriter,
                ["savedAtUtcMs"] = data.SavedAtUtcMs,
                ["folders"] = new Dictionary<object, object>()
            };

            foreach (var kvp in data.Folders)
            {
                var entryObj = new Dictionary<object, object>
                {
                    ["folderName"] = kvp.Value.FolderName,
                    ["rating"] = kvp.Value.Rating,
                    ["updatedAt"] = kvp.Value.UpdatedAt
                };

                if (kvp.Value.CbzZipCount.HasValue && kvp.Value.CbzZipCount.Value > 0)
                    entryObj["CbzZipCount"] = kvp.Value.CbzZipCount.Value;
                if (kvp.Value.ImageCount.HasValue && kvp.Value.ImageCount.Value > 0)
                    entryObj["imageCount"] = kvp.Value.ImageCount.Value;
                if (kvp.Value.IsNew)
                    entryObj["isNew"] = true;

                if (kvp.Value.MaxReadVolIndex >= 0)
                    entryObj["maxReadVolIndex"] = kvp.Value.MaxReadVolIndex;
                if (kvp.Value.MaxReadIndex >= 0)
                    entryObj["maxReadIndex"] = kvp.Value.MaxReadIndex;

                ((Dictionary<object, object>)obj["folders"])[kvp.Key] = entryObj;
            }

            return JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true });
        }
    }
}
