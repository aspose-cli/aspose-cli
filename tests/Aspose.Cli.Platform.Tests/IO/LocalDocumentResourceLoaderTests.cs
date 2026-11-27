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
            [("a b.png", "not found"), (Path.Combine("img", "sub.png"), "not found"), ("linked.png", "empty reference")],
            loader.Omitted.Select(static item => (item.Reference, item.Reason)));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
