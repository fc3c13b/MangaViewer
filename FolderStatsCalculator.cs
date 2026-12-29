using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MangaViewer
{
    public class FolderStatsCalculator
    {
        private readonly Settings _settings;
        private readonly FolderIndexBuilder _builder;
        public FolderStatsCalculator(Settings settings, FolderIndexBuilder builder) { _settings = settings; _builder = builder; }
        public List<string> LoadAndSortImages(string folderPath)
        {
            var imagePaths = new List<string>();

            if (string.IsNullOrWhiteSpace(folderPath)) return imagePaths;
            if (!Directory.Exists(folderPath)) return imagePaths;

            string folderName = Path.GetFileName(folderPath);
            string jsonPath = Path.Combine(folderPath, $"{folderName}.json");
            var (cachedImageCount, cachedCbzCount, _) = FolderJsonCache.ReadFolderJson(jsonPath);

            // 安全策(2): 通常画像0件 + CBZあり かつ フォルダ更新時刻 <= JSON更新時刻 のとき、
            // 通常画像スキャンをスキップする。
            // 追加案(1): ただし誤スキップ防止として、先頭一致のみの軽量プローブを行う。
            if (cachedImageCount == 0 && cachedCbzCount > 0 && IsFolderNotNewerThanJson(folderPath, jsonPath))
            {
                string? imageProbe = ProbeFirstSupportedImagePath(folderPath);
                if (imageProbe == null)
                {
                    LogWriter.WriteStartupLog($"[IMG-SCAN] skipped folder={folderPath} reason=meta-no-image cbzCount={cachedCbzCount}");
                    return imagePaths;
                }

                LogWriter.WriteStartupLog($"[IMG-SCAN] fallback-rescan folder={folderPath} reason=probe-found file={Path.GetFileName(imageProbe)}");
            }

            // 追加案(3): 拡張子ごとの4回列挙を廃止し、1回列挙 + 拡張子フィルタに統一。
            var scanWatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                imagePaths = Directory.EnumerateFiles(folderPath, "*.*", SearchOption.TopDirectoryOnly)
                    .Where(path => SupportedImageExtensions.Contains(Path.GetExtension(path)))
                    .OrderBy(path => ExtractNumberFromFileName(path))
                    .ToList();
            }
            catch
            {
                return new List<string>();
            }

            scanWatch.Stop();
            LogWriter.WriteStartupLog($"[IMG-SCAN] scanned folder={folderPath} images={imagePaths.Count} elapsedMs={scanWatch.ElapsedMilliseconds}");

            if (imagePaths.Count != cachedImageCount)
                FolderJsonCache.SaveImageCountJson(jsonPath, imagePaths.Count);

            return imagePaths;
        }

        private static bool IsFolderNotNewerThanJson(string folderPath, string jsonPath)
        {
            try
            {
                if (!File.Exists(jsonPath))
                    return false;

                DateTime folderWriteTime = Directory.GetLastWriteTime(folderPath);
                DateTime jsonWriteTime = File.GetLastWriteTime(jsonPath);
                return folderWriteTime <= jsonWriteTime;
            }
            catch
            {
                return false;
            }
        }

        private static string? ProbeFirstSupportedImagePath(string folderPath)
        {
            try
            {
                return Directory.EnumerateFiles(folderPath, "*.*", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(path => SupportedImageExtensions.Contains(Path.GetExtension(path)));
            }
            catch
            {
                return null;
            }
        }

        private static readonly HashSet<string> SupportedImageExtensions = new(StringComparer.Create(CultureInfo.CurrentCulture, true))
        {
            ".jpg", ".jpeg", ".webp", ".png", ".avif"
        };

        public static int ExtractNumberFromFileName(string filePath)
        {
            string fileName = Path.GetFileNameWithoutExtension(filePath);
            var match = Regex.Match(fileName, @"\d+");
            if (match.Success && int.TryParse(match.Value, out int number)) return number;
            return 0;
        }

        /// <summary>
        /// 指定フォルダ内の画像数をカウント（1回のディスクI/Oで完了）
        /// 既存の動作を保持のため、CBZも +1 のフォールバックとして扱う。
        /// </summary>
        public static int CountImages(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return 0;
            if (!Directory.Exists(dir)) return 0;

            try
            {
                int imgCount = CountImagesWithoutCbzFallback(dir);
                int cbzCount = CountCbzFiles(dir);
                // 後方互換: CBZがある場合は必ず >0 とみなす（CBZ自体を1として加算）
                return imgCount + Math.Max(0, cbzCount);
            }
            catch { return 0; }
        }

        /// <summary>
        /// 通常の画像ファイルのみをカウント（CBZフォールバックなし）。
        /// BuildFolderIndex など内部的に使用。
        /// </summary>
        public static int CountImagesWithoutCbzFallback(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return 0;
            if (!Directory.Exists(dir)) return 0;

            try
            {
                var imageExtensions = new HashSet<string>(StringComparer.Create(CultureInfo.CurrentCulture, true))
                {
                    ".jpg", ".jpeg", ".webp", ".png", ".avif"
                };

                return Directory.EnumerateFiles(dir, "*.*")
                    .Where(f => imageExtensions.Contains(Path.GetExtension(f)))
                    .Count();
            }
            catch { return 0; }
        }

        /// <summary>
        /// 指定フォルダ内の CBZ ファイル数をカウント。
        /// </summary>
        public static int CountCbzFiles(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return 0;
            if (!Directory.Exists(dir)) return 0;

            try
            {
                return Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly)
                    .Count(ArchiveExtensions.IsArchive);
            }
            catch { return 0; }
        }

        public (int passCount, int failCount, int totalCount) ComputeFilterStats(string rootPath)
        {
            if (string.IsNullOrWhiteSpace(rootPath)) return (0, 0, 0);
            if (!Directory.Exists(rootPath)) return (0, 0, 0);

            int passCount = 0;
            int failCount = 0;
            int totalCount = 0;

            try
            {
                var dirs = Directory.GetDirectories(rootPath);
                foreach (var dir in dirs)
                {
                    string folderName = Path.GetFileName(dir);
                    string jsonPath = Path.Combine(dir, $"{folderName}.json");
                    var (imageCount, cbzFileCount, _) = FolderJsonCache.ReadFolderJson(jsonPath);

                    // スキャン前に値を最新化
                    if (imageCount == 0)
                        imageCount = GetCachedOrCount(dir);

                    if (cbzFileCount == 0)
                        cbzFileCount = CountCbzFiles(dir);

                    totalCount++;

                    bool inRange = true;
                    if (_settings.MinDisplayCount > 0 && imageCount < _settings.MinDisplayCount)
                        inRange = false;
                    // ComputeFilterStats は MaxDisplayCount を今のところ使っていないので、
                    // ここで追加したい場合は後で調整可能。

                    bool pass = inRange || (cbzFileCount >= 1);

                    if (pass)
                        passCount++;
                    else
                        failCount++;
                }
            }
            catch { /* フィルタ統計計算失敗時は0で継続 */ }

            return (passCount, failCount, totalCount);
        }

        private int GetCachedOrCount(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return 0;

            string folderName = Path.GetFileName(dir);
            string jsonPath = Path.Combine(dir, $"{folderName}.json");
            var (imageCount, _, _) = FolderJsonCache.ReadFolderJson(jsonPath);

            if (imageCount > 0)
                return imageCount;

            int count = CountImages(dir);
            FolderJsonCache.SaveImageCountJson(jsonPath, count);
            return count;
        }

        /// <summary>
        /// SettingsDialog で使用。指定されたパラメータで2段階フィルタ統計を計算。
        /// 戻り値：(画像数フィルター通過数、総フォルダ数、評価フィルター通過数)
        /// 同じルールを一貫させる: (画像条件OKまたはCBZあり) + 評価条件。
        /// </summary>
        public (int imagePassCount, int totalCount, int ratingPassCount) ComputeDisplayStats(
            string rootPath, int minImages, int maxImages, int minRating)
        {
            if (string.IsNullOrWhiteSpace(rootPath)) return (0, 0, 0);
            if (!Directory.Exists(rootPath)) return (0, 0, 0);

            int imagePassCount = 0;
            int totalCount = 0;
            int ratingPassCount = 0;

            try
            {
                var dirs = Directory.GetDirectories(rootPath);
                foreach (var dir in dirs)
                {
                    string folderName = Path.GetFileName(dir);
                    string jsonPath = Path.Combine(dir, $"{folderName}.json");
                    var (imageCount, cbzFileCount, rating) = FolderJsonCache.ReadFolderJson(jsonPath);

                    // キャッシュ未存在の場合はカウント＋保存
                    if (imageCount == 0)
                    {
                        imageCount = CountImagesWithoutCbzFallback(dir);
                        FolderJsonCache.SaveFolderMetaJson(jsonPath, imageCount, cbzFileCount, rating);
                    }

                    if (cbzFileCount == 0)
                    {
                        cbzFileCount = CountCbzFiles(dir);
                        FolderJsonCache.SaveFolderMetaJson(jsonPath, imageCount, cbzFileCount, rating);
                    }

                    totalCount++;

                    // 1段目：画像数フィルター または CBZあり
                    bool inRange = true;
                    if (minImages > 0 && imageCount < minImages)
                        inRange = false;
                    if (maxImages > 0 && imageCount > maxImages)
                        inRange = false;

                    // （（最小画像数以上かつ最大画像数以下）または（CBZファイル数が1以上））
                    bool passImageOrCbz = inRange || (cbzFileCount >= 1);
                    if (!passImageOrCbz)
                        continue;

                    imagePassCount++;

                    // 2段目：評価フィルター（minRating <= 0 は無効）
                    // rating == -1（未設定）は通過する
                    if (minRating <= 0)
                    {
                        ratingPassCount++;
                        continue;
                    }

                    // rating >= 0 で且つ rating < minRating の場合のみ除外
                    if (rating >= 0 && rating < minRating)
                        continue;

                    ratingPassCount++;
                }
            }
            catch { /* 失敗時は0で継続 */ }

            return (imagePassCount, totalCount, ratingPassCount);
        }

        public static bool IsReadOnlyFolder(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
                return false;

            string normalized = Path.GetFullPath(Path.TrimEndingDirectorySeparator(folderPath));
            string probeFile = Path.Combine(normalized, ".write_test_tmp");

            try
            {
                File.WriteAllText(probeFile, "test");
                File.Delete(probeFile);
                return false;
            }
            catch
            {
                try
                {
                    if (File.Exists(probeFile))
                        File.Delete(probeFile);
                }
                catch { }
                return true;
            }
        }

        public List<string> BuildSubfolderList(string rootPath)
        {
            var entries = _builder.BuildFolderIndex(rootPath);
            return entries.Select(e => e.Path).ToList();
        }

        /// <summary>
        /// ListBox表示用のフォルダデータ一覧を取得（パス + 画像数）
        /// （後方互換用：BuildFolderIndex から派生）
        /// </summary>
        public List<(string path, int imageCount)> GetFolderDisplayData(string rootPath)
        {
            var entries = _builder.BuildFolderIndex(rootPath);
            return entries.Select(e => (e.Path, e.ImageCount)).ToList();
        }
    }
}
