using System;
using System.Collections.Generic;
using System.Linq;

namespace MangaViewer
{
    /// <summary>
    /// CJ（Collection JSON）の読み込み・作成・同期を管理する。
    /// 実装は CjCommonCache・CjSync・CjMerge・CjStore に分割し、本クラスは公開APIのファサード。
    /// </summary>
    public static class CjService
    {
        /// <summary>共通CJの1エントリ（タイトルをキーに統合）。</summary>
        public class CommonCacheEntry : CjCommonCache.CommonCacheEntry { }

        public static Dictionary<string, CommonCacheEntry>? LoadCommonCache()
        {
            var data = CjCommonCache.LoadCommonCache();
            if (data == null) return null;
            return data.ToDictionary(kvp => kvp.Key, kvp => new CommonCacheEntry
            {
                MaxReadVolIndex = kvp.Value.MaxReadVolIndex,
                MaxReadIndex = kvp.Value.MaxReadIndex,
                Rating = kvp.Value.Rating,
                UpdatedAt = kvp.Value.UpdatedAt
            });
        }

        public static bool SaveCommonCache(Dictionary<string, CommonCacheEntry> data)
        {
            var converted = data.ToDictionary(kvp => kvp.Key, kvp => new CjCommonCache.CommonCacheEntry
            {
                MaxReadVolIndex = kvp.Value.MaxReadVolIndex,
                MaxReadIndex = kvp.Value.MaxReadIndex,
                Rating = kvp.Value.Rating,
                UpdatedAt = kvp.Value.UpdatedAt
            });
            return CjCommonCache.SaveCommonCache(converted);
        }

        public static (string cjFile, CjRoot data)? FindAndLoadCj(string parentFolder) => CjSync.FindAndLoadCj(parentFolder);
        public static (string cjFile, CjRoot data) CreateCj(string parentFolder, IEnumerable<string> folderPaths) => CjSync.CreateCj(parentFolder, folderPaths);
        public static (string cjPath, CjRoot data) CreateForParent(string parentFolder) => CjSync.CreateForParent(parentFolder);
        public static (string cjPath, CjRoot data) CreateForParent(string parentFolder, IProgress<(int current, int total, string folderName)>? progress) => CjSync.CreateForParent(parentFolder, progress);
        public static (string cjPath, CjRoot data, int updated, int added, int removed) SyncForParent(string parentFolder, CjRoot existing, IProgress<(int current, int total, string folderName)>? progress) => CjSync.SyncForParent(parentFolder, existing, progress);
        public static CjRoot? LoadCjFromFile(string path) => CjStore.LoadCjFromFile(path);
        public static void SaveCjSynced(string parentFolder, CjRoot cjRoot) => CjStore.SaveCjSynced(parentFolder, cjRoot);
        public static CjRoot? LoadBestCjForParent(string parentFolder) => CjMerge.LoadBestCjForParent(parentFolder);
        public static bool TryWriteAtomic(string path, CjRoot data, bool makeConflictCopy, long? expectedTimestamp = null) => CjStore.TryWriteAtomic(path, data, makeConflictCopy, expectedTimestamp);
    }
}
