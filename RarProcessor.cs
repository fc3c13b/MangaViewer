using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace MangaViewer
{
    internal class RarProcessItem
    {
        public string RarPath { get; set; } = "";
        public string FileName => Path.GetFileName(RarPath);
        public int? StartVolume { get; set; }
        public int? EndVolume { get; set; }
        public int FolderCount { get; set; }
        public List<string> SubFolders { get; set; } = new();
        public bool Selected { get; set; } = true;
        public string Status { get; set; } = "待機中";
        public string ErrorMessage { get; set; } = "";
    }

    internal static class RarProcessor
    {
        public static List<RarProcessItem> ScanRarFiles(string folderPath)
        {
            var result = new List<RarProcessItem>();
            if (!Directory.Exists(folderPath))
                return result;

            var rarFiles = Directory.GetFiles(folderPath, "*.rar", SearchOption.TopDirectoryOnly);
            StartupHandler.WriteStartupLog($"[RarProcessor] ScanRarFiles folder={folderPath}, found {rarFiles.Length} rar files");
            
            foreach (var rarFile in rarFiles)
            {
                try
                {
                    var item = AnalyzeRarFile(rarFile);
                    StartupHandler.WriteStartupLog($"[RarProcessor] Analyzed {item.FileName}: FolderCount={item.FolderCount}");
                    if (item.FolderCount >= 2)
                    {
                        // RARファイル名と親フォルダパスをキャッシュに登録
                        string rarFileName = item.FileName;
                        string parentFolderPath = Path.GetDirectoryName(rarFile) ?? rarFile;
                        RarPathCache.RegisterRarPath(rarFileName, parentFolderPath);
                        result.Add(item);
                    }
                    else
                    {
                        StartupHandler.WriteStartupLog($"[RarProcessor] Skipped {item.FileName}: FolderCount={item.FolderCount} < 2");
                    }
                }
                catch (Exception ex)
                {
                    StartupHandler.WriteErrorLog($"[RarProcessor] Scan failed: {rarFile} -> {ex.Message}");
                }
            }

            // バッチ登録したキャッシュを一度に保存
            RarPathCache.FlushCache();

            return result;
        }

        private static RarProcessItem AnalyzeRarFile(string rarPath)
        {
            var item = new RarProcessItem { RarPath = rarPath };

            var (startVol, endVol) = VolumeNameParser.TryParseVolumeRange(Path.GetFileNameWithoutExtension(rarPath));
            item.StartVolume = startVol;
            item.EndVolume = endVol;

            using var archive = ArchiveFactory.OpenArchive(rarPath);
            var rootFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // 1段目が1つの場合、2段目もチェックするための辞書
            var secondLevelFolders = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            var entries = archive.Entries.Where(e => !e.IsDirectory).ToList();
            StartupHandler.WriteStartupLog($"[RarProcessor] OpenArchive {Path.GetFileName(rarPath)}: found {entries.Count} entries");

            foreach (var entry in entries)
            {
                string entryPath = entry.Key ?? string.Empty;
                string[] parts = entryPath.Split('/', '\\');
                if (parts.Length > 0)
                {
                    string rootFolder = parts[0];
                    if (string.IsNullOrEmpty(rootFolder))
                        continue;
                    rootFolders.Add(rootFolder);
                    // 2段目のフォルダも記録
                    if (parts.Length > 1)
                    {
                        string secondFolder = parts[1];
                        if (string.IsNullOrEmpty(secondFolder))
                            continue;
                        if (!secondLevelFolders.ContainsKey(rootFolder))
                            secondLevelFolders[rootFolder] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        secondLevelFolders[rootFolder].Add(secondFolder);
                    }
                }
            }

            int folderCount = rootFolders.Count;
            List<string> subFolders = rootFolders.OrderBy(x => x).ToList();

            // 1段目が1つの場合、2段目をチェック（ただし3段構造がある場合のみ）
            if (folderCount == 1)
            {
                string onlyRoot = rootFolders.First();
                if (secondLevelFolders.TryGetValue(onlyRoot, out var level2))
                {
                    // 2段目の数が多い（10以上）場合は、ファイル名としてカウントしない
                    // 例: v03s/001.jpg, v03s/002.jpg ... → 155個のファイル
                    // 例: v01-02/v01/001.jpg → v01, v02 の2フォルダ
                    // 判断基準: 2段目の数が2以上10以下ならフォルダ、それ以外はファイルとみなす
                    if (level2.Count >= 2 && level2.Count <= 10)
                    {
                        folderCount = level2.Count;
                        subFolders = level2.OrderBy(x => x).ToList();
                        StartupHandler.WriteStartupLog($"[RarProcessor] {Path.GetFileName(rarPath)}: root=1, level2 has {level2.Count} folders: {string.Join(", ", level2)}");
                    }
                    else
                    {
                        StartupHandler.WriteStartupLog($"[RarProcessor] {Path.GetFileName(rarPath)}: root=1, level2 has {level2.Count} items → 単一フォルダ");
                    }
                }
            }
            else
            {
                StartupHandler.WriteStartupLog($"[RarProcessor] {Path.GetFileName(rarPath)} root folders: {string.Join(", ", rootFolders)}");
            }

            item.FolderCount = folderCount;
            item.SubFolders = subFolders;

            return item;
        }

        public static async Task ProcessSelectedAsync(
            List<RarProcessItem> items,
            IProgress<(int current, int total, string fileName, string status)> progress,
            CancellationToken cancellationToken)
        {
            int total = items.Count(i => i.Selected);
            int current = 0;

            foreach (var item in items.Where(i => i.Selected))
            {
                cancellationToken.ThrowIfCancellationRequested();
                
                current++;
                progress.Report((current, total, item.FileName, "解凍中..."));
                item.Status = "解凍中...";

                string? extractRoot = null;
                try
                {
                    extractRoot = await Task.Run(() => ExtractRar(item.RarPath, new Progress<string>(s => progress.Report((current, total, item.FileName, s)))), cancellationToken);
                    
                    if (extractRoot == null)
                    {
                        item.Status = "失敗: 解凍失敗";
                        continue;
                    }

                    progress.Report((current, total, item.FileName, "巻フォルダ検出中..."));
                    item.Status = "巻フォルダ検出中...";

                    var allDirs = Directory.GetDirectories(extractRoot);
                    StartupHandler.WriteStartupLog($"[RarProcessor] {item.FileName}: ExtractRoot={extractRoot}, Found {allDirs.Length} directories: {string.Join(", ", allDirs.Select(Path.GetFileName))}");

                    var volumeFolders = VolumeNameParser.FindVolumeFolders(extractRoot);
                    
                    // 1段目で0件なら、再帰探索にフォールバック
                    if (volumeFolders.Count == 0)
                    {
                        StartupHandler.WriteStartupLog($"[RarProcessor] {item.FileName}: 1段目で0件、再帰探索にフォールバック");
                        volumeFolders = VolumeNameParser.FindVolumeFolders(extractRoot, recursive: true);
                        StartupHandler.WriteStartupLog($"[RarProcessor] {item.FileName}: 再帰探索結果 {volumeFolders.Count} folders: {string.Join(", ", volumeFolders.Select(v => $"{Path.GetFileName(v.folderPath)}={v.volumeNumber}"))}");
                        
                        // 再帰探索で同じ巻数番号が複数見つかった場合、パスが短い方（浅い方）のみを使用
                        var grouped = volumeFolders.GroupBy(v => v.volumeNumber)
                            .Select(g => g.OrderBy(x => x.folderPath.Length).First())
                            .ToList();
                        if (grouped.Count != volumeFolders.Count)
                        {
                            StartupHandler.WriteStartupLog($"[RarProcessor] {item.FileName}: 重複巻数を除去 {volumeFolders.Count} → {grouped.Count}");
                            volumeFolders = grouped;
                        }
                    }
                    
                    if (volumeFolders.Count == 0)
                    {
                        item.Status = "失敗: 巻フォルダが見つからない";
                        continue;
                    }

                    string rarDir = Path.GetDirectoryName(item.RarPath)!;
                    string baseName = Path.GetFileNameWithoutExtension(item.FileName);

                    progress.Report((current, total, item.FileName, $"圧縮中 ({volumeFolders.Count}巻)..."));
                    item.Status = "圧縮中...";

                    StartupHandler.WriteStartupLog($"[RarProcessor] {item.FileName}: 圧縮ループ開始 - volumeFolders.Count={volumeFolders.Count}");

                    foreach (var (folderPath, volNum) in volumeFolders)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        
                        string zipName = VolumeNameParser.BuildVolumeZipName(baseName, volNum);
                        string zipPath = Path.Combine(rarDir, zipName);

                        if (File.Exists(zipPath))
                        {
                            File.Delete(zipPath);
                        }

                        StartupHandler.WriteStartupLog($"[RarProcessor] {item.FileName}: 圧縮開始 - folder={folderPath}, zip={zipPath}");
                    await Task.Run(() => ZipFolder(folderPath, zipPath, new Progress<string>(s => progress.Report((current, total, item.FileName, $"第{volNum}巻: {s}")))), cancellationToken);
                    StartupHandler.WriteStartupLog($"[RarProcessor] {item.FileName}: 圧縮完了 - zip={zipPath}");
                        
                        progress.Report((current, total, item.FileName, $"圧縮完了: 第{volNum}巻"));
                    }

                    progress.Report((current, total, item.FileName, "クリーンアップ中..."));
                    item.Status = "クリーンアップ中...";

                    StartupHandler.WriteStartupLog($"[RarProcessor] {item.FileName}: クリーンアップ開始 - extractRoot={extractRoot}");
                    StartupHandler.WriteStartupLog($"[RarProcessor] {item.FileName}: extractRootがnullまたは存在しない: {extractRoot == null} / {Directory.Exists(extractRoot ?? "")}");
                    
                    if (extractRoot != null && Directory.Exists(extractRoot))
                    {
                        try
                        {
                            await Task.Run(() =>
                            {
                                // まず全ファイルを削除
                                foreach (var file in Directory.GetFiles(extractRoot, "*", SearchOption.AllDirectories))
                                {
                                    try { File.Delete(file); } catch { }
                                }
                                
                                // ディレクトリを深い方から削除
                                foreach (var dir in Directory.GetDirectories(extractRoot, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
                                {
                                    try { Directory.Delete(dir, false); } catch { }
                                }
                                if (Directory.Exists(extractRoot))
                                {
                                    Directory.Delete(extractRoot, false);
                                }
                            });
                            StartupHandler.WriteStartupLog($"[RarProcessor] {item.FileName}: クリーンアップ完了");
                        }
                        catch (Exception ex)
                        {
                            StartupHandler.WriteErrorLog($"[RarProcessor] {item.FileName}: クリーンアップ失敗 - {ex.Message}");
                        }
                    }
                    item.Status = "完了";
                    progress.Report((current, total, item.FileName, "完了"));
                    StartupHandler.WriteStartupLog($"[RarProcessor] {item.FileName}: 処理完了 - Status={item.Status}");
                }
                catch (OperationCanceledException)
                {
                    item.Status = "キャンセル済み";
                    if (extractRoot != null && Directory.Exists(extractRoot))
                    {
                        try
                        {
                            foreach (var file in Directory.GetFiles(extractRoot, "*", SearchOption.AllDirectories))
                            {
                                try { File.Delete(file); } catch { }
                            }
                            foreach (var dir in Directory.GetDirectories(extractRoot, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
                            {
                                try { Directory.Delete(dir, false); } catch { }
                            }
                            if (Directory.Exists(extractRoot))
                            {
                                Directory.Delete(extractRoot, false);
                            }
                        }
                        catch { }
                    }
                    throw;
                }
                catch (Exception ex)
                {
                    item.Status = $"失敗: {ex.Message}";
                    item.ErrorMessage = ex.ToString();
                    StartupHandler.WriteErrorLog($"[RarProcessor] Process failed: {item.FileName} -> {ex}");
                    
                    if (extractRoot != null && Directory.Exists(extractRoot))
                    {
                        try
                        {
                            foreach (var file in Directory.GetFiles(extractRoot, "*", SearchOption.AllDirectories))
                            {
                                try { File.Delete(file); } catch { }
                            }
                            foreach (var dir in Directory.GetDirectories(extractRoot, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
                            {
                                try { Directory.Delete(dir, false); } catch { }
                            }
                            if (Directory.Exists(extractRoot))
                            {
                                Directory.Delete(extractRoot, false);
                            }
                        }
                        catch { }
                    }
                }
            }
        }

        private static string ExtractRar(string rarPath, IProgress<string> progress)
        {
            string tempRoot = Path.Combine(
                Path.GetTempPath(), 
                $"MangaViewer_RarExtract_{Guid.NewGuid():N}");
            
            Directory.CreateDirectory(tempRoot);

            using var archive = ArchiveFactory.OpenArchive(rarPath);
            var entries = archive.Entries.Where(e => !e.IsDirectory).ToList();
            int totalEntries = entries.Count;
            
            var options = new ExtractionOptions
            {
                ExtractFullPath = true,
                Overwrite = true
            };

            int count = 0;
            foreach (var entry in entries)
            {
                count++;
                if (count % 10 == 0 || count == totalEntries)
                {
                    progress.Report($"解凍中 ({count}/{totalEntries})...");
                }
                entry.WriteToDirectory(tempRoot, options);
            }
            return tempRoot;
        }

        private static void ZipFolder(string sourceFolder, string zipPath, IProgress<string> progress)
        {
            progress.Report("圧縮開始...");
            string parentDir = Path.GetDirectoryName(sourceFolder)!;
            string folderName = Path.GetFileName(sourceFolder);

            ZipFile.CreateFromDirectory(sourceFolder, zipPath, CompressionLevel.Optimal, false, Encoding.UTF8);
            progress.Report("圧縮完了");
        }
    }
}