using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.IO.Publication;
using Aspose.Cli.TestKit;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Cli.Product.Pdf.Tests;

public sealed class PdfArtifactWorkflowTests
{
    /// <summary>
    /// A page the engine gives as null, as Aspose.PDF gives the second page of a file whose page
    /// tree names an object the file does not hold, is no object: the document opens and converts,
    /// and what the engine throws for it, as when a read counts the document before it looks up an
    /// address, is the engine's, which the host reports as ENGINE_ERROR.
    /// </summary>
    [Fact]
    public void APageTheEngineGivesAsNull_IsNoPage()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("missing-page.pdf");
        PdfEngineFixture.WriteRawPdf(input,
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 9 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
        ]);

        PdfConvert.Run(fixture.Session, new PdfConvertRequest { Input = input, Output = TestOutput.At(fixture.File("converted.docx")) });
        Exception? read = Record.Exception(() => PdfRead.Run(fixture.Session, new Sdk.Tables.TableReadRequest { Input = input, At = "page/2" }));
        Exception? images = Record.Exception(() => PdfExtract.Run(fixture.Session, new PdfExtractRequest
        {
            Input = input,
            Output = new ResolvedDirectory(fixture.File("images")),
            What = "images",
        }));

        Assert.True(new FileInfo(fixture.File("converted.docx")).Length > 0);
        Assert.NotNull(read);
        Assert.True(ExceptionOrigin.FromEngine(read), read.ToString());
        Assert.NotNull(images);
        Assert.True(ExceptionOrigin.FromEngine(images), images.ToString());
    }

    /// <summary>
    /// Read lists what the engine gives for a damaged entry: a field it enumerates as null and a
    /// page label it gives as null are none, and an attachment it gives as a new object each
    /// time is read at its position.
    /// </summary>
    [Fact]
    public void Read_ListsWhatTheEngineGivesForADamagedEntry()
    {
        using var fixture = new PdfEngineFixture();
        string Write(string name, string catalog, params string[] more)
        {
            string path = fixture.File(name);
            PdfEngineFixture.WriteRawPdf(path,
            [
                $"<< /Type /Catalog /Pages 2 0 R {catalog} >>",
                "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
                .. more,
            ]);
            return path;
        }

        string fields = Write("fields.pdf", "/AcroForm << /Fields [4 0 R] >>", "42");
        string labels = Write("labels.pdf", "/PageLabels << /Nums [0 42] >>");
        string names = Write("names.pdf", "/Names << /EmbeddedFiles << /Names [(a) 42] >> >>");

        PdfReadResult field = PdfRead.Run(fixture.Session, new Sdk.Tables.TableReadRequest { Input = fields, Kinds = ["field"] });
        CliException label = Assert.Throws<CliException>(() => PdfRead.Run(fixture.Session, new Sdk.Tables.TableReadRequest { Input = labels, At = "pageLabel/0" }));
        PdfReadResult attachment = PdfRead.Run(fixture.Session, new Sdk.Tables.TableReadRequest { Input = names, Kinds = ["attachment"] });

        Assert.Empty(field.Objects);
        Assert.Equal(ErrorCodes.AddressNotFound, label.Code);
        Assert.Equal("attachment/1", Assert.Single(attachment.Objects).At);
    }

    /// <summary>
    /// Beside an attachment the engine gives with no contents and as a new object each time, an
    /// extraction writes that attachment's file empty, and an attachment an edit adds is the one
    /// under the key no attachment had before, wherever the name tree puts it.
    /// </summary>
    [Theory]
    [InlineData("notes.txt", "attachment/2")]
    [InlineData("0.txt", "attachment/1")]
    public void BesideADamagedAttachment_ExtractAndAddTakeWhatTheEngineGives(string name, string at)
    {
        PdfEngineFixture.RequireLicense();
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("names.pdf");
        PdfEngineFixture.WriteRawPdf(input,
        [
            "<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles << /Names [(a) 42] >> >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
        ]);
        string file = fixture.File("notes.txt");
        File.WriteAllText(file, "notes");
        string escaped = file.Replace("\\", "\\\\", StringComparison.Ordinal);

        PdfExtractResult extracted = PdfExtract.Run(fixture.Session, new PdfExtractRequest
        {
            Input = input,
            Output = new ResolvedDirectory(fixture.File("attachments")),
            What = "attachments",
        });
        PdfEditResult added = PdfEdit.Run(fixture.Session, PdfEngineFixture.Edit(input, fixture.File("added.pdf"),
            $$$"""{"ops":[{"add":"attachment","in":"document","args":{"file":"{{{escaped}}}","name":"{{{name}}}"}}]}"""));

        PdfExtractOutput output = Assert.Single(extracted.Outputs);
        Assert.Null(output.Name);
        Assert.Equal(0, new FileInfo(output.Path).Length);
        Sdk.Contracts.TableOpReport op = Assert.Single(added.Ops);
        Assert.Equal(at, op.At);
        Assert.Equal(name, op.Now!["name"]!.GetValue<string>());
    }

    /// <summary>
    /// The inventory counts the page labels read lists: a page index whose label the engine gives
    /// as null, here the middle one of three, is counted as none.
    /// </summary>
    [Fact]
    public void Read_CountsThePageLabelsItLists()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("labels.pdf");
        PdfEngineFixture.WriteRawPdf(input,
        [
            "<< /Type /Catalog /Pages 2 0 R /PageLabels << /Nums [0 << /S /D >> 1 42 2 << /S /r /P (x-) >>] >> >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
        ]);

        PdfReadResult read = PdfRead.Run(fixture.Session, new Sdk.Tables.TableReadRequest { Input = input, Kinds = ["pageLabel"] });

        Assert.Equal(["pageLabel/0", "pageLabel/2"], read.Objects.Select(static item => item.At));
        Assert.Equal(2, read.Inventory.Read["pageLabels"]);
    }

    /// <summary>
    /// The pixel guard measures no page the engine gives as null: rendering that page as a bitmap
    /// throws what the engine throws for it, and converting the file to TIFF is the engine's
    /// conversion of the pages it gives.
    /// </summary>
    [Fact]
    public void APageTheEngineGivesAsNull_IsRasterizedAsTheEngineDoes()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("missing-page.pdf");
        PdfEngineFixture.WriteRawPdf(input,
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 9 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
        ]);

        Exception? render = Record.Exception(() => PdfRender.Run(fixture.Session, new PdfRenderRequest
        {
            Input = input,
            Output = TestOutput.At(fixture.File("page.png"), format: "png"),
            Pages = Sdk.Addressing.PageRange.Parse("2"),
            Dpi = 96,
        }));
        PdfConvert.Run(fixture.Session, new PdfConvertRequest { Input = input, Output = TestOutput.At(fixture.File("converted.tiff")) });

        Assert.NotNull(render);
        Assert.True(ExceptionOrigin.FromEngine(render), render.ToString());
        Assert.True(new FileInfo(fixture.File("converted.tiff")).Length > 0);
    }

    /// <summary>
    /// The engine converts one run of pages to TIFF: pages with a gap between them are refused,
    /// naming --pages, and nothing is written; one run converts.
    /// </summary>
    [Fact]
    public void ConvertToTiff_OfPagesWithAGap_IsRefused()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.CreateDocument("three.pdf", pages: 3);
        string gap = fixture.File("gap.tiff");
        string run = fixture.File("run.tiff");

        CliException refused = Assert.Throws<CliException>(() => PdfConvert.Run(fixture.Session, new PdfConvertRequest
        {
            Input = input,
            Output = TestOutput.At(gap),
            Pages = Sdk.Addressing.PageRange.Parse("1,3"),
        }));
        PdfConvert.Run(fixture.Session, new PdfConvertRequest { Input = input, Output = TestOutput.At(run), Pages = Sdk.Addressing.PageRange.Parse("2-3") });

        Assert.Equal(ErrorCodes.OptionInvalid, refused.Code);
        Assert.Equal("--pages", refused.Details!["option"]!.GetValue<string>());
        Assert.False(File.Exists(gap));
        Assert.True(new FileInfo(run).Length > 0);
    }

    [Fact]
    public void Render_ProducesOnlyTheSelectedPage()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.CreateDocument("render.pdf", pages: 2);
        string output = fixture.File("selected.png");

        PdfRenderResult result = PdfRender.Run(fixture.Session, new PdfRenderRequest
        {
            Input = input,
            Output = TestOutput.At(output, format: "png"),
            Pages = Sdk.Addressing.PageRange.Parse("2"),
            Dpi = 96,
        });

        PdfPageOutput page = Assert.Single(result.Outputs);
        Assert.Equal(2, page.Page);
        Assert.Equal(output, page.Path);
        Assert.True(new FileInfo(output).Length > 100);
    }

    [Fact]
    public void Split_SpellsPagesAsRangesAndNumbersTheParts()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.CreateDocument("region.pdf", pages: 4);

        PdfSplitResult split = PdfSplit.Run(fixture.Session, new PdfSplitRequest
        {
            Input = input,
            Output = new ResolvedDirectory(fixture.File("parts")),
            Plan = new Sdk.Addressing.SplitPlan(Sdk.Addressing.SplitBy.Pages, null, [Sdk.Addressing.PageRange.Parse("1-3"), Sdk.Addressing.PageRange.Parse("1,3-4"), Sdk.Addressing.PageRange.Parse("2")], null),
        });

        Assert.Equal(["1-3", "1,3-4", "2"], split.Outputs.Select(static part => part.Pages));
        Assert.Equal(
            ["region.1.pdf", "region.2.pdf", "region.3.pdf"],
            split.Outputs.Select(static part => Path.GetFileName(part.Path)));
        Assert.Equal([3, 3, 1], split.Outputs.Select(static part =>
        {
            using var reopened = new Document(part.Path);
            return reopened.Pages.Count;
        }));
    }

    private static OutlineItemCollection Bookmark(
        Document document, ICollection<OutlineItemCollection> parent, string title, IAppointment destination)
    {
        var item = new OutlineItemCollection(document.Outlines) { Title = title, Destination = destination };
        parent.Add(item);
        return item;
    }

    /// <summary>The outline of a PDF as titles and pages, a child after its parent's ' > '.</summary>
    private static string Outline(string path)
    {
        using var document = new Document(path);
        static IEnumerable<string> Items(IEnumerable<OutlineItemCollection> items, string prefix) =>
            items.SelectMany(item => Items(item, $"{prefix}{item.Title}({((ExplicitDestination)item.Destination).PageNumber}) > ")
                .DefaultIfEmpty($"{prefix}{item.Title}({((ExplicitDestination)item.Destination).PageNumber})"));
        return string.Join(" | ", Items(document.Outlines, string.Empty));
    }

    [Fact]
    public void ExtractAttachments_PublishesOriginalBytesAndMeasuredLengths()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("attachments.pdf");
        byte[] payload = [0, 255, 4, 17, 0, 128];
        using (var document = new Document())
        using (var content = new MemoryStream(payload))
        using (var empty = new MemoryStream())
        {
            document.Pages.Add().Paragraphs.Add(new Aspose.Pdf.Text.TextFragment("Supporting evidence"));
            document.EmbeddedFiles.Add(new FileSpecification(content, "evidence.bin"));
            document.EmbeddedFiles.Add(new FileSpecification(empty, "empty.txt"));
            document.Save(input);
        }
        byte[] original = File.ReadAllBytes(input);
        string directory = fixture.File("extracted");
        PdfExtractResult result = PdfExtract.Run(fixture.Session, new PdfExtractRequest { Input = input, Output = new ResolvedDirectory(directory), What = "attachments" });

        Assert.Equal(2, result.Outputs.Count);
        var evidence = Assert.Single(result.Outputs, item => item.Name == "evidence.bin");
        var emptyItem = Assert.Single(result.Outputs, item => item.Name == "empty.txt");
        Assert.All(result.Outputs, static item => Assert.Null(item.Page));
        Assert.Equal(["bin", "txt"], result.Outputs.Select(static item => item.Format).Order());
        Assert.Equal(payload.LongLength, evidence.SizeBytes);
        Assert.Equal(payload, File.ReadAllBytes(evidence.Path));
        Assert.Equal(0, emptyItem.SizeBytes);
        Assert.Empty(File.ReadAllBytes(emptyItem.Path));
        Assert.Equal(original, File.ReadAllBytes(input));
        Assert.Equal(2, Directory.GetFiles(directory).Length);
    }

    [Fact]
    public void ExtractAttachments_LaterBudgetFailureDeletesWhatItWrote()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("attachment-budget.pdf");
        using (var document = new Document())
        using (var first = new MemoryStream([1]))
        using (var second = new MemoryStream([2, 3, 4]))
        {
            document.Pages.Add().Paragraphs.Add(new Aspose.Pdf.Text.TextFragment("Supporting evidence"));
            document.EmbeddedFiles.Add(new FileSpecification(first, "a.bin"));
            document.EmbeddedFiles.Add(new FileSpecification(second, "b.bin"));
            document.Save(input);
        }
        byte[] original = File.ReadAllBytes(input);
        ResourceBudgetLedger budgets = ProductTestBudgets.Create<PdfModule>();
        budgets.Consume(ResourceBudgetKinds.OutputBytes,
            budgets.Remaining(ResourceBudgetKinds.OutputBytes) - 2, "bytes", "test-reservation");
        var session = PdfActivation.Session(fixture.Outputs(new SafeFileWriter(budgets)), new(budgets, []));
        string output = fixture.File(Path.Combine("extracted", "attachments"));

        CliException error = Assert.Throws<CliException>(() => PdfExtract.Run(session, new PdfExtractRequest { Input = input, Output = new ResolvedDirectory(output), What = "attachments" }));

        // The first attachment was written before the second went over the budget; both are gone,
        // with the directory and the parent the extraction created.
        Assert.Equal(ErrorCodes.ExtractBudgetExceeded, error.Code);
        Assert.Equal(original, File.ReadAllBytes(input));
        Assert.False(Directory.Exists(fixture.File("extracted")));
        Assert.Empty(budgets.RetainedStaging);
    }

    private static string PageText(Page page)
    {
        var absorber = new TextAbsorber();
        page.Accept(absorber);
        return absorber.Text ?? string.Empty;
    }
}
