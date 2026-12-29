using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aspose.Cells;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Product.Cells.Tests;

/// <summary>
/// Contract regression tests for Cells: render FontSubstitution during save,
/// whole-column clear_formats without materializing 1,048,576 rows, empty apply_style
/// rejection, CSV --password refusal, duplicate --sheet PDF deduplication, copy_range
/// passwordEnv without file refusal, and Excel serial date 60 consistency.
/// </summary>
public sealed class Wave0CellsRegressionTests : IDisposable
{
    private static readonly Dictionary<string, string?> Passwords = new(StringComparer.Ordinal)
    {
        ["CELLS_PASSWORD"] = "cells-secret",
    };

    private readonly TempWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void Render_WithMissingFont_ReportsFontSubstitutionDuringSave()
    {
        string input = _workspace.File("missing-font.xlsx");
        using (var workbook = new Workbook())
        {
            Cell cell = workbook.Worksheets[0].Cells["A1"];
            cell.PutValue("Rendered with a missing font.");
            Style style = cell.GetStyle();
            style.Font.Name = "AsposeCliMissingFont_Wave0_18a";
            cell.SetStyle(style);
            workbook.Save(input, SaveFormat.Xlsx);
        }

        JsonNode rendered = _workspace.Run(
            "cells", "render", "missing-font.xlsx",
            "--sheet", "Sheet1",
            "--out", "page.png",
            "--output-format", "json").Json();

        JsonArray warnings = Assert.IsType<JsonArray>(rendered["engineWarnings"]);
        Assert.Contains(warnings, static item =>
            item!["type"]!.GetValue<string>() == "FontSubstitution"
            && item["during"]!.GetValue<string>() == "save");
    }

    [Fact]
    public void Edit_ClearFormatsOnWholeColumn_OmitsNowAndClearsFormatting()
    {
        string input = _workspace.File("column.xlsx");
        using (var workbook = new Workbook())
        {
            Cell cell = workbook.Worksheets[0].Cells["A1"];
            cell.PutValue("Bold");
            Style style = cell.GetStyle();
            style.Font.IsBold = true;
            cell.SetStyle(style);
            workbook.Save(input, SaveFormat.Xlsx);
        }

        File.WriteAllText(
            _workspace.File("ops.json"),
            """{"ops":[{"do":"clear_formats","args":{"range":"sheet/Sheet1/range/A:A"}}]}""");

        JsonNode edited = _workspace.Run(
            "cells", "edit", "column.xlsx",
            "--ops", "ops.json",
            "--out", "out.xlsx",
            "--output-format", "json").Json();

        JsonNode op = Assert.Single(edited["ops"]!.AsArray())!;
        Assert.Equal("clear_formats", op["do"]!.GetValue<string>());
        Assert.Null(op["now"]);

        using var saved = new Workbook(_workspace.File("out.xlsx"));
        Assert.False(saved.Worksheets[0].Cells["A1"].GetStyle().Font.IsBold);
    }

    [Fact]
    public void Edit_ApplyStyleWithEmptyStyleObject_ReturnsOpsInvalid()
    {
        using (var workbook = new Workbook())
        {
            workbook.Worksheets[0].Cells["A1"].PutValue("Hello");
            workbook.Save(_workspace.File("book.xlsx"), SaveFormat.Xlsx);
        }

        File.WriteAllText(
            _workspace.File("ops.json"),
            """{"ops":[{"do":"apply_style","args":{"range":"sheet/Sheet1/range/A1","style":{},"flag":["FontBold"]}}]}""");

        CliResult result = _workspace.Run(
            "cells", "edit", "book.xlsx",
            "--ops", "ops.json",
            "--out", "out.xlsx",
            "--output-format", "json");

        Assert.Equal((int)ErrorCodes.OpsInvalid.ExitCode, result.ExitCode);
        Assert.Equal(ErrorCodes.OpsInvalid.Name, Error(result)["code"]!.GetValue<string>());
        Assert.False(File.Exists(_workspace.File("out.xlsx")));
    }

