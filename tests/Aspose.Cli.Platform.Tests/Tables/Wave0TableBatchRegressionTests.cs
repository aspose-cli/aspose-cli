using System.Text.Json;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Tables;
using Aspose.Cli.TestKit;
using Json.Schema;
using Xunit;

namespace Aspose.Cli.Platform.Tests.Tables;

/// <summary>
/// Regression tests for table batch error code preservation, closed details schemas, and table declaration guards.
/// </summary>
public sealed class Wave0TableBatchRegressionTests
{
    [Fact]
    public void Parse_InvocationFailureAfterOpsInvalid_PreservesInvocationFailureCode()
    {
        DocumentTable<Book> table = CreateBookTable();
        var inputs = new StubInputs(
            readFile: static _ => throw CliErrors.FileTooLarge(actual: 2_000, limit: 1_000));

        string json = """
            {"ops":[
              {"set":"book","props":{"unknown":1}},
              {"do":"attach","args":{"file":"huge.bin"}}
            ]}
            """;

        CliException error = Assert.Throws<CliException>(() => TableBatch.Parse(json, table, inputs));

        Assert.Equal(ErrorCodes.FileTooLarge, error.Code);
    }

    [Fact]
    public void Parse_MultipleFileNotFoundFailures_DoesNotOverwriteCodeToOpsInvalid()
    {
        DocumentTable<Book> table = CreateBookTable();
        var inputs = new StubInputs(
            readFile: static path => throw CliErrors.FileNotFound(path));

        string json = """
            {"ops":[
              {"do":"attach","args":{"file":"missing-a.bin"}},
              {"do":"attach","args":{"file":"missing-b.bin"}}
            ]}
            """;

        CliException error = Assert.Throws<CliException>(() => TableBatch.Parse(json, table, inputs));

        Assert.NotEqual(ErrorCodes.OpsInvalid, error.Code);
        Assert.Equal(ErrorCodes.FileNotFound, error.Code);
        Assert.NotNull(error.Details);
        Assert.Null(error.Details["errors"]);
        Assert.DoesNotContain("details.errors", error.Message, StringComparison.Ordinal);

        JsonSchema schema = (JsonSchema)SchemaTestRegistry.CreateOptions().SchemaRegistry.Get(
            new Uri(ResultEnvelope.SchemaUri("common", NotFoundDetails.SchemaName)))!;
        using JsonDocument details = JsonDocument.Parse(error.Details.ToJsonString());
        Assert.True(schema.Evaluate(details.RootElement).IsValid);
    }

    [Fact]
    public void DocumentTable_AddAlias_DuplicateSegmentOnSameParent_Throws()
    {
        var book = new ObjectKind<Book>("book", "The book.");
        var chapter = new ObjectKind<Chapter>("chapter", "A chapter.");
        var table = new DocumentTable<Book>(book);
        table.Place(book, chapter, new Locator<Book, Chapter>
        {
            Segment = "chapter",
            Key = [KeyPart.Index],
            Find = static (b, key) => key.Index() < b.Chapters.Count ? b.Chapters[key.Index()] : null,
            List = static b => b.Chapters,
            KeyOf = static (b, c) => Key.Of(b.Chapters.IndexOf(c)),
        });

        table.Alias(book, chapter, new AliasLocator<Book, Chapter>
        {
            Segment = "named",
            Key = [KeyPart.Name],
            Find = static (b, key) => [.. b.Chapters.Where(c => c.Name == key.Name())],
            List = static b => b.Chapters.Select(static c => Key.Of(c.Name)),
            Description = "First alias.",
        });

        Assert.ThrowsAny<Exception>(() => table.Alias(book, chapter, new AliasLocator<Book, Chapter>
        {
            Segment = "named",
            Key = [KeyPart.Name],
            Find = static (b, key) => [.. b.Chapters.Where(c => c.Name == key.Name())],
            List = static b => b.Chapters.Select(static c => Key.Of(c.Name)),
            Description = "Duplicate alias.",
        }));
    }

