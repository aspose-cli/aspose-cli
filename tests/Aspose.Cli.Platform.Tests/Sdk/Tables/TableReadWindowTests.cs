using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Formats;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.Licensing;
using Aspose.Cli.Sdk.Tables;
using Xunit;

namespace Aspose.Cli.Sdk.Tests.Tables;

/// <summary>
/// Protective contract tests for <see cref="TableRead.Run{TDocument}"/> windowing and paging:
/// boundary metadata, multi-window walks via <c>window.next</c>, empty/null slots, custom
/// <c>OrderOf</c> interleaving, <c>--at</c> subtrees, <c>--kind</c> and
/// <c>notListedUnlessNamed</c>, alias resolution, invalid <c>--from</c> handling, and lazy row
/// evaluation. Plain in-memory objects only; no engine is involved.
/// </summary>
public sealed class TableReadWindowTests
{
    private static readonly string[] DefaultSampleAddresses =
    [
        "binder",
        "section/10",
        "section/10/note/2",
        "section/10/box/100",
        "section/10/box/100/span/1",
        "section/10/box/100/span/3",
        "section/10/note/0",
        "section/10/box/101",
        "section/20",
        "section/20/note/0",
    ];

    /// <summary>
    /// Window metadata reports exact unit, returned count, remaining total, truncation flag, and
    /// next-window cursor across all <c>--max-objects</c> boundaries.
    /// </summary>
    [Theory]
    [InlineData(1, 1, true, "section/10")]
    [InlineData(3, 3, true, "section/10/box/100")]
    [InlineData(9, 9, true, "section/20/note/0")]
    [InlineData(10, 10, false, null)]
    [InlineData(25, 10, false, null)]
    public void Read_ReportsExactWindowMetadata_AcrossMaxObjectsBoundaries(
        int maxObjects,
        int expectedReturned,
        bool expectedTruncated,
        string? expectedNextFrom)
    {
        Binder binder = Binder.Sample();

        TableReadOutcome outcome = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            MaxObjects = maxObjects,
        });

        Assert.Equal(DefaultSampleAddresses[..expectedReturned], outcome.Objects.Select(static obj => obj.At));
        Assert.Equal("object", outcome.Window.Unit);
        Assert.Equal(expectedReturned, outcome.Window.Returned);
        Assert.Equal(DefaultSampleAddresses.Length, outcome.Window.Total);
        Assert.Equal(expectedTruncated, outcome.Window.Truncated);
        if (expectedNextFrom is null)
        {
            Assert.Null(outcome.Window.Next);
        }
        else
        {
            Assert.NotNull(outcome.Window.Next);
            KeyValuePair<string, string> next = Assert.Single(outcome.Window.Next);
            Assert.Equal(("from", expectedNextFrom), (next.Key, next.Value));
        }

        Assert.Equal(["token", "detail"], outcome.Window.NotListedUnlessNamed);
        Assert.Equal(2, outcome.Inventory.Read["sections"]);
        Assert.Equal(3, outcome.Inventory.Read["notes"]);
    }

    /// <summary>
    /// When <c>--kind</c> matches zero objects—either globally or within an <c>--at</c> subtree—the
    /// window is empty, non-truncated, has no next cursor, and omits <c>notListedUnlessNamed</c>.
    /// </summary>
    [Theory]
    [InlineData(null, "unused")]
    [InlineData("section/20", "box")]
    public void Read_WhenKindMatchesNoObjects_ReturnsEmptyNonTruncatedWindow(string? at, string kind)
    {
        Binder binder = Binder.Sample();

        TableReadOutcome outcome = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            At = at,
            Kinds = [kind],
            MaxObjects = 5,
        });

        Assert.Empty(outcome.Objects);
        Assert.Equal("object", outcome.Window.Unit);
        Assert.Equal(0, outcome.Window.Returned);
        Assert.Equal(0, outcome.Window.Total);
        Assert.False(outcome.Window.Truncated);
        Assert.Null(outcome.Window.Next);
        Assert.Null(outcome.Window.NotListedUnlessNamed);
    }

    /// <summary>
    /// Walking every window via <c>window.next</c> (<c>--from</c>) produces the exact same objects
    /// (addresses, kinds, and properties) as a single full read, with <c>window.total</c>
    /// decreasing by the previously returned count on each step.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(9)]
    [InlineData(10)]
    public void Read_WalkingAllWindowsViaNext_MatchesSingleFullReadItemForItem(int maxObjects)
    {
        Binder binder = Binder.Sample();
        TableReadOutcome full = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            MaxObjects = 100,
        });

        Assert.False(full.Window.Truncated);
        Assert.Null(full.Window.Next);

        List<TableObject> walked = WalkAllWindows(binder, at: null, kinds: [], maxObjects, full);

        AssertSameObjects(full.Objects, walked);
    }

    /// <summary>
    /// Null entries in positional placements hold their indices without being listed or counted in
    /// <c>window.total</c>, and paging advances directly across empty slots to the next non-null
    /// object's canonical address.
    /// </summary>
    [Fact]
    public void Read_AroundNullSlotsInPositionalPlacements_SkipsNullsAndPagesAcrossGaps()
    {
        Binder binder = Binder.Sample();

        TableReadOutcome full = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            At = "section/10/box/100",
            MaxObjects = 100,
        });

        Assert.Equal(
            ["section/10/box/100", "section/10/box/100/span/1", "section/10/box/100/span/3"],
            full.Objects.Select(static obj => obj.At));
        Assert.Equal(3, full.Window.Total);
        Assert.Equal(3, full.Window.Returned);
        Assert.False(full.Window.Truncated);

        List<TableObject> walked = WalkAllWindows(binder, at: "section/10/box/100", kinds: [], maxObjects: 1, full);

        AssertSameObjects(full.Objects, walked);
    }

    /// <summary>
    /// Custom <c>OrderOf</c> interleaves children across placements (including nested subtrees
    /// under interleaved objects) and preserves that exact order across pages, both unfiltered and
    /// with <c>--kind</c>.
    /// </summary>
    [Fact]
    public void Read_WithCustomOrderOf_InterleavesPlacementsAndPagesInDeclaredOrder()
    {
        Binder binder = Binder.Sample();

        TableReadOutcome interleavedKinds = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            At = "section/10",
            Kinds = ["note", "box"],
            MaxObjects = 100,
        });

        Assert.Equal(
            ["section/10/note/2", "section/10/box/100", "section/10/note/0", "section/10/box/101"],
            interleavedKinds.Objects.Select(static obj => obj.At));
        Assert.Equal(["note", "box", "note", "box"], interleavedKinds.Objects.Select(static obj => obj.Kind));
        Assert.Null(interleavedKinds.Window.NotListedUnlessNamed);

        List<TableObject> walked = WalkAllWindows(binder, at: "section/10", kinds: ["note", "box"], maxObjects: 2, interleavedKinds);

        AssertSameObjects(interleavedKinds.Objects, walked);
    }

    /// <summary>
    /// <c>--at</c> scopes the selection, window counts, and <c>notListedUnlessNamed</c> to the
    /// named subtree while keeping whole-document inventory intact.
    /// </summary>
    [Fact]
    public void Read_AtSubtree_ScopesSelectionWindowAndNotListedUnlessNamed()
    {
        Binder binder = Binder.Sample();

        TableReadOutcome sectionFull = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            At = "section/10",
            MaxObjects = 100,
        });
        List<TableObject> sectionWalked = WalkAllWindows(binder, at: "section/10", kinds: [], maxObjects: 2, sectionFull);

        Assert.Equal(DefaultSampleAddresses[1..8], sectionFull.Objects.Select(static obj => obj.At));
        Assert.Equal(["token", "detail"], sectionFull.Window.NotListedUnlessNamed);
        Assert.Equal(2, sectionFull.Inventory.Read["sections"]);
        AssertSameObjects(sectionFull.Objects, sectionWalked);

        TableReadOutcome box = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            At = "section/10/box/100",
            MaxObjects = 100,
        });
        Assert.Equal(["token"], box.Window.NotListedUnlessNamed);

        TableReadOutcome leaf = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            At = "section/10/note/0",
            MaxObjects = 10,
        });
        Assert.Equal(["section/10/note/0"], leaf.Objects.Select(static obj => obj.At));
        Assert.Equal(1, leaf.Window.Returned);
        Assert.Equal(1, leaf.Window.Total);
        Assert.False(leaf.Window.Truncated);
        Assert.Null(leaf.Window.Next);
        Assert.Null(leaf.Window.NotListedUnlessNamed);
    }

    /// <summary>
    /// Naming <c>ListedWhenNamed</c> kinds via <c>--kind</c> lists them in document and
    /// <c>OrderOf</c> order (skipping null slots), clears <c>notListedUnlessNamed</c>, and pages
    /// cleanly across windows.
    /// </summary>
    [Fact]
    public void Read_WithListedWhenNamedKinds_ListsPagesAndClearsNotListedUnlessNamed()
    {
        Binder binder = Binder.Sample();

        TableReadOutcome full = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            Kinds = ["detail", "token"],
            MaxObjects = 100,
        });

        Assert.Equal(
            [
                "section/10/detail/500",
                "section/10/box/100/token/0",
                "section/10/box/100/token/2",
                "section/10/detail/501",
                "section/10/box/101/token/0",
                "section/20/detail/600",
            ],
            full.Objects.Select(static obj => obj.At));
        Assert.Null(full.Window.NotListedUnlessNamed);

        List<TableObject> walked = WalkAllWindows(binder, at: null, kinds: ["detail", "token"], maxObjects: 2, full);

        AssertSameObjects(full.Objects, walked);
    }

    /// <summary>
    /// Aliases in <c>--at</c> and <c>--from</c> resolve to canonical addresses before matching the
    /// selection, so returned addresses and <c>window.next</c> are canonical and match a read using
    /// canonical inputs.
    /// </summary>
    [Fact]
    public void Read_WithAliasInAtOrFrom_ResolvesCanonicalAddressesAndMatchesCanonicalRead()
    {
        Binder binder = Binder.Sample();

        TableReadOutcome viaAliasAt = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            At = "slug/INTRO",
            MaxObjects = 2,
        });
        TableReadOutcome viaCanonicalAt = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            At = "section/10",
            MaxObjects = 2,
        });

        AssertSameObjects(viaCanonicalAt.Objects, viaAliasAt.Objects);
        Assert.Equal(viaCanonicalAt.Window.Total, viaAliasAt.Window.Total);
        Assert.Equal("section/10/box/100", viaAliasAt.Window.Next!["from"]);

        TableReadOutcome viaAliasFrom = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            From = "slug/intro/tag/FIRST",
            MaxObjects = 3,
        });
        TableReadOutcome viaCanonicalFrom = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            From = "section/10/note/2",
            MaxObjects = 3,
        });

        AssertSameObjects(viaCanonicalFrom.Objects, viaAliasFrom.Objects);
        Assert.Equal(8, viaAliasFrom.Window.Total);
        Assert.Equal(3, viaAliasFrom.Window.Returned);
        Assert.True(viaAliasFrom.Window.Truncated);
        Assert.Equal("section/10/box/100/span/3", viaAliasFrom.Window.Next!["from"]);

        TableReadOutcome fromSubtreeRootAlias = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            At = "slug/intro",
            From = "slug/INTRO",
            MaxObjects = 2,
        });

        AssertSameObjects(viaCanonicalAt.Objects, fromSubtreeRootAlias.Objects);
        Assert.Equal(viaCanonicalAt.Window.Total, fromSubtreeRootAlias.Window.Total);
    }

    /// <summary>
    /// A <c>--from</c> address that is not among the objects selected by the read—because it lies
    /// outside <c>--at</c>, is excluded by <c>--kind</c>, is a <c>ListedWhenNamed</c> kind omitted
    /// from <c>--kind</c>, or is an alias resolving to an excluded object—fails with
    /// <c>OPTION_INVALID</c> naming the canonical address.
    /// </summary>
    [Theory]
    [InlineData("section/10", null, "section/20", "section/20")]
    [InlineData(null, "box", "section/10/note/0", "section/10/note/0")]
    [InlineData(null, null, "section/10/detail/500", "section/10/detail/500")]
    [InlineData("section/10", null, "slug/appendix", "section/20")]
    public void Read_WithFromOutsideSelection_ThrowsOptionInvalid(
        string? at,
        string? kind,
        string from,
        string canonicalFrom)
    {
        Binder binder = Binder.Sample();

        CliException error = Assert.Throws<CliException>(() => Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            At = at,
            Kinds = kind is null ? [] : [kind],
            From = from,
        }));

        Assert.Equal(ErrorCodes.OptionInvalid, error.Code);
        Assert.Equal($"Invalid use of --from: {canonicalFrom} is not among the objects this read selects", error.Message);
    }

    /// <summary>A syntactically invalid <c>--from</c> address fails with <c>OPTION_INVALID</c>.</summary>
    [Fact]
    public void Read_WithMalformedFromAddress_ThrowsOptionInvalid()
    {
        Binder binder = Binder.Sample();

        CliException error = Assert.Throws<CliException>(() => Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            From = "unknown/1",
        }));

        Assert.Equal(ErrorCodes.OptionInvalid, error.Code);
    }

    /// <summary>
    /// Row getters are evaluated only for objects returned in the requested window: never for
    /// objects beyond <c>--max-objects</c> on the first window, and never for skipped or trailing
    /// objects on a continuation window.
    /// </summary>
    [Fact]
    public void Read_EvaluatesRowGettersOnlyForObjectsReturnedInWindow()
    {
        Binder binder = Binder.Sample();

        TableReadOutcome first = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            MaxObjects = 3,
        });

        Assert.Equal(["binder", "section/10", "section/10/note/2"], first.Objects.Select(static obj => obj.At));
        Assert.True(first.Window.Truncated);
        Assert.Equal(
            [
                ("binder", "title"),
                ("section/10", "id"),
                ("section/10", "name"),
                ("section/10/note/2", "text"),
            ],
            binder.RowReads);

        binder.RowReads.Clear();

        TableReadOutcome second = Run(binder, new TableReadRequest
        {
            Input = "sample.binder",
            From = first.Window.Next!["from"],
            MaxObjects = 2,
        });

        Assert.Equal(["section/10/box/100", "section/10/box/100/span/1"], second.Objects.Select(static obj => obj.At));
        Assert.Equal(
            [
                ("section/10/box/100", "label"),
                ("section/10/box/100/span/1", "text"),
            ],
            binder.RowReads);
    }

    private static TableReadOutcome Run(Binder binder, TableReadRequest request) =>
        TableRead.Run(new StaticLicense(LicenseState.Licensed), new MemoryBinderDocuments(binder), request);

    private static List<TableObject> WalkAllWindows(
        Binder binder,
        string? at,
        IReadOnlyList<string> kinds,
        int maxObjects,
        TableReadOutcome full)
    {
        var collected = new List<TableObject>();
        string? from = null;
        int guard = 0;

        while (true)
        {
            guard++;
            Assert.True(guard <= full.Objects.Count + 1, "Paging loop did not terminate.");

            TableReadOutcome page = Run(binder, new TableReadRequest
            {
                Input = "sample.binder",
                At = at,
                Kinds = kinds,
                From = from,
                MaxObjects = maxObjects,
            });

            int expectedRemaining = full.Objects.Count - collected.Count;
            int expectedReturned = Math.Min(maxObjects, expectedRemaining);
            bool expectedTruncated = collected.Count + expectedReturned < full.Objects.Count;

            Assert.Equal("object", page.Window.Unit);
            Assert.Equal(expectedReturned, page.Objects.Count);
            Assert.Equal(expectedReturned, page.Window.Returned);
            Assert.Equal(expectedRemaining, page.Window.Total);
            Assert.Equal(expectedTruncated, page.Window.Truncated);
            Assert.Equal(full.Window.NotListedUnlessNamed, page.Window.NotListedUnlessNamed);

            collected.AddRange(page.Objects);

            if (!page.Window.Truncated)
            {
                Assert.Null(page.Window.Next);
                break;
            }

            Assert.NotNull(page.Window.Next);
            KeyValuePair<string, string> next = Assert.Single(page.Window.Next);
            Assert.Equal("from", next.Key);
            Assert.Equal(full.Objects[collected.Count].At, next.Value);
            from = next.Value;
        }

        return collected;
    }

    private static void AssertSameObjects(IReadOnlyList<TableObject> expected, IReadOnlyList<TableObject> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int index = 0; index < expected.Count; index++)
        {
            Assert.Equal(expected[index].At, actual[index].At);
            Assert.Equal(expected[index].Kind, actual[index].Kind);
            Assert.True(
                JsonNode.DeepEquals(expected[index].Props, actual[index].Props),
                $"Props differed at index {index} ({expected[index].At}): expected {expected[index].Props}, got {actual[index].Props}.");
        }
    }

    private sealed record StaticLicense(LicenseState License) : ILicenseState;

    private sealed class MemoryBinderDocuments(Binder binder) : ITableDocuments<Binder>
    {
        public DocumentTable<Binder> Table => BinderTable.Table;

        public IReadOnlyList<FormatDescriptor> Formats => [new("binder", FormatUse.Input, ".binder")];

        public IOpenedDocument<Binder> Open(string path, Secret? password, EngineWarningLog warnings) => new OpenedBinder(binder);

        public IOpenedDocument<Binder> Reopen(string path, Secret? password, EngineWarningLog warnings) => throw new NotSupportedException();

        public void Save(IOpenedDocument<Binder> document, string path, string format, OutputProtection protection, EngineWarningLog warnings) =>
            throw new NotSupportedException();
    }

    private sealed class OpenedBinder(Binder document) : IOpenedDocument<Binder>
    {
        public Binder Document { get; } = document;

        public string FormatId => "binder";

        public IReadOnlyList<Warning> Warnings => [];

        public InputProtection Protection => new(false);

        public long SizeBytes => 64;

        public void Dispose()
        {
        }
    }

    private interface IOrderedItem
    {
        int Order { get; }
    }

    private sealed class Binder
    {
        public string Title { get; init; } = string.Empty;

        public List<Section> Sections { get; } = [];

        public List<(string At, string Row)> RowReads { get; } = [];

        public string Record(string at, string row, string value)
        {
            RowReads.Add((at, row));
            return value;
        }

        public uint Record(string at, string row, uint value)
        {
            RowReads.Add((at, row));
            return value;
        }

        public static Binder Sample()
        {
            var binder = new Binder { Title = "Handbook" };

            var box100 = new Box(binder, "section/10/box/100")
            {
                Id = 100,
                Label = "alpha",
                Order = 20,
                Spans =
                {
                    null,
                    new Span(binder, "section/10/box/100/span/1") { Text = "s-one" },
                    null,
                    new Span(binder, "section/10/box/100/span/3") { Text = "s-three" },
                    null,
                },
                Tokens =
                {
                    new Token(binder, "section/10/box/100/token/0") { Value = "tok-a" },
                    null,
                    new Token(binder, "section/10/box/100/token/2") { Value = "tok-c" },
                },
            };

            var box101 = new Box(binder, "section/10/box/101")
            {
                Id = 101,
                Label = "beta",
                Order = 40,
                Tokens =
                {
                    new Token(binder, "section/10/box/101/token/0") { Value = "tok-d" },
                },
            };

            var intro = new Section(binder, "section/10")
            {
                Id = 10,
                Name = "Intro",
                Slug = "intro",
                Notes =
                {
                    new Note(binder, "section/10/note/0") { Tag = "second", Text = "n-zero", Order = 30 },
                    null,
                    new Note(binder, "section/10/note/2") { Tag = "first", Text = "n-two", Order = 10 },
                },
                Boxes = { box100, box101 },
                Details =
                {
                    new Detail(binder, "section/10/detail/500") { Id = 500, Info = "d-500", Order = 5 },
                    new Detail(binder, "section/10/detail/501") { Id = 501, Info = "d-501", Order = 25 },
                },
            };

            var appendix = new Section(binder, "section/20")
            {
                Id = 20,
                Name = "Appendix",
                Slug = "appendix",
                Notes =
                {
                    new Note(binder, "section/20/note/0") { Tag = "end", Text = "n-end", Order = 10 },
                },
                Details =
                {
                    new Detail(binder, "section/20/detail/600") { Id = 600, Info = "d-600", Order = 1 },
                },
            };

            binder.Sections.Add(intro);
            binder.Sections.Add(appendix);
            return binder;
        }
    }

    private sealed class Section(Binder owner, string address)
    {
        public Binder Owner { get; } = owner;

        public string Address { get; } = address;

        public uint Id { get; init; }

        public string Name { get; init; } = string.Empty;

        public string Slug { get; init; } = string.Empty;

        public List<Note?> Notes { get; } = [];

        public List<Box> Boxes { get; } = [];

        public List<Detail> Details { get; } = [];
    }

    private sealed class Note(Binder owner, string address) : IOrderedItem
    {
        public Binder Owner { get; } = owner;

        public string Address { get; } = address;

        public string Tag { get; init; } = string.Empty;

        public string Text { get; init; } = string.Empty;

        public int Order { get; init; }
    }

    private sealed class Box(Binder owner, string address) : IOrderedItem
    {
        public Binder Owner { get; } = owner;

        public string Address { get; } = address;

        public uint Id { get; init; }

        public string Label { get; init; } = string.Empty;

        public int Order { get; init; }

        public List<Span?> Spans { get; } = [];

        public List<Token?> Tokens { get; } = [];
    }

    private sealed class Span(Binder owner, string address)
    {
        public Binder Owner { get; } = owner;

        public string Address { get; } = address;

        public string Text { get; init; } = string.Empty;
    }

    private sealed class Token(Binder owner, string address)
    {
        public Binder Owner { get; } = owner;

        public string Address { get; } = address;

        public string Value { get; init; } = string.Empty;
    }

    private sealed class Detail(Binder owner, string address) : IOrderedItem
    {
        public Binder Owner { get; } = owner;

        public string Address { get; } = address;

        public uint Id { get; init; }

        public string Info { get; init; } = string.Empty;

        public int Order { get; init; }
    }

    private sealed class UnusedItem;

    private static class BinderTable
    {
        private static readonly ObjectKind<Binder> BinderKind = new("binder", "The binder.")
        {
            Row.Text<Binder>("title", "Binder.Title", static b => b.Record("binder", "title", b.Title)),
        };

        private static readonly ObjectKind<Section> SectionKind = new("section", "A section.")
        {
            Row.UnsignedInteger<Section>("id", "Section.Id", static s => s.Owner.Record(s.Address, "id", s.Id)),
            Row.Text<Section>("name", "Section.Name", static s => s.Owner.Record(s.Address, "name", s.Name)),
        };

        private static readonly ObjectKind<Note> NoteKind = new("note", "A note.")
        {
            Row.Text<Note>("text", "Note.Text", static n => n.Owner.Record(n.Address, "text", n.Text)),
        };

        private static readonly ObjectKind<Box> BoxKind = new("box", "A box.")
        {
            Row.Text<Box>("label", "Box.Label", static b => b.Owner.Record(b.Address, "label", b.Label)),
        };

        private static readonly ObjectKind<Span> SpanKind = new("span", "A span.")
        {
            Row.Text<Span>("text", "Span.Text", static s => s.Owner.Record(s.Address, "text", s.Text)),
        };

        private static readonly ObjectKind<Token> TokenKind = new("token", "A token.")
        {
            Row.Text<Token>("value", "Token.Value", static t => t.Owner.Record(t.Address, "value", t.Value)),
        };

        private static readonly ObjectKind<Detail> DetailKind = new("detail", "A detail.")
        {
            Row.Text<Detail>("info", "Detail.Info", static d => d.Owner.Record(d.Address, "info", d.Info)),
        };

        private static readonly ObjectKind<UnusedItem> UnusedKind = new("unused", "An unused kind.");

        public static DocumentTable<Binder> Table { get; } = Build();

        private static DocumentTable<Binder> Build()
        {
            var table = new DocumentTable<Binder>(BinderKind);
            table.Place(BinderKind, SectionKind, new Locator<Binder, Section>
            {
                Segment = "section",
                Key = [KeyPart.Id],
                Find = static (binder, key) => binder.Sections.FirstOrDefault(section => section.Id == key.Id()),
                List = static binder => binder.Sections,
                KeyOf = static (_, section) => Key.Of(section.Id),
            });
            table.Alias(BinderKind, SectionKind, new AliasLocator<Binder, Section>
            {
                Segment = "slug",
                Key = [KeyPart.Text],
                Find = static (binder, key) => [.. binder.Sections.Where(section => string.Equals(section.Slug, key.Name(), StringComparison.OrdinalIgnoreCase))],
                List = static binder => binder.Sections.Select(static section => Key.Of(section.Slug)),
                Description = "A section by its slug.",
            });
            table.Place(SectionKind, NoteKind, new Locator<Section, Note>
            {
                Segment = "note",
                Key = [KeyPart.Index],
                Positional = true,
                Find = static (section, key) => key.Index() < section.Notes.Count ? section.Notes[key.Index()] : null,
                List = static section => section.Notes!,
                KeyOf = static (section, note) => Key.Of(section.Notes.IndexOf(note)),
            });
            table.Alias(SectionKind, NoteKind, new AliasLocator<Section, Note>
            {
                Segment = "tag",
                Key = [KeyPart.Text],
                Find = static (section, key) => [.. section.Notes.OfType<Note>().Where(note => string.Equals(note.Tag, key.Name(), StringComparison.OrdinalIgnoreCase))],
                List = static section => section.Notes.OfType<Note>().Select(static note => Key.Of(note.Tag)),
                Description = "A note by its tag.",
            });
            table.Place(SectionKind, BoxKind, new Locator<Section, Box>
            {
                Segment = "box",
                Key = [KeyPart.Id],
                Find = static (section, key) => section.Boxes.FirstOrDefault(box => box.Id == key.Id()),
                List = static section => section.Boxes,
                KeyOf = static (_, box) => Key.Of(box.Id),
            });
            table.Place(BoxKind, SpanKind, new Locator<Box, Span>
            {
                Segment = "span",
                Key = [KeyPart.Index],
                Positional = true,
                Find = static (box, key) => key.Index() < box.Spans.Count ? box.Spans[key.Index()] : null,
                List = static box => box.Spans!,
                KeyOf = static (box, span) => Key.Of(box.Spans.IndexOf(span)),
            });
            table.Place(BoxKind, TokenKind, new Locator<Box, Token>
            {
                Segment = "token",
                Key = [KeyPart.Index],
                Positional = true,
                ListedWhenNamed = true,
                Find = static (box, key) => key.Index() < box.Tokens.Count ? box.Tokens[key.Index()] : null,
                List = static box => box.Tokens!,
                KeyOf = static (box, token) => Key.Of(box.Tokens.IndexOf(token)),
            });
            table.Place(SectionKind, DetailKind, new Locator<Section, Detail>
            {
                Segment = "detail",
                Key = [KeyPart.Id],
                ListedWhenNamed = true,
                Find = static (section, key) => section.Details.FirstOrDefault(detail => detail.Id == key.Id()),
                List = static section => section.Details,
                KeyOf = static (_, detail) => Key.Of(detail.Id),
            });
            table.Place(BinderKind, UnusedKind, new Locator<Binder, UnusedItem>
            {
                Segment = "unused",
                Key = [KeyPart.Id],
                Find = static (_, _) => null,
                List = static _ => [],
                KeyOf = static (_, _) => Key.Of(0u),
            });
            table.Orders(SectionKind, static _ => static child => ((IOrderedItem)child).Order);
            table.Inventory(
                [
                    new InventoryKind("sections", "The sections.", SectionKind),
                    new InventoryKind("notes", "The notes.", NoteKind),
                ],
                static binder => new Dictionary<string, long>
                {
                    ["sections"] = binder.Sections.Count,
                    ["notes"] = binder.Sections.Sum(static section => (long)section.Notes.Count(static note => note is not null)),
                });
            return table;
        }
    }
}