    [Fact]
    public void ConvertCsv_WithPassword_IsRefused()
    {
        File.WriteAllText(_workspace.File("data.csv"), "a,b\n1,2\n", Encoding.UTF8);

        CliResult result = _workspace.RunWithEnv(
            Passwords,
            "cells", "convert", "data.csv",
            "--to", "xlsx",
            "--separator", ",",
            "--encoding", "utf-8",
            "--convert-numbers", "false",
            "--convert-dates", "false",
            "--password-env", "CELLS_PASSWORD",
            "--out", "out.xlsx",
            "--output-format", "json");

        Assert.Equal((int)ErrorCodes.OptionInvalid.ExitCode, result.ExitCode);
        Assert.Equal(ErrorCodes.OptionInvalid.Name, Error(result)["code"]!.GetValue<string>());
        Assert.False(File.Exists(_workspace.File("out.xlsx")));
    }

    [Fact]
    public void ConvertToPdf_WithDuplicateSheetNames_DeduplicatesPages()
    {
        using (var workbook = new Workbook())
        {
            workbook.Worksheets[0].Name = "Sheet1";
            workbook.Worksheets[0].Cells["A1"].PutValue("Hello");
            workbook.Save(_workspace.File("book.xlsx"), SaveFormat.Xlsx);
        }

        _workspace.Run(
            "cells", "convert", "book.xlsx",
            "--to", "pdf",
            "--sheet", "Sheet1",
            "--out", "single.pdf",
            "--output-format", "json").Succeeded();

        JsonNode duplicate = _workspace.Run(
            "cells", "convert", "book.xlsx",
            "--to", "pdf",
            "--sheet", "Sheet1",
            "--sheet", "Sheet1",
            "--out", "dup.pdf",
            "--output-format", "json").Json();

        Assert.Single(duplicate["sheets"]!.AsArray());
        Assert.Equal(
            CountPdfPages(_workspace.File("single.pdf")),
            CountPdfPages(_workspace.File("dup.pdf")));
    }

    [Fact]
    public void Edit_CopyRangeWithPasswordEnvWithoutFile_IsRefused()
    {
        using (var workbook = new Workbook())
        {
            workbook.Worksheets[0].Cells["A1"].PutValue("Source");
            workbook.Save(_workspace.File("book.xlsx"), SaveFormat.Xlsx);
        }

        File.WriteAllText(
            _workspace.File("ops.json"),
            """{"ops":[{"do":"copy_range","args":{"range":"sheet/Sheet1/range/B1","sourceRange":"sheet/Sheet1/range/A1","pasteType":"All","passwordEnv":"CELLS_PASSWORD"}}]}""");

        CliResult result = _workspace.RunWithEnv(
            Passwords,
            "cells", "edit", "book.xlsx",
            "--ops", "ops.json",
            "--out", "out.xlsx",
            "--output-format", "json");

        Assert.Equal((int)ErrorCodes.OpsInvalid.ExitCode, result.ExitCode);
        Assert.Equal(ErrorCodes.OpsInvalid.Name, Error(result)["code"]!.GetValue<string>());
        Assert.False(File.Exists(_workspace.File("out.xlsx")));
    }

    [Fact]
    public void Read_SerialDate60_RangeAndCellAgree()
    {
        string input = _workspace.File("serial60.xlsx");
        using (var workbook = new Workbook())
        {
            Cell cell = workbook.Worksheets[0].Cells["A1"];
            cell.PutValue(60.0);
            Style style = cell.GetStyle();
            style.Number = 14;
            cell.SetStyle(style);
            workbook.Save(input, SaveFormat.Xlsx);
        }

        JsonNode cellRead = _workspace.Run(
            "cells", "read", "serial60.xlsx",
            "--at", "sheet/Sheet1/cell/A1",
            "--output-format", "json").Json();

        JsonNode rangeRead = _workspace.Run(
            "cells", "read", "serial60.xlsx",
            "--at", "sheet/Sheet1/range/A1:A1",
            "--output-format", "json").Json();

        double cellValue = cellRead["objects"]![0]!["props"]!["value"]!.GetValue<double>();
        double rangeValue = rangeRead["objects"]![0]!["props"]!["value"]![0]![0]!.GetValue<double>();
        Assert.Equal(60.0, cellValue);
        Assert.Equal(cellValue, rangeValue);
    }

    private static int CountPdfPages(string path)
    {
        string content = Encoding.ASCII.GetString(File.ReadAllBytes(path));
        return Regex.Matches(content, @"/Type\s*/Page\b").Count;
    }

    private static JsonNode Error(CliResult result)
    {
        Assert.NotEqual(0, result.ExitCode);
        return JsonNode.Parse(result.StdErr)!["error"]!;
    }
}
