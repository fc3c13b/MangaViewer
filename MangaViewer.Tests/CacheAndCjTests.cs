using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using MangaViewer;
using NUnit.Framework;

namespace MangaViewer.Tests;

[TestFixture]
public class CacheAndCjTests
{
    private string root = null!;

    [SetUp]
    public void SetUp() => root = Path.Combine(Path.GetTempPath(), "MangaViewerTests-" + Guid.NewGuid().ToString("N"));

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private (string archive, string cache) CreateArchive()
    {
        Directory.CreateDirectory(root);
        string archive = Path.Combine(root, "test.cbz");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            foreach (string name in new[] { "01.jpg", "02.png" })
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(name);
            }
        }
        return (archive, Path.Combine(root, "cache"));
    }

    [Test]
    public void Extraction_marks_complete_only_after_all_pages_exist()
    {
        var (archive, cache) = CreateArchive();
        var pages = CbzProgressiveCache.Begin(cache, archive);
        CbzProgressiveCache.RunFullExtraction(cache, archive, null, CancellationToken.None);
        Assert.That(pages.Count, Is.EqualTo(2));
        Assert.That(pages, Has.All.Matches<string>(File.Exists));
        Assert.That(File.Exists(Path.Combine(cache, ".complete")), Is.True);
    }

    [Test]
    public void Extraction_failure_does_not_mark_cache_complete()
    {
        var (archive, cache) = CreateArchive();
        var pages = CbzProgressiveCache.Begin(cache, archive);
        Directory.CreateDirectory(pages[0]);
        CbzProgressiveCache.RunFullExtraction(cache, archive, null, CancellationToken.None);
        Assert.That(File.Exists(Path.Combine(cache, ".complete")), Is.False);
    }

    [Test]
    public void Cancelled_extraction_does_not_mark_cache_complete()
    {
        var (archive, cache) = CreateArchive();
        CbzProgressiveCache.Begin(cache, archive);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        CbzProgressiveCache.RunFullExtraction(cache, archive, null, cts.Token);
        Assert.That(File.Exists(Path.Combine(cache, ".complete")), Is.False);
    }

    private (string archive, string cache) CreateArchive(params string[] names)
    {
        Directory.CreateDirectory(root);
        string archive = Path.Combine(root, "test.cbz");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            foreach (string name in names)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(name);
            }
        }
        return (archive, Path.Combine(root, "cache"));
    }

    [Test]
    public void Avif_only_cbz_is_listed_and_extracted()
    {
        var (archive, cache) = CreateArchive("01.avif", "02.avif");
        var pages = CbzProgressiveCache.Begin(cache, archive);
        CbzProgressiveCache.RunFullExtraction(cache, archive, null, CancellationToken.None);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages, Has.All.Matches<string>(File.Exists));
        Assert.That(File.Exists(Path.Combine(cache, ".complete")), Is.True);
    }

    [Test]
    public void Mixed_jpg_and_avif_cbz_extracts_both_and_ignores_other_extensions()
    {
        var (archive, cache) = CreateArchive("01.jpg", "02.avif", "03.txt");
        var pages = CbzProgressiveCache.Begin(cache, archive);
        CbzProgressiveCache.RunFullExtraction(cache, archive, null, CancellationToken.None);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages, Has.All.Matches<string>(File.Exists));
        Assert.That(pages, Has.All.Matches<string>(p => Path.GetExtension(p) is ".jpg" or ".avif"));
        Assert.That(File.Exists(Path.Combine(cache, ".complete")), Is.True);
        // キャッシュ再利用時: 2回目の Begin/RunFullExtraction で .complete が維持され全ページ残る
        var again = CbzProgressiveCache.Begin(cache, archive);
        CbzProgressiveCache.RunFullExtraction(cache, archive, null, CancellationToken.None);
        Assert.That(again, Has.Count.EqualTo(2));
        Assert.That(again, Has.All.Matches<string>(File.Exists));
    }

    [Test]
    public void Cj_save_preserves_backup_and_rejects_stale_timestamp()
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "test.json");
        File.WriteAllText(path, "original");
        Assert.That(CjService.TryWriteAtomic(path, new CjRoot(), false), Is.True);
        Assert.That(File.ReadAllText(path + ".bak"), Is.EqualTo("original"));
        string saved = File.ReadAllText(path);
        Assert.That(CjService.TryWriteAtomic(path, new CjRoot(), false), Is.True);
        Assert.That(File.ReadAllText(path + ".bak"), Is.EqualTo(saved));
        Assert.That(CjService.TryWriteAtomic(path, new CjRoot(), false, 1), Is.False);
        Assert.That(File.ReadAllText(path), Is.EqualTo(saved));
    }

    [Test]
    public void Cj_save_does_not_overwrite_if_conflict_copy_fails()
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "test.json");
        File.WriteAllText(path, "original");
        Directory.CreateDirectory(path + ".conflict");
        Assert.That(CjService.TryWriteAtomic(path, new CjRoot(), true), Is.False);
        Assert.That(File.ReadAllText(path), Is.EqualTo("original"));
    }
}