    [Fact]
    public void DocumentTable_AddAdder_SharedNameAcrossParentsWithDifferentTargetKind_Throws()
    {
        var book = new ObjectKind<Book>("book", "The book.");
        var chapter = new ObjectKind<Chapter>("chapter", "A chapter.");
        var note = new ObjectKind<Note>("note", "A note.");
        var table = new DocumentTable<Book>(book);
        PlaceStandard(table, book, chapter, note);

        table.Adds(book, chapter, new Adder<Book, Chapter>
        {
            Name = "entry",
            Description = "Adds a chapter.",
            Create = static (b, _) =>
            {
                var created = new Chapter();
                b.Chapters.Add(created);
                return created;
            },
        });

        Assert.ThrowsAny<Exception>(() => table.Adds(chapter, note, new Adder<Chapter, Note>
        {
            Name = "entry",
            Description = "Adds a note with the same add name.",
            Create = static (c, _) =>
            {
                var created = new Note();
                c.Notes.Add(created);
                return created;
            },
        }));
    }

    [Fact]
    public void DocumentTable_AddAdder_SharedNameAcrossParentsWithMismatchedArguments_Throws()
    {
        var book = new ObjectKind<Book>("book", "The book.");
        var chapter = new ObjectKind<Chapter>("chapter", "A chapter.");
        var note = new ObjectKind<Note>("note", "A note.");
        var table = new DocumentTable<Book>(book);
        PlaceStandard(table, book, chapter, note);
        table.Place(book, note, new Locator<Book, Note>
        {
            Segment = "note",
            Key = [KeyPart.Index],
            Find = static (b, key) => key.Index() < b.Notes.Count ? b.Notes[key.Index()] : null,
            List = static b => b.Notes,
            KeyOf = static (b, n) => Key.Of(b.Notes.IndexOf(n)),
        });

        table.Adds(book, note, new Adder<Book, Note>
        {
            Name = "note",
            Description = "Adds a note to the book.",
            Arguments = [Argument.Of("text", ValueKinds.Text, "Note text.")],
            Create = static (b, _) =>
            {
                var created = new Note();
                b.Notes.Add(created);
                return created;
            },
        });

        Assert.ThrowsAny<Exception>(() => table.Adds(chapter, note, new Adder<Chapter, Note>
        {
            Name = "note",
            Description = "Adds a note to a chapter with different arguments.",
            Arguments = [Argument.Of("priority", ValueKinds.Integer, "Note priority.")],
            Create = static (c, _) =>
            {
                var created = new Note();
                c.Notes.Add(created);
                return created;
            },
        }));
    }

    private static DocumentTable<Book> CreateBookTable()
    {
        var book = new ObjectKind<Book>("book", "The book.")
        {
            Row.Text<Book>("title", "Book.Title", static b => b.Title, static (b, v) => b.Title = v),
        };
        var table = new DocumentTable<Book>(book);
        table.Action(new TableAction<Book>
        {
            Name = "attach",
            Description = "Attaches a file.",
            Arguments = [Argument.Of("file", ValueKinds.FileBytes, "File to attach.")],
            Run = static (_, _, _) => new ActionResult(null),
        });
        return table;
    }

    private static void PlaceStandard(
        DocumentTable<Book> table,
        ObjectKind<Book> book,
        ObjectKind<Chapter> chapter,
        ObjectKind<Note> note)
    {
        table.Place(book, chapter, new Locator<Book, Chapter>
        {
            Segment = "chapter",
            Key = [KeyPart.Index],
            Find = static (b, key) => key.Index() < b.Chapters.Count ? b.Chapters[key.Index()] : null,
            List = static b => b.Chapters,
            KeyOf = static (b, c) => Key.Of(b.Chapters.IndexOf(c)),
        });
        table.Place(chapter, note, new Locator<Chapter, Note>
        {
            Segment = "note",
            Key = [KeyPart.Index],
            Find = static (c, key) => key.Index() < c.Notes.Count ? c.Notes[key.Index()] : null,
            List = static c => c.Notes,
            KeyOf = static (c, n) => Key.Of(c.Notes.IndexOf(n)),
        });
    }

    private sealed class StubInputs(Func<string, byte[]> readFile) : ITableInputs
    {
        public string ResolvePath(string path) => Path.GetFullPath(path);

        public byte[] ReadImage(string path) => readFile(path);

        public byte[] ReadFile(string path) => readFile(path);

        public Secret? ReadSecret(string variable) => null;
    }

    private sealed class Book
    {
        public string Title { get; set; } = string.Empty;

        public List<Chapter> Chapters { get; } = [];

        public List<Note> Notes { get; } = [];
    }

    private sealed class Chapter
    {
        public string Name { get; set; } = string.Empty;

        public List<Note> Notes { get; } = [];
    }

    private sealed class Note;
}
