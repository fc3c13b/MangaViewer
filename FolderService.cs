using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MangaViewer
{
    /// <summary>
    /// フォルダリストの構築・フィルタリング・JSONキャッシュを担当するサービス。
    /// 実際の処理は FolderIndexBuilder / FolderJsonCache / FolderStatsCalculator へ委譲する薄いファサード。
    /// </summary>
    public class FolderService
    {
        private readonly FolderIndexBuilder _builder;
        private readonly FolderStatsCalculator _stats;
        private Action<string>? _statusCallback;

        internal List<FolderEntry> entries => _builder.entries;

        public FolderService(Settings settings)
        {
            _builder = new FolderIndexBuilder(settings, m => _statusCallback?.Invoke(m));
            _stats = new FolderStatsCalculator(settings, _builder);
        }

        public void SetStatusCallback(Action<string>? callback) => _statusCallback = callback;

        private void Status(string message) => _statusCallback?.Invoke(message);

        public void StartTimeout() => _builder.StartTimeout();

        public string GetFolderNameWithCbzCount(string folderPath)
            => $"[{FolderStatsCalculator.CountCbzFiles(folderPath)}] {Path.GetFileName(folderPath)}";

        public List<FolderEntry> BuildFolderIndex(string rootPath) => _builder.BuildFolderIndex(rootPath);
        public List<FolderEntry> BuildFolderIndexWithCj(string rootPath) => _builder.BuildFolderIndexWithCj(rootPath);
        public List<FolderEntry> LoadCachedFolderMeta(string rootPath) => _builder.LoadCachedFolderMeta(rootPath);

        public List<string> BuildSubfolderList(string rootPath) => _stats.BuildSubfolderList(rootPath);
        public List<(string path, int imageCount)> GetFolderDisplayData(string rootPath) => _stats.GetFolderDisplayData(rootPath);
        public List<string> LoadAndSortImages(string folderPath) => _stats.LoadAndSortImages(folderPath);
        public (int passCount, int failCount, int totalCount) ComputeFilterStats(string rootPath) => _stats.ComputeFilterStats(rootPath);
        public (int imagePassCount, int totalCount, int ratingPassCount) ComputeDisplayStats(string rootPath, int minImages, int maxImages, int minRating) => _stats.ComputeDisplayStats(rootPath, minImages, maxImages, minRating);

        public static bool IsReadOnlyFolder(string folderPath) => FolderStatsCalculator.IsReadOnlyFolder(folderPath);
        public static int ExtractNumberFromFileName(string filePath) => FolderStatsCalculator.ExtractNumberFromFileName(filePath);
        public static int CountImages(string dir) => FolderStatsCalculator.CountImages(dir);
        public static int CountImagesWithoutCbzFallback(string dir) => FolderStatsCalculator.CountImagesWithoutCbzFallback(dir);
        public static int CountCbzFiles(string dir) => FolderStatsCalculator.CountCbzFiles(dir);

        public static (int imageCount, int cbzFileCount, int rating) ReadFolderJson(string jsonPath) => FolderJsonCache.ReadFolderJson(jsonPath);
        public static void SaveImageCountJson(string jsonPath, int imageCount) => FolderJsonCache.SaveImageCountJson(jsonPath, imageCount);
        public static void SaveRatingToFolder(string folderPath, int rating) => FolderJsonCache.SaveRatingToFolder(folderPath, rating);
        public static string GenerateCjFileName(string parentFolder) => FolderJsonCache.GenerateCjFileName(parentFolder);
        public static string GetCjFilePath(string parentFolder) => FolderJsonCache.GetCjFilePath(parentFolder);
        public static bool CjExists(string parentFolder) => FolderJsonCache.CjExists(parentFolder);
        public static CjRoot? LoadCj(string parentFolder) => FolderJsonCache.LoadCj(parentFolder);
        public static void SaveCj(string parentFolder, CjRoot cjRoot) => FolderJsonCache.SaveCj(parentFolder, cjRoot);
    }
}
