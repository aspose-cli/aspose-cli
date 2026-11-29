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
    /// are two: they are told apart by their whole names, and only the warning shortens them.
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
        string shown = $"{folder[..120]}... (outside the input folder)";
        Assert.Equal($"2 resource(s) the document references were omitted: {shown}, {shown}.", Assert.IsType<Warning>(loader.Warning).Message);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
