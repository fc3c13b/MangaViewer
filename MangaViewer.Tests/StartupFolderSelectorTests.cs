using System.Collections.Generic;
using MangaViewer;
using NUnit.Framework;

namespace MangaViewer.Tests;

public class StartupFolderSelectorTests
{
    [Test]
    public void Selects_first_unrated_entry_in_display_order()
    {
        var cj = new CjRoot { Folders = new Dictionary<string, CjFolderEntry>
        {
            ["rated"] = new() { Rating = 9 },
            ["unrated-second"] = new() { Rating = -1 },
            ["unrated-first"] = new() { Rating = -1 }
        }};

        Assert.That(StartupFolderSelector.FindFirstUnrated(
            new[] { "rated", "unrated-first", "unrated-second" }, cj), Is.EqualTo(1));
    }

    [Test]
    public void Falls_back_to_first_entry_when_no_visible_entry_is_unrated()
    {
        var cj = new CjRoot { Folders = new Dictionary<string, CjFolderEntry>
        {
            ["rated"] = new() { Rating = 0 },
            ["hidden-unrated"] = new() { Rating = -1 }
        }};

        Assert.That(StartupFolderSelector.FindFirstUnrated(new[] { "rated" }, cj), Is.Zero);
        Assert.That(StartupFolderSelector.FindFirstUnrated(new[] { "rated" }, null), Is.Zero);
    }
}
