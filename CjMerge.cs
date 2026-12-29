using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
namespace MangaViewer
{
    /// <summary>マージ・共有フォルダ判定。</summary>
    public static class CjMerge
    {
        public static CjRoot? LoadBestCjForParent(string parentFolder)
        {
            return TryLoadMergedCj(parentFolder)?.data;
        }

        internal static (string cjFile, CjRoot data)? TryLoadMergedCj(string parentFolder)
        {
            string localPath = AppPaths.GetCacheFilePath(parentFolder);
            string sharedPath = GetSharedCacheFilePath(parentFolder);

            var local = CjStore.LoadCjFromFile(localPath);
            var shared = TryLoadShared(sharedPath, out bool sharedReadable);
            long localTs = GetFileLastWriteUtcMs(localPath);
            long sharedTs = GetFileLastWriteUtcMs(sharedPath);

            LogWriter.WriteStartupLog($"[CJ-SYNC] read local={(local != null ? "ok" : "ng")} shared={(shared != null ? "ok" : "ng")}");
            LogWriter.WriteStartupLog($"[KEY3] local/shared found local={(local != null ? "yes" : "no")} shared={(shared != null ? "yes" : "no")} parent={parentFolder}");

            if (local == null && shared == null)
            {
                LogWriter.WriteStartupLog("[KEY3] shared->local copied=no");
                return null;
            }

            if (local != null && shared == null)
            {
                local.LocalFileTimestampUtcMs = localTs;
                local.SharedFileTimestampUtcMs = 0;
                LogWriter.WriteStartupLog("[KEY3] shared->local copied=no");
                return (localPath, local);
            }

            if (shared != null && local == null)
            {
                var localBase = CloneCj(shared);
                bool copied = CjStore.TryWriteAtomic(localPath, localBase, makeConflictCopy: false);
                localBase.LocalFileTimestampUtcMs = copied ? GetFileLastWriteUtcMs(localPath) : 0;
                localBase.SharedFileTimestampUtcMs = sharedTs;
                LogWriter.WriteStartupLog($"[CJ-SYNC] local missing -> copied shared to local result={(copied ? "ok" : "ng")}");
                LogWriter.WriteStartupLog($"[KEY3] shared->local copied={(copied ? "yes" : "no")}");
                return (localPath, localBase);
            }

            if (local != null && shared != null && localTs < sharedTs)
            {
                var localBase = CloneCj(shared);
                bool copied = CjStore.TryWriteAtomic(localPath, localBase, makeConflictCopy: false);
                localBase.LocalFileTimestampUtcMs = copied ? GetFileLastWriteUtcMs(localPath) : localTs;
                localBase.SharedFileTimestampUtcMs = sharedTs;
                LogWriter.WriteStartupLog($"[CJ-SYNC] shared newer -> copied to local result={(copied ? "ok" : "ng")}");
                LogWriter.WriteStartupLog($"[KEY3] shared->local copied={(copied ? "yes" : "no")}");
                return (localPath, localBase);
            }

            local!.LocalFileTimestampUtcMs = localTs;
            local.SharedFileTimestampUtcMs = sharedTs;
            LogWriter.WriteStartupLog("[KEY3] shared->local copied=no");
            return (localPath, local);
        }

        internal static long GetFileLastWriteUtcMs(string path)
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

        internal static CjRoot CloneCj(CjRoot src)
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

        internal static void TryRepair(string targetPath, CjRoot current, CjRoot winner)
        {
            bool sameContent = ComputeHash(current) == ComputeHash(winner);
            bool ok = CjStore.TryWriteAtomic(targetPath, winner, makeConflictCopy: !sameContent);
            LogWriter.WriteStartupLog($"[CJ-SYNC] repair target={targetPath} result={(ok ? "ok" : "ng")}");
        }

        internal static CjRoot? TryLoadShared(string sharedPath, out bool sharedReadable)
        {
            sharedReadable = false;
            try
            {
                string? dir = Path.GetDirectoryName(sharedPath);
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                    return null;
                sharedReadable = true;
                return CjStore.LoadCjFromFile(sharedPath);
            }
            catch
            {
                return null;
            }
        }

        internal static string GetSharedCacheFilePath(string parentFolder)
        {
            string localPath = AppPaths.GetCacheFilePath(parentFolder);
            string fileName = Path.GetFileName(localPath);
            return Path.Combine(AppPaths.SharedCacheDir, fileName);
        }

        internal static string GetOrCreateWriterId()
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

        internal static long GetFolderLastWriteMs(string dir)
        {
            try { return new DateTimeOffset(Directory.GetLastWriteTime(dir)).ToUnixTimeMilliseconds(); }
            catch { return 0; }
        }

        internal static string ComputeHash(CjRoot data)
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
    }
}
