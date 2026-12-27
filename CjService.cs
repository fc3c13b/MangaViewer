using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MangaViewer
{
    /// <summary>
    /// CJ（Collection JSON）の読み込み・作成・同期を管理する。
    /// </summary>
    public static class CjService
    {
        private static readonly object SyncLock = new();

        /// <summary>
        /// 共通CJの1エントリ（タイトルをキーに統合）。
        /// </summary>
        public class CommonCacheEntry
        {
            public int MaxReadVolIndex { get; set; } = -1;
            public int MaxReadIndex { get; set; } = -1;
            public int Rating { get; set; } = -1;
            public long UpdatedAt { get; set; } = 0;
        }

        /// <summary>
        /// 共通CJを読み込む。タイトル → CommonCacheEntry の辞書を返す。
        /// 読み込み失敗時は null を返す。
        /// </summary>
        public static Dictionary<string, CommonCacheEntry>? LoadCommonCache()
        {
            string path = AppPaths.CommonCacheFilePath;
            if (!File.Exists(path)) return null;

            try
            {
                var json = File.ReadAllText(path);
                using var doc = JsonDocument.Parse(json);
                var data = new Dictionary<string, CommonCacheEntry>();

                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var item in doc.RootElement.EnumerateObject())
                    {
                        var entry = new CommonCacheEntry();
                        if (item.Value.TryGetProperty("maxReadVolIndex", out var mrv) && mrv.ValueKind == JsonValueKind.Number)
                            entry.MaxReadVolIndex = mrv.GetInt32();
                        if (item.Value.TryGetProperty("maxReadIndex", out var mri) && mri.ValueKind == JsonValueKind.Number)
                            entry.MaxReadIndex = mri.GetInt32();
                        if (item.Value.TryGetProperty("rating", out var r) && r.ValueKind == JsonValueKind.Number)
                            entry.Rating = r.GetInt32();
                        if (item.Value.TryGetProperty("updatedAt", out var ua) && ua.ValueKind == JsonValueKind.Number)
                            entry.UpdatedAt = ua.GetInt64();

                        data[item.Name] = entry;
                    }
                }
                return data;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 共通CJを保存する。成功時は true、失敗時は false を返す。
        /// </summary>
        public static bool SaveCommonCache(Dictionary<string, CommonCacheEntry> data)
        {
            string path = AppPaths.CommonCacheFilePath;
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir))
                    Directory.CreateDirectory(dir);

                var obj = new Dictionary<string, object>();
                foreach (var kvp in data)
                {
                    var entryObj = new Dictionary<string, object>();
                    if (kvp.Value.MaxReadVolIndex >= 0)
                        entryObj["maxReadVolIndex"] = kvp.Value.MaxReadVolIndex;
                    if (kvp.Value.MaxReadIndex >= 0)
                        entryObj["maxReadIndex"] = kvp.Value.MaxReadIndex;
                    if (kvp.Value.Rating >= 0)
                        entryObj["rating"] = kvp.Value.Rating;
                    if (kvp.Value.UpdatedAt > 0)
                        entryObj["updatedAt"] = kvp.Value.UpdatedAt;

                    obj[kvp.Key] = entryObj;
                }

                string json = JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true });
                string tmpPath = path + ".tmp";
                File.WriteAllText(tmpPath, json);
                File.Move(tmpPath, path, overwrite: true);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static (string cjFile, CjRoot data)? FindAndLoadCj(string parentFolder)
        {
            if (!Directory.Exists(parentFolder)) return null;

            var merged = TryLoadMergedCj(parentFolder);
            if (merged.HasValue)
                return merged;

            // 互換: 親フォルダ直下の collection_*.json をフォールバック読込
            var candidates = Directory.GetFiles(parentFolder, "*.json", SearchOption.TopDirectoryOnly)
                .Where(p => p.Contains("collection_", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            foreach (var file in candidates)
            {
                var fallback = LoadCjFromFile(file);
                if (fallback == null || fallback.Folders.Count == 0)
                    continue;

                SaveCjSynced(parentFolder, fallback);
                return (AppPaths.GetCacheFilePath(parentFolder), fallback);
            }

            return null;
        }

        public static (string cjFile, CjRoot data) CreateCj(string parentFolder, IEnumerable<string> folderPaths)
        {
            if (!Directory.Exists(parentFolder))
                throw new DirectoryNotFoundException($"Parent folder not found: {parentFolder}");

            var cjData = new CjRoot
            {
                ParentFolder = parentFolder,
                Folders = new Dictionary<string, CjFolderEntry>()
            };

            foreach (var path in folderPaths)
            {
                if (!Directory.Exists(path)) continue;
                string name = Path.GetFileName(path);
                int rating = RatingService.GetCachedRating(path);
                cjData.Folders[path] = new CjFolderEntry
                {
                    FolderName = name,
                    Rating = rating,
                    UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                };
            }

            SaveCjSynced(parentFolder, cjData);
            return (AppPaths.GetCacheFilePath(parentFolder), cjData);
        }

        public static (string cjPath, CjRoot data) CreateForParent(string parentFolder)
        {
            return CreateForParent(parentFolder, null);
        }

        /// <summary>
        /// 親フォルダ直下の各フォルダをスキャンして CJ を作成する。
        /// progress が指定されると (処理済み件数, 総件数, 現在のフォルダ名) を逐次通知する。
        /// </summary>
        public static (string cjPath, CjRoot data) CreateForParent(
            string parentFolder,
            IProgress<(int current, int total, string folderName)>? progress)
        {
            if (!Directory.Exists(parentFolder))
                throw new DirectoryNotFoundException($"Parent folder not found: {parentFolder}");

            var commonCache = LoadCommonCache();
            var dirs = Directory.GetDirectories(parentFolder, "*", SearchOption.TopDirectoryOnly);
            int total = dirs.Length;
            int processed = 0;

            var folders = new Dictionary<string, CjFolderEntry>();
            foreach (string dir in dirs)
            {
                progress?.Report((processed, total, Path.GetFileName(dir)));
                try
                {
                    folders[dir] = ScanFolderEntry(dir, commonCache);
                }
                catch
                {
                    // フォルダ読み取りエラーはスキップ
                }
                finally
                {
                    processed++;
                    progress?.Report((processed, total, Path.GetFileName(dir)));
                }
            }

            var cjData = new CjRoot
            {
                ParentFolder = parentFolder,
                Folders = folders
            };

            SaveCjSynced(parentFolder, cjData);
            return (AppPaths.GetCacheFilePath(parentFolder), cjData);
        }

        /// <summary>
        /// 既存 CJ を基準に親フォルダ直下を差分同期する。
        /// - 変化なし（フォルダの LastWriteTime が UpdatedAt 以下）: 既存エントリを保持
        /// - 更新あり（LastWriteTime が UpdatedAt より新しい）: 再スキャンしてエントリ更新
        /// - 新規フォルダ: スキャンして追加
        /// - ディスク上に存在しないフォルダ: CJ から削除
        /// 変更が1件でもあれば保存する。
        /// </summary>
        public static (string cjPath, CjRoot data, int updated, int added, int removed) SyncForParent(
            string parentFolder,
            CjRoot existing,
            IProgress<(int current, int total, string folderName)>? progress)
        {
            if (!Directory.Exists(parentFolder))
                throw new DirectoryNotFoundException($"Parent folder not found: {parentFolder}");

            var commonCache = LoadCommonCache();
            var cjData = existing ?? new CjRoot { ParentFolder = parentFolder, Folders = new Dictionary<string, CjFolderEntry>() };
            cjData.Folders ??= new Dictionary<string, CjFolderEntry>();

            var dirs = Directory.GetDirectories(parentFolder, "*", SearchOption.TopDirectoryOnly);
            int total = dirs.Length;
            int processed = 0;
            int updated = 0, added = 0, removed = 0;

            var existingOnDisk = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string dir in dirs)
            {
                existingOnDisk.Add(dir);
                progress?.Report((processed, total, Path.GetFileName(dir)));
                try
                {
                    long folderMs = GetFolderLastWriteMs(dir);

                    if (cjData.Folders.TryGetValue(dir, out var entry))
                    {
                        if (folderMs > entry.UpdatedAt)
                        {
                            cjData.Folders[dir] = ScanFolderEntry(dir, commonCache);
                            updated++;
                        }
                        // 変化なしは保持（何もしない）
                    }
                    else
                    {
                        cjData.Folders[dir] = ScanFolderEntry(dir, commonCache);
                        cjData.Folders[dir].IsNew = true;
                        added++;
                    }
                }
                catch
                {
                    // フォルダ読み取りエラーはスキップ
                }
                finally
                {
                    processed++;
                    progress?.Report((processed, total, Path.GetFileName(dir)));
                }
            }

            var toRemove = cjData.Folders.Keys.Where(p => !existingOnDisk.Contains(p)).ToList();
            foreach (var p in toRemove)
            {
                cjData.Folders.Remove(p);
                removed++;
            }

            cjData.ParentFolder = parentFolder;

            if (updated > 0 || added > 0 || removed > 0)
                SaveCjSynced(parentFolder, cjData);

            return (AppPaths.GetCacheFilePath(parentFolder), cjData, updated, added, removed);
        }

        private static long GetFolderLastWriteMs(string dir)
        {
            try { return new DateTimeOffset(Directory.GetLastWriteTime(dir)).ToUnixTimeMilliseconds(); }
            catch { return 0; }
        }

        private static CjFolderEntry ScanFolderEntry(string dir, Dictionary<string, CommonCacheEntry>? commonCache)
        {
            int imageCount = 0;
            int cbzZipCount = 0;

            var files = Directory.GetFiles(dir, "*");
            foreach (var f in files)
            {
                string ext = Path.GetExtension(f)?.ToLowerInvariant() ?? "";
                if (ext == ".cbz" || ext == ".zip" || ext == ".rar")
                    cbzZipCount++;
                else if (ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".webp")
                    imageCount++;
            }

            int rating = RatingService.ReadRating(dir);
            int maxReadVolIndex = -1;
            int maxReadIndex = -1;
            string folderName = Path.GetFileName(dir);

            if (commonCache != null && commonCache.TryGetValue(folderName, out var seed))
            {
                if (rating == -1 && seed.Rating >= 0)
                    rating = seed.Rating;
                if (seed.MaxReadVolIndex >= 0)
                    maxReadVolIndex = seed.MaxReadVolIndex;
                if (seed.MaxReadIndex >= 0)
                    maxReadIndex = seed.MaxReadIndex;
            }

            // CBZありなら ImageCount=null、画像のみなら CbzZipCount=null（FolderService の規約に統一）
            return new CjFolderEntry
            {
                FolderName = folderName,
                ImageCount = cbzZipCount > 0 ? null : imageCount,
                CbzZipCount = cbzZipCount > 0 ? cbzZipCount : null,
                Rating = rating,
                MaxReadVolIndex = maxReadVolIndex,
                MaxReadIndex = maxReadIndex,
                UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
        }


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
                string writerId = GetOrCreateWriterId();
                string localPath = AppPaths.GetCacheFilePath(parentFolder);
                string sharedPath = GetSharedCacheFilePath(parentFolder);

                cjRoot.SavedAtUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                cjRoot.LastWriter = writerId;

                bool localOk = TryWriteAtomic(localPath, cjRoot, makeConflictCopy: false);

                bool sharedOk = false;
                var sharedExisting = TryLoadShared(sharedPath, out bool sharedReadable);
                long sharedBeforeWrite = GetFileLastWriteUtcMs(sharedPath);
                long expectedSharedTs = cjRoot.SharedFileTimestampUtcMs;

                if (sharedReadable)
                {
                    bool canWriteShared = true;
                    if (expectedSharedTs <= 0 && sharedExisting != null)
                    {
                        canWriteShared = false;
                        StartupHandler.WriteStartupLog($"[CJ-SYNC] skip shared write: shared appeared after load path={sharedPath}");
                    }
                    else if (expectedSharedTs > 0 && expectedSharedTs != sharedBeforeWrite)
                    {
                        canWriteShared = false;
                        StartupHandler.WriteStartupLog($"[CJ-SYNC] skip shared write: shared changed by another writer path={sharedPath} expectedTs={expectedSharedTs} actualTs={sharedBeforeWrite}");
                    }

                    if (canWriteShared)
                    {
                        sharedOk = TryWriteAtomic(sharedPath, cjRoot, makeConflictCopy: false, expectedTimestamp: expectedSharedTs);
                    }
                }

                cjRoot.SharedFileTimestampUtcMs = sharedOk
                    ? GetFileLastWriteUtcMs(sharedPath)
                    : expectedSharedTs;
                cjRoot.LocalFileTimestampUtcMs = localOk ? GetFileLastWriteUtcMs(localPath) : cjRoot.LocalFileTimestampUtcMs;

                StartupHandler.WriteStartupLog($"[CJ-SYNC] write local={(localOk ? "ok" : "ng")} shared={(sharedOk ? "ok" : "ng")} localTs={cjRoot.LocalFileTimestampUtcMs} sharedTs={cjRoot.SharedFileTimestampUtcMs}");
            }
        }

        public static CjRoot? LoadBestCjForParent(string parentFolder)
        {
            return TryLoadMergedCj(parentFolder)?.data;
        }

        private static (string cjFile, CjRoot data)? TryLoadMergedCj(string parentFolder)
        {
            string localPath = AppPaths.GetCacheFilePath(parentFolder);
            string sharedPath = GetSharedCacheFilePath(parentFolder);

            var local = LoadCjFromFile(localPath);
            var shared = TryLoadShared(sharedPath, out bool sharedReadable);
            long localTs = GetFileLastWriteUtcMs(localPath);
            long sharedTs = GetFileLastWriteUtcMs(sharedPath);

            StartupHandler.WriteStartupLog($"[CJ-SYNC] read local={(local != null ? "ok" : "ng")} shared={(shared != null ? "ok" : "ng")}");
            StartupHandler.WriteStartupLog($"[KEY3] local/shared found local={(local != null ? "yes" : "no")} shared={(shared != null ? "yes" : "no")} parent={parentFolder}");

            if (local == null && shared == null)
            {
                StartupHandler.WriteStartupLog("[KEY3] shared->local copied=no");
                return null;
            }

            if (local != null && shared == null)
            {
                local.LocalFileTimestampUtcMs = localTs;
                local.SharedFileTimestampUtcMs = 0;
                StartupHandler.WriteStartupLog("[KEY3] shared->local copied=no");
                return (localPath, local);
            }

            if (shared != null && local == null)
            {
                var localBase = CloneCj(shared);
                bool copied = TryWriteAtomic(localPath, localBase, makeConflictCopy: false);
                localBase.LocalFileTimestampUtcMs = copied ? GetFileLastWriteUtcMs(localPath) : 0;
                localBase.SharedFileTimestampUtcMs = sharedTs;
                StartupHandler.WriteStartupLog($"[CJ-SYNC] local missing -> copied shared to local result={(copied ? "ok" : "ng")}");
                StartupHandler.WriteStartupLog($"[KEY3] shared->local copied={(copied ? "yes" : "no")}");
                return (localPath, localBase);
            }

            if (local != null && shared != null && localTs < sharedTs)
            {
                var localBase = CloneCj(shared);
                bool copied = TryWriteAtomic(localPath, localBase, makeConflictCopy: false);
                localBase.LocalFileTimestampUtcMs = copied ? GetFileLastWriteUtcMs(localPath) : localTs;
                localBase.SharedFileTimestampUtcMs = sharedTs;
                StartupHandler.WriteStartupLog($"[CJ-SYNC] shared newer -> copied to local result={(copied ? "ok" : "ng")}");
                StartupHandler.WriteStartupLog($"[KEY3] shared->local copied={(copied ? "yes" : "no")}");
                return (localPath, localBase);
            }

            local!.LocalFileTimestampUtcMs = localTs;
            local.SharedFileTimestampUtcMs = sharedTs;
            StartupHandler.WriteStartupLog("[KEY3] shared->local copied=no");
            return (localPath, local);
        }

        private static long GetFileLastWriteUtcMs(string path)
        {
            try
            {
                if (!File.Exists(path))
                    return 0;
                return new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeMilliseconds();
            }
            catch
            {
                return 0;
            }
        }

        private static CjRoot CloneCj(CjRoot src)
        {
            return new CjRoot
            {
                ParentFolder = src.ParentFolder,
                LastWriter = src.LastWriter,
                SavedAtUtcMs = src.SavedAtUtcMs,
                Folders = src.Folders.ToDictionary(
                    kvp => kvp.Key,
                    kvp => new CjFolderEntry
                    {
                        FolderName = kvp.Value.FolderName,
                        CbzZipCount = kvp.Value.CbzZipCount,
                        ImageCount = kvp.Value.ImageCount,
                        Rating = kvp.Value.Rating,
                        UpdatedAt = kvp.Value.UpdatedAt,
                        IsNew = kvp.Value.IsNew,
                        IsReadComplete = kvp.Value.IsReadComplete,
                        MaxReadVolIndex = kvp.Value.MaxReadVolIndex,
                        MaxReadIndex = kvp.Value.MaxReadIndex,
                    },
                    StringComparer.OrdinalIgnoreCase),
                SharedFileTimestampUtcMs = src.SharedFileTimestampUtcMs,
                LocalFileTimestampUtcMs = src.LocalFileTimestampUtcMs,
            };
        }

        private static void TryRepair(string targetPath, CjRoot current, CjRoot winner)
        {
            bool sameContent = ComputeHash(current) == ComputeHash(winner);
            bool ok = TryWriteAtomic(targetPath, winner, makeConflictCopy: !sameContent);
            StartupHandler.WriteStartupLog($"[CJ-SYNC] repair target={targetPath} result={(ok ? "ok" : "ng")}");
        }

        private static CjRoot? TryLoadShared(string sharedPath, out bool sharedReadable)
        {
            sharedReadable = false;
            try
            {
                string? dir = Path.GetDirectoryName(sharedPath);
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                    return null;
                sharedReadable = true;
                return LoadCjFromFile(sharedPath);
            }
            catch
            {
                return null;
            }
        }

        private static string GetSharedCacheFilePath(string parentFolder)
        {
            string localPath = AppPaths.GetCacheFilePath(parentFolder);
            string fileName = Path.GetFileName(localPath);
            return Path.Combine(AppPaths.SharedCacheDir, fileName);
        }

        private static string GetOrCreateWriterId()
        {
            try
            {
                string path = AppPaths.WriterIdFilePath;
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                if (File.Exists(path))
                {
                    string cached = File.ReadAllText(path).Trim();
                    if (!string.IsNullOrWhiteSpace(cached))
                        return cached;
                }

                string created = Environment.MachineName + "-" + Guid.NewGuid().ToString("N")[..8];
                File.WriteAllText(path, created);
                return created;
            }
            catch
            {
                return Environment.MachineName;
            }
        }

        private static string ComputeHash(CjRoot data)
        {
            var canonical = new StringBuilder();
            canonical.Append(data.ParentFolder).Append('|');
            foreach (var kv in data.Folders.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                canonical.Append(kv.Key).Append('|')
                    .Append(kv.Value.FolderName).Append('|')
                    .Append(kv.Value.CbzZipCount?.ToString() ?? "").Append('|')
                    .Append(kv.Value.ImageCount?.ToString() ?? "").Append('|')
                    .Append(kv.Value.Rating).Append('|')
                    .Append(kv.Value.UpdatedAt).Append(';');
            }

            using var sha = SHA256.Create();
            byte[] bytes = Encoding.UTF8.GetBytes(canonical.ToString());
            return Convert.ToHexString(sha.ComputeHash(bytes));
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
                if (expectedTimestamp.HasValue && GetFileLastWriteUtcMs(path) != expectedTimestamp.Value)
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
