using System.Text;
using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.TestKit;
using Aspose.Words;
using Aspose.Words.Markup;
using Aspose.Words.Properties;
using Aspose.Words.Tables;
using Xunit;

namespace Aspose.Cli.Product.Words.Tests;

/// <summary>
/// Contract regression tests for Words: duplicate mail-merge field rejection, GB18030
/// HTML saved as .txt and --leading-spaces validation, block SDT document order,
/// null listFormat.list error field reporting, DateTime custom property preservation, and
/// render FontSubstitution warning phase.
/// </summary>
public sealed class Wave0WordsRegressionTests : IDisposable
{
    private readonly TempWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void Edit_MailMergeWithDuplicateFieldNames_ReturnsOpsInvalid()
    {
        new Document().Save(_workspace.File("doc.docx"));
        File.WriteAllText(
            _workspace.File("ops.json"),
            """{"ops":[{"do":"mail_merge","args":{"fieldNames":["A","A"],"rows":[["1","2"]]}}]}""");

        CliResult result = _workspace.Run(
            "words", "edit", "doc.docx",
            "--ops", "ops.json",
            "--out", "out.docx",
            "--output-format", "json");

        Assert.Equal((int)ErrorCodes.OpsInvalid.ExitCode, result.ExitCode);
        Assert.Equal(ErrorCodes.OpsInvalid.Name, Error(result)["code"]!.GetValue<string>());
        Assert.False(File.Exists(_workspace.File("out.docx")));
    }

    [Fact]
    public void ConvertHtmlSavedAsTxt_WithGb18030Encoding_PreservesChineseText()
    {
        const string expectedText = "合同的付款条款与交付日期";
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        File.WriteAllBytes(
            _workspace.File("page.txt"),
            Encoding.GetEncoding("gb18030").GetBytes(
                $"<html><head><meta charset=\"utf-8\"></head><body><p>{expectedText}</p></body></html>"));

        _workspace.Run(
            "words", "convert", "page.txt",
            "--to", "docx",
            "--encoding", "gb18030",
            "--auto-numbering-detection", "false",
            "--detect-numbering-with-whitespaces", "false",
            "--detect-hyperlinks", "false",
            "--leading-spaces", "Preserve",
            "--out", "page.docx",
            "--output-format", "json").Succeeded();

        Assert.Contains(expectedText, new Document(_workspace.File("page.docx")).GetText(), StringComparison.Ordinal);
    }

    [Fact]
    public void ConvertHtmlSavedAsTxt_WithInvalidLeadingSpaces_IsRejected()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        File.WriteAllBytes(
            _workspace.File("page.txt"),
            Encoding.GetEncoding("gb18030").GetBytes("<html><body><p>Hello</p></body></html>"));

        CliResult result = _workspace.Run(
            "words", "convert", "page.txt",
            "--to", "docx",
            "--encoding", "gb18030",
            "--auto-numbering-detection", "false",
            "--detect-numbering-with-whitespaces", "false",
            "--detect-hyperlinks", "false",
            "--leading-spaces", "BOGUS",
            "--out", "bogus.docx",
            "--output-format", "json");

