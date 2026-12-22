using System.Collections.Concurrent;
using System.Text;
using Aspose.Cli.TestKit;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Xunit;

namespace Aspose.Cli.Product.Pdf.Tests;

/// <summary>
/// The known Aspose.PDF defects, reproduced with the SDK alone. Each passes while
/// the pinned SDK still has its defect.
/// </summary>
public sealed class PdfKnownIssueTests
{
    /// <summary>
    /// The HTML importer throws when the loader supplies no bytes for a font an @font-face rule
    /// names, where it imports the page without a picture the loader supplies no bytes for.
    /// </summary>
    [LicensedFact]
    public void HtmlImport_ThrowsOnAFontTheLoaderSuppliesNothingFor()
    {
        using var fixture = new PdfEngineFixture();
        File.WriteAllText(fixture.File("font.html"), "<html><head><style>@font-face { font-family: F; src: url('font.ttf'); } p { font-family: F; }</style></head><body><p>Text</p></body></html>");
        File.WriteAllText(fixture.File("image.html"), "<html><body><p>Text</p><img src=\"image.png\"></body></html>");

        Exception? Import(string name) => Record.Exception(() =>
        {
            using var document = new Document(fixture.File(name), new HtmlLoadOptions(fixture.Temp.Path + Path.DirectorySeparatorChar)
            {
                CustomLoaderOfExternalResources = static _ => new LoadOptions.ResourceLoadingResult([]) { LoadingCancelled = false },
            });
            document.Save(fixture.File(name + ".pdf"));
        });

        Exception? font = Import("font.html");
        Exception? image = Import("image.html");
        KnownIssue.Reproduces("PDF-HTML-EMPTY-FONT", font is not null && image is null, $"font: {font?.GetType().Name} {font?.Message}; image: {image?.GetType().Name}");
    }

    /// <summary>
    /// The HTML importer throws NullReferenceException for an object element whose data the
    /// loader supplies no bytes for, where it imports the page without such an image.
    /// </summary>
    [LicensedFact]
    public void HtmlImport_ThrowsOnAnObjectTheLoaderSuppliesNothingFor()
    {
        using var fixture = new PdfEngineFixture();
        File.WriteAllText(fixture.File("object.html"), "<html><body><p>Text</p><object data=\"missing.svg\"></object></body></html>");
        File.WriteAllText(fixture.File("image.html"), "<html><body><p>Text</p><img src=\"missing.png\"></body></html>");

        Exception? Import(string name) => Record.Exception(() =>
        {
            using var document = new Document(fixture.File(name), new HtmlLoadOptions(fixture.Temp.Path + Path.DirectorySeparatorChar)
            {
                CustomLoaderOfExternalResources = static _ => new LoadOptions.ResourceLoadingResult([]) { LoadingCancelled = false },
            });
            document.Save(fixture.File(name + ".pdf"));
        });

        Exception? missingObject = Import("object.html");
        Exception? missingImage = Import("image.html");
        KnownIssue.Reproduces("PDF-HTML-EMPTY-OBJECT", missingObject is NullReferenceException && missingImage is null,
            $"object: {missingObject?.GetType().Name} {missingObject?.Message}; image: {missingImage?.GetType().Name}");
    }

    /// <summary>
    /// Without a license, the page collection counts six pages, its enumerator gives four and the
    /// fifth page cannot be read. It runs only without a license: a licensed run sets the license
    /// for the whole process.
    /// </summary>
    [Fact]
    public void EvaluationCollections_CountMoreThanTheyEnumerate()
    {
        Assert.SkipWhen(TestLicense.Path is not null, "Evaluation mode only: a licensed run sets the license for the whole process.");
        // Evaluation mode refuses a fifth page added in memory too, so the document is a file.
        using var fixture = new PdfEngineFixture();
        var objects = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Count 6 /Kids [3 0 R 4 0 R 5 0 R 6 0 R 7 0 R 8 0 R] >>" };
        objects.AddRange(Enumerable.Repeat("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>", 6));
        PdfEngineFixture.WriteRawPdf(fixture.File("six.pdf"), objects);
        using var document = new Document(fixture.File("six.pdf"));

        int enumerated = 0;
        foreach (Page _ in document.Pages)
        {
            enumerated++;
        }

        Exception? fifth = Record.Exception(() => document.Pages[5].Annotations.Count);
        KnownIssue.Reproduces("PDF-EVALUATION-COLLECTIONS", document.Pages.Count == 6 && enumerated == 4 && fifth is not null,
            $"count {document.Pages.Count}, enumerated {enumerated}, page 5: {fifth?.GetType().Name} {fifth?.Message}");
    }

    [LicensedFact]
    public async Task HtmlAndMarkdownImports_FetchNetworkResourcesPastTheLoader()
    {
        using var fixture = new PdfEngineFixture();
        await using var server = new ResourceHttpServer();
        string html = fixture.File("input.html");
        File.WriteAllText(html, $"""
            <html><head><link rel="stylesheet" href="{server.Url}/style.css"></head>
            <body><p>Local content</p><img src="{server.Url}/image.png"></body></html>
            """);
        var loaderCalls = new ConcurrentQueue<string>();
        var options = new HtmlLoadOptions(fixture.Temp.Path + Path.DirectorySeparatorChar)
        {
            // An empty result that is not cancelled keeps the SDK's own loader off.
            CustomLoaderOfExternalResources = uri =>
            {
                loaderCalls.Enqueue(uri);
                return new LoadOptions.ResourceLoadingResult([]) { LoadingCancelled = false };
            },
        };
        using (var document = new Document(html, options))
        {
            document.Save(fixture.File("html.pdf"));
        }
        int htmlRequests = server.RequestCount;
        Assert.NotEmpty(loaderCalls);

        // MdLoadOptions has no resource hook to install.
        string markdown = fixture.File("input.md");
        File.WriteAllText(markdown, $"# Local content\n\n![image]({server.Url}/markdown.png)\n");
        using (var document = new Document(markdown, new MdLoadOptions()))
        {
            document.Save(fixture.File("markdown.pdf"));
        }
        int markdownRequests = server.RequestCount - htmlRequests;

        KnownIssue.Reproduces(
            "PDF-HTML-EGRESS",
            htmlRequests > 0 && markdownRequests > 0,
            $"HTML made {htmlRequests} request(s) past a refusing loader, Markdown {markdownRequests}");
    }

    /// <summary>
    /// The HTML importer reads an image the page names by a relative address itself and embeds it,
    /// while the loader it asks for the image supplies no bytes; it resolves the address against
    /// the load options' base path, not the page's base element.
    /// </summary>
    [LicensedFact]
    public void HtmlImport_ReadsARelativeImageItselfPastTheLoaderAndThePagesBase()
    {
        using var fixture = new PdfEngineFixture();
        using (var bitmap = new SkiaSharp.SKBitmap(20, 20))
        {
            bitmap.Erase(new SkiaSharp.SKColor(0, 200, 0));
            using SkiaSharp.SKData png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(fixture.File("brand.png"), png.ToArray());
        }
        File.WriteAllText(fixture.File("page.html"), "<html><head><base href=\"https://example.invalid/dir/\"></head><body><p>Text</p><img src=\"brand.png\"></body></html>");
        var asked = new ConcurrentBag<string>();
        int placements;
        using (var page = File.OpenRead(fixture.File("page.html")))
        using (var document = new Document(page, new HtmlLoadOptions(fixture.Temp.Path + Path.DirectorySeparatorChar)
        {
            CustomLoaderOfExternalResources = address =>
            {
                asked.Add(address);
                return new LoadOptions.ResourceLoadingResult([]) { LoadingCancelled = false };
            },
        }))
        {
            var absorber = new ImagePlacementAbsorber();
            absorber.Visit(document.Pages[1]);
            placements = absorber.ImagePlacements.Count;
        }

        string requests = string.Join(" | ", asked);
        KnownIssue.Reproduces(
            "PDF-HTML-FILE-REQUEST",
            placements == 1 && asked.Count == 1 && requests.StartsWith("file:", StringComparison.Ordinal) && requests.EndsWith("/brand.png", StringComparison.Ordinal),
            $"{placements} image(s) embedded; the loader, which supplied none, was asked for [{requests}]");
    }

