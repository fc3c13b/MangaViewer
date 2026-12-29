using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
namespace MangaViewer
{
    /// <summary>CJ の作成・同期。</summary>
    public static class CjSync
    {
        public static (string cjFile, CjRoot data)? FindAndLoadCj(string parentFolder)
        {
            if (!Directory.Exists(parentFolder)) return null;

            var merged = CjMerge.TryLoadMergedCj(parentFolder);
            if (merged.HasValue)
                return merged;

            // 互換: 親フォルダ直下の collection_*.json をフォールバック読込
            var candidates = Directory.GetFiles(parentFolder, "*.json", SearchOption.TopDirectoryOnly)
                .Where(p => p.Contains("collection_", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            foreach (var file in candidates)
            {
                var fallback = CjStore.LoadCjFromFile(file);
                if (fallback == null || fallback.Folders.Count == 0)
                    continue;

                CjStore.SaveCjSynced(parentFolder, fallback);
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

            CjStore.SaveCjSynced(parentFolder, cjData);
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

            var commonCache = CjCommonCache.LoadCommonCache();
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

            CjStore.SaveCjSynced(parentFolder, cjData);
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

            var commonCache = CjCommonCache.LoadCommonCache();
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
                    long folderMs = CjMerge.GetFolderLastWriteMs(dir);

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
                CjStore.SaveCjSynced(parentFolder, cjData);

            return (AppPaths.GetCacheFilePath(parentFolder), cjData, updated, added, removed);
        }

        internal static CjFolderEntry ScanFolderEntry(string dir, Dictionary<string, CjCommonCache.CommonCacheEntry>? commonCache)
        {
            int imageCount = 0;
            int cbzZipCount = 0;

            var files = Directory.GetFiles(dir, "*");
            foreach (var f in files)
            {
                string ext = Path.GetExtension(f)?.ToLowerInvariant() ?? "";
                if (ext == ".cbz" || ext == ".zip" || ext == ".rar")
                    cbzZipCount++;
                else if (ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".webp" || ext == ".avif")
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
    }
}
