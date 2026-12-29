using System.Text.Json;
using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Formats;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.Licensing;
using Aspose.Cli.Sdk.Tables;
using Aspose.Cli.Sdk.Tests;
using Aspose.Cli.Sdk.Text;
using Aspose.Cli.TestKit;
using Json.Schema;
using Xunit;

namespace Aspose.Cli.Platform.Tests.Tables;

/// <summary>
/// Contract regression tests for SDK Tables: search branch pruning, colliding-key pagination for
/// FindAll and Find placements, delete read-back without parent enumeration, and composite file
/// value kind tracking in TableBatch.
/// </summary>
public sealed class Wave1TablesRegressionTests
{
    [Fact]
    public void Search_DoesNotEnumerateUnsearchableSiblingBranch()
    {
        var docKind = new ObjectKind<DummyDoc>("doc", "The document.");
        var textKind = new ObjectKind<TextItem>("text", "A text item.")
        {
            Row.Text<TextItem>("value", "TextItem.Value", static item => item.Value),
        };
        var metadataKind = new ObjectKind<MetadataItem>("metadata", "A metadata container.");
        var detailKind = new ObjectKind<DetailItem>("detail", "A metadata detail.")
        {
            Row.Integer<DetailItem>("code", "DetailItem.Code", static item => item.Code),
        };

        int metadataListCalls = 0;
        int detailListCalls = 0;

        var table = new DocumentTable<DummyDoc>(docKind);
        table.Place(docKind, textKind, new Locator<DummyDoc, TextItem>
        {
            Segment = "text",
            Key = [KeyPart.Index],
            Positional = true,
            Find = static (doc, key) => key.Index() < doc.Texts.Count ? doc.Texts[key.Index()] : null,
            List = static doc => doc.Texts,
            KeyOf = static (doc, item) => Key.Of(doc.Texts.IndexOf(item)),
        });
        table.Place(docKind, metadataKind, new Locator<DummyDoc, MetadataItem>
        {
            Segment = "metadata",
            Key = [KeyPart.Index],
            Positional = true,
            Find = static (doc, key) => key.Index() < doc.Metadata.Count ? doc.Metadata[key.Index()] : null,
            List = doc =>
            {
                metadataListCalls++;
                return doc.Metadata;
            },
            KeyOf = static (doc, item) => Key.Of(doc.Metadata.IndexOf(item)),
        });
        table.Place(metadataKind, detailKind, new Locator<MetadataItem, DetailItem>
        {
            Segment = "detail",
            Key = [KeyPart.Index],
            Positional = true,
            Find = static (meta, key) => key.Index() < meta.Details.Count ? meta.Details[key.Index()] : null,
            List = meta =>
            {
                detailListCalls++;
                return meta.Details;
            },
            KeyOf = static (meta, item) => Key.Of(meta.Details.IndexOf(item)),
        });
        table.SearchesText(textKind, "value");

        var doc = new DummyDoc
        {
            Texts = { new TextItem("alpha needle omega") },
            Metadata = { new MetadataItem { Details = { new DetailItem(42) } } },
        };

        TableSearchOutcome outcome = TableRead.Search(
            new StaticLicense(LicenseState.Licensed),
            new MemoryDocuments(table, doc),
            new TableSearchRequest
            {
                Input = "sample.dummy",
                Query = new SearchQuery(TextSearch.Create("needle", regex: false, caseSensitive: true), 10),
            });

        TableHit hit = Assert.Single(outcome.Hits);
        Assert.Equal("text/0", hit.At);
        Assert.Equal(0, metadataListCalls);
        Assert.Equal(0, detailListCalls);
    }

    [Fact]
    public void Read_FindAllCollidingKeys_PaginatesAllItemsWithoutAddressAmbiguous()
    {
        var docKind = new ObjectKind<DummyDoc>("doc", "The document.");
        var itemKind = new ObjectKind<NamedItem>("item", "A named item.")
        {
            Row.Text<NamedItem>("value", "NamedItem.Value", static item => item.Value),
        };

        var table = new DocumentTable<DummyDoc>(docKind);
        table.Place(docKind, itemKind, new Locator<DummyDoc, NamedItem>
        {
            Segment = "item",
            Key = [KeyPart.Text],
            FindAll = static (doc, key) =>
                [.. doc.NamedItems.Where(item => string.Equals(item.Key, key.Name(), StringComparison.OrdinalIgnoreCase))],
            List = static doc => doc.NamedItems,
            KeyOf = static (_, item) => Key.Of(item.Key),
        });

        var doc = new DummyDoc
        {
            NamedItems =
            {
                new NamedItem("dup", "first"),
                new NamedItem("dup", "second"),
                new NamedItem("dup", "third"),
            },
        };

        List<string> values = PaginateValues(table, doc, maxPages: 6);

        Assert.Equal(["first", "second", "third"], values);
    }

