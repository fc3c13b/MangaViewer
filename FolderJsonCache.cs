using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MangaViewer
{
    public static class FolderJsonCache
    {
        public static (int imageCount, int cbzFileCount, int rating) ReadFolderJson(string jsonPath)
        {
            int imageCount = 0;
            int cbzFileCount = 0;
            int rating = -1;

            if (!File.Exists(jsonPath))
                return (imageCount, cbzFileCount, rating);

            try
            {
                var json = File.ReadAllText(jsonPath);
                using var doc = JsonDocument.Parse(json);

                if (doc.RootElement.TryGetProperty("imageCount", out var ic) && ic.ValueKind == JsonValueKind.Number)
                    imageCount = ic.GetInt32();

                if (doc.RootElement.TryGetProperty("cbzFileCount", out var cb) && cb.ValueKind == JsonValueKind.Number)
                    cbzFileCount = cb.GetInt32();

                if (doc.RootElement.TryGetProperty("rating", out var r) && r.ValueKind == JsonValueKind.Number)
                    rating = r.GetInt32();
            }
            catch { /* JSON解析エラーはデフォルト値(0,0,-1)で継続 */ }

            return (imageCount, cbzFileCount, rating);
        }

        /// <summary>
        /// 画像数を JSON ファイルに保存（{ "imageCount": N }）
        /// 既存のメソッドは後方互換のため残すが、内部では新しいSaveFolderMetaJsonを使う。
        /// </summary>
        public static void SaveImageCountJson(string jsonPath, int imageCount)
        {
            try
            {
                // この呼び出し元では cbzFileCount/rating が不明な場合が多いので、
                // 既存のJSONから復旧し、imageCountのみ更新する。
                var (existingImg, existingCbz, existingRating) = ReadFolderJson(jsonPath);

                SaveFolderMetaJson(
                    jsonPath,
                    imageCount,
                    existingCbz,
                    existingRating
                );
            }
            catch { /* 保存失敗は無視 */ }
        }

        /// <summary>
        /// フォルダメタJSON（imageCount, cbzFileCount, rating）を一括保存。
        /// </summary>
        public static void SaveFolderMetaJson(string jsonPath, int imageCount, int cbzFileCount, int rating)
        {
            try
            {
                var obj = new Dictionary<string, object>();

                if (imageCount > 0)
                    obj["imageCount"] = imageCount;

                if (cbzFileCount > 0)
                    obj["cbzFileCount"] = cbzFileCount;

                if (rating != -1)
                    obj["rating"] = rating;

                File.WriteAllText(jsonPath, JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { /* 保存失敗は無視 */ }
        }

        /// <summary>
        /// 指定フォルダの評価値を JSON に保存（既存のJSONにratingを追加・更新）
        /// </summary>
        public static void SaveRatingToFolder(string folderPath, int rating)
        {
            try
            {
                string folderName = Path.GetFileName(folderPath);
                string jsonPath = Path.Combine(folderPath, $"{folderName}.json");

                var (imageCount, cbzFileCount, _) = ReadFolderJson(jsonPath);

                SaveFolderMetaJson(jsonPath, imageCount, cbzFileCount, rating);
            }
            catch { /* 評価値JSONの保存失敗は無視 */ }
        }

        public static string GenerateCjFileName(string parentFolder)
        {
            // パスの区切り文字を_に置き換え
            string safe = Regex.Replace(parentFolder, @"[\\/:*?"+"|<>]", "_");
            return $"ratings_cache_{safe}.json";
        }

        /// <summary>
        /// CJファイルのフルパスを取得
        /// </summary>
        public static string GetCjFilePath(string parentFolder)
        {
            string dir = AppPaths.CacheDir;
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            return Path.Combine(dir, GenerateCjFileName(parentFolder));
        }

        /// <summary>
        /// CJファイルの存在を確認
        /// </summary>
        public static bool CjExists(string parentFolder)
        {
            return File.Exists(GetCjFilePath(parentFolder));
        }

        /// <summary>
        /// CJを読み込む。なければnullを返す。
        /// </summary>
        public static CjRoot? LoadCj(string parentFolder)
        {
            return CjService.LoadBestCjForParent(parentFolder);
        }

        /// <summary>
        /// CJを保存する。
        /// </summary>
        public static void SaveCj(string parentFolder, CjRoot cjRoot)
        {
            CjService.SaveCjSynced(parentFolder, cjRoot);
        }
    }
}
