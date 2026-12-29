using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Tables;
using Aspose.Cli.TestKit;
using Aspose.Slides;
using Aspose.Slides.Charts;
using Aspose.Slides.Export;
using Xunit;

namespace Aspose.Cli.Product.Slides.Tests;

/// <summary>
/// Contract regression tests for Slides: encrypted non-PPTX edit/convert protection,
/// SVG render font-substitution warnings, nested group shape budget enforcement, slide-filtered
/// media extraction for poster images and table cell fills, and nullable chart values.
/// </summary>
public sealed class Wave0SlidesRegressionTests : IDisposable
{
    private static readonly Dictionary<string, string?> Passwords = new(StringComparer.Ordinal)
    {
        ["SLIDES_PASSWORD"] = "slides-secret",
        ["SLIDES_NEW_PASSWORD"] = "slides-renewed",
    };

    private readonly TempWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Theory]
    [InlineData("locked.ppsx", SaveFormat.Ppsx)]
    [InlineData("locked.potx", SaveFormat.Potx)]
    [InlineData("locked.ppt", SaveFormat.Ppt)]
    public void EditEncryptedFormatInPlace_PreservesEncryption(string fileName, SaveFormat format)
    {
        using (var presentation = new Presentation())
        {
            presentation.ProtectionManager.Encrypt(Passwords["SLIDES_PASSWORD"]!);
            presentation.Save(_workspace.File(fileName), format);
        }

        File.WriteAllText(
            _workspace.File("ops.json"),
            """{"ops":[{"set":"presentation","props":{"title":"Updated"}}]}""");

        JsonNode edited = _workspace.RunWithEnv(
            Passwords,
            "slides", "edit", fileName,
            "--password-env", "SLIDES_PASSWORD",
            "--in-place",
            "--ops", "ops.json",
            "--output-format", "json").Json();

        Assert.True(edited["output"]!["encrypted"]?.GetValue<bool>() == true);
        Assert.DoesNotContain("ENCRYPTION_REMOVED", ResultWarnings.Codes(edited));

        CliResult withoutPassword = _workspace.Run(
            "slides", "read", fileName, "--kind", "presentation", "--output-format", "json");
        Assert.Equal("PASSWORD_REQUIRED", Error(withoutPassword)["code"]!.GetValue<string>());

        JsonNode withPassword = _workspace.RunWithEnv(
            Passwords,
            "slides", "read", fileName,
            "--kind", "presentation",
            "--password-env", "SLIDES_PASSWORD",
            "--output-format", "json").Json();
        Assert.True(withPassword["input"]!["encrypted"]!.GetValue<bool>());
    }

    [Fact]
    public void ConvertWithEncryptEnv_ToPpt_EncryptsOutput()
    {
        _workspace.Run("slides", "create", "plain.pptx", "--output-format", "json").Succeeded();

        JsonNode converted = _workspace.RunWithEnv(
            Passwords,
            "slides", "convert", "plain.pptx",
            "--to", "ppt",
            "--out", "locked.ppt",
            "--encrypt-env", "SLIDES_NEW_PASSWORD",
            "--output-format", "json").Json();

        Assert.True(converted["outputs"]![0]!["encrypted"]?.GetValue<bool>() == true);

        CliResult withoutPassword = _workspace.Run(
            "slides", "read", "locked.ppt", "--kind", "presentation", "--output-format", "json");
        Assert.Equal("PASSWORD_REQUIRED", Error(withoutPassword)["code"]!.GetValue<string>());

        JsonNode withPassword = _workspace.RunWithEnv(
            Passwords,
            "slides", "read", "locked.ppt",
            "--kind", "presentation",
            "--password-env", "SLIDES_NEW_PASSWORD",
            "--output-format", "json").Json();
        Assert.True(withPassword["input"]!["encrypted"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("rekey.ppsx", SaveFormat.Ppsx)]
    [InlineData("rekey.potx", SaveFormat.Potx)]
    [InlineData("rekey.ppt", SaveFormat.Ppt)]
    public void EditWithEncryptEnv_OnProtectedFormat_ReEncryptsInPlace(string fileName, SaveFormat format)
    {
        using (var presentation = new Presentation())
        {
            presentation.ProtectionManager.Encrypt(Passwords["SLIDES_PASSWORD"]!);
            presentation.Save(_workspace.File(fileName), format);
        }

        File.WriteAllText(
            _workspace.File("ops.json"),
            """{"ops":[{"set":"presentation","props":{"title":"Rekeyed"}}]}""");

        JsonNode edited = _workspace.RunWithEnv(
            Passwords,
            "slides", "edit", fileName,
            "--password-env", "SLIDES_PASSWORD",
            "--encrypt-env", "SLIDES_NEW_PASSWORD",
            "--in-place",
            "--ops", "ops.json",
            "--output-format", "json").Json();

        Assert.True(edited["output"]!["encrypted"]?.GetValue<bool>() == true);
        Assert.Equal("PASSWORD_INVALID", Error(_workspace.RunWithEnv(
            Passwords,
            "slides", "read", fileName,
            "--kind", "presentation",
            "--password-env", "SLIDES_PASSWORD",
            "--output-format", "json"))["code"]!.GetValue<string>());
        Assert.True(_workspace.RunWithEnv(
            Passwords,
            "slides", "read", fileName,
            "--kind", "presentation",
            "--password-env", "SLIDES_NEW_PASSWORD",
            "--output-format", "json").Json()["input"]!["encrypted"]!.GetValue<bool>());
    }

    [Fact]
    public void RenderToSvg_WithMissingFont_ReportsFontSubstitutionWarning()
    {
        string input = _workspace.File("missing-font.pptx");
        using (var presentation = new Presentation())
        {
            IAutoShape shape = presentation.Slides[0].Shapes.AddAutoShape(ShapeType.Rectangle, 40, 40, 400, 80);
            shape.TextFrame.Text = "Rendered with a missing font.";
            shape.TextFrame.Paragraphs[0].Portions[0].PortionFormat.LatinFont =
                new FontData("AsposeCliMissingFont_Wave0_18b");
            presentation.Save(input, SaveFormat.Pptx);
        }

        JsonNode rendered = _workspace.Run(
            "slides", "render", "missing-font.pptx",
            "--to", "svg",
            "--out", "slide.svg",
            "--output-format", "json").Json();

        JsonArray warnings = Assert.IsType<JsonArray>(rendered["engineWarnings"]);
        Assert.Contains(warnings, static item =>
            item!["during"]!.GetValue<string>() == "save"
            && item["description"]!.GetValue<string>().Contains("AsposeCliMissingFont_Wave0_18b", StringComparison.Ordinal));
    }

    [Fact]
    public void LoadPresentation_NestedGroupShapesExceedingBudget_RefusesWithInputBudgetExceeded()
    {
        string input = _workspace.File("grouped-shapes.pptx");
        using (var presentation = new Presentation())
        {
            IGroupShape group = presentation.Slides[0].Shapes.AddGroupShape();
            for (int index = 0; index < 5; index++)
            {
                group.Shapes.AddAutoShape(ShapeType.Rectangle, 10 + (index * 20), 10, 15, 15);
            }

            presentation.Save(input, SaveFormat.Pptx);
        }

        ResourceBudgetLedger budgets = ProductTestBudgets.Create(
            new SlidesModule().Define(),
            new Dictionary<string, long> { [SlidesBudgetDomains.Shapes] = 3 });
        SlidesPresentationLoader loader = SlidesEngineFixture.Loader(budgets);

        CliException error = Assert.Throws<CliException>(() =>
            loader.OpenTable(input, password: null, new EngineWarningLog()));

        Assert.Equal(ErrorCodes.InputBudgetExceeded, error.Code);
        Assert.Equal(SlidesBudgetDomains.Shapes, error.Details!["resource"]!.GetValue<string>());
    }

    [Fact]
    public void ExtractMedia_FilteredToSlide1_IncludesAudioPosterImageAndTableCellPictureFill()
    {
        string input = _workspace.File("slide-media.pptx");
        using (var presentation = new Presentation())
        {
            IPPImage cellImage = presentation.Images.AddImage(SlidesEngineFixture.Png(16));
            ITable table = presentation.Slides[0].Shapes.AddTable(20, 20, [100], [50]);
            table[0, 0].CellFormat.FillFormat.FillType = FillType.Picture;
            table[0, 0].CellFormat.FillFormat.PictureFillFormat.Picture.Image = cellImage;

            IPPImage posterImage = presentation.Images.AddImage(SlidesEngineFixture.Png(24));
            IAudio audio = presentation.Audios.AddAudio([0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x41, 0x56, 0x45]);
            IAudioFrame audioFrame = presentation.Slides[0].Shapes.AddAudioFrameEmbedded(20, 100, 40, 40, audio);
            audioFrame.PictureFormat.Picture.Image = posterImage;

            presentation.Save(input, SaveFormat.Pptx);
        }

        JsonNode unfiltered = _workspace.Run(
            "slides", "extract", "slide-media.pptx",
            "--what", "media",
            "--out-dir", "all",
            "--output-format", "json").Json();
        JsonNode filtered = _workspace.Run(
            "slides", "extract", "slide-media.pptx",
            "--what", "media",
            "--slides", "1",
            "--out-dir", "slide1",
            "--output-format", "json").Json();

        string[] expectedNames = [.. unfiltered["outputs"]!.AsArray()
            .Select(static item => Path.GetFileName(item!["path"]!.GetValue<string>()))
            .Order(StringComparer.Ordinal)];
        string[] actualNames = [.. filtered["outputs"]!.AsArray()
            .Select(static item => Path.GetFileName(item!["path"]!.GetValue<string>()))
            .Order(StringComparer.Ordinal)];

        Assert.True(expectedNames.Length >= 3, $"Expected at least 2 images and 1 audio, found: {string.Join(", ", expectedNames)}");
        Assert.Equal(expectedNames, actualNames);
    }

    [Fact]
    public void EditChartPointAndDataCell_SetValueToNull_SucceedsAndReadsBackNull()
    {
        string input = _workspace.File("chart.pptx");
        uint slideId;
        long shapeId;
        using (var presentation = new Presentation())
        {
            ISlide slide = presentation.Slides[0];
            IChart chart = slide.Shapes.AddChart(ChartType.ClusteredColumn, 20, 20, 400, 250);
            slideId = slide.SlideId;
            shapeId = chart.OfficeInteropShapeId;
            presentation.Save(input, SaveFormat.Pptx);
        }

        string chartAddress = $"slide/{slideId}/shape/{shapeId}";
        File.WriteAllText(
            _workspace.File("ops.json"),
            $$$"""
            {
              "ops": [
                {"set":"{{{chartAddress}}}/series/0/point/0","props":{"value":null}},
                {"set":"{{{chartAddress}}}/data/0/2/1","props":{"value":null}}
              ]
            }
            """);

        JsonNode edited = _workspace.Run(
            "slides", "edit", "chart.pptx",
            "--ops", "ops.json",
            "--out", "edited.pptx",
            "--output-format", "json").Json();

        JsonArray ops = edited["ops"]!.AsArray();
        Assert.Equal(2, ops.Count);
        Assert.Null(ops[0]!["now"]!["value"]);
        Assert.Null(ops[1]!["now"]!["value"]);
    }

    private static JsonNode Error(CliResult result)
    {
        Assert.NotEqual(0, result.ExitCode);
        return JsonNode.Parse(result.StdErr)!["error"]!;
    }
}