    /// <summary>
    /// Given the page's folder as a path, the HTML importer asks for a resource the page references
    /// by a file URI that holds the folder's '%' and '#' as they are: in a folder named in%41 it
    /// names the folder inA, and in one named a#b the folder above.
    /// </summary>
    [LicensedFact]
    public void HtmlImport_AsksForAResourceByAFileUriThatKeepsTheFoldersPercentAndHash()
    {
        using var fixture = new PdfEngineFixture();

        string Asked(string folder)
        {
            string directory = Directory.CreateDirectory(fixture.File(folder)).FullName;
            File.WriteAllText(Path.Combine(directory, "page.html"), "<html><body><p>Text</p><img src=\"brand.png\"></body></html>");
            var asked = new ConcurrentBag<string>();
            using var page = File.OpenRead(Path.Combine(directory, "page.html"));
            using var document = new Document(page, new HtmlLoadOptions(directory + Path.DirectorySeparatorChar)
            {
                CustomLoaderOfExternalResources = address =>
                {
                    asked.Add(address);
                    return new LoadOptions.ResourceLoadingResult([]) { LoadingCancelled = false };
                },
            });
            return string.Join(" | ", asked);
        }

        // The importer's own spelling of the folder the test folders are in.
        string plain = Asked("in");
        string parent = plain.EndsWith("/in/brand.png", StringComparison.Ordinal) ? plain[..^"in/brand.png".Length] : "";
        string percent = Asked("in%41");
        string hash = Asked("a#b");
        KnownIssue.Reproduces(
            "PDF-HTML-BASE-PATH",
            parent.Length > 0 && percent == parent + "in%41/brand.png" && hash == parent + "brand.png",
            $"asked for [{plain}] in a folder named in, [{percent}] in in%41 and [{hash}] in a#b");
    }

    [Fact]
    public void LinkDestination_KeepsItsPageNumberAfterAPageDeletion()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("link.pdf");
        PdfEngineFixture.WriteRawPdf(input,
        [
            "<< /Type /Catalog /Pages 2 0 R /Outlines 7 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Annots [6 0 R] >>",
            "<< /Type /Annot /Subtype /Link /Rect [72 600 272 620] /Dest [3 0 R /XYZ 0 700 0] >>",
            "<< /Type /Outlines /First 8 0 R /Last 8 0 R /Count 1 >>",
            "<< /Title (One) /Parent 7 0 R /Dest [3 0 R /XYZ 0 700 0] >>",
        ]);
        using var document = new Document(input);
        LinkAnnotation link = document.Pages[3].Annotations.OfType<LinkAnnotation>().Single();
        int before = ((ExplicitDestination)link.Destination).PageNumber;
        document.Pages.Delete([1]);
        int after = ((ExplicitDestination)link.Destination).PageNumber;
        int bookmark = ((ExplicitDestination)document.Outlines[1].Destination).PageNumber;
        using var saved = new MemoryStream();
        document.Save(saved);
        using var reopened = new Document(saved);
        int written = reopened.Pages[2].Annotations.OfType<LinkAnnotation>().Single().Destination is ExplicitDestination { PageNumber: var page } ? page : 0;