    [Fact]
    public void Read_FindDuplicateKeys_PaginatesAndTerminatesWithoutInfiniteLoop()
    {
        var docKind = new ObjectKind<DummyDoc>("doc", "The document.");
        var itemKind = new ObjectKind<NamedItem>("item", "A named item.")
        {
            Row.Text<NamedItem>("value", "NamedItem.Value", static item => item.Value),
        };

        var table = new DocumentTable<DummyDoc>(docKind);
        table.Place(docKind, itemKind, new Locator<DummyDoc, NamedItem>
        {
            Segment = "item",
            Key = [KeyPart.Text],
            Find = static (doc, key) =>
                doc.NamedItems.FirstOrDefault(item => string.Equals(item.Key, key.Name(), StringComparison.Ordinal)),
            List = static doc => doc.NamedItems,
            KeyOf = static (_, item) => Key.Of(item.Key),
        });

        var doc = new DummyDoc
        {
            NamedItems =
            {
                new NamedItem("same", "first"),
                new NamedItem("same", "second"),
            },
        };

        List<string> values = PaginateValues(table, doc, maxPages: 5);

        Assert.Equal(["first", "second"], values);
    }

    [Fact]
    public void Edit_DeleteReadBack_ReturnsNotExistsWithoutEnumeratingParentList()
    {
        var docKind = new ObjectKind<DummyDoc>("doc", "The document.");
        var itemKind = new ObjectKind<KeyedItem>("item", "A keyed item.")
        {
            Row.UnsignedInteger<KeyedItem>("id", "KeyedItem.Id", static item => item.Id),
        };

        var table = new DocumentTable<DummyDoc>(docKind);
        table.Place(docKind, itemKind, new Locator<DummyDoc, KeyedItem>
        {
            Segment = "item",
            Key = [KeyPart.Id],
            Find = static (doc, key) => doc.KeyedItems.FirstOrDefault(item => item.Id == key.Id()),
            List = static doc =>
            {
                doc.ListCalls++;
                return doc.KeyedItems;
            },
            KeyOf = static (_, item) => Key.Of(item.Id),
            Delete = static (doc, item) => doc.KeyedItems.Remove(item),
        });

        using var directory = new TempDirectory();
        string input = directory.File("input.dummy");
        string output = directory.File("output.dummy");
        File.WriteAllText(input, "1,2");

        var documents = new PersistedDocuments(table);
        TableBatch batch = TableBatch.Parse("""{"ops":[{"delete":"item/1"}]}""", table, new StubInputs());

        TableEditOutcome outcome = TableEdit.Run(
            TestBindings.Create("dummy", static () => new object()).Publishing,
            documents,
            new TableEditRequest
            {
                Input = input,
                Batch = batch,
                Output = new EditOutput(output),
            });

        TableOpReport report = Assert.Single(outcome.Ops);
        Assert.Equal("item/1", report.At);
        Assert.False(report.Exists);
        Assert.Null(report.Now);
        Assert.NotNull(documents.Reopened);
        Assert.Equal(0, documents.Reopened!.ListCalls);
    }

    [Fact]
    public void BatchParse_ListOfFileArgument_TracksResolvedFilePaths()
    {
        var docKind = new ObjectKind<DummyDoc>("doc", "The document.");
        var table = new DocumentTable<DummyDoc>(docKind);
        table.Action(new TableAction<DummyDoc>
        {
            Name = "attach_many",
            Description = "Attaches several files.",
            Arguments = [Argument.Of("files", ValueKinds.ListOf(ValueKinds.File), "Local files to attach.")],
            Run = static (_, _, _) => new ActionResult(null),
        });

        using var directory = new TempDirectory();
        string first = directory.File("first.bin");
        string second = directory.File("second.bin");
        File.WriteAllText(first, "one");
        File.WriteAllText(second, "two");

        string json = $$$"""
            {"ops":[{"do":"attach_many","args":{"files":[{{{JsonSerializer.Serialize(first)}}},{{{JsonSerializer.Serialize(second)}}}]}}]}
            """;

        TableBatch batch = TableBatch.Parse(json, table, new StubInputs());

        Assert.Equal([Path.GetFullPath(first), Path.GetFullPath(second)], batch.Files);
    }

