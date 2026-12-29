using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
namespace MangaViewer
{
    /// <summary>共通キャッシュの読み込み・保存。</summary>
    public static class CjCommonCache
    {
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
    }
}
