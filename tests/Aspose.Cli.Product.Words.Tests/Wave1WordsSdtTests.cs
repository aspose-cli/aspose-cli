using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.TestKit;
using Aspose.Words;
using Aspose.Words.Markup;
using Xunit;

namespace Aspose.Cli.Product.Words.Tests;

/// <summary>
/// Contract regression tests for Words block SDT root-read behavior: reading paragraphs scoped
/// to a block SDT returns its paragraphs, out-of-range paragraph lookup reports availableCount == 2,
/// and whole-document paragraph read lists each SDT paragraph once.
/// </summary>
public sealed class Wave1WordsSdtTests : IDisposable
{
    private readonly TempWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void Read_AtBlockSdtWithKindParagraph_ReturnsBothParagraphs()
    {
        WriteBlockSdtWithTwoParagraphs(_workspace.File("sdt.docx"));

        JsonNode result = _workspace.Run(
            "words", "read", "sdt.docx",
            "--at", "section/0/body/sdt/0",
            "--kind", "paragraph",
            "--output-format", "json").Json();

        JsonArray objects = result["objects"]!.AsArray();
        Assert.Equal(2, objects.Count);
        string[] texts = [.. objects.Select(static obj => obj!["props"]!["text"]?.GetValue<string>() ?? string.Empty)];
        Assert.Contains("SDT-P1", texts[0], StringComparison.Ordinal);
        Assert.Contains("SDT-P2", texts[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Read_AtBlockSdtOutOfRangeParagraph_ReturnsAddressNotFoundWithAvailableCountTwo()
    {
        WriteBlockSdtWithTwoParagraphs(_workspace.File("sdt.docx"));

        CliResult result = _workspace.Run(
            "words", "read", "sdt.docx",
            "--at", "section/0/body/sdt/0/paragraph/99",
            "--output-format", "json");

        Assert.Equal((int)ErrorCodes.AddressNotFound.ExitCode, result.ExitCode);
        JsonNode error = JsonNode.Parse(result.StdErr)!["error"]!;
        Assert.Equal(ErrorCodes.AddressNotFound.Name, error["code"]!.GetValue<string>());
        Assert.Equal(2, error["details"]!["availableCount"]!.GetValue<int>());
    }

    [Fact]
    public void Read_WholeDocumentKindParagraph_ListsBlockSdtParagraphsOnceEach()
    {
        WriteBlockSdtWithTwoParagraphs(_workspace.File("sdt.docx"));

        JsonNode result = _workspace.Run(
            "words", "read", "sdt.docx",
            "--kind", "paragraph",
            "--output-format", "json").Json();

        JsonArray objects = result["objects"]!.AsArray();
        Assert.Single(objects, static obj =>
            (obj!["props"]!["text"]?.GetValue<string>() ?? string.Empty).Contains("SDT-P1", StringComparison.Ordinal));
        Assert.Single(objects, static obj =>
            (obj!["props"]!["text"]?.GetValue<string>() ?? string.Empty).Contains("SDT-P2", StringComparison.Ordinal));
    }

    private static void WriteBlockSdtWithTwoParagraphs(string path)
    {
        var document = new Document();
        Body body = document.FirstSection.Body;
        body.RemoveAllChildren();

        var sdt = new StructuredDocumentTag(document, SdtType.RichText, MarkupLevel.Block);
        sdt.RemoveAllChildren();

        var p1 = new Paragraph(document);
        p1.AppendChild(new Run(document, "SDT-P1"));
        sdt.AppendChild(p1);

        var p2 = new Paragraph(document);
        p2.AppendChild(new Run(document, "SDT-P2"));
        sdt.AppendChild(p2);

        body.AppendChild(sdt);
        document.Save(path);
    }
}
