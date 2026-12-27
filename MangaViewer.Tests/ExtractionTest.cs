using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace MangaViewer.Tests
{
    [TestFixture]
    public class ExtractionTest
    {
        // 路径をここで指定してください。
        private const string RarFilePath = @"N:\Mangas\Manga\Manga 0th\いせか 異世界最強の嫁ですが、夜の戦いは俺の方が強いようです 1-7\異世界最強の嫁ですが、夜の戦いは俺の方が強いようです　知略を活かして成り上がるハーレム戦記 第01-02巻.rar";
        private string extractionRoot;

        [SetUp]
        public void Setup()
        {
            // 高優先度で実行
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High;
            extractionRoot = Path.Combine(Path.GetTempPath(), "MangaViewerTestExtraction");
            if (Directory.Exists(extractionRoot)) Directory.Delete(extractionRoot, true);
        }

        [Test]
        [Explicit("Requires a user-specific RAR file and is intended for manual performance checks.")]
        public async Task Test_RarExtraction_AndZip_Verify()
        {
            // Arrange
            Assert.IsTrue(File.Exists(RarFilePath), $"RAR file not found: {RarFilePath}");

            // Act – 解凍
            var sw = Stopwatch.StartNew();
            await Task.Run(() => ExtractArchive(RarFilePath, extractionRoot));
            sw.Stop();
            Console.WriteLine($"Extraction finished in {sw.Elapsed.TotalSeconds:F2}s");

            // Verify at least two subfolders exist
            var subDirs = Directory.GetDirectories(extractionRoot);
            Assert.IsTrue(subDirs.Length >= 2, "Expected at least two subfolders after extraction.");

            // Act – ZIP each subfolder
            foreach (var dir in subDirs)
            {
                var zipPath = Path.Combine(Path.GetDirectoryName(dir)!, $"{Path.GetFileName(dir)}.zip");
                await Task.Run(() => ZipFolder(dir, zipPath));
                Assert.IsTrue(File.Exists(zipPath), $"Zip not created: {zipPath}");
            }

            // Act – Cleanup
            Directory.Delete(extractionRoot, true);
            Assert.IsFalse(Directory.Exists(extractionRoot), "Extraction root not deleted.");
        }

        // Reuse extraction helper from Form1.cs via reflection (or copy the logic here)
        private static void ExtractArchive(string rarPath, string extractDir)
        {
            var options = new ExtractionOptions { ExtractFullPath = true, Overwrite = true };
            using var archive = ArchiveFactory.OpenArchive(rarPath);
            foreach (var entry in archive.Entries.Where(e => !e.IsDirectory))
                entry.WriteToDirectory(extractDir, options);
        }

        private static void ZipFolder(string folderPath, string zipPath)
        {
            System.IO.Compression.ZipFile.CreateFromDirectory(folderPath, zipPath, System.IO.Compression.CompressionLevel.Fastest, false);
        }
    }
}
