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
        Assert.Equal(
            [("x.png#f", "not found"), ("x.png?v=1", "not found")],
            loader.Omitted.Select(static item => (item.Reference, item.Reason)));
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
        Assert.Equal(
            [("y%41.png", "not found")],
            loader.Omitted.Select(static item => (item.Reference, item.Reason)));
    }

    /// <summary>
    /// A Windows path on a drive is read and named as one path: white space before it is no part
    /// of it, and a trailing dot is, which the boundary refuses as an alias, so the name is the
    /// file looked for and not one beside it. One that holds a NUL names no file.
    /// </summary>
    [Fact]
    public void TryRead_OfAWindowsPath_NamesTheFileItReads()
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
            [("(unreadable reference)", "not a file reference"), ("x.png.", "not an ordinary file"), ("z%41.png", "not found")],
            loader.Omitted.Select(static item => (item.Reference, item.Reason)));
    }

    /// <summary>
    /// A file URI and a Windows path that name one file are one resource, named by the path read,
    /// whose trailing dot or device name the boundary refuses: the engine gives an HTML page's
    /// relative image as the one and its full path as the other.
    /// </summary>
    [Fact]
    public void TryRead_OfAFileUriAndAWindowsPathToOneFile_ListsItOnce()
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
            [("nul.png", "not found"), ("x.png.", "not an ordinary file")],
            loader.Omitted.Select(static item => (item.Reference, item.Reason)));
    }

    /// <summary>
    /// A path rooted on no drive and a file URI are named by the path read: an empty segment kept
    /// before "..", and the escapes a URI reference decodes decoded in the name too.
    /// </summary>
    [Fact]
    public void TryRead_OfAPathRootedOnNoDriveOrAFileUri_NamesTheFileItReads()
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

        Assert.Equal(
            [("(unreadable reference)", "not found"), ("p q.png", "not found"), (Path.Combine("sub", "x.png"), "not found"), (Path.Combine("sub", "y.png"), "not found")],
            loader.Omitted.Select(static item => (item.Reference, item.Reason)));
    }

    /// <summary>
    /// A Windows path's dot segments are removed as a URI removes them, an empty segment kept
    /// before "..", and the name is the file looked for so.
    /// </summary>
    [Fact]
    public void TryRead_OfAWindowsPathWithAnEmptySegment_NamesTheFileItLooksFor()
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
        Assert.Equal(
            [(Path.Combine("sub", "pic.png"), "not found")],
            loader.Omitted.Select(static item => (item.Reference, item.Reason)));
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
    /// reference, whatever order it was asked in, and its warning names the first ten of them.
    /// </summary>
    [Fact]
    public void Omitted_AreListedByReference()
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.html");
        File.WriteAllText(document, "document");
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());

        foreach (int index in Enumerable.Range(0, 12).Reverse())
        {
            Assert.False(loader.TryRead($"{index:D2}.png", out _));
        }

        Assert.Equal(Enumerable.Range(0, 12).Select(static index => $"{index:D2}.png"), loader.Omitted.Select(static item => item.Reference));
        string listed = string.Join(", ", Enumerable.Range(0, 10).Select(static index => $"{index:D2}.png (not found)"));
        Assert.Equal($"12 resource(s) the document references were omitted: {listed}, and 2 more.", Assert.IsType<Warning>(loader.Warning).Message);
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
        string[][] expected = [["a b.png", "a%20b.png"], [Path.Combine("sub", "x.png"), "x.png"], ["a b.png", "a%20b.png"]];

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

                Assert.Equal(expected[index], loader.Omitted.Select(static item => item.Reference));
            }
        }

        static (string, string, string) Html(string uri, string original) => (uri, original, uri);
        static (string, string, string) Markdown(string uri, string original) => (uri, original, original);
    }

    /// <summary>
    /// A resource is named by the address the engine asks for it by, and by the other address it
    /// gives only when it gives none, and a later request by any address it gave for the resource
    /// is that resource, listed once with the reason of the first: Aspose.Words asks again at the
    /// save with no address (WORDS-RESOURCE-EMPTY-URI), and as its OriginalUri the address it
    /// resolved at the load from HTML, and the OriginalUri of the load from Markdown.
    /// </summary>
    [Fact]
    public void Omitted_AreNamedByTheAddressTheEngineAskedBy()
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

        Assert.Equal(
            [("a b.png", "not found"), (Path.Combine("img", "sub.png"), "not found"), ("linked.png", "no address from the engine")],
            loader.Omitted.Select(static item => (item.Reference, item.Reason)));
    }

    /// <summary>
    /// A local resource outside the input folder is named by its full path, so two references that
    /// share a file name are two resources, each with its reason; a share is named by its path too.
    /// </summary>
    [Fact]
    public void Omitted_OutsideTheInputFolder_AreNamedByTheirFullPaths()
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.html");
        File.WriteAllText(document, "document");
        string elsewhere = Path.Combine(Path.GetDirectoryName(_root)!, "elsewhere", "x.png");
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());

        Assert.False(loader.TryRead("x.png", out _));
        Assert.False(loader.TryRead(new Uri(elsewhere).AbsoluteUri, out _));
        Assert.False(loader.TryRead("//example.invalid/proto.png", out _));

        Assert.Equal(
            new[] { (elsewhere, "outside the input folder"), (@"\\example.invalid\proto.png", "network address"), ("x.png", "not found") }
                .OrderBy(static item => item.Item1, StringComparer.Ordinal),
            loader.Omitted.Select(static item => (item.Reference, item.Reason)));
    }

    /// <summary>
    /// A path rooted on no drive, such as /img/x.png, is named on the input folder's drive, where
    /// the loader resolves it and judges it, whatever drive the process's current directory is on.
    /// </summary>
    [Fact]
    public void Omitted_OnNoDrive_AreNamedOnTheInputFoldersDrive()
    {
        char drive = char.ToUpperInvariant(Environment.CurrentDirectory[0]) == 'Z' ? 'Y' : 'Z';
        Assert.Equal($@"{drive}:\img\x.png", LocalDocumentResourceLoader.NameOf("/img/x.png", $@"{drive}:\in"));
        Assert.Equal(Path.Combine("img", "x.png"), LocalDocumentResourceLoader.NameOf(@"\in\img\x.png", $@"{drive}:\in"));

        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.html");
        File.WriteAllText(document, "document");
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());

        Assert.False(loader.TryRead("/img/x.png", out _));

        Assert.Equal(
            [(Path.Combine(Path.GetPathRoot(_root)!, "img", "x.png"), "outside the input folder")],
            loader.Omitted.Select(static item => (item.Reference, item.Reason)));
    }

    /// <summary>
    /// Two resources outside the input folder whose full paths share their first 120 characters
    /// are two: they are told apart by their whole names, and only the warning shortens them,
    /// each to its first and last 60 characters, so each keeps its file name.
    /// </summary>
    [Fact]
    public void Omitted_ThatShareALongPrefix_AreTwo()
    {
        Directory.CreateDirectory(_root);
        string document = Path.Combine(_root, "input.html");
        File.WriteAllText(document, "document");
        string folder = Path.Combine(Path.GetDirectoryName(_root)!, new string('d', 120));
        string region = Path.Combine(folder, "chart-revenue-by-region.png");
        string product = Path.Combine(folder, "chart-revenue-by-product.png");
        using var loader = new LocalDocumentResourceLoader(document, new ResourceBudgetLedger());

        Assert.False(loader.TryRead(region, out _));
        Assert.False(loader.TryRead(product, out _));

        Assert.Equal([product, region], loader.Omitted.Select(static item => item.Reference));
        Assert.Equal(
            $"2 resource(s) the document references were omitted: {product[..60]}...{product[^60..]} (outside the input folder), {region[..60]}...{region[^60..]} (outside the input folder).",
            Assert.IsType<Warning>(loader.Warning).Message);
    }

    /// <summary>
    /// A name longer than 120 characters is written as its first 60 and its last 60 with "..."
    /// between them, so its file name stays; one of 120 is written whole.
    /// </summary>
    [Fact]
    public void Shortened_KeepsTheStartAndTheEndOfALongName()
    {
        string name = $@"D:\reports\{new string('d', 100)}\quarterly-2026\figures\revenue-by-region.png";
        string whole = new('w', 120);

        string shown = LocalDocumentResourceLoader.Shortened(name);

        Assert.Equal($@"D:\reports\{new string('d', 49)}...{new string('d', 15)}\quarterly-2026\figures\revenue-by-region.png", shown);
        Assert.Equal(whole, LocalDocumentResourceLoader.Shortened(whole));
    }

    /// <summary>
    /// A cut that would fall inside a surrogate pair, such as an emoji's, leaves the pair out
    /// whole, so no half of a character is written: that side keeps one character fewer.
    /// </summary>
    [Fact]
    public void Shortened_LeavesOutASurrogatePairACutWouldSplit()
    {
        const string Emoji = "\U0001F600";
        string atHead = new string('h', 59) + Emoji + new string('t', 89);
        string atTail = new string('h', 89) + Emoji + new string('t', 59);

        Assert.Equal(new string('h', 59) + "..." + new string('t', 60), LocalDocumentResourceLoader.Shortened(atHead));
        Assert.Equal(new string('h', 60) + "..." + new string('t', 59), LocalDocumentResourceLoader.Shortened(atTail));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
