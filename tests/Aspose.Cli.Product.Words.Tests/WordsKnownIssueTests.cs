using System.Globalization;
using System.Text;
using Aspose.Cli.TestKit;
using Aspose.Words;
using Aspose.Words.Drawing;
using Aspose.Words.Loading;
using Aspose.Words.Saving;
using Aspose.Words.Tables;
using Xunit;

namespace Aspose.Cli.Product.Words.Tests;

/// <summary>
/// The Aspose.Words defects in KNOWN-ISSUES.md, reproduced with the SDK alone. Each passes while
/// the pinned SDK still has its defect.
/// </summary>
public sealed class WordsKnownIssueTests
{
    [Fact]
    public void HtmlLoad_FailsOnAnSvgImageWhoseOwnImageIsSkipped()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        File.WriteAllText(fixture.File("picture.svg"),
            """<svg xmlns="http://www.w3.org/2000/svg" width="40" height="40"><rect width="40" height="40" fill="blue"/><image href="missing.png" width="2" height="2"/></svg>""");
        File.WriteAllText(fixture.File("page.html"), """<html><body><p>Text</p><img src="picture.svg"></body></html>""");

        Exception? skipped = Load(ResourceLoadingAction.Skip);
        Exception? defaulted = Load(ResourceLoadingAction.Default);

        KnownIssue.Reproduces(
            "WORDS-HTML-SVG-SKIP",
            skipped is FileCorruptedException { InnerException: ArgumentNullException } && defaulted is null,
            $"Skip: {Outcome(skipped)}; Default: {Outcome(defaulted)}");

        Exception? Load(ResourceLoadingAction image) => Record.Exception(() => new Document(
            fixture.File("page.html"),
            new HtmlLoadOptions { ResourceLoadingCallback = new SvgOwnImage(image) }));

