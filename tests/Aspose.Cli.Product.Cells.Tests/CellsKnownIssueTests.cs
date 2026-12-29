using System.Globalization;
using System.Text;
using Aspose.Cells;
using Aspose.Cells.Charts;
using Aspose.Cells.Rendering;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Product.Cells.Tests;

/// <summary>
/// The known Aspose.Cells defects, reproduced with the SDK alone. Each passes while
/// the pinned SDK still has its defect.
/// </summary>
public sealed class CellsKnownIssueTests
{
    [LicensedFact]
    public async Task SvgPictures_ReadTheirImagesPastTheResourceProvider()
    {
        Requires.Windows();
        using var fixture = new CellsFixture();
        await using var server = new ResourceHttpServer();
        string secret = fixture.Temp.File("outside.png");
        using (var green = new SkiaSharp.SKBitmap(20, 20))
        {
            green.Erase(new SkiaSharp.SKColor(0, 200, 0));
            using SkiaSharp.SKData encoded = green.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(secret, encoded.ToArray());
        }
        byte[] svg = Encoding.UTF8.GetBytes(
            $"""<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="40" height="40"><image xlink:href="{secret}" width="20" height="20"/><image xlink:href="{server.Url}/svg-image.png" x="20" width="20" height="20"/></svg>""");

        string rendered = fixture.Temp.File("svg.png");
        using (var workbook = new Workbook())
        {
            workbook.Settings.ResourceProvider = new RefuseEveryResource();
            using (var stream = new MemoryStream(svg, writable: false))
            {
                workbook.Worksheets[0].Pictures.Add(1, 1, stream);
            }
            new Aspose.Cells.Rendering.SheetRender(workbook.Worksheets[0], new Aspose.Cells.Rendering.ImageOrPrintOptions
            {
                ImageType = Aspose.Cells.Drawing.ImageType.Png,
                OnePagePerSheet = true,
            }).ToImage(0, rendered);
        }
        using SkiaSharp.SKBitmap image = SkiaSharp.SKBitmap.Decode(rendered);
        bool readFile = image.Pixels.Any(static color => color.Green > 150 && color.Red < 60 && color.Blue < 60);

        KnownIssue.Reproduces(
            "CELLS-SVG-EGRESS",
            readFile && server.RequestCount > 0,
            $"past a provider that refuses every resource, the SVG picture {(readFile ? "drew" : "did not draw")} the file its image names by path and made {server.RequestCount} request(s)");
    }

    [LicensedFact]
    public void StoredSvgPicture_DrawsItsSvgAndReadsItsImagesPastTheResourceProvider()
    {
        Requires.Windows();
        using var fixture = new CellsFixture();
        string secret = fixture.Temp.File("outside.png");
        File.WriteAllBytes(secret, Png(new SkiaSharp.SKColor(0, 200, 0)));
        byte[] svg = Encoding.UTF8.GetBytes(
            $"""<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="40" height="40"><image xlink:href="{secret}" width="20" height="20"/></svg>""");

        // An SVG picture with a raster image, as Office stores one; the raster image is blue.
        string input = fixture.Temp.File("svg.xlsx");
        using (var workbook = new Workbook())
        {
            workbook.Worksheets[0].Shapes.AddSvg(1, 0, 1, 0, 40, 40, svg, Png(new SkiaSharp.SKColor(30, 30, 200)));
            workbook.Save(input, SaveFormat.Xlsx);
        }

        var refused = new RefuseEveryResource();
        using var rendered = new MemoryStream();
        using (var stream = File.OpenRead(input))
        using (var workbook = new Workbook(stream, new LoadOptions()))
        {
            workbook.Settings.ResourceProvider = refused;
            new SheetRender(workbook.Worksheets[0], new ImageOrPrintOptions
            {
                ImageType = Aspose.Cells.Drawing.ImageType.Png,
                OnePagePerSheet = true,
            }).ToImage(0, rendered);
        }
        using SkiaSharp.SKBitmap image = SkiaSharp.SKBitmap.Decode(rendered.ToArray());
        int drawn = image.Pixels.Count(static color => color.Green > 150 && color.Red < 60 && color.Blue < 60);

        KnownIssue.Reproduces(
            "CELLS-SVG-RENDER",
            drawn > 0,
            $"past a provider that refuses every resource, the loaded SVG picture drew {drawn} pixels of the file its image names by path");

        static byte[] Png(SkiaSharp.SKColor colour)
        {
            using var bitmap = new SkiaSharp.SKBitmap(20, 20);
            bitmap.Erase(colour);
            using SkiaSharp.SKData encoded = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            return encoded.ToArray();
        }
    }

    [LicensedFact]
    public void RemovingAnSvgPicture_LeavesItsSvgInTheSavedPackageUnreferenced()
    {
        using var fixture = new CellsFixture();
        string input = fixture.Temp.File("svg.xlsx");
        string output = fixture.Temp.File("removed.xlsx");
        using (var workbook = new Workbook())
        {
            byte[] svg = Encoding.UTF8.GetBytes("""<svg xmlns="http://www.w3.org/2000/svg" width="40" height="40"><desc>orphan marker</desc></svg>""");
            workbook.Worksheets[0].Shapes.AddSvg(1, 0, 1, 0, 40, 40, svg, null);
            workbook.Save(input);
        }

        using (var workbook = new Workbook(input))
        {
            workbook.Worksheets[0].Pictures.RemoveAt(0);
            workbook.Save(output);
        }

        using System.IO.Compression.ZipArchive package = System.IO.Compression.ZipFile.OpenRead(output);
        static string Read(System.IO.Compression.ZipArchiveEntry entry) => new StreamReader(entry.Open()).ReadToEnd();
        string[] kept = [.. package.Entries.Where(entry => Read(entry).Contains("orphan marker", StringComparison.Ordinal)).Select(static entry => entry.FullName)];
        bool referenced = package.Entries.Where(static entry => entry.FullName.EndsWith(".rels", StringComparison.Ordinal))
            .Any(entry => kept.Any(part => Read(entry).Contains(Path.GetFileName(part), StringComparison.Ordinal)));
        KnownIssue.Reproduces(
            "CELLS-SVG-ORPHAN",
            kept.Length > 0 && !referenced,
            kept.Length == 0 ? "the saved package holds no SVG of the removed picture" : $"the saved package holds {string.Join(", ", kept)}, {(referenced ? "referenced" : "unreferenced")}");
    }