        Assert.Equal((int)ErrorCodes.OptionInvalid.ExitCode, result.ExitCode);
        Assert.Equal(ErrorCodes.OptionInvalid.Name, Error(result)["code"]!.GetValue<string>());
        Assert.False(File.Exists(_workspace.File("bogus.docx")));
    }

    [Fact]
    public void Read_BlockSdtWithParagraphsAndTable_PreservesDocumentOrder()
    {
        WriteBlockSdtDocument(_workspace.File("sdt-order.docx"));

        JsonNode all = _workspace.Run(
            "words", "read", "sdt-order.docx",
            "--kind", "paragraph",
            "--kind", "table",
            "--output-format", "json").Json();

        JsonArray ordered = all["objects"]!.AsArray();
        int p1Index = FindIndex(ordered, static item =>
            item["kind"]!.GetValue<string>() == "paragraph"
            && (item["props"]!["text"]?.GetValue<string>() ?? string.Empty).Contains("Paragraph1", StringComparison.Ordinal));
        int tableIndex = FindIndex(ordered, static item => item["kind"]!.GetValue<string>() == "table");
        int p2Index = FindIndex(ordered, static item =>
            item["kind"]!.GetValue<string>() == "paragraph"
            && (item["props"]!["text"]?.GetValue<string>() ?? string.Empty).Contains("Paragraph2", StringComparison.Ordinal));

        Assert.True(p1Index >= 0 && tableIndex >= 0 && p2Index >= 0,
            $"Expected Paragraph1, Table, and Paragraph2 in read output: {ordered.ToJsonString()}");
        Assert.True(p1Index < tableIndex && tableIndex < p2Index,
            $"Expected document order Paragraph1 ({p1Index}) < Table ({tableIndex}) < Paragraph2 ({p2Index}).");
    }

    private static void WriteBlockSdtDocument(string path)
    {
        var document = new Document();
        Body body = document.FirstSection.Body;
        body.RemoveAllChildren();

        var outerSdt = new StructuredDocumentTag(document, SdtType.RichText, MarkupLevel.Block);
        outerSdt.RemoveAllChildren();

        var paragraph1 = new Paragraph(document);
        var inlineSdt = new StructuredDocumentTag(document, SdtType.RichText, MarkupLevel.Inline);
        inlineSdt.RemoveAllChildren();
        inlineSdt.AppendChild(new Run(document, "Paragraph1"));
        paragraph1.AppendChild(inlineSdt);
        outerSdt.AppendChild(paragraph1);

        var table = new Table(document);
        var row = new Row(document);
        var cell = new Cell(document);
        var cellParagraph = new Paragraph(document);
        cellParagraph.AppendChild(new Run(document, "TableCell"));
        cell.AppendChild(cellParagraph);
        row.AppendChild(cell);
        table.AppendChild(row);
        outerSdt.AppendChild(table);

        var paragraph2 = new Paragraph(document);
        paragraph2.AppendChild(new Run(document, "Paragraph2"));
        outerSdt.AppendChild(paragraph2);

        body.AppendChild(outerSdt);
        document.Save(path);
    }

    [Fact]
    public void Edit_SetNullOnParagraphListFormatList_ReportsFieldAsPropsListFormatList()
    {
        new Document().Save(_workspace.File("doc.docx"));
        File.WriteAllText(
            _workspace.File("ops.json"),
            """{"ops":[{"set":"section/0/body/paragraph/0","props":{"listFormat.list":null}}]}""");

        CliResult result = _workspace.Run(
            "words", "edit", "doc.docx",
            "--ops", "ops.json",
            "--out", "out.docx",
            "--output-format", "json");

        JsonNode error = Error(result);
        Assert.Equal(ErrorCodes.OpsInvalid.Name, error["code"]!.GetValue<string>());
        Assert.Equal("props.listFormat.list", error["details"]!["field"]!.GetValue<string>());
        Assert.False(File.Exists(_workspace.File("out.docx")));
    }

    [Fact]
    public void Edit_DateTimeCustomProperty_PreservesPropertyTypeDateTime()
    {
        string input = _workspace.File("custom-date.docx");
        var document = new Document();
        document.CustomDocumentProperties.Add("SignedOn", new DateTime(2026, 3, 1, 9, 30, 0, DateTimeKind.Unspecified));
        document.Save(input);

        File.WriteAllText(
            _workspace.File("ops.json"),
            """{"ops":[{"set":"customProperty/SignedOn","props":{"value":"2026-04-15T14:20:00"}}]}""");

        JsonNode edited = _workspace.Run(
            "words", "edit", "custom-date.docx",
            "--ops", "ops.json",
            "--out", "out.docx",
            "--output-format", "json").Json();

        JsonNode now = edited["ops"]![0]!["now"]!;
        Assert.Equal("DateTime", now["type"]!.GetValue<string>());
        Assert.Equal("2026-04-15T14:20:00", now["value"]!.GetValue<string>());

        var saved = new Document(_workspace.File("out.docx"));
        DocumentProperty? property = saved.CustomDocumentProperties["SignedOn"];
        Assert.NotNull(property);
        Assert.Equal(PropertyType.DateTime, property.Type);
    }

    [Fact]
    public void Render_WithMissingFont_ReportsFontSubstitutionDuringSave()
    {
        string input = _workspace.File("missing-font.docx");
        var builder = new DocumentBuilder();
        builder.Font.Name = "AsposeCliMissingFont_Wave0_31";
        builder.Writeln("Rendered with a missing font.");
        builder.Document.Save(input);

        JsonNode rendered = _workspace.Run(
            "words", "render", "missing-font.docx",
            "--out", "page.png",
            "--output-format", "json").Json();

        JsonArray warnings = Assert.IsType<JsonArray>(rendered["engineWarnings"]);
        Assert.Contains(warnings, static item =>
            item!["type"]!.GetValue<string>() == "FontSubstitution"
            && item["during"]!.GetValue<string>() == "save");
    }

    [Fact]
    public void ConvertPlainText_MissingRequiredOptions_ReportedBeforePasswordAndMissingFile()
    {
        CliResult result = _workspace.Run(
            "words", "convert", "missing.txt",
            "--to", "docx",
            "--out", "out.docx",
            "--password-env", "WORDS_UNSET_SECRET",
            "--output-format", "json");

        Assert.Equal((int)ErrorCodes.OptionInvalid.ExitCode, result.ExitCode);
        JsonNode error = Error(result);
        Assert.Equal(ErrorCodes.OptionInvalid.Name, error["code"]!.GetValue<string>());
        Assert.Equal("--encoding", error["details"]!["option"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("plain.txt", new[] { "--encoding", "utf-8", "--auto-numbering-detection", "false", "--detect-numbering-with-whitespaces", "false", "--detect-hyperlinks", "false", "--leading-spaces", "Preserve" })]
    [InlineData("notes.md", new[] { "--encoding", "utf-8" })]
    [InlineData("page.html", new string[0])]
    public void ConvertTextOrHtml_WithPassword_IsRefused(string fileName, string[] extraArgs)
    {
        File.WriteAllText(_workspace.File(fileName), "hello", Encoding.UTF8);
        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["WORDS_PASSWORD"] = "secret",
        };
        string[] args =
        [
            "words", "convert", fileName,
            "--to", "docx",
            "--out", "out.docx",
            .. extraArgs,
            "--password-env", "WORDS_PASSWORD",
            "--output-format", "json",
        ];

        CliResult result = _workspace.RunWithEnv(env, args);

        Assert.Equal((int)ErrorCodes.OptionInvalid.ExitCode, result.ExitCode);
        JsonNode error = Error(result);
        Assert.Equal(ErrorCodes.OptionInvalid.Name, error["code"]!.GetValue<string>());
        Assert.Equal("--password-env", error["details"]!["option"]!.GetValue<string>());
        Assert.False(File.Exists(_workspace.File("out.docx")));
    }

    private static int FindIndex(JsonArray items, Func<JsonNode, bool> predicate)
    {
        for (int index = 0; index < items.Count; index++)
        {
            if (items[index] is { } item && predicate(item))
            {
                return index;
            }
        }

        return -1;
    }

    private static JsonNode Error(CliResult result)
    {
        Assert.NotEqual(0, result.ExitCode);
        return JsonNode.Parse(result.StdErr)!["error"]!;
    }
}