    [Fact]
    public void BatchParse_SetImageDecodeFormatUnsupported_PreservesIndexAtAndField()
    {
        DocumentTable<DummyDoc> table = CreateImagePropTable();
        const string json = """{"ops":[{"set":"item/0","props":{"image":"bad.svg"}}]}""";

        CliException error = Assert.Throws<CliException>(() => TableBatch.Parse(json, table, new FailingInputs(
            readImage: static _ => throw CliErrors.FormatUnsupported("svg", ["png", "jpeg"]))));

        Assert.Equal(ErrorCodes.FormatUnsupported, error.Code);
        Assert.Equal(0, error.Details!["index"]!.GetValue<int>());
        Assert.Equal("item/0", error.Details["at"]!.GetValue<string>());
        Assert.Equal("props.image", error.Details["field"]!.GetValue<string>());
    }

    [Fact]
    public void BatchParse_SetImageDecodeFileNotFound_PreservesIndexAndAtWithoutViolatingNotFoundSchema()
    {
        DocumentTable<DummyDoc> table = CreateImagePropTable();
        const string json = """{"ops":[{"set":"item/0","props":{"image":"missing.png"}}]}""";

        CliException error = Assert.Throws<CliException>(() => TableBatch.Parse(json, table, new FailingInputs(
            readImage: static path => throw CliErrors.FileNotFound(path))));

        Assert.Equal(ErrorCodes.FileNotFound, error.Code);
        Assert.Equal(0, error.Details!["index"]!.GetValue<int>());
        Assert.Equal("item/0", error.Details["at"]!.GetValue<string>());
        Assert.Null(error.Details["field"]);

        JsonSchema schema = (JsonSchema)SchemaTestRegistry.CreateOptions().SchemaRegistry.Get(
            new Uri(ResultEnvelope.SchemaUri("common", NotFoundDetails.SchemaName)))!;
        using JsonDocument details = JsonDocument.Parse(error.Details.ToJsonString());
        Assert.True(schema.Evaluate(details.RootElement).IsValid);
    }

    private static DocumentTable<DummyDoc> CreateImagePropTable()
    {
        var docKind = new ObjectKind<DummyDoc>("doc", "The document.");
        var itemKind = new ObjectKind<TextItem>("item", "An item.")
        {
            Row.Of<TextItem, byte[]>("image", ValueKinds.Image, "TextItem.Image", static _ => [], static (_, _) => { }),
        };
        var table = new DocumentTable<DummyDoc>(docKind);
        table.Place(docKind, itemKind, new Locator<DummyDoc, TextItem>
        {
            Segment = "item",
            Key = [KeyPart.Index],
            Positional = true,
            Find = static (doc, key) => key.Index() < doc.Texts.Count ? doc.Texts[key.Index()] : null,
            List = static doc => doc.Texts,
            KeyOf = static (doc, item) => Key.Of(doc.Texts.IndexOf(item)),
        });
        return table;
    }

    private static List<string> PaginateValues(DocumentTable<DummyDoc> table, DummyDoc doc, int maxPages)
    {
        var values = new List<string>();
        var documents = new MemoryDocuments(table, doc);
        var license = new StaticLicense(LicenseState.Licensed);
        string? from = null;
        int pages = 0;

        while (true)
        {
            pages++;
            Assert.True(pages <= maxPages, $"Pagination exceeded {maxPages} pages and did not terminate.");

            TableReadOutcome page = TableRead.Run(license, documents, new TableReadRequest
            {
                Input = "sample.dummy",
                Kinds = ["item"],
                From = from,
                MaxObjects = 1,
            });

            TableObject obj = Assert.Single(page.Objects);
            values.Add(obj.Props["value"]!.GetValue<string>());

            if (!page.Window.Truncated)
            {
                Assert.Null(page.Window.Next);
                break;
            }

            Assert.NotNull(page.Window.Next);
            from = page.Window.Next!["from"];
        }

        return values;
    }

