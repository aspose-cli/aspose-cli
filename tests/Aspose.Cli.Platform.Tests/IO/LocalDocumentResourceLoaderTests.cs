using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Input;
using Xunit;

namespace Aspose.Cli.Platform.Tests.IO;

public sealed class LocalDocumentResourceLoaderTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "aspose-cli-resource-tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public void TryRead_AllowsOnlyGuardedLocalFiles()
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.html");
        string local = Path.Combine(_root, "image.bin");
        File.WriteAllText(document, "document");
        File.WriteAllBytes(local, [1, 2, 3]);
        var budgets = new ResourceBudgetLedger();
        using var loader = new LocalDocumentResourceLoader(document, budgets);

        Assert.True(loader.TryRead("image.bin", out byte[] bytes));
        Assert.Equal([1, 2, 3], bytes);
        Assert.True(loader.TryRead(new Uri(local).AbsoluteUri, out bytes));
        Assert.Equal([1, 2, 3], bytes);
        Assert.False(loader.TryRead("../outside.bin", out _));
        Assert.False(loader.TryRead("https://example.invalid/image.bin", out _));
    }

    [Theory]
    [InlineData("https://example.invalid/image.png")]
    [InlineData("http://example.invalid/image.png")]
    [InlineData("//example.invalid/image.png")]
    [InlineData("data:image/png;base64,AA==")]
    [InlineData("file:///outside/image.png")]
    [InlineData("\\\\server\\share\\image.png")]
    [InlineData("../outside.png")]
    public void TryRead_BlocksExternalAndEscapingReferences(string reference)
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.html");
        File.WriteAllText(document, "document");
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());

        Assert.False(loader.TryRead(reference, out byte[] bytes));
        Assert.Empty(bytes);
    }

    [Fact]
    public void TryRead_EnforcesItemAndAggregateBudgets()
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.html");
        File.WriteAllText(document, "document");
        File.WriteAllBytes(Path.Combine(_root, "one.bin"), [1, 2]);
        File.WriteAllBytes(Path.Combine(_root, "two.bin"), [3, 4]);
        using var loader = new LocalDocumentResourceLoader(
            document, new ResourceBudgetLedger(),
            maximumItems: 1,
            maximumItemBytes: 2,
            maximumTotalBytes: 2);

        Assert.True(loader.TryRead("one.bin", out _));
        Assert.False(loader.TryRead("two.bin", out _));
    }

    /// <summary>
    /// An address the engine gives as a file path, as Aspose.Cells gives DefaultPath, names the
    /// file of that name below the input folder, with the '%', '#' and '?' that a URI reference
    /// would decode or end at; a file of the name a URI reference reads is not read.
    /// </summary>
    [Fact]
    public void TryRead_OfAPath_ReadsTheFileOfThatName()
    {
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        string document = Path.Combine(_root, "input.xlsx");
        File.WriteAllText(document, "document");
        (string Name, byte Content)[] files = [("p%20q.png", 1), ("p q.png", 2), ("a#b.png", 3), ("a", 4), ("100%.png", 5), (Path.Combine("sub", "p%20q.png"), 6), ("x.png", 7)];
        foreach ((string name, byte content) in files)
        {
            File.WriteAllBytes(Path.Combine(_root, name), [content]);
        }
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());

        byte[] Read(string reference) => loader.TryRead(reference, out byte[] data, asPath: true) ? data : [];

        Assert.Equal([1], Read("p%20q.png"));
        Assert.Equal([3], Read("a#b.png"));
        Assert.Equal([5], Read("100%.png"));
        Assert.Equal([6], Read("sub/p%20q.png"));
        Assert.Empty(Read("x.png?v=1"));
        Assert.Empty(Read("x.png#f"));
        Assert.Equal(["x.png#f", "x.png?v=1"], loader.Omitted);
    }

    /// <summary>
    /// A Windows path on a drive is a path, as every engine gives one with its escapes decoded
    /// already: it names the file of that name, its escapes kept, whether or not the caller says
    /// the engine gives paths, and one that is missing is named so.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryRead_OfAWindowsPath_ReadsTheFileOfThatName(bool asPath)
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.pptx");
        File.WriteAllText(document, "document");
        (string Name, byte Content)[] files = [("x%41.png", 1), ("xA.png", 2), ("%E4%B8%AD.png", 3), ("中.png", 4)];
        foreach ((string name, byte content) in files)
        {
            File.WriteAllBytes(Path.Combine(_root, name), [content]);
        }
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());

        byte[] Read(string reference) => loader.TryRead(reference, out byte[] data, asPath: asPath) ? data : [];

        Assert.Equal([1], Read(Path.Combine(_root, "x%41.png")));
        Assert.Equal([1], Read(Path.Combine(_root, "x%41.png").Replace('\\', '/')));
        Assert.Equal([3], Read(Path.Combine(_root, "%E4%B8%AD.png")));
        Assert.Empty(Read(Path.Combine(_root, "y%41.png")));
        Assert.Equal([Path.Combine(_root, "y%41.png")], loader.Omitted);
    }

    /// <summary>
    /// A Windows path on a drive is read as one path: white space before it is no part of it, and
    /// a trailing dot is, which the boundary refuses as an alias, so the file beside it is not
    /// read. One that holds a NUL names no file. Each left out is recorded as given.
    /// </summary>
    [Fact]
    public void TryRead_OfAWindowsPath_ReadsTheFileItNames()
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.xlsx");
        File.WriteAllText(document, "document");
        (string Name, byte Content)[] files = [("y%41.png", 1), ("yA.png", 2), ("x.png", 3)];
        foreach ((string name, byte content) in files)
        {
            File.WriteAllBytes(Path.Combine(_root, name), [content]);
        }
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());

        byte[] Read(string reference) => loader.TryRead(reference, out byte[] data, asPath: true) ? data : [];

        Assert.Equal([1], Read(" " + Path.Combine(_root, "y%41.png")));
        Assert.Empty(Read(" " + Path.Combine(_root, "z%41.png")));
        Assert.Empty(Read(Path.Combine(_root, "x.png.")));
        Assert.Empty(Read(_root + Path.DirectorySeparatorChar + "\0.png"));
        Assert.Equal(
            new[] { " " + Path.Combine(_root, "z%41.png"), Path.Combine(_root, "x.png."), _root + Path.DirectorySeparatorChar + "\0.png" }.Order(StringComparer.Ordinal),
            loader.Omitted);
    }

    /// <summary>
    /// A file URI and a Windows path that name one file, whose trailing dot or device name the
    /// boundary refuses, are each left out and recorded by the address given: the engine gives an
    /// HTML page's relative image as the one and its full path as the other.
    /// </summary>
    [Fact]
    public void TryRead_OfAFileUriAndAWindowsPathToOneFile_RecordsEachAddress()
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.html");
        File.WriteAllText(document, "document");
        File.WriteAllBytes(Path.Combine(_root, "x.png"), [1]);
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());
        string uri = "file:///" + _root.Replace('\\', '/') + "/";

        foreach (string name in new[] { "x.png.", "nul.png" })
        {
            Assert.False(loader.TryRead(uri + name, out _));
            Assert.False(loader.TryRead(Path.Combine(_root, name), out _));
        }

        Assert.Equal(
            new[] { "x.png.", "nul.png" }.SelectMany(name => new[] { uri + name, Path.Combine(_root, name) }).Order(StringComparer.Ordinal),
            loader.Omitted);
    }

    /// <summary>
    /// A path rooted on no drive and a file URI are read as the path they resolve to: an empty
    /// segment kept before "..", and the escapes a URI reference decodes decoded. Each left out is
    /// recorded as given.
    /// </summary>
    [Fact]
    public void TryRead_OfAPathRootedOnNoDriveOrAFileUri_ReadsTheFileItResolvesTo()
    {
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        string document = Path.Combine(_root, "input.pptx");
        File.WriteAllText(document, "document");
        File.WriteAllBytes(Path.Combine(_root, "x.png"), [1]);
        File.WriteAllBytes(Path.Combine(_root, "p%20q.png"), [2]);
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());
        string rooted = _root[2..].Replace('\\', '/');

        Assert.False(loader.TryRead(rooted + "/sub//../x.png", out _));
        Assert.False(loader.TryRead("file:///" + _root.Replace('\\', '/') + "/sub//../y.png", out _));
        Assert.False(loader.TryRead(rooted + "/p%20q.png", out _));
        Assert.True(loader.TryRead(rooted + "/p%20q.png", out byte[] data, asPath: true));
        Assert.Equal([2], data);
        Assert.False(loader.TryRead("file:///" + _root.Replace('\\', '/') + "/%00.png", out _));

        string uri = "file:///" + _root.Replace('\\', '/');
        Assert.Equal(
            new[] { rooted + "/sub//../x.png", uri + "/sub//../y.png", rooted + "/p%20q.png", uri + "/%00.png" }.Order(StringComparer.Ordinal),
            loader.Omitted);
    }

    /// <summary>
    /// A Windows path's dot segments are removed as a URI removes them, an empty segment kept
    /// before "..", and the file looked for so is read.
    /// </summary>
    [Fact]
    public void TryRead_OfAWindowsPathWithAnEmptySegment_ReadsTheFileItLooksFor()
    {
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        string document = Path.Combine(_root, "input.xlsx");
        File.WriteAllText(document, "document");
        File.WriteAllBytes(Path.Combine(_root, "pic.png"), [1]);
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());
        string root = _root.Replace('\\', '/');

        Assert.True(loader.TryRead(root + "/sub/../pic.png", out byte[] data));
        Assert.Equal([1], data);
        Assert.False(loader.TryRead(root + "/sub//../pic.png", out _));
        Assert.Equal([root + "/sub//../pic.png"], loader.Omitted);
    }

    /// <summary>
    /// The input folder's file URI names the folder whole, the escapes its name holds included,
    /// so a reference relative to it is read beneath it.
    /// </summary>
    [Theory]
    [InlineData("in%41")]
    [InlineData("in%E4%B8%AD")]
    public void TryRead_InAFolderWhoseNameHoldsAnEscape_ReadsTheFilesBesideTheInput(string folder)
    {
        string directory = Directory.CreateDirectory(Path.Combine(_root, folder)).FullName;
        string document = Path.Combine(directory, "input.md");
        File.WriteAllText(document, "document");
        File.WriteAllBytes(Path.Combine(directory, "x.png"), [1]);
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());

        Assert.Equal(directory + Path.DirectorySeparatorChar, new Uri(loader.BaseUri).LocalPath);
        Assert.True(loader.TryRead("x.png", out byte[] uriReference));
        Assert.Equal([1], uriReference);
        Assert.True(loader.TryRead("x.png", out byte[] path, asPath: true));
        Assert.Equal([1], path);
        Assert.Empty(loader.Omitted);
    }

    /// <summary>
    /// An engine asks for resources on several threads, so the loader lists what it left out by
    /// address, whatever order it was asked in, and its warning lists the first 20 of them and
    /// counts them all.
    /// </summary>
    [Fact]
    public void Omitted_AreListedByAddress()
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.html");
        File.WriteAllText(document, "document");
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());

        foreach (int index in Enumerable.Range(0, 25).Reverse())
        {
            Assert.False(loader.TryRead($"{index:D2}.png", out _));
        }

        Assert.Equal(Enumerable.Range(0, 25).Select(static index => $"{index:D2}.png"), loader.Omitted);
        Warning warning = Assert.IsType<Warning>(loader.Warning);
        Assert.Equal(WarningCodes.RemoteResourcesBlocked, warning.Code);
        Assert.True(warning.AffectsCompleteness);
        Assert.Equal(Enumerable.Range(0, 20).Select(static index => $"{index:D2}.png"), warning.Resources!);
        Assert.Equal(25, warning.Count);
    }

    /// <summary>
    /// Which requests are one resource does not depend on the order of a page's references: a
    /// request with an address is the resource of its name, and only one with none is matched
    /// against the addresses earlier requests gave. As Aspose.Words asks for them, from HTML with
    /// a b.png, a%20b.png and a%2520b.png (two files), from HTML whose base is sub/ with x.png and
    /// the page's own x.png (two files), and from Markdown with &lt;a b.png&gt; twice and
    /// a%2520b.png, each loaded forwards and backwards, and then saved: the save asks again with
    /// no address and, as OriginalUri, the Uri of an HTML load and the OriginalUri of a Markdown one.
    /// </summary>
    [Fact]
    public void Omitted_AreTheSame_WhateverTheOrderOfThePagesReferences()
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.html");
        File.WriteAllText(document, "document");
        string page = new Uri(_root + Path.DirectorySeparatorChar).AbsoluteUri;
        (string Uri, string Original, string Saved)[][] pages =
        [
            [Html(page + "a b.png", "a b.png"), Html(page + "a%20b.png", "a%20b.png"), Html(page + "a%2520b.png", "a%2520b.png")],
            [Html(page + "sub/x.png", "x.png"), Html(page + "x.png", page + "x.png")],
            [Markdown("a b.png", "a%20b.png"), Markdown("a b.png", "a%20b.png"), Markdown("a%20b.png", "a%2520b.png")],
        ];
        string[][] expected = [[page + "a b.png", page + "a%20b.png", page + "a%2520b.png"], [page + "sub/x.png", page + "x.png"], ["a b.png", "a%20b.png"]];

        for (int index = 0; index < pages.Length; index++)
        {
            foreach ((string Uri, string Original, string Saved)[] order in new[] { pages[index], [.. pages[index].Reverse()] })
            {
                using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());
                foreach ((string uri, string original, _) in order)
                {
                    Assert.False(loader.TryRead(uri, out _, original: original));
                }

                foreach ((_, _, string saved) in order)
                {
                    Assert.False(loader.TryRead("", out _, original: saved));
                }

                Assert.Equal(expected[index], loader.Omitted);
            }
        }

        static (string, string, string) Html(string uri, string original) => (uri, original, uri);
        static (string, string, string) Markdown(string uri, string original) => (uri, original, original);
    }

    /// <summary>
    /// A resource is recorded by the address the engine asks for it by, and by the other address
    /// it gives only when it gives none, and a later request with no address by any address it
    /// gave for the resource is that resource, listed once: Aspose.Words asks again at the save
    /// with no address (WORDS-RESOURCE-EMPTY-URI), and as its OriginalUri the address it resolved
    /// at the load from HTML, and the OriginalUri of the load from Markdown.
    /// </summary>
    [Fact]
    public void Omitted_AreRecordedByTheAddressTheEngineAskedBy()
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.html");
        File.WriteAllText(document, "document");
        string resolved = Path.Combine(_root, "img", "sub.png");
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());

        Assert.False(loader.TryRead(resolved, out _, original: "img/sub.png"));
        Assert.False(loader.TryRead("", out _, original: resolved));
        Assert.False(loader.TryRead("a b.png", out _, original: "a%20b.png"));
        Assert.False(loader.TryRead("", out _, original: "a%20b.png"));
        Assert.False(loader.TryRead(null, out _, original: "linked.png"));

        Assert.Equal(new[] { resolved, "a b.png", "linked.png" }.Order(StringComparer.Ordinal), loader.Omitted);
    }

    /// <summary>
    /// A resource is recorded by the address the engine gave, whole: a local one outside the input
    /// folder, a share and a path rooted on no drive as given, and two whose addresses share their
    /// first 120 characters as two.
    /// </summary>
    [Fact]
    public void Omitted_AreRecordedAsGiven()
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.html");
        File.WriteAllText(document, "document");
        string elsewhere = new Uri(Path.Combine(Path.GetDirectoryName(_root)!, "elsewhere", "x.png")).AbsoluteUri;
        string folder = Path.Combine(Path.GetDirectoryName(_root)!, new string('d', 120));
        string region = Path.Combine(folder, "chart-revenue-by-region.png");
        string product = Path.Combine(folder, "chart-revenue-by-product.png");
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());

        foreach (string reference in new[] { "x.png", elsewhere, "//example.invalid/proto.png", "/img/x.png", region, product })
        {
            Assert.False(loader.TryRead(reference, out _));
        }

        Assert.Equal(
            new[] { "x.png", elsewhere, "//example.invalid/proto.png", "/img/x.png", region, product }.Order(StringComparer.Ordinal),
            loader.Omitted);
        Assert.Equal(6, loader.Warning!.Count);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