        KnownIssue.Reproduces(
            "PDF-LINK-STALE-PAGE",
            before == 1 && after == 1 && bookmark < 1 && written < 1,
            $"the link read page {before}, then {after} once that page was deleted, while the bookmark to it read {bookmark} and the saved link {written}");
    }

    [Fact]
    public void Redaction_LeavesARemovedFieldInTheCalculationOrder()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("calculated.pdf"), output = fixture.File("calculated.redacted.pdf");
        PdfEngineFixture.WriteRawPdf(input,
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [4 0 R] /CO [4 0 R] >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Annots [4 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /FT /Tx /T (total) /V (TOTALSECRET) /Rect [72 500 272 520] /P 3 0 R /AA << /C << /S /JavaScript /JS (event.value = 4;) >> >> >>",
        ]);
        using (var document = new Document(input))
        {
            var redaction = new RedactionAnnotation(document.Pages[1], new Rectangle(62, 490, 282, 530));
            document.Pages[1].Annotations.Add(redaction);
            redaction.Redact();
            document.Save(output);
        }

        using var reopened = new Document(output);
        string bytes = Encoding.Latin1.GetString(File.ReadAllBytes(output));
        KnownIssue.Reproduces(
            "PDF-REDACT-CALCULATED",
            reopened.Form.Count == 0 && System.Text.RegularExpressions.Regex.IsMatch(bytes, @"/CO\s*\[\s*\d+ 0 R") && bytes.Contains("TOTALSECRET", StringComparison.Ordinal),
            $"{reopened.Form.Count} field(s) left; the order and the value are{(bytes.Contains("/CO", StringComparison.Ordinal) ? "" : " not")} in the file");
    }

    [Fact]
    public void Redaction_LeavesAFieldOrParentWithoutItsWidgetsAsAField()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("parent.pdf"), output = fixture.File("parent.redacted.pdf");
        PdfEngineFixture.WriteRawPdf(input,
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [4 0 R 6 0 R] >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Annots [5 0 R 7 0 R 8 0 R] >>",
            "<< /T (person) /Kids [5 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /FT /Tx /T (name) /V (Ann) /Parent 4 0 R /Rect [72 500 160 520] /P 3 0 R >>",
            "<< /FT /Tx /T (code) /V (C1) /Kids [7 0 R 8 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /Parent 6 0 R /Rect [180 500 220 520] /P 3 0 R >>",
            "<< /Type /Annot /Subtype /Widget /Parent 6 0 R /Rect [230 500 270 520] /P 3 0 R >>",
        ]);
        using (var document = new Document(input))
        {
            var redaction = new RedactionAnnotation(document.Pages[1], new Rectangle(62, 490, 282, 530));
            document.Pages[1].Annotations.Add(redaction);
            redaction.Redact();
            document.Save(output);
        }

        using var reopened = new Document(output);
        string[] fields = [.. reopened.Form.Fields.Select(static field => $"{field.FullName}={field.Value}").Order(StringComparer.Ordinal)];
        KnownIssue.Reproduces("PDF-REDACT-EMPTY-PARENT", fields.SequenceEqual(["code=C1", "person="]), $"the form holds {string.Join(", ", fields)}");
    }

    [Fact]
    public void Redaction_SavesTheRemovedFieldThatNothingReferences()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("field.pdf"), redacted = fixture.File("field.redacted.pdf"), flattened = fixture.File("field.flattened.pdf");
        PdfEngineFixture.WriteRawPdf(input,
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [4 0 R] >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Annots [4 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /FT /Tx /T (id) /V (IDSECRET) /Rect [72 500 272 520] /P 3 0 R >>",
        ]);
        using (var document = new Document(input))
        {
            var redaction = new RedactionAnnotation(document.Pages[1], new Rectangle(62, 490, 282, 530));
            document.Pages[1].Annotations.Add(redaction);
            redaction.Redact();
            document.Save(redacted);
        }

        using (var document = new Document(redacted))
        {
            document.Form.Flatten();
            document.Save(flattened);
        }

        using var reopened = new Document(flattened);
        string bytes = Encoding.Latin1.GetString(File.ReadAllBytes(flattened));
        System.Text.RegularExpressions.Match field = System.Text.RegularExpressions.Regex.Match(bytes, @"(\d+) 0 obj\s*<<[^>]*/V\s*\(IDSECRET\)");
        bool referenced = field.Success && System.Text.RegularExpressions.Regex.IsMatch(bytes, $@"(?<!\d){field.Groups[1].Value} 0 R");
        KnownIssue.Reproduces(
            "PDF-REDACT-UNREFERENCED-FIELD",
            reopened.Form.Count == 0 && reopened.Pages[1].Annotations.Count == 0 && field.Success && !referenced,
            $"{reopened.Form.Count} field(s) and {reopened.Pages[1].Annotations.Count} annotation(s) left; the value is{(field.Success ? "" : " not")} in an object, {(referenced ? "" : "not ")}referenced");
    }

    [Fact]
    public void Redaction_LeavesARadioGroupCountingTheButtonItTook()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("radio.pdf");
        PdfEngineFixture.WriteRawPdf(input,
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [4 0 R] >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Annots [5 0 R 6 0 R] >>",
            "<< /FT /Btn /Ff 49152 /T (r) /V /A /Kids [5 0 R 6 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /Parent 4 0 R /Rect [72 600 92 620] /P 3 0 R /AS /A /AP << /N << /A 7 0 R /Off 7 0 R >> >> >>",
            "<< /Type /Annot /Subtype /Widget /Parent 4 0 R /Rect [72 560 92 580] /P 3 0 R /AS /Off /AP << /N << /B 7 0 R /Off 7 0 R >> >> >>",
            "<< /Type /XObject /Subtype /Form /BBox [0 0 20 20] /Length 0 >>\nstream\n\nendstream",
        ]);
        using var document = new Document(input);
        // The form is read before the redaction, as an edit reads it before its operations.
        Assert.Equal(2, document.Form.Fields.Length);
        var redaction = new RedactionAnnotation(document.Pages[1], new Rectangle(62, 590, 102, 630));
        document.Pages[1].Annotations.Add(redaction);
        redaction.Redact();
        var group = (Aspose.Pdf.Forms.RadioButtonField)document.Form["r"];
        Exception? thrown = Record.Exception(() => group.Value = "Off");

        KnownIssue.Reproduces(
            "PDF-REDACT-RADIO-BUTTONS",
            thrown is IndexOutOfRangeException,
            $"{group.Count} buttons and {group.Options.Count} options; setting the value {(thrown is null ? "succeeded" : $"threw {thrown.GetType().Name}")}");
    }

    [Fact]
    public void PageCopy_NamesTheCopiedFieldApartAndKeepsTheOriginal()
    {
        using var document = new Document();
        document.Form.Add(new Aspose.Pdf.Forms.TextBoxField(document.Pages.Add(), new Rectangle(72, 650, 280, 680)) { PartialName = "ssn", Value = "123" });
        document.Pages.Add();
        using var copy = new Document();
        copy.Pages.Add(document.Pages[1]);
        document.Pages.Delete([1]);
        document.Pages.Insert(2, copy.Pages.ToArray());
        string[] fields = [.. document.Form.Fields.Select(static field => $"{field.FullName}@{field.PageIndex}")];

        KnownIssue.Reproduces("PDF-PAGE-COPY-FIELDS", fields.SequenceEqual(["ssn@0", "ssn1@2"]), string.Join(", ", fields));
    }

    /// <summary>
    /// The enumerator of an outline whose one item names itself as its next gives items without
    /// end. The test takes at most a hundred of them, and waits at most a minute for them, so it
    /// ends either way.
    /// </summary>
    [LicensedFact]
    public void Outlines_EnumerateAnItemThatIsItsOwnNextWithoutEnd()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("self-next.pdf");
        PdfEngineFixture.WriteRawPdf(input,
        [
            "<< /Type /Catalog /Pages 2 0 R /Outlines 4 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
            "<< /Type /Outlines /First 5 0 R /Last 5 0 R /Count 1 >>",
            "<< /Title (One) /Parent 4 0 R /Next 5 0 R >>",
        ]);
        const int Cap = 100;
        using var document = new Document(input);
        Task<int> enumerated = Task.Run(() =>
        {
            int given = 0;
            using IEnumerator<OutlineItemCollection> items = ((IEnumerable<OutlineItemCollection>)document.Outlines).GetEnumerator();
            while (given < Cap && items.MoveNext())
            {
                given++;
            }

            return given;
        });
        bool ended = enumerated.Wait(TimeSpan.FromMinutes(1));

        KnownIssue.Reproduces(
            "PDF-OUTLINE-NEXT-CYCLE",
            ended && enumerated.Result == Cap,
            ended ? $"the enumerator of a one-item outline gave {enumerated.Result} item(s), stopped at {Cap}" : "MoveNext did not return within a minute");
    }

    [LicensedFact]
    public void Destinations_ReadAnOmittedCoordinateAsZero()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("destinations.pdf");
        WriteDestinationDocument(input);

        using var document = new Document(input);
        var omitted = (XYZExplicitDestination)document.Outlines.Single(static item => item.Title == "Omitted").Destination;
        var zero = (XYZExplicitDestination)document.Outlines.Single(static item => item.Title == "Zero").Destination;

        KnownIssue.Reproduces(
            "PDF-MOVE-BOOKMARK",
            (omitted.Left, omitted.Top, omitted.Zoom) == (zero.Left, zero.Top, zero.Zoom),
            $"/XYZ null null null reads as {omitted.Left} {omitted.Top} {omitted.Zoom}");
    }

    [LicensedFact]
    public void OutlineDelete_RemovesBookmarksByTitle()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("same-titles.pdf");
        using (var document = new Document())
        {
            Page first = document.Pages.Add();
            Page second = document.Pages.Add();
            document.Outlines.Add(new OutlineItemCollection(document.Outlines)
            {
                Title = "Results",
                Destination = new FitExplicitDestination(first),
            });
            document.Outlines.Add(new OutlineItemCollection(document.Outlines)
            {
                Title = "Results",
                Destination = new FitExplicitDestination(second),
            });
            document.Save(input);
        }

        string output = fixture.File("same-titles.out.pdf");
        using (var document = new Document(input))
        {
            document.Outlines.Skip(1).First().Delete();
            document.Save(output);
        }

        using var reopened = new Document(output);
        int keptPage = ((ExplicitDestination)reopened.Outlines.Single().Destination).PageNumber;
        KnownIssue.Reproduces(
            "PDF-OUTLINE-DELETE-TITLE",
            keptPage == 2,
            $"deleting the second of two bookmarks titled Results kept the one on page {keptPage}");
    }

    /// <summary>
    /// The TIFF device writes nothing for a page the engine gives as null, and when that page ends
    /// the range it writes the range's first page alone. The pages differ in size, so each of
    /// their images has a length of its own.
    /// </summary>
    [LicensedFact]
    public void TiffDevice_OfARangeThatEndsWithAPageTheEngineGivesAsNull_WritesItsFirstPageAlone()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("null-last.pdf");
        PdfEngineFixture.WriteRawPdf(input,
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R 5 0 R 99 0 R] /Count 4 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 400] >>",
        ]);
        using var document = new Document(input);

        long Written(int from, int to)
        {
            using var stream = new MemoryStream();
            new Aspose.Pdf.Devices.TiffDevice(new Aspose.Pdf.Devices.Resolution(96), new Aspose.Pdf.Devices.TiffSettings()).Process(document, from, to, stream);
            return stream.Length;
        }

        long first = Written(1, 1);
        long second = Written(2, 2);
        long readable = Written(1, 3);
        long whole = Written(1, 4);
        long fromSecond = Written(2, 4);
        long nullOnly = Written(4, 4);

        KnownIssue.Reproduces(
            "PDF-TIFF-NULL-PAGE",
            document.Pages[4] is null && readable > first && whole == first && fromSecond == second && nullOnly == 0,
            $"bytes: page 1 {first}, page 2 {second}, pages 1-3 {readable}, pages 1-4 {whole}, pages 2-4 {fromSecond}, page 4 alone {nullOnly}");
    }

    /// <summary>Removing the page label that starts at page index 0 leaves it; the one at index 2 goes.</summary>
    [LicensedFact]
    public void RemoveLabel_LeavesTheLabelAtTheFirstPage()
    {
        using var fixture = new PdfEngineFixture();
        string labelled = fixture.File("labelled.pdf");
        using (var document = new Document())
        {
            for (int page = 0; page < 3; page++)
            {
                document.Pages.Add();
            }

            document.PageLabels.UpdateLabel(0, new PageLabel());
            document.PageLabels.UpdateLabel(2, new PageLabel());
            document.Save(labelled);
        }

        int[] Remaining(int pageIndex)
        {
            string removed = fixture.File($"removed-{pageIndex}.pdf");
            using (var document = new Document(labelled))
            {
                document.PageLabels.RemoveLabel(pageIndex);
                document.Save(removed);
            }

            using var reopened = new Document(removed);
            return [.. reopened.PageLabels.GetPages()];
        }

        int[] first = Remaining(0);
        int[] third = Remaining(2);

        KnownIssue.Reproduces(
            "PDF-LABEL-REMOVE-FIRST",
            first.SequenceEqual([0, 2]) && third.SequenceEqual([0]),
            $"after RemoveLabel(0) the labels start at [{string.Join(", ", first)}], after RemoveLabel(2) at [{string.Join(", ", third)}]");
    }

    [LicensedFact]
    public void PdfaConversion_TypesAnUntypedAttachmentAsPdf()
    {
        using var fixture = new PdfEngineFixture();
        string input = CreateAttachmentOnlyNameTree(fixture, "attachments.pdf");
        string output = fixture.File("archive.pdf");
        using (var document = new Document(input))
        {
            using var log = new MemoryStream();
            document.Convert(log, PdfFormat.PDF_A_3B, ConvertErrorAction.Delete);
            document.Save(output);
        }

        using var archived = new Document(output);
        string? type = archived.EmbeddedFiles.Cast<FileSpecification>().Single().MIMEType;

        KnownIssue.Reproduces(
            "PDF-PDFA-ATTACHMENT-TYPE",
            type == "application/pdf",
            $"converting an untyped CSV attachment to PDF/A-3B typed it '{type}'");
    }

    [LicensedFact]
    public void EmbeddedFilesAdd_DropsTheMediaTypeOfAnotherDocumentsAttachment()
    {
        using var fixture = new PdfEngineFixture();
        _ = fixture.LicenseState;
        string input = fixture.File("typed.pdf");
        using (var created = new Document())
        {
            created.Pages.Add();
            created.EmbeddedFiles.Add("schedule.xml", new FileSpecification(new MemoryStream("<x/>"u8.ToArray()), "schedule.xml", "Schedule")
            {
                MIMEType = "application/xml",
            });
            created.Save(input);
        }

        using var target = new Document();
        target.Pages.Add();
        // The same attachment, added once untouched and once after reading its type.
        using var untouchedSource = new Document(input);
        FileSpecification untouched = untouchedSource.EmbeddedFiles[1];
        target.EmbeddedFiles.Add("untouched.xml", untouched);
        using var readSource = new Document(input);
        FileSpecification read = readSource.EmbeddedFiles[1];
        string? sourceType = read.MIMEType;
        target.EmbeddedFiles.Add("read.xml", read);

        string? untouchedAfter = untouched.MIMEType;
        string? readAfter = read.MIMEType;
        string? untouchedAdded = target.EmbeddedFiles["untouched.xml"].MIMEType;
        string? readAdded = target.EmbeddedFiles["read.xml"].MIMEType;

        KnownIssue.Reproduces(
            "PDF-ATTACHMENT-COPY-TYPE",
            sourceType == "application/xml" && readAfter == sourceType && string.IsNullOrEmpty(untouchedAfter)
                && string.IsNullOrEmpty(untouchedAdded) && string.IsNullOrEmpty(readAdded),
            $"an attachment typed '{sourceType}' is typed '{untouchedAdded}' and '{readAdded}' once added to another document; "
            + $"afterwards the source's specification reads '{untouchedAfter}' when its type was not read before the add, and '{readAfter}' when it was");
    }

    [LicensedFact]
    public void DocxSave_AsksForEmbeddedFontsItDoesNotEmbed()
    {
        using var fixture = new PdfEngineFixture();
        _ = fixture.LicenseState;
        string docx = fixture.File("record.docx");
        using (var document = new Document())
        {
            document.Pages.Add().Paragraphs.Add(new Aspose.Pdf.Text.TextFragment("Employee record"));
            document.Save(docx, SaveFormat.DocX);
        }

        using var package = System.IO.Compression.ZipFile.OpenRead(docx);
        using var reader = new StreamReader(package.GetEntry("word/settings.xml")!.Open());
        string settings = reader.ReadToEnd();
        bool trueType = settings.Contains("<w:embedTrueTypeFonts", StringComparison.Ordinal);
        bool system = settings.Contains("<w:embedSystemFonts", StringComparison.Ordinal);
        int fonts = package.Entries.Count(static entry => entry.FullName.StartsWith("word/fonts/", StringComparison.Ordinal));

        KnownIssue.Reproduces(
            "PDF-DOCX-EMBED-FONTS",
            trueType && system && fonts == 0,
            $"the saved docx asks to embed TrueType fonts: {trueType}, system fonts: {system}, and embeds {fonts} font part(s)");
    }

    [LicensedFact]
    public void CompressObjects_InAnEncryptedDocument_WritesAFileNoReaderOpens()
    {
        using var fixture = new PdfEngineFixture();
        string encrypted = fixture.File("encrypted.pdf");
        using (var document = new Document(fixture.CreateDocument("plain.pdf", pages: 1)))
        {
            document.Encrypt("user", "owner", Aspose.Pdf.Facades.DocumentPrivilege.AllowAll, CryptoAlgorithm.AESx256, usePdf20: false);
            document.Save(encrypted);
        }

        string optimized = fixture.File("optimized.pdf");
        using (var document = new Document(encrypted, "user"))
        {
            document.OptimizeResources(new Aspose.Pdf.Optimization.OptimizationOptions { CompressObjects = true });
            document.Save(optimized);
        }

        bool reencrypted;
        string text;
        try
        {
            using var reopened = new Document(optimized, "user");
            reencrypted = reopened.IsEncrypted;
            var absorber = new Aspose.Pdf.Text.TextAbsorber();
            reopened.Pages.Accept(absorber);
            text = absorber.Text;
        }
        catch (Exception exception) when (exception.GetType().Assembly.GetName().Name == "Aspose.PDF")
        {
            (reencrypted, text) = (false, string.Empty);
        }

        KnownIssue.Reproduces(
            "PDF-ENCRYPTED-OBJECT-STREAMS",
            !reencrypted && !text.Contains("Portable PDF page 1", StringComparison.Ordinal),
            $"the optimized file reads back {(reencrypted ? "encrypted" : "unencrypted")} with the text '{text.Trim()}'");
    }

    [LicensedFact]
    public void NamedDestinations_ThrowForANameTreeWithoutDests()
    {
        using var fixture = new PdfEngineFixture();
        string input = CreateAttachmentOnlyNameTree(fixture, "attachments.pdf");

        using var document = new Document(input);
        Exception? names = Record.Exception(() => document.NamedDestinations.Names);
        Exception? count = Record.Exception(() => document.NamedDestinations.Count);
        Exception? lookup = Record.Exception(() => document.NamedDestinations["appendix"]);

        KnownIssue.Reproduces(
            "PDF-NAMES-WITHOUT-DESTS",
            names is NullReferenceException && count is NullReferenceException && lookup is NullReferenceException,
            $"for a name tree with only EmbeddedFiles, Names threw {names?.GetType().Name ?? "nothing"}, Count threw {count?.GetType().Name ?? "nothing"} and the name lookup threw {lookup?.GetType().Name ?? "nothing"}");
    }

    [Fact]
    public void NamedDestinations_ReadOnlyTheDestsDictionaryBesideANameTree()
    {
        using var fixture = new PdfEngineFixture();
        string both = fixture.File("both.pdf"), tree = fixture.File("tree.pdf");
        static string[] Objects(string dests) =>
        [
            "<< /Type /Catalog /Pages 2 0 R /Names << /Dests << /Names [(intree) [3 0 R /Fit]] >> >>" + dests + " >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
        ];
        PdfEngineFixture.WriteRawPdf(both, Objects(" /Dests << /indict [4 0 R /Fit] >>"));
        PdfEngineFixture.WriteRawPdf(tree, Objects(string.Empty));
        using var document = new Document(both);
        using var alone = new Document(tree);

        KnownIssue.Reproduces(
            "PDF-NAMES-BESIDE-DESTS",
            document.NamedDestinations["indict"] is ExplicitDestination && document.NamedDestinations["intree"] is null
                && alone.NamedDestinations["intree"] is ExplicitDestination { PageNumber: 1 },
            $"beside the Dests dictionary the names read [{string.Join(", ", document.NamedDestinations.Names)}], the name tree alone [{string.Join(", ", alone.NamedDestinations.Names)}]");
    }

    [LicensedFact]
    public void TaggedContent_RewritesTheDocumentWhenRead()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.CreateDocument("plain.pdf", pages: 1);
        string archive = fixture.File("archive.pdf");
        using (var document = new Document(input))
        {
            using var log = new MemoryStream();
            document.Convert(log, PdfFormat.PDF_A_2B, ConvertErrorAction.Delete);
            document.Save(archive);
        }

        using var reopened = new Document(archive);
        bool declaredBefore = reopened.IsPdfaCompliant;
        _ = reopened.TaggedContent.RootElement.ChildElements.Count;

        KnownIssue.Reproduces(
            "PDF-TAGGED-CONTENT-WRITES",
            declaredBefore && !reopened.IsPdfaCompliant && reopened.Info.Title == "Tagged PDF",
            $"reading TaggedContent changed IsPdfaCompliant from {declaredBefore} to {reopened.IsPdfaCompliant} and the title to '{reopened.Info.Title}'");
    }

    [LicensedFact]
    public void HtmlAndMarkdownImports_SetAPlaceholderTitleAuthorAndSubject()
    {
        using var fixture = new PdfEngineFixture();
        string html = fixture.File("titled.html");
        File.WriteAllText(html, """
            <html><head><title>Real title</title><meta name="author" content="Jane"></head>
            <body><p>Body</p></body></html>
            """);
        string markdown = fixture.File("notes.md");
        File.WriteAllText(markdown, "# Notes\n\nBody\n");

        using var fromHtml = new Document(html, new HtmlLoadOptions(fixture.Temp.Path + Path.DirectorySeparatorChar));
        using var fromMarkdown = new Document(markdown, new MdLoadOptions());
        string[] values =
        [
            fromHtml.Info.Title, fromHtml.Info.Author, fromHtml.Info.Subject,
            fromMarkdown.Info.Title, fromMarkdown.Info.Author, fromMarkdown.Info.Subject,
        ];

        KnownIssue.Reproduces(
            "PDF-IMPORT-INFO-PLACEHOLDER",
            values.All(static value => value == "Aspose"),
            $"the imports set title, author and subject to [{string.Join(", ", values)}]");
    }

    [LicensedFact]
    public void HtmlAndMarkdownImports_WriteTheLocalAddressOfARelativeLinkIntoIt()
    {
        using var fixture = new PdfEngineFixture();
        string folder = fixture.Temp.Path + Path.DirectorySeparatorChar;
        string html = fixture.File("links.html");
        File.WriteAllText(html, """<html><body><h1 id="part">One</h1><p><a href="#part">Part</a> <a href="annex.html">Annex</a></p></body></html>""");
        string markdown = fixture.File("links.md");
        File.WriteAllText(markdown, "# One\n\n[Annex](annex.md)\n");

        using var fromHtml = new Document(html, new HtmlLoadOptions(folder));
        using var fromMarkdown = new Document(markdown, new MdLoadOptions());
        LinkAnnotation[] links = [.. fromHtml.Pages[1].Annotations.OfType<LinkAnnotation>()];
        string?[] addresses = [.. links.Select(static link => link.Contents), .. fromMarkdown.Pages[1].Annotations.OfType<LinkAnnotation>().Select(static link => link.Contents)];

        KnownIssue.Reproduces(
            "PDF-IMPORT-LINK-ADDRESSES",
            links.Length == 2 && links[0].Action is null && links[0].Destination is null
                && links[1].Action is GoToURIAction { URI: var annex } && annex.StartsWith(new Uri(folder).AbsoluteUri, StringComparison.OrdinalIgnoreCase)
                && addresses.Length == 3 && addresses.All(static address => address?.StartsWith("file:///", StringComparison.Ordinal) == true),
            $"the imports gave their links the texts [{string.Join(", ", addresses)}] and the actions [{string.Join(", ", links.Select(static link => link.Action?.GetType().Name ?? "none"))}]");
    }

    [LicensedFact]
    public void HtmlImport_NamesFormControlsOtherThanTextInputsItself()
    {
        using var fixture = new PdfEngineFixture();
        string html = fixture.File("form.html");
        File.WriteAllText(html, """
            <html><body><form>
            <input type="text" name="company"/>
            <input type="radio" name="kind" value="maker"/> Maker
            <input type="radio" name="kind" value="seller"/> Seller
            <input type="checkbox" name="iso9001" value="yes"/> ISO 9001
            <select name="region"><option value="east">East</option></select>
            </form></body></html>
            """);

        using var document = new Document(html, new HtmlLoadOptions(fixture.Temp.Path + Path.DirectorySeparatorChar));
        string[] names = [.. document.Form.Fields.Select(static field => field.FullName).Distinct()];
        string[] radioValues = [.. document.Form.Fields.OfType<Aspose.Pdf.Forms.RadioButtonOptionField>()
            .Select(static button => button.OptionName)];

        KnownIssue.Reproduces(
            "PDF-HTML-FORM-NAMES",
            names.Contains("company") && !names.Intersect(["kind", "iso9001", "region"]).Any()
                && !radioValues.Intersect(["maker", "seller"]).Any(),
            $"the import named the fields [{string.Join(", ", names)}] and gave the radio buttons the values [{string.Join(", ", radioValues)}]");
    }

    [LicensedFact]
    public void HtmlImport_DropsSomeInputTypesWithoutAField()
    {
        using var fixture = new PdfEngineFixture();
        string html = fixture.File("contact.html");
        string[] types = ["email", "tel", "url", "time", "datetime-local", "month", "week", "color", "range", "file", "image", "hidden"];
        File.WriteAllText(html, "<html><body><form><p><input type=\"text\" name=\"company\"/></p>"
            + string.Concat(types.Select(static type => $"<p><input type=\"{type}\" name=\"{type}\" value=\"x\"/></p>"))
            + "</form></body></html>");

        using var document = new Document(html, new HtmlLoadOptions(fixture.Temp.Path + Path.DirectorySeparatorChar));
        string[] names = [.. document.Form.Fields.Select(static field => field.FullName)];

        KnownIssue.Reproduces(
            "PDF-HTML-FORM-INPUTS",
            names.SequenceEqual(["company"]),
            $"the import of a text input and inputs of type {string.Join(", ", types)} made the fields [{string.Join(", ", names)}]");
    }

    [LicensedFact]
    public void AttachmentName_OpensTheFileItNames()
    {
        using var fixture = new PdfEngineFixture();
        string attachment = fixture.File("vendor-bank.csv");
        File.WriteAllText(attachment, "bank,account\n");

        using var stream = new FileStream(attachment, FileMode.Open, FileAccess.Read, FileShare.Read);
        var specification = new FileSpecification(stream, "vendor-bank.csv", string.Empty);
        // An absolute name stands for a relative one resolved against the working directory.
        Exception? error = Record.Exception(() => specification.Name = attachment);

        KnownIssue.Reproduces(
            "PDF-ATTACHMENT-NAME-OPENS-FILE",
            error is IOException,
            $"setting Name to a file opened for reading threw {error?.GetType().Name ?? "nothing"}");
    }

    [LicensedFact]
    public void MarkdownExport_WritesTheValueOfAFlattenedHtmlFormFieldTwice()
    {
        using var fixture = new PdfEngineFixture();
        const string Value = "ZEBRA42";
        string html = fixture.File("form.html");
        File.WriteAllText(html, """<html><body><p>Name: <input type="text" name="name" value=""></p></body></html>""");
        string filled = fixture.File("filled.pdf");
        string flat = fixture.File("flat.pdf");
        using (var document = new Document(html, new HtmlLoadOptions(fixture.Temp.Path + Path.DirectorySeparatorChar)))
        {
            document.Form.Fields.Single().Value = Value;
            document.Save(filled);
        }

        using (var document = new Document(filled))
        {
            document.Form.Flatten();
            document.Save(flat);
        }

        using var reopened = new Document(flat);
        using var markdown = new MemoryStream();
        reopened.Save(markdown, SaveFormat.Markdown);
        var absorber = new Aspose.Pdf.Text.TextAbsorber();
        reopened.Pages.Accept(absorber);
        int written = Encoding.UTF8.GetString(markdown.ToArray()).Split(Value).Length - 1;
        int read = absorber.Text.Split(Value).Length - 1;

        KnownIssue.Reproduces(
            "PDF-MD-FIELD-REPEATS",
            written == 2 && read == 1,
            $"the Markdown export wrote the flattened value {written} time(s) and TextAbsorber read it {read} time(s)");
    }

    [LicensedFact]
    public void HtmlImport_DrawsNoBoxForACheckBox()
    {
        using var fixture = new PdfEngineFixture();
        string html = fixture.File("checkbox.html");
        File.WriteAllText(html, """<html><body><form><input type="checkbox" name="iso9001"/> ISO 9001</form></body></html>""");

        using var document = new Document(html, new HtmlLoadOptions(fixture.Temp.Path + Path.DirectorySeparatorChar));
        var box = document.Form.Fields.OfType<Aspose.Pdf.Forms.CheckboxField>().Single();
        string[] drawn = [.. box.Appearance["N.Off"].Contents.Select(static drawing => drawing.GetType().Name)];

        KnownIssue.Reproduces(
            "PDF-HTML-CHECKBOX-BOX",
            box.Border is null && box.Characteristics.Border.IsEmpty && !drawn.Contains("ClosePathStroke") && !drawn.Contains("Stroke"),
            $"the check box has border {box.Border?.Width.ToString() ?? "none"}, border colour {box.Characteristics.Border} and its unchecked appearance draws [{string.Join(" ", drawn)}]");
    }

    [LicensedFact]
    public void PdfaConversion_KeepsTheRadioGroupAppearanceOfAnHtmlImport()
    {
        using var fixture = new PdfEngineFixture();
        string html = fixture.File("radio.html");
        File.WriteAllText(html, """
            <html><body><form>
            <input type="radio" name="kind" value="maker"/> Maker <input type="radio" name="kind" value="seller"/> Seller
            </form></body></html>
            """);
        string archive = fixture.File("radio.pdfa.pdf");
        bool converted;
        using (var document = new Document(html, new HtmlLoadOptions(fixture.Temp.Path + Path.DirectorySeparatorChar)))
        {
            using var log = new MemoryStream();
            converted = document.Convert(log, PdfFormat.PDF_A_2B, ConvertErrorAction.Delete);
            document.Save(archive);
        }

        using var reopened = new Document(archive);
        using var validation = new MemoryStream();
        bool valid = reopened.Validate(validation, PdfFormat.PDF_A_2B);
        string problems = Encoding.UTF8.GetString(validation.ToArray());

        KnownIssue.Reproduces(
            "PDF-PDFA-RADIO-APPEARANCE",
            converted && !valid && problems.Contains("Clause=\"6.3.3\"", StringComparison.Ordinal),
            $"the conversion returned {converted} and validation of the saved file returned {valid}");
    }

    [LicensedFact]
    public void TextSearch_ReadsAGapBetweenRunsAsASpace()
    {
        using var fixture = new PdfEngineFixture();
        string input = WriteSpacedRuns(fixture, "autospace.pdf", "2026", "年", "10", "月");

        using var document = new Document(input);
        var absorber = new Aspose.Pdf.Text.TextAbsorber();
        document.Pages[1].Accept(absorber);
        var search = new Aspose.Pdf.Text.TextFragmentAbsorber("2026年10月");
        document.Pages[1].Accept(search);

        KnownIssue.Reproduces(
            "PDF-TEXT-GAP-SPACE",
            absorber.Text.Contains("2026 年", StringComparison.Ordinal) && search.TextFragments.Count == 0,
            $"runs 3 points apart extract as '{absorber.Text.Trim()}', and a search for them without spaces found {search.TextFragments.Count}");
    }

    [LicensedFact]
    public void Redaction_MovesTheRunsThatFollowTheRemovedText()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.CreateRawDocument("runs.pdf", pages: 1, textContent: ConsecutiveRuns);

        using var document = new Document(input);
        Page page = document.Pages[1];
        double before = RunStart(page, "signed");
        var secret = new Aspose.Pdf.Text.TextFragmentAbsorber("Jane Roe");
        page.Accept(secret);
        Rectangle removed = secret.TextFragments[1].Rectangle;
        var redaction = new RedactionAnnotation(page, removed);
        page.Annotations.Add(redaction);
        redaction.Redact();
        double after = RunStart(page, "signed");

        KnownIssue.Reproduces(
            "PDF-REDACT-TEXT-SHIFT",
            Math.Abs(before - after - removed.Width) < 1,
            $"the run after the {removed.Width:F1} points removed moved from x {before:F1} to x {after:F1}");

        static double RunStart(Page page, string text)
        {
            var absorber = new Aspose.Pdf.Text.TextFragmentAbsorber(text);
            page.Accept(absorber);
            return absorber.TextFragments[1].Rectangle.LLX;
        }
    }

    [LicensedFact]
    public void EncryptedSave_GarblesDocumentInformationBeyondLatin1()
    {
        using var fixture = new PdfEngineFixture();
        string output = fixture.File("encrypted.pdf");
        using (var document = new Document())
        {
            document.Pages.Add();
            document.Info.Subject = "采购申请";
            document.Encrypt(string.Empty, "owner", Permissions.PrintDocument, CryptoAlgorithm.AESx256);
            document.Save(output);
        }

        using var reopened = new Document(output, "owner");

        KnownIssue.Reproduces(
            "PDF-ENCRYPTED-INFO-TEXT",
            reopened.Info.Subject != "采购申请",
            $"the subject '采购申请' reads '{reopened.Info.Subject}'");
    }

    [LicensedFact]
    public void Save_GarblesADocumentInformationNameBeyondLatin1()
    {
        using var fixture = new PdfEngineFixture();
        string output = fixture.File("names.pdf");
        using (var document = new Document())
        {
            document.Pages.Add();
            document.Info["项目编号"] = "A-1";
            document.Info["Café"] = "B-2";
            document.Save(output);
        }

        using var reopened = new Document(output);
        string[] keys = [.. reopened.Info.Keys];

        KnownIssue.Reproduces(
            "PDF-INFO-KEY-BEYOND-LATIN1",
            !keys.Contains("项目编号") && keys.Contains("Café"),
            $"the names read back as {string.Join(", ", keys.Select(static key => $"'{key}'"))}");
    }

    [LicensedFact]
    public void Signing_EmbedsTheWholeFontOfTheSignatureAppearance()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.CreateDocument("unsigned.pdf", pages: 1);
        string certificate = fixture.CreateCertificate("pw");
        string output = fixture.File("signed.pdf");
        using (var document = new Document(input))
        using (var facade = new Aspose.Pdf.Facades.PdfFileSignature(document))
        {
            facade.Sign(1, false, new System.Drawing.Rectangle(0, 0, 0, 0),
                new Aspose.Pdf.Forms.PKCS7(certificate, "pw") { Reason = "Approved", Location = "Shanghai" });
            facade.Save(output);
        }

        long growth = new FileInfo(output).Length - new FileInfo(input).Length;
        using var signed = new Document(output);
        string[] whole = [.. signed.FontUtilities.GetAllFonts().Where(static font => font.IsEmbedded && !font.IsSubset).Select(static font => font.FontName)];

        KnownIssue.Reproduces(
            "PDF-SIGN-FULL-FONT",
            whole.Length > 0 && growth > 200_000,
            $"an invisible signature added {growth} bytes and embedded the whole font(s) {string.Join(", ", whole)}");
    }

    [LicensedFact]
    public void Signing_LeavesOutAChineseSignerNameWhenNoOtherTextIsChinese()
    {
        using var fixture = new PdfEngineFixture();
        _ = fixture.LicenseState;
        string input = fixture.CreateDocument("unsigned.pdf", pages: 1);
        using var key = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=张伟", key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using (var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(2)))
        {
            File.WriteAllBytes(fixture.File("signer.pfx"), created.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx, "pw"));
        }

        (string latinLine, string latinFont) = SignerLine("Café");
        (string chineseLine, string chineseFont) = SignerLine("采购申请");

        KnownIssue.Reproduces(
            "PDF-SIGN-CJK-SIGNER-FONT",
            latinLine == "Digitally signed by 'CN='" && chineseLine == "Digitally signed by 'CN=张伟'",
            $"with the reason 'Café' the signer line reads \"{latinLine}\" in {latinFont}; with '采购申请' it reads \"{chineseLine}\" in {chineseFont}");

        (string Line, string Font) SignerLine(string reason)
        {
            string output = fixture.File($"signed-{reason.Length}.pdf");
            using (var document = new Document(input))
            using (var facade = new Aspose.Pdf.Facades.PdfFileSignature(document))
            {
                facade.Sign(1, true, new System.Drawing.Rectangle(100, 500, 300, 80),
                    new Aspose.Pdf.Forms.PKCS7(fixture.File("signer.pfx"), "pw") { Reason = reason });
                facade.Save(output);
            }

            using var signed = new Document(output);
            signed.Form.Flatten();
            var absorber = new Aspose.Pdf.Text.TextFragmentAbsorber();
            signed.Pages[1].Accept(absorber);
            Aspose.Pdf.Text.TextFragment line = absorber.TextFragments.First(static fragment => fragment.Text.StartsWith("Digitally signed by", StringComparison.Ordinal));
            return (line.Text, line.TextState.Font.FontName);
        }
    }

    [LicensedFact]
    public void Rendering_LeavesOutThinGlyphStrokesBelow300Dpi()
    {
        using var fixture = new PdfEngineFixture();
        string path = fixture.File("underscores.pdf");
        using (var document = new Document())
        {
            // The same line at six sub-pixel offsets.
            for (int index = 0; index < 6; index++)
            {
                var stamp = new TextStamp("签字 ________") { XIndent = 24, YIndent = 20 + index * 0.17 };
                stamp.TextState.Font = Aspose.Pdf.Text.FontRepository.FindFont("SimSun");
                document.Pages.Add().AddStamp(stamp);
            }
            document.Save(path);
        }

        using var reopened = new Document(path);
        int missing150 = MissingUnderscores(reopened, 150);
        int missing300 = MissingUnderscores(reopened, 300);

        KnownIssue.Reproduces(
            "PDF-RENDER-THIN-GLYPH",
            missing150 > 0 && missing300 == 0,
            $"the underscores are missing on {missing150} of 6 pages at 150 DPI and {missing300} at 300 DPI");

        static int MissingUnderscores(Document document, int dpi)
        {
            int missing = 0;
            foreach (Page page in document.Pages)
            {
                var absorber = new Aspose.Pdf.Text.TextFragmentAbsorber("________");
                page.Accept(absorber);
                Rectangle box = absorber.TextFragments[1].Rectangle;
                using var png = new MemoryStream();
                new Aspose.Pdf.Devices.PngDevice(new Aspose.Pdf.Devices.Resolution(dpi)).Process(page, png);
                png.Position = 0;
                using SkiaSharp.SKBitmap bitmap = SkiaSharp.SKBitmap.Decode(png);
                missing += DarkestUnderscorePixel(bitmap, page, box, dpi / 72d) < 250 ? 0 : 1;
            }

            return missing;
        }
    }

    [LicensedFact]
    public void Sign_SwapsTheRectangleOfAPageRotatedByAQuarterTurn()
    {
        using var fixture = new PdfEngineFixture();
        string certificate = fixture.CreateCertificate("pw");
        var placed = new Dictionary<int, Rectangle>();
        foreach ((int degrees, Rotation rotation) in new[] { (0, Rotation.None), (90, Rotation.on90), (180, Rotation.on180) })
        {
            string input = fixture.File($"page-{degrees}.pdf");
            using (var document = new Document())
            {
                Page page = document.Pages.Add();
                page.SetPageSize(400, 600);
                page.Rotate = rotation;
                document.Save(input);
            }

            string output = fixture.File($"signed-{degrees}.pdf");
            using (var document = new Document(input))
            using (var facade = new Aspose.Pdf.Facades.PdfFileSignature(document))
            {
                facade.Sign(1, true, new System.Drawing.Rectangle(10, 20, 100, 30), new Aspose.Pdf.Forms.PKCS7(certificate, "pw"));
                facade.Save(output);
            }

            using var signed = new Document(output);
            placed[degrees] = signed.Form.Fields[0].Rect;
        }

        static string Describe(Rectangle rect) => $"{rect.LLX},{rect.LLY},{rect.Width},{rect.Height}";
        KnownIssue.Reproduces(
            "PDF-SIGN-RECT-ROTATED",
            Describe(placed[0]) == "10,20,100,30" && Describe(placed[180]) == "10,20,100,30" && Describe(placed[90]) == "20,10,30,100",
            $"the rectangle 10,20,100,30 lands at {Describe(placed[0])} unrotated, {Describe(placed[90])} at 90 degrees and {Describe(placed[180])} at 180 degrees");
    }

    [LicensedFact]
    public void TextRectangles_OnARotatedCroppedPage_StartFromAnOriginThatMovesWithTheRotation()
    {
        using var fixture = new PdfEngineFixture();
        var found = new Dictionary<int, string>();
        foreach ((int degrees, Rotation rotation) in new[] { (0, Rotation.None), (90, Rotation.on90), (180, Rotation.on180), (270, Rotation.on270) })
        {
            string path = TextPage(fixture, $"page-{degrees}.pdf");
            using (var turned = new Document(path))
            {
                turned.Pages[1].CropBox = new Rectangle(20, 30, 400, 600);
                turned.Pages[1].Rotate = rotation;
                turned.Save(path);
            }

            using var document = new Document(path);
            Page page = document.Pages[1];
            var absorber = new Aspose.Pdf.Text.TextFragmentAbsorber("SECRET");
            page.Accept(absorber);
            Rectangle rect = absorber.TextFragments[1].Rectangle;
            found[degrees] = $"{Math.Round(rect.LLX)},{Math.Round(rect.URY)}";
        }

        // The crop shows 380 x 570 points of the page, 570 x 380 turned a quarter. Measured from
        // the lower-left corner of what is seen, the text's top-left corner lies at 470,320 at
        // 90 degrees, 239,100 at 180 and 78,141 at 270; upright the engine measures from the
        // page's own origin, at 80,522.
        string reported = string.Join(" ", found.Select(static pair => $"{pair.Key}:{pair.Value}"));
        KnownIssue.Reproduces(
            "PDF-TEXT-RECT-ROTATED-CROP",
            reported == "0:80,522 90:500,320 180:239,100 270:78,161",
            $"the corner is reported at {reported}");
    }

    [LicensedFact]
    public void Redact_OnARotatedPageLeavesTheTextUnderItsCover()
    {
        using var fixture = new PdfEngineFixture();
        string input = TextPage(fixture, "page.pdf");
        Rectangle drawn;
        using (var document = new Document(input))
        {
            var absorber = new Aspose.Pdf.Text.TextFragmentAbsorber("SECRET");
            document.Pages[1].Accept(absorber);
            drawn = absorber.TextFragments[1].Rectangle;
        }

        bool Removed(Rotation rotation)
        {
            using var document = new Document(input);
            Page page = document.Pages[1];
            page.Rotate = rotation;
            var cover = new RedactionAnnotation(page, new Rectangle(drawn.LLX - 1, drawn.LLY - 1, drawn.URX + 1, drawn.URY + 1));
            page.Annotations.Add(cover);
            cover.Redact();
            var absorber = new Aspose.Pdf.Text.TextFragmentAbsorber("SECRET");
            page.Accept(absorber);
            return absorber.TextFragments.Count == 0;
        }

        bool upright = Removed(Rotation.None);
        bool turned = Removed(Rotation.on90);
        KnownIssue.Reproduces(
            "PDF-REDACT-ROTATED",
            upright && !turned,
            $"a cover over the text removes it {(upright ? "upright" : "not even upright")} and {(turned ? "also" : "not")} on a page rotated by 90 degrees");
    }

    [LicensedFact]
    public void TextSearch_OnAStampedPageWrapsItsContentInASavedGraphicsState()
    {
        using var fixture = new PdfEngineFixture();
        string path = TextPage(fixture, "stamped.pdf");
        using (var document = new Document(path))
        {
            document.Pages[1].AddStamp(new Aspose.Pdf.TextStamp("Internal") { Background = false });
            document.Save(path);
        }

        using var reopened = new Document(path);
        Page page = reopened.Pages[1];
        string[] before = [.. page.Contents.Select(static op => op.ToString() ?? string.Empty)];
        page.Accept(new Aspose.Pdf.Text.TextFragmentAbsorber("absent"));
        string[] after = [.. page.Contents.Select(static op => op.ToString() ?? string.Empty)];
        KnownIssue.Reproduces(
            "PDF-TEXT-SEARCH-WRAPS-CONTENT",
            after.Length == before.Length + 2 && after[0] == "q" && after[^1] == "Q" && after[1..^1].SequenceEqual(before),
            $"a search left {after.Length} operators where there were {before.Length}");
    }

    /// <summary>A 595 x 842 pt page with SECRET drawn upright at 80,500 pt in 20 pt type.</summary>
    private static string TextPage(PdfEngineFixture fixture, string fileName)
    {
        string path = fixture.File(fileName);
        using var document = new Document();
        Page page = document.Pages.Add();
        page.SetPageSize(595, 842);
        var fragment = new Aspose.Pdf.Text.TextFragment("SECRET") { Position = new Aspose.Pdf.Text.Position(80, 500) };
        fragment.TextState.FontSize = 20;
        page.Paragraphs.Add(fragment);
        document.Save(path);
        return path;
    }

    [LicensedFact]
    public async Task ConcurrentSaves_LeaveTheModificationDateOut()
    {
        using var fixture = new PdfEngineFixture();
        string[] inputs = [.. Enumerable.Range(0, 16).Select(index =>
        {
            string path = fixture.File($"input-{index}.pdf");
            using var document = new Document();
            document.Pages.Add();
            document.Info.Title = "Quarterly";
            document.Save(path);
            return path;
        })];

        static bool Stamped(string path)
        {
            using var document = new Document(path);
            return document.Info.TryGetValue("ModDate", out string? value) && !string.IsNullOrWhiteSpace(value);
        }

        // Saved one at a time, as the PdfSaveStampTests collection does, every output has the date;
        // other tests of this process may save at the same time, so this test checks only the
        // concurrent saves. Each save has a thread of its own, because a busy thread pool can run
        // them one by one, and they start together; a round in which none collides is run again.
        const int Rounds = 20;
        var together = new List<bool>();
        for (int round = 0; round < Rounds && !together.Contains(false); round++)
        {
            using var start = new Barrier(inputs.Length);
            Task<bool>[] saves = [.. inputs.Select(input => Task.Factory.StartNew(
                () =>
                {
                    string output = input.Replace("input-", "together-", StringComparison.Ordinal);
                    using (var document = new Document(input))
                    {
                        document.Info.Clear();
                        // Bounded so that one failed load fails the test instead of hanging the others.
                        start.SignalAndWait(TimeSpan.FromSeconds(60));
                        document.Save(output);
                    }

                    return Stamped(output);
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default))];
            together.AddRange(await Task.WhenAll(saves));
        }

        KnownIssue.Reproduces(
            "PDF-CONCURRENT-SAVE-MODDATE",
            together.Contains(false),
            $"saved at the same time, {together.Count(static stamped => !stamped)} of {together.Count} outputs have no ModDate");
    }

    private const string FormRecursionVariable = "ASPOSE_CLI_TEST_FORM_RECURSION_PDF";

    /// <summary>
    /// The overflow ends the process that reads the text, so this test reads it in a new test
    /// process, which runs this test again with the input in <see cref="FormRecursionVariable"/>.
    /// </summary>
    [LicensedFact]
    public void TextOfAFormXObjectThatDrawsItself_OverflowsTheStack()
    {
        if (Environment.GetEnvironmentVariable(FormRecursionVariable) is { } recursive)
        {
            _ = TestLicense.Apply(PdfActivation.ApplyLicense);
            using var opened = new Document(recursive);
            opened.Pages[1].Accept(new Aspose.Pdf.Text.TextAbsorber());
            return;
        }

        using var temp = new TempDirectory();
        string input = temp.File("recursive-form.pdf");
        PdfEngineFixture.WriteRawPdf(input,
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << /XObject << /X0 5 0 R >> >> /Contents 4 0 R >>",
            "<< /Length 10 >>\nstream\nq /X0 Do Q\nendstream",
            "<< /Type /XObject /Subtype /Form /BBox [0 0 200 200] /Resources << /XObject << /X0 5 0 R >> >> /Length 22 >>\nstream\n0 0 m 10 10 l S /X0 Do\nendstream",
        ]);

        (int exitCode, string output) = TestProcess.RunAlone(
            typeof(PdfKnownIssueTests), nameof(TextOfAFormXObjectThatDrawsItself_OverflowsTheStack), FormRecursionVariable, input);

        const int StackOverflow = unchecked((int)0xC00000FD);
        KnownIssue.Reproduces(
            "PDF-FORM-RECURSION-CRASH",
            exitCode == StackOverflow,
            $"reading the text ended its process with exit code 0x{exitCode:X8}: {output[..Math.Min(output.Length, 2000)]}");
    }

    /// <summary>One page and two bookmarks: one omits every coordinate, one names 0.</summary>
    private static void WriteDestinationDocument(string path)
    {
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R /Outlines 5 0 R >>",
            "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R >>",
            "<< /Length 0 >>\nstream\n\nendstream",
            "<< /Type /Outlines /First 6 0 R /Last 7 0 R /Count 2 >>",
            "<< /Title (Omitted) /Parent 5 0 R /Next 7 0 R /Dest [3 0 R /XYZ null null null] >>",
            "<< /Title (Zero) /Parent 5 0 R /Prev 6 0 R /Dest [3 0 R /XYZ 0 0 0] >>",
        ];
        PdfEngineFixture.WriteRawPdf(path, objects);
    }

    [LicensedFact]
    public void EmbeddedFilesKeys_ThrowsOnADocumentWithoutAttachments()
    {
        using var fixture = new PdfEngineFixture();
        using var document = new Document(fixture.CreateDocument("plain.pdf", pages: 1));

        Exception? keys = Record.Exception(() => document.EmbeddedFiles.Keys);

        KnownIssue.Reproduces(
            "PDF-ATTACHMENT-KEYS-EMPTY",
            keys is not null && document.EmbeddedFiles.Count == 0,
            $"EmbeddedFiles.Keys threw {keys?.GetType().Name ?? "nothing"} with Count {document.EmbeddedFiles.Count}");
    }

    [LicensedFact]
    public void AttachmentDescription_SetOnAReadAttachment_IsNotSaved()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("attached.pdf");
        string output = fixture.File("described.pdf");
        using (var document = new Document())
        {
            document.Pages.Add();
            document.EmbeddedFiles.Add(new FileSpecification(new MemoryStream("a"u8.ToArray()), "a.txt", "before"));
            document.Save(input);
        }

        using (var document = new Document(input))
        {
            document.EmbeddedFiles[1].Description = "after";
            document.EmbeddedFiles[1].MIMEType = "text/plain";
            document.Save(output);
        }

        using var saved = new Document(output);
        KnownIssue.Reproduces(
            "PDF-ATTACHMENT-DESCRIPTION-NOT-SAVED",
            saved.EmbeddedFiles[1].Description == "before" && saved.EmbeddedFiles[1].MIMEType == "text/plain",
            $"the saved description is '{saved.EmbeddedFiles[1].Description}', the media type '{saved.EmbeddedFiles[1].MIMEType}'");
    }

    [LicensedFact]
    public void PageCopy_WithinItsDocument_DoublesTheWidgetsOfTheCopy()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("form.pdf");
        using (var document = new Document())
        {
            Page page = document.Pages.Add();
            document.Form.Add(new Aspose.Pdf.Forms.TextBoxField(page, new Rectangle(50, 700, 250, 720)) { PartialName = "name" }, 1);
            document.Form.Add(new Aspose.Pdf.Forms.TextBoxField(page, new Rectangle(50, 650, 250, 670)) { PartialName = "date" }, 1);
            document.Save(input);
        }

        string output = fixture.File("copied.pdf");
        using (var document = new Document(input))
        {
            document.Pages.Insert(1, document.Pages[1]);
            document.Save(output);
        }

        using var copied = new Document(output);
        KnownIssue.Reproduces(
            "PDF-PAGE-COPY-OWN-WIDGETS",
            copied.Form.Count == 2 && copied.Pages[1].Annotations.Count == 2 * copied.Pages[2].Annotations.Count,
            $"after the copy the form has {copied.Form.Count} fields, the copy {copied.Pages[1].Annotations.Count} widgets and the original {copied.Pages[2].Annotations.Count}");
    }

    [LicensedFact]
    public void PageImages_WhenRead_AddAnEmptyXObjectDictionary()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.CreateRawDocument("plain.pdf", pages: 1);
        string untouched = fixture.File("untouched.pdf");
        string read = fixture.File("read.pdf");
        using (var document = new Document(input))
        {
            document.Save(untouched);
        }

        using (var document = new Document(input))
        {
            _ = document.Pages[1].Resources.Images.Count;
            document.Save(read);
        }

        KnownIssue.Reproduces(
            "PDF-IMAGES-READ-WRITES",
            !Encoding.Latin1.GetString(File.ReadAllBytes(untouched)).Contains("/XObject", StringComparison.Ordinal)
                && Encoding.Latin1.GetString(File.ReadAllBytes(read)).Contains("/XObject", StringComparison.Ordinal),
            "the save after reading Page.Resources.Images writes an /XObject dictionary the save without it does not");
    }

    [LicensedFact]
    public void Redaction_TruncatesOverlayTextCoordinatesToFiveDecimalPlaces()
    {
        using var fixture = new PdfEngineFixture();
        var rect = new Rectangle(254.80078125, 560.909687, 381.46875, 574.109687);
        var truncated = new Rectangle(254.80078, rect.LLY, rect.URX, rect.URY);
        string input = fixture.File("secret.pdf");
        using (var document = new Document())
        {
            Page page = document.Pages.Add();
            var fragment = new Aspose.Pdf.Text.TextFragment("CONFIDENTIAL") { Position = new Aspose.Pdf.Text.Position(255, 563) };
            fragment.TextState.FontSize = 10;
            page.Paragraphs.Add(fragment);
            document.Save(input);
        }

        string output = fixture.File("redacted.pdf");
        using (var document = new Document(input))
        {
            Page page = document.Pages[1];
            var redaction = new RedactionAnnotation(page, rect) { OverlayText = "REDACTED" };
            page.Annotations.Add(redaction);
            redaction.Redact();
            document.Save(output);
        }

        using var reopened = new Document(output);
        string exactText = ReadArea(reopened.Pages[1], rect);
        string truncatedText = ReadArea(reopened.Pages[1], truncated);

        KnownIssue.Reproduces(
            "PDF-REDACT-OVERLAY-COORD",
            exactText == "EDACTED" && truncatedText == "REDACTED",
            $"reading back with the redaction rectangle gave '{exactText}', while the 5-decimal truncated LLX gave '{truncatedText}'");

        static string ReadArea(Page page, Rectangle area)
        {
            var absorber = new Aspose.Pdf.Text.TextAbsorber(new Aspose.Pdf.Text.TextSearchOptions(area));
            page.Accept(absorber);
            return absorber.Text;
        }
    }

    /// <summary>One line of three runs drawn one after another.</summary>
    private const string ConsecutiveRuns = "BT /F1 12 Tf 72 720 Td (Name: ) Tj (Jane Roe) Tj ( signed the order.) Tj ET";

    /// <summary>One page and one attachment: the name tree has EmbeddedFiles and no Dests.</summary>
    private static string CreateAttachmentOnlyNameTree(PdfEngineFixture fixture, string name)
    {
        string path = fixture.File(name);
        using var document = new Document();
        document.Pages.Add().Paragraphs.Add(new Aspose.Pdf.Text.TextFragment("Attachments only"));
        document.EmbeddedFiles.Add("figures.csv", new FileSpecification(new MemoryStream("a,b"u8.ToArray()), "figures.csv", "Figures")
        {
            Name = "figures.csv",
            UnicodeName = "figures.csv",
        });
        document.Save(path);
        return path;
    }

    /// <summary>
    /// One line of runs, each placed 3 points after the previous one ends, the space Word's
    /// automatic spacing leaves between East Asian text and digits.
    /// </summary>
    private static string WriteSpacedRuns(PdfEngineFixture fixture, string fileName, params string[] runs)
    {
        string path = fixture.File(fileName);
        using var document = new Document();
        var builder = new Aspose.Pdf.Text.TextBuilder(document.Pages.Add());
        Aspose.Pdf.Text.Font font = Aspose.Pdf.Text.FontRepository.FindFont("SimSun");
        double x = 72;
        foreach (string run in runs)
        {
            var fragment = new Aspose.Pdf.Text.TextFragment(run) { Position = new Aspose.Pdf.Text.Position(x, 700) };
            fragment.TextState.Font = font;
            fragment.TextState.FontSize = 12;
            builder.AppendText(fragment);
            x += font.MeasureString(run, 12) + 3;
        }

        document.Save(path);
        return path;
    }

    /// <summary>
    /// The darkest red level in <paramref name="bitmap"/>, a render of <paramref name="page"/> at
    /// <paramref name="scale"/> pixels per point, of the band where the underscores of the text
    /// in <paramref name="box"/> are drawn.
    /// </summary>
    private static int DarkestUnderscorePixel(SkiaSharp.SKBitmap bitmap, Page page, Rectangle box, double scale)
    {
        int darkest = 255;
        for (int x = (int)((box.LLX + 1) * scale); x < (int)((box.URX - 1) * scale); x++)
        {
            for (int y = (int)((page.Rect.Height - box.URY) * scale); y < Math.Min(bitmap.Height, (int)((page.Rect.Height - box.LLY + 3) * scale)); y++)
            {
                darkest = Math.Min(darkest, bitmap.GetPixel(x, y).Red);
            }
        }

        return darkest;
    }
}
