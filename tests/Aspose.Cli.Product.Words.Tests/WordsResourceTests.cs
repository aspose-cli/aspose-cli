using System.IO.Compression;
using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Errors;
using Aspose.Words;
using Aspose.Words.Drawing;
using Xunit;

namespace Aspose.Cli.Product.Words.Tests;

/// <summary>
/// The network and file boundary (SECURITY.md), through the command line: the engine asks its
/// resource callback for every external resource, which supplies files beneath the input's folder
/// and nothing else, when it loads, saves, renders and updates fields. Each command runs in a
/// process of its own, so the cases hold with and without a license.
/// </summary>
public sealed class WordsResourceTests
{
    [Fact]
    public async Task LinkedImagesAndIncludeFields_AreNeverFetched_ByAnyCommand()
    {
        using var workspace = new TempWorkspace();
        await using var server = new ResourceHttpServer();
        string input = workspace.File("fields.docx");
        string outside = workspace.File("outside.png");
        File.WriteAllBytes(outside, ResourceHttpServer.Image);
        Directory.CreateDirectory(workspace.File("documents"));
        input = workspace.File("documents/fields.docx");
        var source = new Document();
        var builder = new DocumentBuilder(source);
        builder.Writeln("Remote resources");
        builder.InsertField($"INCLUDEPICTURE \"{server.Url}/include-picture.png\" \\d", "");
        builder.InsertField($"INCLUDETEXT \"{server.Url}/include-text.docx\"", "placeholder");
        builder.InsertField($"INCLUDETEXT \"{outside.Replace("\\", "\\\\")}\"", "placeholder");
        var linked = new Shape(source, ShapeType.Image) { Width = 20, Height = 20, WrapType = WrapType.Inline };
        linked.ImageData.SourceFullName = $"{server.Url}/linked.png";
        builder.InsertNode(linked);
        source.Save(input);
        string ops = workspace.File("documents/ops.json");
        File.WriteAllText(ops, """{"ops":[{"do":"update_fields"}]}""");
        string edited = workspace.File("documents/edited.docx");

        CliResult edit = workspace.Run(["words", "edit", input, "--ops", ops, "--out", edited]);
        CliResult read = workspace.Run(["words", "read", edited, "--at", "section/0/body/range"]);
        CliResult render = workspace.Run(["words", "render", edited, "--out", workspace.File("documents/page.png")]);
        CliResult convert = workspace.Run(["words", "convert", edited, "--to", "pdf"]);

        Assert.True(edit.ExitCode == 0, edit.StdErr);
        Assert.True(read.ExitCode == 0, read.StdErr);
        Assert.True(render.ExitCode == 0, render.StdErr);
        Assert.True(convert.ExitCode == 0, convert.StdErr);
        Assert.True(server.RequestCount == 0, string.Join("; ", server.Requests));
        Assert.Contains(JsonNode.Parse(edit.StdOut)!["warnings"]!.AsArray(),
            warning => warning!["code"]!.GetValue<string>() == WarningCodes.RemoteResourcesBlocked.Name);
        Assert.DoesNotContain("IHDR", JsonNode.Parse(read.StdOut)!["objects"]![0]!["props"]!["text"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task HtmlInput_KeepsTheImageBesideIt_AndFetchesNothing()
    {
        using var workspace = new TempWorkspace();
        await using var server = new ResourceHttpServer();
        string input = workspace.File("input.html");
        File.WriteAllBytes(workspace.File("local image.png"), ResourceHttpServer.Image);
        File.WriteAllText(input, $"""
            <html><head><link rel="stylesheet" href="{server.Url}/style.css"></head>
            <body><p>Local content</p><img src="local%20image.png">
            <img src="{server.Url}/image.png"></body></html>
            """);
        string output = workspace.File("converted.docx");

        CliResult convert = workspace.Run(["words", "convert", input, "--to", "docx", "--out", output]);

        Assert.True(convert.ExitCode == 0, convert.StdErr);
        Assert.Equal(0, server.RequestCount);
        Assert.Contains(JsonNode.Parse(convert.StdOut)!["warnings"]!.AsArray(),
            warning => warning!["code"]!.GetValue<string>() == WarningCodes.RemoteResourcesBlocked.Name);
        CliResult extract = workspace.Run(["words", "extract", output, "--what", "images", "--out-dir", workspace.File("images")]);
        Assert.True(extract.ExitCode == 0, extract.StdErr);
        Assert.Contains(Directory.GetFiles(workspace.File("images")), file => File.ReadAllBytes(file).AsSpan().SequenceEqual(ResourceHttpServer.Image));
    }

    /// <summary>
    /// Each reference of a page the CLI does not let the engine read is left out and named in the
    /// loader's warning, the image beside the page is read and not named, and nothing is fetched.
    /// </summary>
    [Fact]
    public async Task HtmlConversion_LeavesOutAndNamesEachReferenceItDoesNotRead()
    {
        using var workspace = new TempWorkspace();
        await using var server = new ResourceHttpServer();
        string folder = workspace.File("page");
        UnreadReferences.WriteFiles(folder);
        File.WriteAllText(Path.Combine(folder, "input.html"),
            $"<html><body><p>Page</p>{string.Concat(UnreadReferences.References(server.Url).Select(static source => $"<img src=\"{source}\">"))}</body></html>");

        CliResult result = workspace.Run(["words", "convert", Path.Combine(folder, "input.html"), "--to", "docx", "--out", Path.Combine(folder, "out.docx")]);

        Assert.True(server.RequestCount == 0, string.Join("; ", server.Requests));
        UnreadReferences.AssertLeftOutAndNamed(result, warnings: 1);
    }

    /// <summary>
    /// A long address the page names, such as a 370-character URL with its query, is listed whole,
    /// as the engine gave it.
    /// </summary>
    [Fact]
    public void HtmlConversion_ListsALongAddressWhole()
    {
        using var workspace = new TempWorkspace();
        string url = "http://127.0.0.1:9/" + new string('a', 300) + ".png?sig=" + new string('b', 50);
        File.WriteAllText(workspace.File("page.html"), $"<html><body><p>Page</p><img src=\"{url}\"></body></html>");

        CliResult convert = workspace.Run(["words", "convert", workspace.File("page.html"), "--to", "docx", "--out", workspace.File("page.docx")]);

        Assert.True(convert.ExitCode == 0, convert.StdErr);
        Assert.Equal([url], Omitted(convert));
    }

    /// <summary>
    /// Which of a page's missing images are listed does not depend on their order: an HTML load
    /// gives as OriginalUri the reference relative to the page or its base, which can be the name
    /// of another image, and is not matched. A page and the page written backwards list the same
    /// addresses, each once although the engine asks for it again at the save; two spellings of
    /// one file are two addresses.
    /// </summary>
    [Theory]
    [InlineData("", "a b.png|a%20b.png|a%2520b.png", 3)]
    [InlineData("<base href=\"sub/\">", "x.png|{page}x.png", 2)]
    public void HtmlToPdf_ListsTheSameImages_WhateverTheirOrder(string head, string images, int count)
    {
        using var workspace = new TempWorkspace();
        string page = new Uri(workspace.Path + Path.DirectorySeparatorChar).AbsoluteUri;
        string[] sources = [.. images.Split('|').Select(source => source.Replace("{page}", page, StringComparison.Ordinal))];
        File.WriteAllText(workspace.File("forwards.html"), Page(sources));
        File.WriteAllText(workspace.File("backwards.html"), Page([.. sources.Reverse()]));

        CliResult forwards = workspace.Run(["words", "convert", workspace.File("forwards.html"), "--to", "pdf", "--out", workspace.File("forwards.pdf")]);
        CliResult backwards = workspace.Run(["words", "convert", workspace.File("backwards.html"), "--to", "pdf", "--out", workspace.File("backwards.pdf")]);

        Assert.True(forwards.ExitCode == 0, forwards.StdErr);
        Assert.True(backwards.ExitCode == 0, backwards.StdErr);
        Assert.Equal(count, Omitted(forwards).Length);
        Assert.Equal(Omitted(forwards), Omitted(backwards));

        string Page(string[] written) =>
            $"<html><head>{head}</head><body>{string.Concat(written.Select(static source => $"<img src=\"{source}\">"))}</body></html>";
    }

    /// <summary>
    /// Converting Markdown to PDF, the engine asks once more at the save for each image it was
    /// refused at the load, by the reference with its space and other characters percent-encoded,
    /// the OriginalUri it gave at the load beside the decoded Uri (WORDS-RESOURCE-EMPTY-URI): each
    /// missing image is listed once, by the decoded reference the load asked by.
    /// </summary>
    [Fact]
    public void MarkdownToPdf_ListsEachMissingImageOnce_ThoughItsNameIsEncoded()
    {
        using var workspace = new TempWorkspace();
        string input = workspace.File("page.md");
        File.WriteAllText(input, "# Page\n\n![p](<sp ace.png>)\n\n![p](<缺失 图.png>)\n");

        CliResult convert = workspace.Run(["words", "convert", input, "--encoding", "utf-8", "--to", "pdf", "--out", workspace.File("page.pdf")]);

        Assert.True(convert.ExitCode == 0, convert.StdErr);
        Assert.Equal(["sp ace.png", "缺失 图.png"], Omitted(convert));
    }

    /// <summary>
    /// The input folder's file URI names the folder whole, so an image beside a page in a folder
    /// whose name holds an escape is the file beside it, and not one outside the folder.
    /// </summary>
    [Theory]
    [InlineData("page.md", "# Page\n\n![x](x.png)\n", "--encoding", "utf-8")]
    [InlineData("page.html", "<html><body><p>Page</p><img src=\"x.png\"></body></html>")]
    public void PageImage_InAFolderWhoseNameHoldsAnEscape_IsTheFileBesideIt(string name, string page, params string[] options)
    {
        using var workspace = new TempWorkspace();
        string folder = Directory.CreateDirectory(workspace.File("in%41")).FullName;
        File.WriteAllBytes(Path.Combine(folder, "x.png"), ResourceHttpServer.Image);
        string input = Path.Combine(folder, name);
        File.WriteAllText(input, page);

        CliResult convert = workspace.Run(["words", "convert", input, .. options, "--to", "docx", "--out", workspace.File("page.docx")]);

        Assert.True(convert.ExitCode == 0, convert.StdErr);
        Assert.DoesNotContain(WarningCodes.RemoteResourcesBlocked.Name, convert.StdOut, StringComparison.Ordinal);
    }

    /// <summary>
    /// The engine asks for a Markdown or MHTML image by its reference as a path, with its escapes
    /// decoded once (WORDS-RESOURCE-PATH): the image supplied is the file of that name, whose name
    /// keeps the '%' or '#' the path holds, and not the file a second decoding would name.
    /// </summary>
    [Theory]
    [InlineData("page.md", "# Page\n\n![p](p%2520q.png)\n\n![a](a%23b.png)\n", "--encoding", "utf-8")]
    [InlineData("page.mhtml",
        "MIME-Version: 1.0\r\nContent-Type: multipart/related; boundary=\"B\"; type=\"text/html\"\r\n\r\n--B\r\n"
        + "Content-Type: text/html; charset=\"utf-8\"\r\nContent-Location: page.html\r\n\r\n"
        + "<html><body><img src=\"p%2520q.png\"><img src=\"a%23b.png\"></body></html>\r\n--B--\r\n")]
    public void PageImage_IsTheFileItsPathNames(string name, string page, params string[] options)
    {
        using var workspace = new TempWorkspace();
        byte[] named = Png(200);
        byte[] decoded = Png(100);
        byte[] fragment = Png(150);
        File.WriteAllBytes(workspace.File("p%20q.png"), named);
        File.WriteAllBytes(workspace.File("p q.png"), decoded);
        File.WriteAllBytes(workspace.File("a#b.png"), fragment);
        string input = workspace.File(name);
        File.WriteAllText(input, page);
        string output = workspace.File("page.docx");

        CliResult convert = workspace.Run(["words", "convert", input, .. options, "--to", "docx", "--out", output]);

        Assert.True(convert.ExitCode == 0, convert.StdErr);
        Assert.DoesNotContain(WarningCodes.RemoteResourcesBlocked.Name, convert.StdOut, StringComparison.Ordinal);
        CliResult extract = workspace.Run(["words", "extract", output, "--what", "images", "--out-dir", workspace.File("images")]);
        Assert.True(extract.ExitCode == 0, extract.StdErr);
        string[] images = [.. Directory.GetFiles(workspace.File("images")).Select(static file => Convert.ToHexString(File.ReadAllBytes(file)))];
        Assert.Contains(Convert.ToHexString(named), images);
        Assert.Contains(Convert.ToHexString(fragment), images);
        Assert.DoesNotContain(Convert.ToHexString(decoded), images);

        static byte[] Png(byte red)
        {
            using var bitmap = new SkiaSharp.SKBitmap(2, 2);
            bitmap.Erase(new SkiaSharp.SKColor(red, 0, 0));
            using SkiaSharp.SKData encoded = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            return encoded.ToArray();
        }
    }

    /// <summary>
    /// Converting HTML to PDF, the engine asks once more at the save for each image it was refused
    /// at the load, by the address it resolved there (WORDS-RESOURCE-EMPTY-URI): each missing image
    /// is listed once, by that address.
    /// </summary>
    [Fact]
    public void HtmlToPdf_ListsEachMissingImageOnce_ByTheAddressTheEngineResolved()
    {
        using var workspace = new TempWorkspace();
        string input = workspace.File("page.html");
        File.WriteAllText(input, """<html><body><img src="img/sub.png"><img src="img/../up.png"></body></html>""");

        CliResult convert = workspace.Run(["words", "convert", input, "--to", "pdf", "--out", workspace.File("page.pdf")]);

        Assert.True(convert.ExitCode == 0, convert.StdErr);
        string page = new Uri(workspace.Path + Path.DirectorySeparatorChar).AbsoluteUri;
        Assert.Equal([page + "img/../up.png", page + "img/sub.png"], Omitted(convert, whole: true));
    }

    /// <summary>
    /// The engine asks for a linked image of a DOCX with no address (WORDS-RESOURCE-EMPTY-URI): it
    /// is listed by the target the package writes, and left out whether a file of that name is
    /// beside the document or not.
    /// </summary>
    [Fact]
    public void LinkedImage_IsLeftOutWithNoAddressFromTheEngine()
    {
        using var workspace = new TempWorkspace();
        File.WriteAllBytes(workspace.File("beside.png"), ResourceHttpServer.Image);
        var source = new Document();
        var builder = new DocumentBuilder(source);
        foreach (string target in new[] { "beside.png", "missing.png" })
        {
            var linked = new Shape(source, ShapeType.Image) { Width = 20, Height = 20, WrapType = WrapType.Inline };
            linked.ImageData.SourceFullName = target;
            builder.InsertNode(linked);
        }

        string input = workspace.File("linked.docx");
        source.Save(input);

        CliResult convert = workspace.Run(["words", "convert", input, "--to", "pdf", "--out", workspace.File("linked.pdf")]);

        Assert.True(convert.ExitCode == 0, convert.StdErr);
        Assert.Equal(["beside.png", "missing.png"], Omitted(convert));
    }

    /// <summary>
    /// A DOCX's linked image, asked for with no address and the target its package spells
    /// (WORDS-RESOURCE-EMPTY-URI), and an image of its altChunk HTML spelled alike are each listed
    /// by the address the engine gave: the linked one by that target, and the HTML one by the
    /// address it resolves against the document's folder, or the HTML's base, even when the two
    /// name one file.
    /// </summary>
    [Theory]
    [InlineData("<base href=\"sub/\">", "miss.png", "{page}sub/miss.png|miss.png")]
    [InlineData("", "other.png", "{page}other.png|miss.png")]
    [InlineData("", "miss.png", "{page}miss.png|miss.png")]
    public void LinkedImage_AndAnAltChunkImage_AreListedApart(string head, string source, string listed)
    {
        using var workspace = new TempWorkspace();
        var document = new Document();
        var builder = new DocumentBuilder(document);
        var linked = new Shape(document, ShapeType.Image) { Width = 20, Height = 20, WrapType = WrapType.Inline };
        linked.ImageData.SourceFullName = "miss.png";
        builder.InsertNode(linked);
        string input = workspace.File("linked.docx");
        document.Save(input);
        using (ZipArchive package = ZipFile.Open(input, ZipArchiveMode.Update))
        {
            Rewrite(package, "[Content_Types].xml", static xml => xml.Replace("</Types>", "<Override PartName=\"/word/chunk.html\" ContentType=\"text/html\"/></Types>", StringComparison.Ordinal));
            Rewrite(package, "word/_rels/document.xml.rels", static xml => xml.Replace("</Relationships>", "<Relationship Id=\"rIdChunk\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/aFChunk\" Target=\"chunk.html\"/></Relationships>", StringComparison.Ordinal));
            Rewrite(package, "word/document.xml", static xml => xml.Insert(xml.LastIndexOf("<w:sectPr", StringComparison.Ordinal), "<w:altChunk r:id=\"rIdChunk\"/>"));
            using var chunk = new StreamWriter(package.CreateEntry("word/chunk.html").Open());
            chunk.Write($"<html><head>{head}</head><body><p>Chunk</p><img src=\"{source}\"></body></html>");
        }

        CliResult convert = workspace.Run(["words", "convert", input, "--to", "pdf", "--out", workspace.File("linked.pdf")]);

        Assert.True(convert.ExitCode == 0, convert.StdErr);
        string page = new Uri(workspace.Path + Path.DirectorySeparatorChar).AbsoluteUri;
        Assert.Equal(listed.Replace("{page}", page, StringComparison.Ordinal).Split('|'), Omitted(convert, whole: true));

        static void Rewrite(ZipArchive package, string part, Func<string, string> change)
        {
            ZipArchiveEntry entry = package.GetEntry(part)!;
            string xml;
            using (var reader = new StreamReader(entry.Open()))
            {
                xml = reader.ReadToEnd();
            }

            entry.Delete();
            using var writer = new StreamWriter(package.CreateEntry(part).Open());
            writer.Write(change(xml));
        }
    }

    [Fact]
    public async Task SvgImageWithExternalReferences_IsRefusedAsAnImageValue()
    {
        using var workspace = new TempWorkspace();
        await using var server = new ResourceHttpServer();
        string input = workspace.File("doc.docx");
        var document = new Document();
        new DocumentBuilder(document).Writeln("Picture here");
        document.Save(input);
        File.WriteAllText(workspace.File("remote.svg"), $"""<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="20" height="20"><image xlink:href="{server.Url}/svg.png" width="10" height="10"/></svg>""");
        File.WriteAllText(workspace.File("ops.json"), """{"ops":[{"add":"image","in":"section/0/body/paragraph/0","args":{"image":"remote.svg"}}]}""");

        CliResult edit = workspace.Run(["words", "edit", input, "--ops", workspace.File("ops.json"), "--out", workspace.File("out.docx")]);

        Assert.NotEqual(0, edit.ExitCode);
        Assert.False(File.Exists(workspace.File("out.docx")));
        Assert.Equal(0, server.RequestCount);
    }

    /// <summary>
    /// The resources the one REMOTE_RESOURCES_BLOCKED warning of a result lists, which are all it
    /// counts; <paramref name="whole"/> asks that none is written shortened.
    /// </summary>
    private static string[] Omitted(CliResult result, bool whole = false)
    {
        JsonNode warning = Assert.Single(JsonNode.Parse(result.StdOut)!["warnings"]!.AsArray(),
            static warning => warning!["code"]!.GetValue<string>() == WarningCodes.RemoteResourcesBlocked.Name)!;
        string[] listed = [.. warning["resources"]!.AsArray().Select(static address => address!.GetValue<string>())];
        Assert.Equal(listed.Length, warning["count"]!.GetValue<int>());
        Assert.True(!whole || listed.All(static address => !address.Contains("...", StringComparison.Ordinal)), "The workspace path is too long to list addresses whole.");
        return listed;
    }
}