    [LicensedFact]
    public void LinkedPicture_IsAskedForByAPath_ThatKeepsTheUtf8EscapesOfItsTarget()
    {
        using var fixture = new CellsFixture();
        string input = fixture.Temp.File("linked.xlsx");
        string[] targets = ["p%2520q.png", "a%23b.png", "%E4%B8%AD.png"];
        using (var workbook = new Workbook())
        {
            Worksheet sheet = workbook.Worksheets[0];
            for (int index = 0; index < targets.Length; index++)
            {
                using var image = new MemoryStream(ResourceHttpServer.Image, writable: false);
                Aspose.Cells.Drawing.Picture picture = sheet.Pictures[sheet.Pictures.Add(5 * index, 0, image)];
                picture.SourceFullName = targets[index];
                picture.IsLink = true;
            }
            workbook.Save(input, SaveFormat.Xlsx);
        }

        var asked = new AskedPaths();
        using (var workbook = new Workbook(input))
        {
            workbook.Settings.ResourceProvider = asked;
            workbook.Save(new MemoryStream(), SaveFormat.Pdf);
        }

        string[] paths = [.. asked.Paths.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        KnownIssue.Reproduces(
            "CELLS-RESOURCE-PATH-UTF8",
            paths.SequenceEqual(["%E4%B8%AD.png", "a#b.png", "p%20q.png"]),
            $"the targets {string.Join(", ", targets)} were asked for as [{string.Join(", ", paths)}]");
    }

    [LicensedFact]
    public void CsvSaveWithoutFormatting_WritesNumbersInTheThreadsCulture()
    {
        using var fixture = new CellsFixture();
        string input = fixture.Temp.File("price.csv");
        string output = fixture.Temp.File("price-out.csv");
        File.WriteAllText(input, "k,19.9\n");

        string written = InCulture("de-DE", () =>
        {
            using var workbook = new Workbook(input, new TxtLoadOptions(LoadFormat.Csv) { CultureInfo = CultureInfo.InvariantCulture });
            workbook.Settings.CultureInfo = CultureInfo.InvariantCulture;
            workbook.Save(output, new TxtSaveOptions(SaveFormat.Csv) { FormatStrategy = CellValueFormatStrategy.None });
            return File.ReadAllText(output).Trim();
        });

        KnownIssue.Reproduces("CELLS-CSV-SAVE-CULTURE", written.Contains("19,9", StringComparison.Ordinal), $"under de-DE the save wrote {written}");
    }

    [LicensedFact]
    public void CsvLoad_OfAFraction_ThrowsUnderADecimalCommaCulture()
    {
        using var fixture = new CellsFixture();
        string input = fixture.Temp.File("fraction.csv");
        File.WriteAllText(input, "k,3 1/2\n");

        Exception? failure = InCulture("de-DE", () => Record.Exception(() =>
        {
            using var workbook = new Workbook(input, new TxtLoadOptions(LoadFormat.Csv) { CultureInfo = CultureInfo.InvariantCulture });
        }));

        KnownIssue.Reproduces("CELLS-CSV-FRACTION-CULTURE", failure is FormatException, failure?.Message ?? "under de-DE the load read 3 1/2");
    }

    [LicensedFact]
    public void CsvKeepPrecision_ReadsALongNumberAsANumberAllTheSame()
    {
        using var fixture = new CellsFixture();
        string input = fixture.Temp.File("long.csv");
        File.WriteAllText(input, "k,12345678901234567890\n");

        (CellValueType type, string shows) = InCulture("en-US", () =>
        {
            using var workbook = new Workbook(input, new TxtLoadOptions(LoadFormat.Csv) { KeepPrecision = true });
            Cell cell = workbook.Worksheets[0].Cells["B1"];
            return (cell.Type, cell.StringValue);
        });

        KnownIssue.Reproduces("CELLS-CSV-KEEP-PRECISION", type == CellValueType.IsNumeric, $"with KeepPrecision the 20-digit value is read as {type}, {shows}");
    }

    [LicensedFact]
    public void CsvErrorText_IsTypedAsTheErrorWhateverTheParserReturns()
    {
        using var fixture = new CellsFixture();
        string input = fixture.Temp.File("errors.csv");
        File.WriteAllText(input, "k,#N/A\n");

        using var workbook = new Workbook(input, new TxtLoadOptions(LoadFormat.Csv) { PreferredParsers = [new TextParser()] });
        Cell loaded = workbook.Worksheets[0].Cells["B1"];
        Cell put = workbook.Worksheets[0].Cells["C1"];
        put.PutValue("#DIV/0!", false);

        KnownIssue.Reproduces("CELLS-CSV-ERROR-TEXT",
            loaded.Type == CellValueType.IsError && put.Type == CellValueType.IsError,
            $"the parser's text #N/A loads as {loaded.Type}, and #DIV/0! put without conversion as {put.Type}");
    }

    /// <summary>
    /// Without a license, a CSV or TSV save writes the first sheet and then a line of notice,
    /// whatever sheet is active. It runs only without a license: a licensed run sets the license
    /// for the whole process.
    /// </summary>
    [Fact]
    public void EvaluationCsvSave_WritesTheFirstSheetWhateverSheetIsActive()
    {
        Assert.SkipWhen(TestLicense.Path is not null, "Evaluation mode only: a licensed run sets the license for the whole process.");
        using var workbook = new Workbook();
        workbook.Worksheets[0].Cells["A1"].PutValue("first");
        Worksheet active = workbook.Worksheets.Add("Active");
        active.Cells["A1"].PutValue("active");
        workbook.Worksheets.ActiveSheetIndex = active.Index;

        string[] csv = SaveLines(workbook, SaveFormat.Csv);
        string[] tsv = SaveLines(workbook, SaveFormat.Tsv);

        KnownIssue.Reproduces(
            "CELLS-EVALUATION-CSV-FIRST-SHEET",
            csv.Length >= 2 && csv[0] == "first" && csv[1].StartsWith("Evaluation Only.", StringComparison.Ordinal)
                && tsv.Length >= 2 && tsv[0] == "first" && tsv[1].StartsWith("Evaluation Only.", StringComparison.Ordinal),
            $"with the sheet Active active, the CSV reads '{csv[0]}', then '{csv.ElementAtOrDefault(1)}'; "
            + $"the TSV reads '{tsv[0]}', then '{tsv.ElementAtOrDefault(1)}'");

        static string[] SaveLines(Workbook workbook, SaveFormat format)
        {
            using var stream = new MemoryStream();
            workbook.Save(stream, new TxtSaveOptions(format));
            stream.Position = 0;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Split("\r\n");
        }
    }

    /// <summary>
    /// Without a license, a Markdown save writes the first sheet and then a heading of notice,
    /// whatever sheets <see cref="MarkdownSaveOptions.SheetSet"/> names. It runs only without a
    /// license: a licensed run sets the license for the whole process.
    /// </summary>
    [Fact]
    public void EvaluationMarkdownSave_WritesTheFirstSheetWhateverSheetSetNames()
    {
        Assert.SkipWhen(TestLicense.Path is not null, "Evaluation mode only: a licensed run sets the license for the whole process.");
        using var workbook = new Workbook();
        workbook.Worksheets[0].Cells["A1"].PutValue("first");
        Worksheet second = workbook.Worksheets.Add("Second");
        second.Cells["A1"].PutValue("second");
        using var markdown = new MemoryStream();
        workbook.Save(markdown, new MarkdownSaveOptions { SheetSet = new SheetSet([second.Index]) });
        string text = Encoding.UTF8.GetString(markdown.ToArray());

        KnownIssue.Reproduces(
            "CELLS-EVALUATION-MD-FIRST-SHEET",
            text.Contains("|first|", StringComparison.Ordinal)
                && !text.Contains("second", StringComparison.OrdinalIgnoreCase)
                && text.Contains("Evaluation Only.", StringComparison.Ordinal),
            $"with SheetSet naming Second, the Markdown reads: {text}");
    }

    [LicensedFact]
    public void OdsSave_DropsTheSettingToPrintComments()
    {
        using var fixture = new CellsFixture();
        string path = fixture.Temp.File("print-comments.ods");
        using (var workbook = new Workbook())
        {
            Worksheet sheet = workbook.Worksheets[0];
            sheet.Cells["A1"].PutValue("noted");
            sheet.Comments[sheet.Comments.Add("A1")].Note = "a note";
            sheet.PageSetup.PrintComments = PrintCommentsType.PrintSheetEnd;
            workbook.Save(path, SaveFormat.Ods);
        }

        using var reopened = new Workbook(path);
        PrintCommentsType read = reopened.Worksheets[0].PageSetup.PrintComments;

        KnownIssue.Reproduces("CELLS-ODS-PRINT-COMMENTS", read == PrintCommentsType.PrintNoComments, $"an ods saved to print comments at the sheet's end reads back {read}");
    }

    [LicensedFact]
    public void PrintAreaBand_PrintsNoComments()
    {
        using var fixture = new CellsFixture();
        static int Pages(string area)
        {
            using var workbook = new Workbook();
            Worksheet sheet = workbook.Worksheets[0];
            sheet.Cells["A1"].PutValue("noted");
            sheet.Comments[sheet.Comments.Add("A1")].Note = "a note";
            sheet.PageSetup.PrintComments = PrintCommentsType.PrintSheetEnd;
            sheet.PageSetup.PrintArea = area;
            return new SheetRender(sheet, new ImageOrPrintOptions()).PageCount;
        }

        (int bounded, int columns, int rows) = (Pages("A1:A5"), Pages("A:A"), Pages("1:5"));

        KnownIssue.Reproduces("CELLS-PRINT-AREA-BAND-COMMENTS", bounded == 2 && columns == 1 && rows == 1,
            $"a sheet whose comment prints at its end has {bounded} page(s) with the print area A1:A5, {columns} with A:A and {rows} with 1:5");
    }

    [Fact]
    public void MarkdownDetection_TakesLinesOfDataForMarkdownByTheirLineEnds()
    {
        static FileFormatType Detect(string text) =>
            FileFormatUtil.DetectFileFormat(new MemoryStream(Encoding.UTF8.GetBytes(text))).FileFormatType;

        (FileFormatType lf, FileFormatType crlf, FileFormatType numbers, FileFormatType table) =
            (Detect("a-b\nc-d\n"), Detect("a-b\r\nc-d\r\n"), Detect("1E-30\n1E-29\n"), Detect("| a | b |\n|---|---|\n| 1 | 2 |\n"));

        KnownIssue.Reproduces("CELLS-MARKDOWN-DETECTION",
            lf == FileFormatType.Unknown && crlf == FileFormatType.Markdown && numbers == FileFormatType.Markdown && table != FileFormatType.Markdown,
            $"a-b and c-d on lines that end in LF are detected as {lf}, in CRLF as {crlf}; two numbers as {numbers}; a Markdown table as {table}");
    }

    // Returns every value as the text it is.
    private sealed class TextParser : ICustomParser
    {
        public object ParseObject(string value) => value;

        public string GetFormat() => string.Empty;
    }

    // Runs work with the thread's culture set to the named one, then sets it back.
    private static T InCulture<T>(string name, Func<T> work)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
        try
        {
            return work();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [LicensedFact]
    public void OneCallSparklineAdd_RejectsASheetNameWithAnApostrophe()
    {
        using var fixture = new CellsFixture();
        using var workbook = new Workbook();
        Worksheet sheet = workbook.Worksheets[0];
        sheet.Name = "O'Brien";
        for (int column = 0; column < 3; column++)
        {
            sheet.Cells[0, column].PutValue(column + 1);
        }

        Exception? failure = Record.Exception(() => sheet.SparklineGroups.Add(
            SparklineType.Line, "'O''Brien'!A1:C1", false, CellArea.CreateCellArea(4, 4, 4, 4)));

        KnownIssue.Reproduces(
            "CELLS-SPARKLINE-APOSTROPHE",
            failure?.Message.StartsWith("Invalid \"'\"", StringComparison.Ordinal) == true,
            failure is null ? "the one-call Add accepted 'O''Brien'!A1:C1" : failure.Message);
    }

    [LicensedFact]
    public void CopyingASheetFromAnotherWorkbook_ScopesAClashingNameToTheFirstSheet()
    {
        using var source = new Workbook();
        source.Worksheets[0].Name = "Raw";
        source.Worksheets.Add("Rates").Cells["A1"].PutValue(3);
        int sourceName = source.Worksheets.Names.Add("Rate");
        source.Worksheets.Names[sourceName].RefersTo = "=Rates!$A$1";
        source.Worksheets[0].Cells["B1"].Formula = "=Rate*2";

        using var target = new Workbook();
        Worksheet report = target.Worksheets[0];
        report.Name = "Report";
        report.Cells["A1"].PutValue(100);
        target.Worksheets.Add("Rates").Cells["A1"].PutValue(7);
        int targetName = target.Worksheets.Names.Add("Rate");
        target.Worksheets.Names[targetName].RefersTo = "=Report!$A$1";
        report.Cells["B1"].Formula = "=Rate";
        target.Worksheets.Add("Imported").Copy(source.Worksheets[0], new CopyOptions());

        using var saved = new MemoryStream();
        target.Save(saved, SaveFormat.Xlsx);
        saved.Position = 0;
        using var reopened = new Workbook(saved);
        reopened.CalculateFormula();
        double reportRate = reopened.Worksheets["Report"].Cells["B1"].DoubleValue;

        KnownIssue.Reproduces(
            "CELLS-COPY-NAME-SCOPE",
            reportRate != 100,
            "the destination sheet's own formula still reads its workbook-level name after the copy");
    }

    [LicensedFact]
    public void CopyingASheetFromAnotherWorkbook_GivesALinkWithoutCachedValuesAnEmptyCache()
    {
        using var source = new Workbook();
        Cell linked = source.Worksheets[0].Cells["A1"];
        linked.Formula = "='[missing-rates.xlsx]Rates'!$B$2";
        source.CalculateFormula();

        using var target = new Workbook();
        Worksheet copy = target.Worksheets[target.Worksheets.Add()];
        copy.Copy(source.Worksheets[0], new CopyOptions());
        target.Worksheets[0].Cells.CreateRange("B1").Copy(
            source.Worksheets[0].Cells.CreateRange("A1"), new PasteOptions { PasteType = PasteType.All });
        target.CalculateFormula();
        Cell sheetCopy = copy.Cells["A1"];
        Cell rangeCopy = target.Worksheets[0].Cells["B1"];

        KnownIssue.Reproduces(
            "CELLS-COPY-EXTERNAL-CACHE",
            linked.Type == CellValueType.IsError
                && sheetCopy.Type != CellValueType.IsError && rangeCopy.Type != CellValueType.IsError,
            $"the source evaluates to {linked.Value}, the sheet copy to {sheetCopy.Value} and the range copy to {rangeCopy.Value}");
    }

    [LicensedFact]
    public void ALinkToAFileBesideTheOpenedWorkbook_IsSavedAsARelativePathMissingTarget()
    {
        using var fixture = new CellsFixture();
        string opened = fixture.Temp.File(Path.Combine("opened", "book.xlsx"));
        Directory.CreateDirectory(Path.GetDirectoryName(opened)!);
        using (var created = new Workbook())
        {
            created.Save(opened, SaveFormat.Xlsx);
        }
        string saved = fixture.Temp.File(Path.Combine("elsewhere", "book.xlsx"));
        Directory.CreateDirectory(Path.GetDirectoryName(saved)!);

        using (var workbook = new Workbook(opened))
        {
            workbook.Worksheets[0].Cells["A1"].Formula = "='" + Path.GetDirectoryName(opened) + "\\[fx.xlsx]Rates'!$B$2";
            workbook.Save(saved, SaveFormat.Xlsx);
        }

        using var package = System.IO.Compression.ZipFile.OpenRead(saved);
        using var rels = new StreamReader(package.GetEntry("xl/externalLinks/_rels/externalLink1.xml.rels")!.Open());
        System.Xml.Linq.XElement link = System.Xml.Linq.XDocument.Parse(rels.ReadToEnd()).Root!.Elements().Single();
        string type = (string)link.Attribute("Type")!;
        string target = (string)link.Attribute("Target")!;

        KnownIssue.Reproduces(
            "CELLS-LINK-RELATIVE-TARGET",
            type.EndsWith("/xlPathMissing", StringComparison.Ordinal) && target == "fx.xlsx",
            $"the link to the opened folder's fx.xlsx, saved to another folder, has type {type} and target {target}");
    }

    [LicensedFact]
    public void ValueWidth_MeasuresEastAsianTextInALatinFontNarrowerThanAutoFitAndRendering()
    {
        using var workbook = new Workbook();
        Worksheet sheet = workbook.Worksheets[0];
        Cell latin = Put(sheet, 0, "Accessories");
        Cell eastAsian = Put(sheet, 1, "配件配件配件配件");
        sheet.AutoFitColumns();
        // AutoFit adds the same padding to every value it measures in one font.
        int padding = sheet.Cells.GetColumnWidthPixel(0) - latin.GetWidthOfValue();
        int shortfall = sheet.Cells.GetColumnWidthPixel(1) - padding - eastAsian.GetWidthOfValue();

        KnownIssue.Reproduces(
            "CELLS-WIDTH-EAST-ASIAN",
            shortfall > 10,
            $"GetWidthOfValue measures the East Asian text {eastAsian.GetWidthOfValue()}px wide, {shortfall}px short of the width AutoFit gives it");

        static Cell Put(Worksheet sheet, int column, string text)
        {
            Cell cell = sheet.Cells[0, column];
            cell.PutValue(text);
            Style style = cell.GetStyle();
            style.Font.Name = "Calibri";
            style.Font.Size = 10;
            cell.SetStyle(style);
            return cell;
        }
    }

    /// <summary>
    /// Long text in A1 spills over the empty B1 and C1. For each width of column B, the right edge
    /// of its ink is compared with its edge when B is wide enough to hold it: the page layout of a
    /// whole-sheet render cuts it at some width, while the print-area layout of a range render
    /// draws it in full at every width.
    /// </summary>
    [LicensedFact]
    public void PageLayout_CutsOverflowingTextThatEndsAtAColumnEdge()
    {
        Requires.Windows();
        using var fixture = new CellsFixture();
        _ = fixture.LicenseState;
        double[] widths = [.. Enumerable.Range(0, 21).Select(static step => 24 + step * 0.25)];

        // The edge of the ink when column B holds the whole text, rendered once per layout.
        int fullInPage = InkRight(100, onlyArea: false);
        int fullInArea = InkRight(100, onlyArea: true);
        double[] cutInPage = [.. widths.Where(width => InkRight(width, onlyArea: false) < fullInPage)];
        double[] cutInArea = [.. widths.Where(width => InkRight(width, onlyArea: true) < fullInArea)];

        KnownIssue.Reproduces(
            "CELLS-OVERFLOW-EDGE",
            cutInPage.Length > 0 && cutInArea.Length == 0,
            $"page layout cut the text at column B widths [{string.Join(", ", cutInPage)}], print-area layout at [{string.Join(", ", cutInArea)}]");

        int InkRight(double columnB, bool onlyArea)
        {
            using var workbook = new Workbook();
            Style normal = workbook.DefaultStyle;
            normal.Font.Name = "Microsoft YaHei";
            normal.Font.Size = 10;
            workbook.DefaultStyle = normal;
            Worksheet sheet = workbook.Worksheets[0];
            Cell text = sheet.Cells["A1"];
            text.PutValue("查询条件：日期 2026-09-01 至 2026-09-30；部门：全部");
            Style red = text.GetStyle();
            red.Font.Color = System.Drawing.Color.Red;
            text.SetStyle(red);
            sheet.Cells["D1"].PutValue("end");
            sheet.Cells.SetColumnWidth(0, 14);
            sheet.Cells.SetColumnWidth(1, columnB);
            sheet.Cells.SetColumnWidth(2, 12);
            string path = fixture.Temp.File($"overflow-{columnB}-{onlyArea}.png");
            new Aspose.Cells.Rendering.SheetRender(sheet, new Aspose.Cells.Rendering.ImageOrPrintOptions
            {
                ImageType = Aspose.Cells.Drawing.ImageType.Png,
                OnePagePerSheet = true,
                OnlyArea = onlyArea,
            }).ToImage(0, path);
            using SkiaSharp.SKBitmap image = SkiaSharp.SKBitmap.Decode(path);
            int right = -1;
            SkiaSharp.SKColor[] pixels = image.Pixels;
            for (int pixel = 0; pixel < pixels.Length; pixel++)
            {
                SkiaSharp.SKColor color = pixels[pixel];
                if (color.Red > 150 && color.Green < 120 && color.Blue < 120)
                {
                    right = Math.Max(right, pixel % image.Width);
                }
            }
            return right;
        }
    }

    /// <summary>
    /// A pivot with a column field and two value fields labels each value field's grand-total
    /// column with the word of <see cref="Aspose.Cells.Settings.PivotGlobalizationSettings.GetTextOfTotal"/>
    /// before the caption, so Excel's Simplified Chinese form, the caption followed by 汇总, is out of reach.
    /// </summary>
    [LicensedFact]
    public void PivotGrandTotalColumns_PutTheTotalWordBeforeTheCaption()
    {
        using var fixture = new CellsFixture();
        _ = fixture.LicenseState;
        using var workbook = new Workbook();
        workbook.Settings.GlobalizationSettings = new ChineseTotals();
        Worksheet data = workbook.Worksheets[0];
        object[][] rows = [["地区", "产品", "金额", "数量"], ["北京", "甲", 10, 1], ["上海", "乙", 20, 2]];
        for (int row = 0; row < rows.Length; row++)
        {
            for (int column = 0; column < 4; column++)
            {
                data.Cells[row, column].PutValue(rows[row][column]);
            }
        }

        Worksheet sheet = workbook.Worksheets.Add("Pivot");
        Aspose.Cells.Pivot.PivotTable pivot = sheet.PivotTables.Add("=Sheet1!A1:D3", "A1",
            new Aspose.Cells.Pivot.PivotTableCreateOptions { TableName = "P", IsXlsClassic = true });
        pivot.AddFieldToArea(Aspose.Cells.Pivot.PivotFieldType.Row, "地区");
        pivot.AddFieldToArea(Aspose.Cells.Pivot.PivotFieldType.Column, "产品");
        pivot.AddFieldToArea(Aspose.Cells.Pivot.PivotFieldType.Data, "金额");
        pivot.AddFieldToArea(Aspose.Cells.Pivot.PivotFieldType.Data, "数量");
        pivot.DataFields[0].DisplayName = "求和项:金额";
        pivot.DataFields[1].DisplayName = "求和项:数量";
        pivot.AddFieldToArea(Aspose.Cells.Pivot.PivotFieldType.Column, pivot.ValuesField);
        pivot.CalculateData();

        string[] labels = [.. sheet.Cells.Cast<Cell>().Select(static cell => cell.StringValue).Where(static text => text.Contains("汇总", StringComparison.Ordinal))];
        KnownIssue.Reproduces(
            "CELLS-PIVOT-TOTAL-CAPTION",
            labels.SequenceEqual(["汇总 求和项:金额", "汇总 求和项:数量"]),
            $"the grand-total columns read [{string.Join(", ", labels)}]");
    }

    [LicensedFact]
    public void DeletingTheLastRowOfAValidationArea_LeavesTheAreaOneRowTooLong()
    {
        using var fixture = new CellsFixture();
        using var workbook = new Workbook();
        Worksheet sheet = workbook.Worksheets[0];
        int index = sheet.Validations.Add(CellArea.CreateCellArea("C2", "C10"));
        Validation validation = sheet.Validations[index];
        validation.Type = ValidationType.WholeNumber;
        validation.Operator = OperatorType.Between;
        validation.Formula1 = "0";
        validation.Formula2 = "10";

        sheet.Cells.DeleteRows(9, 1, updateReference: true);

        CellArea area = Assert.Single(sheet.Validations[0].Areas);
        KnownIssue.Reproduces(
            "CELLS-VALIDATION-DELETE-END",
            area.EndRow == 9,
            $"deleting row 10 of C2:C10 left the validation ending at row {area.EndRow + 1}");
    }

    /// <summary>Auto-fit leaves a row at the height of the cell's font though the value, measured, has a run taller than it.</summary>
    [LicensedFact]
    public void AutoFitRows_LeavesAnUnwrappedRichTextRunTallerThanItsRow()
    {
        Requires.Windows();
        using var workbook = new Workbook();
        Worksheet sheet = workbook.Worksheets[0];
        Cell cell = sheet.Cells["A1"];
        cell.PutValue("small BIG small");
        cell.Characters(6, 3).Font.Size = 30;

        sheet.AutoFitRows();

        int fitted = sheet.Cells.GetRowHeightPixel(0);
        int measured = cell.GetHeightOfValue();
        KnownIssue.Reproduces("CELLS-AUTOFIT-RICH-TEXT", fitted < measured, $"row {fitted} px, value {measured} px");
    }

    /// <summary>
    /// In a workbook whose standard font is DengXian 11, auto-fit leaves the General number
    /// 15600.75 shown as 15600.8; one pixel wider the cell shows it in full, but rendering still
    /// draws it rounded.
    /// </summary>
    [LicensedFact]
    public void AutoFitColumn_LeavesAGeneralNumberRoundedInDengXian()
    {
        Requires.Windows();
        using var fixture = new CellsFixture();
        _ = fixture.LicenseState;
        using var created = new Workbook();
        Style normal = created.DefaultStyle;
        normal.Font.Name = "DengXian";
        normal.Font.Size = 11;
        created.DefaultStyle = normal;
        using var saved = new MemoryStream();
        created.Save(saved, SaveFormat.Xlsx);
        saved.Position = 0;
        // Loaded again, the standard column width is that of the new font.
        using var workbook = new Workbook(saved);
        Worksheet sheet = workbook.Worksheets[0];
        Cell cell = sheet.Cells["A1"];
        cell.PutValue(15600.75);

        sheet.AutoFitColumn(0);
        string fitted = cell.GetStringValue(CellValueFormatStrategy.DisplayString);
        sheet.Cells.SetColumnWidthPixel(0, sheet.Cells.GetColumnWidthPixel(0) + 1);
        string wider = cell.GetStringValue(CellValueFormatStrategy.DisplayString);
        using var svg = new MemoryStream();
        new Aspose.Cells.Rendering.SheetRender(sheet, new Aspose.Cells.Rendering.ImageOrPrintOptions
        {
            ImageType = Aspose.Cells.Drawing.ImageType.Svg,
            OnePagePerSheet = true,
        }).ToImage(0, svg);
        bool renderedRounded = Encoding.UTF8.GetString(svg.ToArray()).Contains(">15600.8<", StringComparison.Ordinal);

        KnownIssue.Reproduces(
            "CELLS-AUTOFIT-GENERAL-NUMBER",
            fitted == "15600.8" && wider == "15600.75" && renderedRounded,
            $"auto-fit shows {fitted}, one pixel wider the cell shows {wider} and rendering draws it {(renderedRounded ? "rounded" : "in full")}");
    }

    /// <summary>
    /// In pivots whose column area holds more than one field, the item labels of a column field
    /// other than the innermost are drawn about 16 pixels at 96 DPI further right than the same
    /// text in a plain cell of the same width: the products over the value fields, and the regions
    /// over the products. The value field captions, also when they are the outer field, the
    /// subtotal and grand total labels and the innermost field's items are not. Auto-fit gives the
    /// indented label's column the width of the text alone, and the label is cut at its edge.
    /// </summary>
    [LicensedFact]
    public void PivotColumnItemLabels_RenderAnIndentAutoFitLeavesOut()
    {
        Requires.Windows();
        using var fixture = new CellsFixture();
        _ = fixture.LicenseState;
        // Each probe: the layout, a label cell, its text, and whether the engine indents it.
        (string Layout, string Cell, string Text, bool Indented)[] probes =
        [
            ("products-over-values", "B4", "Laptop computer", true),
            ("products-over-values", "F4", "Total Sum of Amount", false),
            ("products-over-values", "B5", "Sum of Amount", false),
            ("regions-over-products", "B4", "East", true),
            ("regions-over-products", "D4", "East Total", false),
            ("regions-over-products", "H4", "Grand Total", false),
            ("regions-over-products", "B5", "Laptop computer", false),
            ("values-over-products", "B4", "Sum of Amount", false),
            ("values-over-products", "B5", "Laptop computer", false),
        ];
        var measured = new List<string>();
        bool reproduced = true;
        foreach ((string layout, string address, string text, bool indented) in probes)
        {
            using Workbook workbook = PivotWorkbook(layout);
            Worksheet sheet = workbook.Worksheets["Pivot"];
            Cell label = sheet.Cells[address];
            Assert.Equal(text, label.StringValue);
            for (int column = 0; column < 12; column++)
            {
                sheet.Cells.SetColumnWidth(column, 30);
            }

            Worksheet plain = workbook.Worksheets.Add("Plain");
            plain.Cells[address].PutValue(text);
            plain.Cells.SetColumnWidth(label.Column, 30);
            // Ink positions at 192 DPI, halved to pixels at 96 DPI.
            double indent = (Ink(fixture, sheet, address).Left - Ink(fixture, plain, address).Left) / 2d;
            measured.Add($"{layout} {address} '{text}' {indent:0.#}px");
            reproduced &= indented ? indent is >= 14 and <= 18 : Math.Abs(indent) <= 2;
        }

        // Auto-fit leaves the indent out: the label's column is as wide as for the text in a plain
        // cell, and the label is drawn cut.
        using (Workbook workbook = PivotWorkbook("products-over-values"))
        {
            Worksheet sheet = workbook.Worksheets["Pivot"];
            sheet.AutoFitColumns();
            Worksheet plain = workbook.Worksheets.Add("Plain");
            plain.Cells["B4"].PutValue("Laptop computer");
            plain.AutoFitColumns();
            int pivotWidth = sheet.Cells.GetColumnWidthPixel(1);
            int plainWidth = plain.Cells.GetColumnWidthPixel(1);
            (int Left, int Right) inPivot = Ink(fixture, sheet, "B4");
            (int Left, int Right) inPlain = Ink(fixture, plain, "B4");
            measured.Add($"auto-fitted to {pivotWidth}px in the pivot and {plainWidth}px in a plain cell, the label's ink spans "
                + $"{inPivot.Left}..{inPivot.Right} in the pivot and {inPlain.Left}..{inPlain.Right} in the plain cell");
            reproduced &= pivotWidth == plainWidth && inPivot.Right - inPivot.Left < inPlain.Right - inPlain.Left - 10;
        }

        KnownIssue.Reproduces("CELLS-PIVOT-LABEL-INDENT", reproduced, string.Join("; ", measured));

        static Workbook PivotWorkbook(string layout)
        {
            var workbook = new Workbook();
            Style normal = workbook.DefaultStyle;
            normal.Font.Name = "Arial";
            normal.Font.Size = 10;
            workbook.DefaultStyle = normal;
            Worksheet data = workbook.Worksheets[0];
            data.Name = "Src";
            object[][] rows =
            [
                ["Region", "Product", "Amount", "Qty", "Channel"],
                ["East", "Laptop computer", 10, 1, "Online"],
                ["East", "Monitor", 20, 2, "Store"],
                ["West", "Laptop computer", 30, 3, "Online"],
                ["West", "Monitor", 40, 4, "Store"],
            ];
            for (int row = 0; row < rows.Length; row++)
            {
                for (int column = 0; column < rows[row].Length; column++)
                {
                    data.Cells[row, column].PutValue(rows[row][column]);
                }
            }

            Worksheet sheet = workbook.Worksheets.Add("Pivot");
            Aspose.Cells.Pivot.PivotTable pivot = sheet.PivotTables.Add("=Src!A1:E5", "A3",
                new Aspose.Cells.Pivot.PivotTableCreateOptions { TableName = "P", IsXlsClassic = true });
            const Aspose.Cells.Pivot.PivotFieldType Row = Aspose.Cells.Pivot.PivotFieldType.Row;
            const Aspose.Cells.Pivot.PivotFieldType Column = Aspose.Cells.Pivot.PivotFieldType.Column;
            const Aspose.Cells.Pivot.PivotFieldType Data = Aspose.Cells.Pivot.PivotFieldType.Data;
            switch (layout)
            {
                case "regions-over-products":
                    pivot.AddFieldToArea(Row, "Channel");
                    pivot.AddFieldToArea(Column, "Region");
                    pivot.AddFieldToArea(Column, "Product");
                    pivot.AddFieldToArea(Data, "Amount");
                    break;
                case "values-over-products":
                    pivot.AddFieldToArea(Row, "Region");
                    pivot.AddFieldToArea(Data, "Amount");
                    pivot.AddFieldToArea(Data, "Qty");
                    pivot.AddFieldToArea(Column, pivot.ValuesField);
                    pivot.AddFieldToArea(Column, "Product");
                    break;
                default:
                    pivot.AddFieldToArea(Row, "Region");
                    pivot.AddFieldToArea(Column, "Product");
                    pivot.AddFieldToArea(Data, "Amount");
                    pivot.AddFieldToArea(Data, "Qty");
                    pivot.AddFieldToArea(Column, pivot.ValuesField);
                    break;
            }

            pivot.CalculateData();
            return workbook;
        }

        // The left and right ink of the text in one cell drawn alone at 192 DPI.
        static (int Left, int Right) Ink(CellsFixture fixture, Worksheet rendered, string cell)
        {
            rendered.PageSetup.PrintArea = cell;
            string path = fixture.Temp.File($"pivot-label-{Guid.NewGuid():N}.png");
            new Aspose.Cells.Rendering.SheetRender(rendered, new Aspose.Cells.Rendering.ImageOrPrintOptions
            {
                ImageType = Aspose.Cells.Drawing.ImageType.Png,
                OnePagePerSheet = true,
                OnlyArea = true,
                HorizontalResolution = 192,
                VerticalResolution = 192,
            }).ToImage(0, path);
            using SkiaSharp.SKBitmap image = SkiaSharp.SKBitmap.Decode(path);
            int left = int.MaxValue;
            int right = -1;
            SkiaSharp.SKColor[] pixels = image.Pixels;
            for (int pixel = 0; pixel < pixels.Length; pixel++)
            {
                SkiaSharp.SKColor color = pixels[pixel];
                // Text only: the pivot's cell borders are light grey.
                if (color.Red < 100 && color.Green < 100 && color.Blue < 100)
                {
                    left = Math.Min(left, pixel % image.Width);
                    right = Math.Max(right, pixel % image.Width);
                }
            }

            return (left, right);
        }
    }

    /// <summary>
    /// A formula that names the destination workbook's own file through a link stored relative to
    /// the source, as Excel stores one to a workbook beside it: set directly it becomes a reference
    /// inside the workbook, but copied in from the source, by a range copy or a sheet copy, it
    /// keeps an external link to the destination itself, which reads as 0 once calculated.
    /// </summary>
    [LicensedFact]
    public void RangeAndSheetCopy_KeepALinkToTheDestinationWorkbookItself()
    {
        using var fixture = new CellsFixture();
        _ = fixture.LicenseState;
        string budgetPath = fixture.Temp.File(Path.Combine("self", "budget.xlsx"));
        string feedPath = fixture.Temp.File(Path.Combine("self", "feed.xlsx"));
        Directory.CreateDirectory(Path.GetDirectoryName(budgetPath)!);
        const string formula = "='[budget.xlsx]Budget'!$D$6";
        using (var created = new Workbook())
        {
            created.Worksheets[0].Name = "Budget";
            created.Worksheets[0].Cells["D6"].PutValue(305170);
            created.Save(budgetPath, SaveFormat.Xlsx);
        }
        using (var created = new Workbook())
        {
            created.Worksheets[0].Cells["B1"].Formula = formula;
            created.Save(feedPath, SaveFormat.Xlsx);
        }

        string stored;
        using (var package = System.IO.Compression.ZipFile.OpenRead(feedPath))
        {
            using var reader = new StreamReader(package.GetEntry("xl/externalLinks/_rels/externalLink1.xml.rels")!.Open());
            stored = System.Xml.Linq.XDocument.Parse(reader.ReadToEnd()).Root!.Elements().Single().Attribute("Target")!.Value;
        }

        using var feed = new Workbook(feedPath);
        using var budget = new Workbook(budgetPath);
        Aspose.Cells.Cells cells = budget.Worksheets[0].Cells;
        cells["B20"].Formula = formula;
        cells.CreateRange("B9").Copy(feed.Worksheets[0].Cells.CreateRange("B1"), new PasteOptions { PasteType = PasteType.All });
        Worksheet sheet = budget.Worksheets[budget.Worksheets.Add()];
        sheet.Copy(feed.Worksheets[0], new CopyOptions());
        budget.CalculateFormula();
        string[] links = [.. budget.Worksheets.ExternalLinks.Cast<ExternalLink>().Select(static link => link.DataSource)];
        Cell range = cells["B9"];
        Cell copied = sheet.Cells["B1"];

        KnownIssue.Reproduces(
            "CELLS-COPY-SELF-LINK",
            stored == "budget.xlsx" && cells["B20"].Formula == "=Budget!$D$6"
                && range.Formula.Contains('[', StringComparison.Ordinal) && !Equals(range.Value, 305170)
                && copied.Formula.Contains('[', StringComparison.Ordinal) && !Equals(copied.Value, 305170)
                && links.Any(static link => Path.GetFileName(link).Equals("budget.xlsx", StringComparison.OrdinalIgnoreCase)),
            $"with the link stored as '{stored}', the set formula reads {cells["B20"].Formula}, the range copy {range.Formula} = {range.Value} "
            + $"and the sheet copy {copied.Formula} = {copied.Value}, with the links [{string.Join(", ", links)}]");
    }

    [LicensedFact]
    public void SheetEndComments_BreakThePrintedPageAreas()
    {
        static Workbook Commented(string note)
        {
            var workbook = new Workbook();
            Worksheet sheet = workbook.Worksheets[0];
            sheet.Cells.ImportTwoDimensionArray(new object[,] { { "Region", "Q1" }, { "North", 10 }, { "South", 8 } }, 0, 0);
            sheet.Comments[sheet.Comments.Add("B2")].Note = note;
            sheet.PageSetup.PrintComments = PrintCommentsType.PrintSheetEnd;
            return workbook;
        }

        using Workbook latin = Commented("Checked");
        CellArea commentPage = latin.Worksheets[0].GetPrintingPageBreaks(new Aspose.Cells.Rendering.ImageOrPrintOptions())[^1];
        using Workbook chinese = Commented("已复核");
        Exception? failure = Record.Exception(() => chinese.Worksheets[0].GetPrintingPageBreaks(new Aspose.Cells.Rendering.ImageOrPrintOptions()));
        using Workbook saved = Commented("已复核");
        using var pdf = new MemoryStream();
        saved.Save(pdf, SaveFormat.Pdf);

        KnownIssue.Reproduces(
            "CELLS-SHEET-END-COMMENT-PAGES",
            failure is NullReferenceException
                || (commentPage.StartRow == 0 && commentPage.EndRow == 0 && commentPage.StartColumn == 0 && commentPage.EndColumn == 0),
            $"the page breaks of a sheet printing a Chinese comment at its end {(failure is null ? "were measured" : $"threw {failure.GetType().Name}")}, "
            + $"its comment page of a Latin comment read rows {commentPage.StartRow}-{commentPage.EndRow}, columns {commentPage.StartColumn}-{commentPage.EndColumn}, "
            + $"and the PDF saved {pdf.Length} bytes");
    }

    [LicensedFact]
    public void ValueAxisAutomaticMinimumOff_WithoutAMinimum_FailsTheSave()
    {
        using var fixture = new CellsFixture();
        using var workbook = new Workbook();
        Worksheet sheet = workbook.Worksheets[0];
        for (int row = 0; row < 4; row++)
        {
            sheet.Cells[row, 0].PutValue(row + 1);
        }

        Chart chart = sheet.Charts[sheet.Charts.Add(ChartType.Column, 5, 0, 20, 6)];
        chart.NSeries.Add("A1:A4", true);
        chart.ValueAxis.IsAutomaticMinValue = false;
        Exception? failure = Record.Exception(() => workbook.Save(fixture.File("axis.xlsx"), SaveFormat.Xlsx));

        KnownIssue.Reproduces(
            "CELLS-AXIS-AUTOMATIC-MIN-SAVE",
            failure is NullReferenceException,
            $"with IsAutomaticMinValue false and no MinValue the save {(failure is null ? "succeeded" : $"threw {failure.GetType().Name}")}");
    }

    [LicensedFact]
    public void SettingTheColorOfAThemeColor_KeepsItsTint()
    {
        using var fixture = new CellsFixture();
        using var workbook = new Workbook();
        Worksheet sheet = workbook.Worksheets[0];
        for (int column = 0; column < 4; column++)
        {
            sheet.Cells[0, column].PutValue(column + 1);
        }

        SparklineGroup group = sheet.SparklineGroups[sheet.SparklineGroups.Add(SparklineType.Line, "A1:D1", false, CellArea.CreateCellArea("F1", "F1"))];
        group.SeriesColor.Color = System.Drawing.Color.FromArgb(0x12, 0xAB, 0x34);
        int read = group.SeriesColor.Color.ToArgb() & 0xFFFFFF;

        KnownIssue.Reproduces(
            "CELLS-COLOR-TINT-KEPT",
            read != 0x12AB34,
            $"the series color of a new sparkline group, set to #12AB34, reads #{read:X6}");
    }

    /// <summary>
    /// A row number past the grid's last row gives an index, and the row collection a row for it,
    /// which takes a height the save drops, while the cell indexer refuses the same row.
    /// </summary>
    [LicensedFact]
    public void RowCollection_GivesARowPastTheGridThatTheSaveDrops()
    {
        using var fixture = new CellsFixture();
        using var workbook = new Workbook();
        Aspose.Cells.Cells cells = workbook.Worksheets[0].Cells;
        int index = CellsHelper.RowNameToIndex("1048577");
        Row row = cells.Rows[index];
        row.Height = 30;
        Exception? cell = Record.Exception(() => cells[index, 0]);
        using var saved = new MemoryStream();
        workbook.Save(saved, SaveFormat.Xlsx);
        saved.Position = 0;
        using var reopened = new Workbook(saved);
        int rows = reopened.Worksheets[0].Cells.Rows.Count;

        KnownIssue.Reproduces(
            "CELLS-ROW-BEYOND-GRID",
            index == workbook.Settings.MaxRow + 1 && row.Index == index && cell is CellsException && rows == 0,
            $"row number 1048577 is index {index} (MaxRow {workbook.Settings.MaxRow}), a row of index {row.Index}; the cell indexer: {cell?.Message}; the saved file holds {rows} row(s)");
    }

    /// <summary>
    /// A replace with RegexKey runs its expression with no time limit, and ReplaceOptions has none
    /// to set: an expression that backtracks catastrophically runs until it finishes.
    /// </summary>
    [LicensedFact]
    public void RegexReplace_RunsWithoutATimeLimit()
    {
        using var fixture = new CellsFixture();
        // Catastrophic backtracking: each further 'a' doubles the work, so this text runs far past
        // a 50 ms budget yet ends in about a second.
        string text = new string('a', 22) + "b";
        var budget = new System.Text.RegularExpressions.Regex(
            "(a+)+$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(50));
        Assert.Throws<System.Text.RegularExpressions.RegexMatchTimeoutException>(() => budget.IsMatch(text));
        bool settable = typeof(ReplaceOptions).GetProperties().Any(static property => property.PropertyType == typeof(TimeSpan));
        using var workbook = new Workbook();
        workbook.Worksheets[0].Cells["A1"].PutValue(text);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Exception? thrown = Record.Exception(() => workbook.Replace("(a+)+$", "x", new ReplaceOptions { RegexKey = true }));
        clock.Stop();

        KnownIssue.Reproduces(
            "CELLS-REGEX-NO-TIMEOUT",
            !settable && thrown is null && clock.Elapsed > budget.MatchTimeout,
            $"ReplaceOptions {(settable ? "has" : "has no")} time limit; Workbook.Replace {(thrown is null ? "returned" : "threw " + thrown.GetType().Name)} after {clock.ElapsedMilliseconds} ms");
    }

    [LicensedFact]
    public void InsertingASheetBeforeTheLast_TakesTheNameOfAnotherSheet()
    {
        using var fixture = new CellsFixture();
        using var workbook = new Workbook();
        workbook.Worksheets[0].Name = "Data";
        workbook.Worksheets.Add("Other");
        workbook.Worksheets.Insert(0, SheetType.Worksheet, "DATA");
        Exception? atEnd = Record.Exception(() => workbook.Worksheets.Insert(workbook.Worksheets.Count, SheetType.Worksheet, "Data"));
        int named = workbook.Worksheets.Count(static sheet => string.Equals(sheet.Name, "Data", StringComparison.OrdinalIgnoreCase));

        KnownIssue.Reproduces(
            "CELLS-SHEET-INSERT-DUPLICATE",
            named == 2 && atEnd is CellsException,
            $"inserted first, the name DATA left {named} sheets named Data in any case; inserted last, Data {(atEnd is null ? "was taken" : $"threw {atEnd.GetType().Name}")}");
    }

    /// <summary>
    /// Removing a duplicate row splits a <see cref="FormatConditionType.DataBar"/> conditional
    /// formatting area over <c>B2:B11</c> into <c>B2:B5</c> and <c>B11</c>, dropping <c>B6:B10</c>.
    /// </summary>
    [LicensedFact]
    public void RemoveDuplicates_SplitsADataBarConditionalFormattingArea()
    {
        using var fixture = new CellsFixture();
        using var workbook = new Workbook();
        Worksheet sheet = workbook.Worksheets[0];
        sheet.Cells["A1"].PutValue("ID");
        sheet.Cells["B1"].PutValue("Val");
        string[] keys = ["ORD-1", "ORD-2", "ORD-3", "ORD-4", "ORD-4", "ORD-5", "ORD-6", "ORD-7", "ORD-8", "ORD-9"];
        for (int index = 0; index < keys.Length; index++)
        {
            sheet.Cells[index + 1, 0].PutValue(keys[index]);
            sheet.Cells[index + 1, 1].PutValue((index + 1) * 10);
        }

        FormatConditionCollection format = sheet.ConditionalFormattings[sheet.ConditionalFormattings.Add()];
        format.AddArea(CellArea.CreateCellArea("B2", "B11"));
        format.AddCondition(FormatConditionType.DataBar);

        sheet.Cells.RemoveDuplicates(0, 0, 10, 1, true, [0]);
        string[] inMemory = FormatAreas(format);

        using var saved = new MemoryStream();
        workbook.Save(saved, SaveFormat.Xlsx);
        saved.Position = 0;
        using var reopened = new Workbook(saved);
        string[] reloaded = FormatAreas(reopened.Worksheets[0].ConditionalFormattings[0]);

        string[] broken = ["B2:B5", "B11"];
        KnownIssue.Reproduces(
            "CELLS-REMOVE-DUPLICATES-CF-AREA",
            inMemory.SequenceEqual(broken) && reloaded.SequenceEqual(broken),
            $"after RemoveDuplicates on A1:B11, the DataBar area is [{string.Join(", ", inMemory)}] in memory "
            + $"and [{string.Join(", ", reloaded)}] after save and reopen");

        static string[] FormatAreas(FormatConditionCollection collection) =>
            [.. Enumerable.Range(0, collection.RangeCount).Select(index =>
            {
                CellArea area = collection.GetCellArea(index);
                string start = CellsHelper.CellIndexToName(area.StartRow, area.StartColumn);
                string end = CellsHelper.CellIndexToName(area.EndRow, area.EndColumn);
                return start == end ? start : $"{start}:{end}";
            })];
    }

    /// <summary>
    /// A <see cref="ChartType.Line"/> chart saved without a series reopens as
    /// <see cref="ChartType.LineWithDataMarkers"/>; with a series it reopens as
    /// <see cref="ChartType.Line"/>.
    /// </summary>
    [LicensedFact]
    public void EmptyLineChart_ReopensAsLineWithDataMarkers()
    {
        using var fixture = new CellsFixture();
        (ChartType emptyInMemory, ChartType emptyReopened) = RoundTrip(withSeries: false);
        (ChartType seriesInMemory, ChartType seriesReopened) = RoundTrip(withSeries: true);

        KnownIssue.Reproduces(
            "CELLS-LINE-CHART-EMPTY-TYPE",
            emptyInMemory == ChartType.Line && emptyReopened == ChartType.LineWithDataMarkers
                && seriesInMemory == ChartType.Line && seriesReopened == ChartType.Line,
            $"an empty Line chart is {emptyInMemory} in memory and reopens as {emptyReopened}; "
            + $"with a series it is {seriesInMemory} in memory and reopens as {seriesReopened}");

        static (ChartType InMemory, ChartType Reopened) RoundTrip(bool withSeries)
        {
            using var workbook = new Workbook();
            Worksheet sheet = workbook.Worksheets[0];
            Chart chart = sheet.Charts[sheet.Charts.Add(ChartType.Line, 0, 0, 10, 5)];
            if (withSeries)
            {
                sheet.Cells["G1"].PutValue(10);
                sheet.Cells["G2"].PutValue(20);
                chart.NSeries.Add("G1:G2", true);
            }

            ChartType inMemory = chart.Type;
            using var saved = new MemoryStream();
            workbook.Save(saved, SaveFormat.Xlsx);
            saved.Position = 0;
            using var reopened = new Workbook(saved);
            return (inMemory, reopened.Worksheets[0].Charts[0].Type);
        }
    }

    /// <summary>
    /// <see cref="Cell.SetSharedFormula(string, int, int)"/> writes a <c>t="shared"</c> element
    /// even when the formula references another worksheet, which Microsoft Excel rejects on normal
    /// open and strips to static cached values on repair.
    /// </summary>
    [LicensedFact]
    public void SetSharedFormula_WithCrossSheetReference_WritesSharedFormulaXml()
    {
        using var fixture = new CellsFixture();
        using var workbook = new Workbook();
        Worksheet data = workbook.Worksheets[0];
        data.Name = "Sales 2026";
        data.Cells["B2"].PutValue("East");
        data.Cells["D2"].PutValue(100);
        data.Cells["E2"].PutValue(200);
        Worksheet summary = workbook.Worksheets.Add("Summary");
        summary.Cells["A2"].PutValue("East");
        summary.Cells["B2"].SetSharedFormula("=SUMIF('Sales 2026'!$B$2:$B$5,$A2,'Sales 2026'!D$2:D$5)", 2, 2);
        workbook.CalculateFormula();

        using var saved = new MemoryStream();
        workbook.Save(saved, SaveFormat.Xlsx);
        saved.Position = 0;
        using var archive = new System.IO.Compression.ZipArchive(saved, System.IO.Compression.ZipArchiveMode.Read);
        using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet2.xml")!.Open());
        string xml = reader.ReadToEnd();

        bool sharedCrossSheet = xml.Contains("t=\"shared\"", StringComparison.Ordinal)
            && xml.Contains("ref=\"B2:C3\"", StringComparison.Ordinal)
            && xml.Contains("'Sales 2026'!", StringComparison.Ordinal);
        KnownIssue.Reproduces(
            "CELLS-SHARED-FORMULA-CROSS-SHEET",
            sharedCrossSheet,
            $"xl/worksheets/sheet2.xml was: {xml}");
    }

    /// <summary>
    /// Reading <see cref="Chart.GapWidth"/> on any of the eight Office 2016+ ChartEx types
    /// saved and reopened without a series throws <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    [LicensedFact]
    public void EmptyChartEx_GapWidthGetter_ThrowsArgumentOutOfRangeException()
    {
        using var fixture = new CellsFixture();
        ChartType[] types =
        [
            ChartType.Treemap,
            ChartType.Sunburst,
            ChartType.Waterfall,
            ChartType.Funnel,
            ChartType.BoxWhisker,
            ChartType.Histogram,
            ChartType.ParetoLine,
            ChartType.Map,
        ];
        var unexpected = new List<string>();
        foreach (ChartType type in types)
        {
            using var workbook = new Workbook();
            Worksheet sheet = workbook.Worksheets[0];
            sheet.Charts.Add(type, 0, 0, 10, 5);
            using var saved = new MemoryStream();
            workbook.Save(saved, SaveFormat.Xlsx);
            saved.Position = 0;
            using var reopened = new Workbook(saved);
            Chart chart = reopened.Worksheets[0].Charts[0];
            Exception? failure = Record.Exception(() => _ = chart.GapWidth);
            if (failure is not ArgumentOutOfRangeException)
            {
                unexpected.Add($"{type}: {failure?.GetType().Name ?? "returned"}");
            }
        }

        KnownIssue.Reproduces(
            "CELLS-CHARTEX-EMPTY-GAPWIDTH",
            unexpected.Count == 0,
            $"reading Chart.GapWidth on a reopened empty ChartEx did not throw ArgumentOutOfRangeException for [{string.Join(", ", unexpected)}]");
    }

    private sealed class ChineseTotals : GlobalizationSettings
    {
        public ChineseTotals() => PivotSettings = new ChinesePivotTotals();
    }

    private sealed class ChinesePivotTotals : Aspose.Cells.Settings.PivotGlobalizationSettings
    {
        public override string GetTextOfTotal() => "汇总";
    }

    /// <summary>Records the path the engine gives for each resource it asks for, and supplies none.</summary>
    private sealed class AskedPaths : IStreamProvider
    {
        private readonly List<string> _paths = [];

        public IReadOnlyList<string> Paths { get { lock (_paths) { return [.. _paths]; } } }

        public void InitStream(StreamProviderOptions options)
        {
            lock (_paths)
            {
                _paths.Add(options.DefaultPath);
            }

            options.Stream = null;
        }

        public void CloseStream(StreamProviderOptions options)
        {
        }
    }

    /// <summary>The documented refusal: skip every resource and supply no stream.</summary>
    private sealed class RefuseEveryResource : IStreamProvider
    {
        public void InitStream(StreamProviderOptions options)
        {
            options.ResourceLoadingType = ResourceLoadingType.Skip;
            options.Stream = null;
        }

        public void CloseStream(StreamProviderOptions options)
        {
        }
    }
}