        static string Outcome(Exception? load) =>
            load is null ? "loaded" : $"{load.GetType().Name} <- {load.InnerException?.GetType().Name ?? "none"}";
    }

    [Fact]
    public void HtmlLoad_ReadsThePageInTheStatedEncodingOverTheCharsetItDeclares()
    {
        WordsFixture.RequireLicense();
        const string Text = "合同的付款条款与交付日期";
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding gb18030 = Encoding.GetEncoding("gb18030");
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        string declaresUtf8 = $"<html><head><meta charset=\"utf-8\"></head><body><p>{Text}</p></body></html>";
        byte[] gb18030DeclaringUtf8 = gb18030.GetBytes(declaresUtf8);
        byte[] utf8DeclaringUtf8 = utf8.GetBytes(declaresUtf8);
        byte[] utf8WithByteOrderMark = [.. Encoding.UTF8.GetPreamble(), .. utf8.GetBytes($"<html><body><p>{Text}</p></body></html>")];

        bool declarationAlone = ReadsRight(gb18030DeclaringUtf8, null);
        bool overWrongDeclaration = ReadsRight(gb18030DeclaringUtf8, gb18030);
        bool overRightDeclaration = ReadsRight(utf8DeclaringUtf8, gb18030);
        bool underByteOrderMark = ReadsRight(utf8WithByteOrderMark, gb18030);

        KnownIssue.Reproduces(
            "WORDS-HTML-ENCODING-OVERRIDES",
            !declarationAlone && overWrongDeclaration && !overRightDeclaration && underByteOrderMark,
            $"GB18030 bytes declaring utf-8: {Outcome(declarationAlone)} with no Encoding, {Outcome(overWrongDeclaration)} with GB18030; "
            + $"UTF-8 bytes declaring utf-8, with GB18030: {Outcome(overRightDeclaration)}; "
            + $"UTF-8 with a byte order mark, with GB18030: {Outcome(underByteOrderMark)}");

        // Loaded from a stream with LoadFormat set, as the CLI loads it.
        static bool ReadsRight(byte[] page, Encoding? encoding) =>
            new Document(new MemoryStream(page), new Aspose.Words.Loading.LoadOptions { LoadFormat = LoadFormat.Html, Encoding = encoding })
                .GetText().Contains(Text, StringComparison.Ordinal);

        static string Outcome(bool right) => right ? "read right" : "read wrong";
    }

    [Fact]
    public void ResourceCallback_GetsNoUriAtTheSave_ThoughTheEngineReadsTheImageItself()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var picture = new Document();
        new DocumentBuilder(picture).Writeln("Linked picture");
        picture.Save(fixture.File("linked.png"), SaveFormat.Png);
        byte[] image = File.ReadAllBytes(fixture.File("linked.png"));
        var linking = new Document();
        var shape = new Shape(linking, ShapeType.Image) { Width = 40, Height = 40, WrapType = WrapType.Inline };
        shape.ImageData.SourceFullName = "linked.png";
        new DocumentBuilder(linking).InsertNode(shape);
        linking.Save(fixture.File("linked.docx"));
        File.WriteAllText(fixture.File("page.html"), """<html><body><img src="linked.png"></body></html>""");
        File.WriteAllText(fixture.File("page.md"), "![p](<missing one.png>)\n");

        (Requests skippedLoad, Requests skippedSave, long skipped) = SavePdf("linked.docx", ResourceLoadingAction.Skip);
        (_, _, long defaulted) = SavePdf("linked.docx", ResourceLoadingAction.Default);
        (_, _, long supplied) = SavePdf("linked.docx", ResourceLoadingAction.UserProvided);
        (_, _, long defaultedByUri) = SavePdf("linked.docx", ResourceLoadingAction.Default, fileUri: true);
        (Requests pageLoad, Requests pageSave, _) = SavePdf("page.html", ResourceLoadingAction.Skip);
        (Requests markdownLoad, Requests markdownSave, _) = SavePdf("page.md", ResourceLoadingAction.Skip);

        KnownIssue.Reproduces(
            "WORDS-RESOURCE-EMPTY-URI",
            skippedLoad.Asked.Count == 0 && skippedSave.Asked.SequenceEqual([("", "linked.png")])
                && pageLoad.Asked.SequenceEqual([(fixture.File("linked.png"), "linked.png")])
                && pageSave.Asked.SequenceEqual([("", fixture.File("linked.png"))])
                && markdownLoad.Asked.SequenceEqual([("missing one.png", "missing%20one.png")])
                && markdownSave.Asked.SequenceEqual([("", "missing%20one.png")])
                && defaulted == supplied && defaulted != skipped && defaultedByUri == skipped,
            $"linked image asked at the load [{string.Join(", ", skippedLoad.Asked)}] and the save [{string.Join(", ", skippedSave.Asked)}]; "
            + $"HTML image at the load [{string.Join(", ", pageLoad.Asked)}] and the save [{string.Join(", ", pageSave.Asked)}]; "
            + $"Markdown image at the load [{string.Join(", ", markdownLoad.Asked)}] and the save [{string.Join(", ", markdownSave.Asked)}]; "
            + $"PDF of {skipped} bytes skipped, {defaulted} by Default, {supplied} supplied, {defaultedByUri} by Default with a file URI as BaseUri");

        (Requests Load, Requests Save, long Pdf) SavePdf(string input, ResourceLoadingAction atSave, bool fileUri = false)
        {
            var load = new Requests(ResourceLoadingAction.Skip, image);
            var save = new Requests(atSave, image);
            Aspose.Words.Loading.LoadOptions options = Path.GetExtension(input) switch
            {
                ".html" => new HtmlLoadOptions(),
                ".md" => new MarkdownLoadOptions(),
                _ => new Aspose.Words.Loading.LoadOptions(),
            };
            options.ResourceLoadingCallback = load;
            options.BaseUri = fileUri ? new Uri(fixture.Temp.Path + Path.DirectorySeparatorChar).AbsoluteUri : null;
            var document = new Document(fixture.File(input), options) { ResourceLoadingCallback = save };
            using var pdf = new MemoryStream();
            document.Save(pdf, SaveFormat.Pdf);
            return (load, save, pdf.Length);
        }
    }

    [Fact]
    public void MarkdownOrMhtmlImage_IsAskedForByItsReferenceDecodedOnce_AsAPath()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        // The files a reference decoded once or twice names, each a picture of its own name.
        var pictures = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in new[] { "p%20q.png", "p q.png", "a#b.png", "中.png", "p q%2520r.png", "p q%20r.png" })
        {
            var picture = new Document();
            new DocumentBuilder(picture).Writeln(name);
            picture.Save(fixture.File(name), SaveFormat.Png);
            pictures[Convert.ToHexString(File.ReadAllBytes(fixture.File(name)))] = name;
        }
        File.WriteAllText(fixture.File("page.md"), "![i](p%2520q.png)\n\n![i](a%23b.png)\n\n![i](%E4%B8%AD.png)\n\n![i](<p q%2520r.png>)\n");
        File.WriteAllText(fixture.File("page.mhtml"),
            "MIME-Version: 1.0\r\nContent-Type: multipart/related; boundary=\"B\"; type=\"text/html\"\r\n\r\n--B\r\n"
            + "Content-Type: text/html; charset=\"utf-8\"\r\nContent-Location: page.html\r\n\r\n"
            + "<html><body><img src=\"p%2520q.png\"><img src=\"a%23b.png\"><img src=\"%E4%B8%AD.png\"></body></html>\r\n--B--\r\n");

        (string[] markdownAsked, string[] markdownRead) = Load("page.md", static () => new MarkdownLoadOptions());
        (string[] mhtmlAsked, string[] mhtmlRead) = Load("page.mhtml", static () => new Aspose.Words.Loading.LoadOptions());

        KnownIssue.Reproduces(
            "WORDS-RESOURCE-PATH",
            // The UTF-8 bytes of 中 decoded as Latin-1, and an address with a space as written.
            markdownAsked.SequenceEqual(["p%20q.png", "a#b.png", "ä¸­.png", "p q%2520r.png"])
                && markdownRead.SequenceEqual(["p%20q.png", "a#b.png", "another file", "p q%2520r.png"])
                && mhtmlAsked.SequenceEqual(["./p%20q.png", "./a#b.png", "./ä¸­.png"])
                && mhtmlRead.SequenceEqual(["another file", "another file", "another file"]),
            $"Markdown image asked for [{string.Join(", ", markdownAsked)}], the engine read [{string.Join(", ", markdownRead)}] itself; "
            + $"MHTML image asked for [{string.Join(", ", mhtmlAsked)}], the engine read [{string.Join(", ", mhtmlRead)}] itself");

        // What the callback is asked for at the load, and the picture each image holds when the
        // engine loads the page from its path with no callback.
        (string[] Asked, string[] Read) Load(string input, Func<Aspose.Words.Loading.LoadOptions> options)
        {
            var requests = new Requests(ResourceLoadingAction.Skip, []);
            Aspose.Words.Loading.LoadOptions asking = options();
            asking.ResourceLoadingCallback = requests;
            _ = new Document(fixture.File(input), asking);
            var own = new Document(fixture.File(input), options());
            return ([.. requests.Asked.Select(static request => request.Uri)],
                [.. own.GetChildNodes(NodeType.Shape, true).Cast<Shape>()
                    .Select(shape => pictures.GetValueOrDefault(Convert.ToHexString(shape.ImageData.ToByteArray() ?? []), "another file"))]);
        }
    }

    [Fact]
    public void TextSave_WritesAFootnoteIntoTheBodyText()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var document = new Document();
        var builder = new DocumentBuilder(document);
        builder.Write("Body");
        builder.InsertFootnote(Aspose.Words.Notes.FootnoteType.Footnote, "Note text.");
        builder.Writeln(" continues.");
        builder.Writeln("Second paragraph.");
        using var saved = new MemoryStream();

        document.Save(saved, SaveFormat.Text);

        string text = System.Text.Encoding.UTF8.GetString(saved.ToArray()).TrimStart('\uFEFF');
        string[] lines = [.. text.Split('\n').Select(static line => line.TrimEnd('\r'))];
        KnownIssue.Reproduces(
            "WORDS-TEXT-FOOTNOTE-BODY",
            lines.Contains("Body Note text.", StringComparer.Ordinal),
            $"the text output reads [{string.Join(" | ", lines)}]");
    }

    [Fact]
    public void MarkdownLoad_TakesAHeadingAfterAFootnoteDefinitionIntoTheNote()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        // CommonMark ends a footnote definition at the first unindented line after a blank one.
        string markdown = "# A\n\nText[^1].\n\n[^1]: Note one.\n\n# B\n\nMore.\n";
        using var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(markdown), writable: false);

        var document = new Document(input, new Aspose.Words.Loading.LoadOptions { LoadFormat = LoadFormat.Markdown });

        string[] headings = [.. document.FirstSection.Body.Paragraphs.Cast<Paragraph>()
            .Where(static paragraph => paragraph.ParagraphFormat.IsHeading)
            .Select(static paragraph => paragraph.GetText().Trim())];
        string note = Assert.Single(document.GetChildNodes(NodeType.Footnote, true).Cast<Aspose.Words.Notes.Footnote>()).ToString(SaveFormat.Text).Trim();
        KnownIssue.Reproduces(
            "WORDS-MD-FOOTNOTE-HEADING",
            !headings.Contains("B") && note.Contains('B', StringComparison.Ordinal),
            $"headings [{string.Join(", ", headings)}], note \"{note}\"");
    }

    [Fact]
    public void MarkdownSave_EscapesANumberThatStartsAParagraphAsAListMarker()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var document = new Document();
        var builder = new DocumentBuilder(document);
        builder.Writeln("22.75");
        builder.Write("22) total");
        string markdown = SaveText(document, new MarkdownSaveOptions { ExportImagesAsBase64 = true });

        // CommonMark: digits and a period start a list only before a space, and a backslash before a digit is text.
        KnownIssue.Reproduces(
            "WORDS-MD-NUMBER-ESCAPE",
            markdown.Contains(@"22\.75", StringComparison.Ordinal) && markdown.Contains(@"\22) total", StringComparison.Ordinal),
            markdown);
    }

    [Fact]
    public void RegexReplace_AnchorsOnlyAtTheStartOfTheRange()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var document = new Document();
        var builder = new DocumentBuilder(document);
        builder.Writeln("1.1 Scope");
        builder.Writeln("1.2 Terms");
        builder.Write("See 1.3 later");

        int starts = document.Range.Replace(new System.Text.RegularExpressions.Regex(@"^(\d)\.(\d) "), "x ", new Aspose.Words.Replacing.FindReplaceOptions());
        int multilineStarts = document.Range.Replace(new System.Text.RegularExpressions.Regex(@"(?m)^1\.2 "), "x ", new Aspose.Words.Replacing.FindReplaceOptions());
        int ends = document.Range.Replace(new System.Text.RegularExpressions.Regex("(Scope|Terms|later)$"), "x", new Aspose.Words.Replacing.FindReplaceOptions());
        int paragraphEnds = document.FirstSection.Body.LastParagraph.Range.Replace(new System.Text.RegularExpressions.Regex("later$"), "x", new Aspose.Words.Replacing.FindReplaceOptions());

        KnownIssue.Reproduces(
            "WORDS-REGEX-ANCHORS",
            starts == 1 && multilineStarts == 0 && ends == 0 && paragraphEnds == 0,
            $"^ replaced {starts} of 2 paragraph starts, (?m)^ {multilineStarts} of 1, $ {ends} of 3 paragraph ends and {paragraphEnds} in the last paragraph's own range");
    }

    [Fact]
    public void RegexReplace_IgnoresTheMatchTimeout()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        // Catastrophic backtracking: each further 'a' doubles the work, so this text runs far
        // past the expression's 50 ms budget yet ends in seconds.
        string text = new string('a', 24) + "!";
        var pattern = new System.Text.RegularExpressions.Regex(
            "(a+)+$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(50));
        Assert.Throws<System.Text.RegularExpressions.RegexMatchTimeoutException>(() => pattern.IsMatch(text));
        var document = new Document();
        new DocumentBuilder(document).Write(text);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Exception? thrown = Record.Exception(() => document.Range.Replace(pattern, "b", new Aspose.Words.Replacing.FindReplaceOptions()));
        clock.Stop();

        KnownIssue.Reproduces(
            "WORDS-REGEX-TIMEOUT",
            thrown is null && clock.Elapsed > pattern.MatchTimeout,
            $"Range.Replace {(thrown is null ? "returned" : "threw " + thrown.GetType().Name)} after {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void FormatDetection_ReportsNoPdfEncrypted()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        (bool Detected, Exception? Load) locked = Probe("user-secret", password: null);
        (bool Detected, Exception? Load) restricted = Probe(string.Empty, password: "wrong-secret");

        KnownIssue.Reproduces(
            "WORDS-PDF-ENCRYPTION",
            !locked.Detected && locked.Load is IncorrectPasswordException && !restricted.Detected && restricted.Load is IncorrectPasswordException,
            $"open password: IsEncrypted {locked.Detected}, a load without one {Outcome(locked.Load)}; "
                + $"owner password only: IsEncrypted {restricted.Detected}, a load with a wrong one {Outcome(restricted.Load)}");

        static (bool, Exception?) Probe(string userPassword, string? password)
        {
            using var output = new MemoryStream();
            new Document().Save(output, new PdfSaveOptions { EncryptionDetails = new PdfEncryptionDetails(userPassword, "owner-secret") });
            output.Position = 0;
            bool detected = FileFormatUtil.DetectFileFormat(output).IsEncrypted;
            output.Position = 0;
            return (detected, Record.Exception(() => new Document(output, new Aspose.Words.Loading.PdfLoadOptions { Password = password, PageCount = 1 })));
        }

        static string Outcome(Exception? load) => load is null ? "succeeded" : "threw " + load.GetType().Name;
    }

    [Fact]
    public void TextSave_WritesCommentTextIntoTheBody()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var document = new Document();
        var builder = new DocumentBuilder(document);
        builder.Writeln("Clause one.");
        builder.Write("Clause two.");
        var comment = new Comment(document, "Ann", "A", new DateTime(2026, 9, 1));
        comment.AppendChild(new Paragraph(document));
        comment.FirstParagraph!.AppendChild(new Run(document, "Reviewer note"));
        document.FirstSection.Body.FirstParagraph!.AppendChild(comment);

        string text = SaveText(document, new TxtSaveOptions());
        string markdown = SaveText(document, new MarkdownSaveOptions { ExportImagesAsBase64 = true });

        KnownIssue.Reproduces(
            "WORDS-TEXT-COMMENTS",
            text.Contains("Reviewer note", StringComparison.Ordinal)
                && markdown.Contains("Reviewer note", StringComparison.Ordinal),
            $"txt: {text.Trim()}; md: {markdown.Trim()}");
    }

    [Fact]
    public void TextSave_WritesDeletedTextBesideInsertedText()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var document = new Document();
        new DocumentBuilder(document).Write("The notice period is thirty days.");
        document.StartTrackRevisions("Ann", new DateTime(2026, 9, 1));
        document.Range.Replace("thirty", "sixty");
        document.StopTrackRevisions();

        string text = SaveText(document, new TxtSaveOptions());
        string markdown = SaveText(document, new MarkdownSaveOptions { ExportImagesAsBase64 = true });

        KnownIssue.Reproduces(
            "WORDS-TEXT-DELETIONS",
            text.Contains("thirtysixty", StringComparison.Ordinal)
                && markdown.Contains("thirtysixty", StringComparison.Ordinal),
            $"txt: {text.Trim()}; md: {markdown.Trim()}");
    }

    [Fact]
    public void TrackedRevisions_FailToSetTheTextOfADetachedRun()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var document = new Document();
        new DocumentBuilder(document).Write("Clause one.");
        var copy = (Run)document.FirstSection.Body.FirstParagraph!.Runs[0].Clone(false);
        document.StartTrackRevisions("Ann", new DateTime(2026, 9, 1));

        Exception? failure = Record.Exception(() => copy.Text = "Clause two.");

        KnownIssue.Reproduces("WORDS-TRACKED-DETACHED-TEXT", failure is NullReferenceException, $"exception: {failure?.GetType().Name ?? "none"}");
    }

    [Fact]
    public void PageField_InsertedAfterLayoutHasNoResult()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var document = new Document();
        var builder = new DocumentBuilder(document);
        builder.Writeln("Clause one.");
        _ = document.PageCount;
        Aspose.Words.Fields.Field field = builder.InsertField("NUMPAGES");
        field.Update();

        KnownIssue.Reproduces("WORDS-PAGE-FIELD-LAYOUT", field.Result.Length == 0, $"result: '{field.Result}'");
    }

    [Fact]
    public void PdfLoad_GuessesHeadersAndFootersAndTurnsTheirNumbersIntoPageFields()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();

        // One page: the footer becomes the last body paragraph, on a page of its own.
        (int onePageSource, Document onePage) = LoadThroughPdf(clauses: 30, HeaderFooterType.FooterPrimary);
        string last = onePage.FirstSection.Body.LastParagraph!.GetText().Trim();
        // Two pages: the header stays a header, and its version number becomes a PAGE field too.
        // (A header, because evaluation mode writes a sentence of its own into the footer.)
        (int twoPageSource, Document twoPages) = LoadThroughPdf(clauses: 80, HeaderFooterType.HeaderPrimary);
        HeaderFooter header = twoPages.FirstSection.HeadersFooters[HeaderFooterType.HeaderPrimary];
        int pageFields = header?.Range.Fields.Cast<Aspose.Words.Fields.Field>()
            .Count(static field => field.Type == Aspose.Words.Fields.FieldType.FieldPage) ?? 0;

        KnownIssue.Reproduces(
            "WORDS-PDF-HEADER-FOOTER",
            onePageSource == 1 && onePage.PageCount > onePageSource && last.EndsWith('1')
                && twoPageSource == 2 && pageFields >= 2,
            $"one page: {onePage.PageCount} pages, last body paragraph '{last}'; "
                + $"two pages: header '{header?.GetText().Trim()}' with {pageFields} PAGE fields");
    }

    [Fact]
    public void PdfLoad_TurnsLineEndsInChineseTextIntoSpaces()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        const string clause = "甲乙双方经平等协商自愿签订本合同共同遵守本合同所列条款";
        var document = new Document();
        var builder = new DocumentBuilder(document);
        builder.Font.NameFarEast = "SimSun";
        builder.Writeln("第一条 合同期限");
        builder.Writeln(string.Concat(Enumerable.Repeat(clause, 4)));
        builder.Writeln("第二条 工作内容");
        using var pdf = new MemoryStream();
        document.Save(pdf, SaveFormat.Pdf);
        pdf.Position = 0;

        var loaded = new Document(pdf, new Aspose.Words.Loading.PdfLoadOptions());
        string text = loaded.FirstSection.Body.Paragraphs.Cast<Paragraph>()
            .Select(static paragraph => paragraph.GetText().Trim())
            .FirstOrDefault(static paragraph => paragraph.Contains(clause[..4], StringComparison.Ordinal)) ?? string.Empty;
        // The clauses have no spaces; only a heading merged into their paragraph may bring one.
        string clauses = text.Replace("第一条 合同期限", string.Empty, StringComparison.Ordinal)
            .Replace("第二条 工作内容", string.Empty, StringComparison.Ordinal);

        KnownIssue.Reproduces(
            "WORDS-PDF-CJK-LINE-END",
            clauses.Trim().Contains(' ', StringComparison.Ordinal),
            $"paragraph of the clauses: '{text}'");
    }

    [Fact]
    public void Layout_BreaksEastAsianLinesAgainstTheRules()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        const string clause = "乙方向甲方供应数控加工中心 2 台，合同总价人民币 1,920,000.00 元（大写：壹佰玖拾贰万元整）。";
        string clauses = string.Concat(Enumerable.Repeat(clause, 4));
        // The English case breaks against the rules while the process culture is Chinese, as here,
        // and on a Windows set to Chinese under any culture; on an English Windows under an
        // English culture the layout follows them.
        CultureInfo previous = CultureInfo.CurrentCulture;
        CultureInfo previousUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("zh-CN");

            // Calibri with Microsoft YaHei for East Asian text: whose East Asian language is
            // English, a line may start with a comma or full stop.
            IReadOnlyList<string> english = WordsFixture.LayoutLines(EastAsianText(clauses, "Calibri", 1033, modern: true));
            IReadOnlyList<string> chinese = WordsFixture.LayoutLines(EastAsianText(clauses, "Calibri", 2052, modern: true));
            static bool Punctuated(IReadOnlyList<string> lines) =>
                lines.Any(static line => line.StartsWith('，') || line.StartsWith('。'));
            // Microsoft YaHei for all text, as PDF loading writes it: outside Word 2013
            // compatibility mode, the amount in words after a space breaks only at that space, so
            // the line ends early.
            IReadOnlyList<string> legacy = WordsFixture.LayoutLines(EastAsianText(clause, "Microsoft YaHei", 2052, modern: false));
            IReadOnlyList<string> modern = WordsFixture.LayoutLines(EastAsianText(clause, "Microsoft YaHei", 2052, modern: true));
            static bool Early(IReadOnlyList<string> lines) =>
                lines.Any(static line => line.StartsWith("元（大写", StringComparison.Ordinal));

            KnownIssue.Reproduces(
                "WORDS-CJK-LINE-BREAK",
                Punctuated(english) && !Punctuated(chinese) && Early(legacy) && !Early(modern),
                $"English: {string.Join(" | ", english)}; Chinese: {string.Join(" | ", chinese)}; "
                    + $"legacy mode: {string.Join(" | ", legacy)}; Word 2013 mode: {string.Join(" | ", modern)}");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
            CultureInfo.CurrentUICulture = previousUi;
        }
    }

    /// <summary>
    /// A paragraph of Chinese text formatted directly in the given Latin font with Microsoft YaHei
    /// for East Asian text, whose East Asian language is the given one, in a new document without a
    /// compatibility mode or in Word 2019 mode. The paragraph turns the East Asian
    /// line-breaking rules on.
    /// </summary>
    private static Document EastAsianText(string text, string latinFont, int localeIdFarEast, bool modern)
    {
        var document = new Document();
        if (modern)
        {
            document.CompatibilityOptions.OptimizeFor(Aspose.Words.Settings.MsWordVersion.Word2019);
        }
        var builder = new DocumentBuilder(document);
        builder.Font.Name = latinFont;
        builder.Font.NameFarEast = "Microsoft YaHei";
        builder.Font.LocaleIdFarEast = localeIdFarEast;
        Assert.True(builder.ParagraphFormat.FarEastLineBreakControl);
        builder.Write(text);
        return document;
    }

    /// <summary>
    /// Saves a document of numbered clauses whose header or footer reads "Version 1  Page {PAGE}"
    /// as PDF and loads the PDF back; returns the source's page count and the loaded document.
    /// </summary>
    private static (int SourcePages, Document Loaded) LoadThroughPdf(int clauses, HeaderFooterType story)
    {
        var document = new Document();
        var builder = new DocumentBuilder(document);
        for (int clause = 1; clause <= clauses; clause++)
        {
            builder.Writeln($"Clause {clause}.");
        }
        builder.MoveToHeaderFooter(story);
        builder.Write("Version 1    Page ");
        builder.InsertField("PAGE");
        int sourcePages = document.PageCount;
        using var pdf = new MemoryStream();
        document.Save(pdf, SaveFormat.Pdf);
        pdf.Position = 0;
        return (sourcePages, new Document(pdf, new Aspose.Words.Loading.PdfLoadOptions()));
    }

    private static string SaveText(Document document, SaveOptions options)
    {
        using var stream = new MemoryStream();
        document.Save(stream, options);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Setting a table's style clears each setting set_table_style writes back, every one set
    /// alone on a table of its own, so an SDK that keeps any of them fails here.
    /// </summary>
    [Fact]
    public void TableStyle_ClearsTheSettingsATableMakesItself()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        static void Float(Table table) => table.TextWrapping = Aspose.Words.Tables.TextWrapping.Around;
        var settings = new (string Name, Action<Table> Set, Func<Table, object> Get)[]
        {
            ("alignment", static table => table.Alignment = TableAlignment.Center, static table => table.Alignment),
            ("left indent", static table => table.LeftIndent = 36, static table => table.LeftIndent),
            ("text wrapping", Float, static table => table.TextWrapping),
            ("horizontal anchor", static table => { Float(table); table.HorizontalAnchor = RelativeHorizontalPosition.Page; }, static table => table.HorizontalAnchor),
            ("vertical anchor", static table => { Float(table); table.VerticalAnchor = RelativeVerticalPosition.Page; }, static table => table.VerticalAnchor),
            ("absolute horizontal distance", static table => { Float(table); table.AbsoluteHorizontalDistance = 72; }, static table => table.AbsoluteHorizontalDistance),
            ("absolute vertical distance", static table => { Float(table); table.AbsoluteVerticalDistance = 90; }, static table => table.AbsoluteVerticalDistance),
            ("relative horizontal alignment", static table => { Float(table); table.RelativeHorizontalAlignment = HorizontalAlignment.Right; }, static table => table.RelativeHorizontalAlignment),
            ("relative vertical alignment", static table => { Float(table); table.RelativeVerticalAlignment = VerticalAlignment.Bottom; }, static table => table.RelativeVerticalAlignment),
            ("distance left", static table => { Float(table); table.DistanceLeft = 10; }, static table => table.DistanceLeft),
            ("distance right", static table => { Float(table); table.DistanceRight = 11; }, static table => table.DistanceRight),
            ("distance top", static table => { Float(table); table.DistanceTop = 12; }, static table => table.DistanceTop),
            ("distance bottom", static table => { Float(table); table.DistanceBottom = 13; }, static table => table.DistanceBottom),
            ("right-to-left", static table => table.Bidi = true, static table => table.Bidi),
            ("title", static table => table.Title = "Revenue", static table => table.Title),
            ("description", static table => table.Description = "Revenue by line", static table => table.Description),
            ("style options", static table => table.StyleOptions = TableStyleOptions.LastRow | TableStyleOptions.ColumnBands, static table => table.StyleOptions),
            ("heading row", static table => table.FirstRow.RowFormat.HeadingFormat = true, static table => table.FirstRow.RowFormat.HeadingFormat),
            ("row break", static table => table.FirstRow.RowFormat.AllowBreakAcrossPages = false, static table => table.FirstRow.RowFormat.AllowBreakAcrossPages),
            ("cell vertical alignment", static table => table.FirstRow.FirstCell.CellFormat.VerticalAlignment = CellVerticalAlignment.Center, static table => table.FirstRow.FirstCell.CellFormat.VerticalAlignment),
            ("hidden row", static table => { SaveOnce((Document)table.Document); table.FirstRow.Hidden = true; }, static table => table.FirstRow.Hidden),
        };

        string[] kept = [.. settings.Where(static setting =>
        {
            var document = new Document();
            var builder = new DocumentBuilder(document);
            Table table = builder.StartTable();
            builder.InsertCell();
            builder.Write("Cell");
            builder.EndRow();
            builder.EndTable();
            setting.Set(table);
            object before = setting.Get(table);
            table.Style = document.Styles["Grid Table 4"];
            return Equals(setting.Get(table), before);
        }).Select(static setting => setting.Name)];

        KnownIssue.Reproduces(
            "WORDS-TABLE-STYLE-RESET",
            kept.Length == 0,
            kept.Length == 0 ? "every setting cleared" : $"kept: {string.Join(", ", kept)}");
    }

    /// <summary>Reading the page count lays the document out, and the save after it writes other table column widths.</summary>
    [Fact]
    public void PageCount_ChangesTheTableGridTheDocumentSaves()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var builder = new DocumentBuilder();
        builder.StartTable();
        foreach (string text in new[] { "A short cell", "A cell with a good deal more text in it", "C" })
        {
            builder.InsertCell();
            builder.Write(text);
        }

        builder.EndRow();
        builder.EndTable();
        string input = fixture.File("grid.docx");
        builder.Document.Save(input);

        var unread = new Document(input);
        var read = new Document(input);
        _ = read.PageCount;

        static string Grid(Document document)
        {
            using var saved = new MemoryStream();
            document.Save(saved, SaveFormat.Docx);
            using var package = new System.IO.Compression.ZipArchive(saved);
            using var reader = new StreamReader(package.GetEntry("word/document.xml")!.Open());
            string xml = reader.ReadToEnd();
            int start = xml.IndexOf("<w:tblGrid>", StringComparison.Ordinal);
            return xml[start..xml.IndexOf("</w:tblGrid>", start, StringComparison.Ordinal)];
        }

        string before = Grid(unread);
        string after = Grid(read);
        KnownIssue.Reproduces("WORDS-LAYOUT-TABLE-GRID", before != after, $"without layout {before}; after PageCount {after}");
    }

    /// <summary>A table without rows and a row without cells are not kept by a save.</summary>
    [Fact]
    public void EmptyTable_IsNotKeptBySave_AndLeavesAParagraph()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var document = new Document();
        Body body = document.FirstSection.Body;
        var table = new Table(document);
        body.AppendChild(table);
        table.AppendChild(new Row(document));
        int paragraphs = document.GetChildNodes(NodeType.Paragraph, true).Count;
        string path = fixture.File("empty.docx");

        document.Save(path);

        var saved = new Document(path);
        int tables = saved.GetChildNodes(NodeType.Table, true).Count;
        int after = saved.GetChildNodes(NodeType.Paragraph, true).Count;
        KnownIssue.Reproduces("WORDS-EMPTY-TABLE-DROPPED", tables == 0 && after > paragraphs, $"tables 1 -> {tables}, paragraphs {paragraphs} -> {after}");
    }

    /// <summary>
    /// Without a license, a save while revision tracking is started throws; after
    /// StopTrackRevisions the same document saves. It runs only without a license: a licensed run
    /// sets the license for the whole process.
    /// </summary>
    [Fact]
    public void EvaluationSave_WhileTrackingRevisions_Throws()
    {
        Assert.SkipWhen(TestLicense.Path is not null, "Evaluation mode only: a licensed run sets the license for the whole process.");
        using var fixture = new WordsFixture();
        var document = new Document();
        new DocumentBuilder(document).Writeln("The notice period is thirty days.");
        document.StartTrackRevisions("Ann", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified));
        document.Range.Replace("thirty", "sixty");
        Exception? tracking = Record.Exception(() => document.Save(fixture.File("tracking.docx")));
        document.StopTrackRevisions();
        Exception? stopped = Record.Exception(() => document.Save(fixture.File("stopped.docx")));

        KnownIssue.Reproduces("WORDS-EVALUATION-TRACKED-SAVE", tracking is ArgumentException && stopped is null,
            $"while tracking: {tracking?.GetType().Name} {tracking?.Message}; after stop: {stopped?.GetType().Name}");
    }

    /// <summary>Two tables with nothing between them are one table once the file is opened again.</summary>
    [Fact]
    public void AdjacentTables_AreOneTableWhenOpenedAgain()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var document = new Document();
        Body body = document.FirstSection.Body;
        body.RemoveAllChildren();
        foreach (string text in new[] { "T1", "T2" })
        {
            var table = new Table(document);
            body.AppendChild(table);
            table.EnsureMinimum();
            table.FirstRow.FirstCell.FirstParagraph.AppendChild(new Run(document, text));
        }

        body.AppendParagraph("After");
        string path = fixture.File("adjacent.docx");
        document.Save(path);

        int tables = new Document(path).GetChildNodes(NodeType.Table, true).Count;
        KnownIssue.Reproduces("WORDS-ADJACENT-TABLES", tables == 1, $"2 tables saved, {tables} opened");
    }

    /// <summary>Saving to ODT drops the results of page fields and drops formula fields.</summary>
    [Fact]
    public void OdtSave_DropsPageFieldResultsAndFormulaFields()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var builder = new DocumentBuilder();
        builder.InsertField("PAGE", "99");
        builder.InsertField("= 1 + 1", "5");
        string path = fixture.File("fields.odt");

        builder.Document.Save(path);

        Aspose.Words.Fields.Field[] fields = [.. new Document(path).Range.Fields.Cast<Aspose.Words.Fields.Field>()];
        string seen = string.Join(", ", fields.Select(static field => $"{field.Type}:{field.Result}"));
        KnownIssue.Reproduces(
            "WORDS-ODT-FIELDS",
            fields.All(static field => field.Type != Aspose.Words.Fields.FieldType.FieldFormula) && fields.Any(static field => field.Type == Aspose.Words.Fields.FieldType.FieldPage && field.Result.Length == 0),
            seen);
    }

    /// <summary>A header that holds no paragraph reads as linked to the previous section's.</summary>
    [Fact]
    public void EmptyHeader_ReadsAsLinkedToThePrevious()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var document = new Document();
        var header = new HeaderFooter(document, HeaderFooterType.HeaderPrimary);
        document.FirstSection.HeadersFooters.Add(header);
        bool empty = header.IsLinkedToPrevious;
        header.AppendChild(new Paragraph(document));

        KnownIssue.Reproduces("WORDS-HEADER-EMPTY-LINKED", empty && !header.IsLinkedToPrevious, $"empty {empty}, with a paragraph {header.IsLinkedToPrevious}");
    }

    /// <summary>The save drops a header that holds no paragraph, and keeps one that holds an empty paragraph.</summary>
    [Fact]
    public void EmptyHeader_IsDroppedBySave()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();

        bool Kept(bool paragraph)
        {
            var document = new Document();
            var header = new HeaderFooter(document, HeaderFooterType.HeaderPrimary);
            document.FirstSection.HeadersFooters.Add(header);
            if (paragraph)
            {
                header.AppendChild(new Paragraph(document));
            }

            string path = fixture.File(paragraph ? "with-paragraph.docx" : "empty.docx");
            document.Save(path);
            return new Document(path).FirstSection.HeadersFooters[HeaderFooterType.HeaderPrimary] is not null;
        }

        bool empty = Kept(paragraph: false);
        bool withParagraph = Kept(paragraph: true);

        KnownIssue.Reproduces("WORDS-HEADER-EMPTY-DROPPED", !empty && withParagraph, $"kept: without a paragraph {empty}, with an empty one {withParagraph}");
    }

    /// <summary>A horizontal merge is saved as one wider cell, whose merge reads None once opened again.</summary>
    [Fact]
    public void HorizontalMerge_IsSavedAsOneWiderCell()
    {
        WordsFixture.RequireLicense();
        using var fixture = new WordsFixture();
        var builder = new DocumentBuilder();
        builder.StartTable();
        builder.InsertCell();
        builder.CellFormat.HorizontalMerge = CellMerge.First;
        builder.Write("Merged");
        builder.InsertCell();
        builder.CellFormat.HorizontalMerge = CellMerge.Previous;
        builder.EndRow();
        builder.EndTable();
        string path = fixture.File("merge.docx");
        builder.Document.Save(path);

        Row row = new Document(path).FirstSection.Body.Tables[0].FirstRow;
        KnownIssue.Reproduces(
            "WORDS-HORIZONTAL-MERGE-SPAN",
            row.Cells.Count == 1 && row.FirstCell.CellFormat.HorizontalMerge == CellMerge.None,
            $"{row.Cells.Count} cell(s), the first {row.FirstCell.CellFormat.HorizontalMerge}");
    }

    // Row.Hidden takes a value only once the document has been saved (WORDS-ROW-HIDDEN-UNSAVED).
    private static void SaveOnce(Document document)
    {
        using var saved = new MemoryStream();
        document.Save(saved, SaveFormat.Docx);
    }

    /// <summary>Records each resource the engine asks for, by Uri and OriginalUri, and answers it with <paramref name="answer"/>.</summary>
    private sealed class Requests(ResourceLoadingAction answer, byte[] image) : IResourceLoadingCallback
    {
        public List<(string Uri, string Original)> Asked { get; } = [];

        public ResourceLoadingAction ResourceLoading(ResourceLoadingArgs args)
        {
            Asked.Add((args.Uri, args.OriginalUri));
            if (answer == ResourceLoadingAction.UserProvided)
            {
                args.SetData(image);
            }

            return answer;
        }
    }

    /// <summary>Lets the engine read the SVG image itself, and answers the image the SVG names with <paramref name="image"/>.</summary>
    private sealed class SvgOwnImage(ResourceLoadingAction image) : IResourceLoadingCallback
    {
        public ResourceLoadingAction ResourceLoading(ResourceLoadingArgs args) =>
            args.OriginalUri.EndsWith(".svg", StringComparison.Ordinal) ? ResourceLoadingAction.Default : image;
    }
}
