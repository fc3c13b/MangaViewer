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
            
            foreach (var rarFile in rarFiles)
            {
                try
                {
                    var item = AnalyzeRarFile(rarFile);
                    if (item.FolderCount >= 2)
                    {
                        result.Add(item);
                    }
                }
                catch (Exception ex)
                {
                    StartupHandler.WriteErrorLog($"[RarProcessor] Scan failed: {rarFile} -> {ex.Message}");
                }
            }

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

            foreach (var entry in archive.Entries.Where(e => !e.IsDirectory))
            {
                string entryPath = entry.Key;
                string[] parts = entryPath.Split('/', '\\');
                if (parts.Length > 0)
                {
                    rootFolders.Add(parts[0]);
                }
            }

            item.FolderCount = rootFolders.Count;
            item.SubFolders = rootFolders.OrderBy(x => x).ToList();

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

                string extractRoot = null;
                try
                {
                    extractRoot = await Task.Run(() => ExtractRar(item.RarPath), cancellationToken);
                    
                    if (extractRoot == null)
                    {
                        item.Status = "失敗: 解凍失敗";
                        continue;
                    }

                    progress.Report((current, total, item.FileName, "巻フォルダ検出中..."));
                    item.Status = "巻フォルダ検出中...";

                    var volumeFolders = VolumeNameParser.FindVolumeFolders(extractRoot);
                    
                    if (volumeFolders.Count == 0)
                    {
                        item.Status = "失敗: 巻フォルダが見つからない";
                        continue;
                    }

                    string rarDir = Path.GetDirectoryName(item.RarPath)!;
                    string baseName = Path.GetFileNameWithoutExtension(item.FileName);

                    progress.Report((current, total, item.FileName, $"圧縮中 ({volumeFolders.Count}巻)..."));
                    item.Status = "圧縮中...";

                    foreach (var (folderPath, volNum) in volumeFolders)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        
                        string zipName = VolumeNameParser.BuildVolumeZipName(baseName, volNum);
                        string zipPath = Path.Combine(rarDir, zipName);

                        if (File.Exists(zipPath))
                        {
                            File.Delete(zipPath);
                        }

                        await Task.Run(() => ZipFolder(folderPath, zipPath), cancellationToken);
                        
                        progress.Report((current, total, item.FileName, $"圧縮完了: 第{volNum}巻"));
                    }

                    progress.Report((current, total, item.FileName, "クリーンアップ中..."));
                    item.Status = "クリーンアップ中...";

                    Directory.Delete(extractRoot, true);
                    item.Status = "完了";
                }
                catch (OperationCanceledException)
                {
                    item.Status = "キャンセル済み";
                    if (extractRoot != null && Directory.Exists(extractRoot))
                    {
                        try { Directory.Delete(extractRoot, true); } catch { }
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
                        try { Directory.Delete(extractRoot, true); } catch { }
                    }
                }
            }
        }

        private static string ExtractRar(string rarPath)
        {
            string tempRoot = Path.Combine(
                Path.GetTempPath(), 
                $"MangaViewer_RarExtract_{Guid.NewGuid():N}");
            
            Directory.CreateDirectory(tempRoot);

            using var archive = ArchiveFactory.OpenArchive(rarPath);
            var options = new ExtractionOptions
            {
                ExtractFullPath = true,
                Overwrite = true
            };

            archive.WriteToDirectory(tempRoot, options);
            return tempRoot;
        }

        private static void ZipFolder(string sourceFolder, string zipPath)
        {
            string parentDir = Path.GetDirectoryName(sourceFolder)!;
            string folderName = Path.GetFileName(sourceFolder);

            ZipFile.CreateFromDirectory(sourceFolder, zipPath, CompressionLevel.Optimal, false, Encoding.UTF8);
        }
    }
}