    private sealed record StaticLicense(LicenseState License) : ILicenseState;

    private sealed class StubInputs : ITableInputs
    {
        public string ResolvePath(string path) => Path.GetFullPath(path);

        public byte[] ReadImage(string path) => File.ReadAllBytes(path);

        public byte[] ReadFile(string path) => File.ReadAllBytes(path);

        public Secret? ReadSecret(string variable) => null;
    }

    private sealed class FailingInputs(Func<string, byte[]> readImage) : ITableInputs
    {
        public string ResolvePath(string path) => Path.GetFullPath(path);

        public byte[] ReadImage(string path) => readImage(path);

        public byte[] ReadFile(string path) => throw new NotSupportedException();

        public Secret? ReadSecret(string variable) => null;
    }

    private sealed class MemoryDocuments(DocumentTable<DummyDoc> table, DummyDoc document) : ITableDocuments<DummyDoc>
    {
        public DocumentTable<DummyDoc> Table => table;

        public IReadOnlyList<FormatDescriptor> Formats => [new("dummy", FormatUse.Input, ".dummy")];

        public IOpenedDocument<DummyDoc> Open(string path, Secret? password, EngineWarningLog warnings) =>
            new OpenedDummyDoc(document);

        public IOpenedDocument<DummyDoc> Reopen(string path, Secret? password, EngineWarningLog warnings) =>
            throw new NotSupportedException();

        public void Save(
            IOpenedDocument<DummyDoc> documentToSave,
            string path,
            string format,
            OutputProtection protection,
            EngineWarningLog warnings) =>
            throw new NotSupportedException();
    }

    private sealed class PersistedDocuments(DocumentTable<DummyDoc> table) : ITableDocuments<DummyDoc>
    {
        public DummyDoc? Reopened { get; private set; }

        public DocumentTable<DummyDoc> Table => table;

        public IReadOnlyList<FormatDescriptor> Formats => [new("dummy", FormatUse.Input, ".dummy")];

        public IOpenedDocument<DummyDoc> Open(string path, Secret? password, EngineWarningLog warnings) =>
            new OpenedDummyDoc(Load(path));

        public IOpenedDocument<DummyDoc> Reopen(string path, Secret? password, EngineWarningLog warnings)
        {
            Reopened = Load(path);
            return new OpenedDummyDoc(Reopened);
        }

        public void Save(
            IOpenedDocument<DummyDoc> document,
            string path,
            string format,
            OutputProtection protection,
            EngineWarningLog warnings) =>
            File.WriteAllText(path, string.Join(',', document.Document.KeyedItems.Select(static item => item.Id)));

        private static DummyDoc Load(string path)
        {
            var doc = new DummyDoc();
            string content = File.ReadAllText(path);
            foreach (string token in content.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                doc.KeyedItems.Add(new KeyedItem(uint.Parse(token, System.Globalization.CultureInfo.InvariantCulture)));
            }

            return doc;
        }
    }

    private sealed class OpenedDummyDoc(DummyDoc document) : IOpenedDocument<DummyDoc>
    {
        public DummyDoc Document { get; } = document;

        public string FormatId => "dummy";

        public IReadOnlyList<Warning> Warnings => [];

        public InputProtection Protection => new(false);

        public long SizeBytes => 64;

        public void Dispose()
        {
        }
    }

    private sealed class DummyDoc
    {
        public int ListCalls { get; set; }

        public List<TextItem> Texts { get; } = [];

        public List<MetadataItem> Metadata { get; } = [];

        public List<NamedItem> NamedItems { get; } = [];

        public List<KeyedItem> KeyedItems { get; } = [];
    }

    private sealed class TextItem(string value)
    {
        public string Value { get; } = value;
    }

    private sealed class MetadataItem
    {
        public List<DetailItem> Details { get; } = [];
    }

    private sealed class DetailItem(int code)
    {
        public int Code { get; } = code;
    }

    private sealed class NamedItem(string key, string value)
    {
        public string Key { get; } = key;

        public string Value { get; } = value;
    }

    private sealed class KeyedItem(uint id)
    {
        public uint Id { get; } = id;
    }
}
