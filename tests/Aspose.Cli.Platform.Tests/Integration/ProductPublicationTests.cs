using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.IntegrationTests;

public sealed class ProductPublicationTests
{
    public static TheoryData<string, string, string> EditCases => new()
    {
        { "words", "docx", """{"ops":[{"set":"document","props":{"builtInDocumentProperties.title":"Edited"}}]}""" },
        { "slides", "pptx", """{"ops":[{"set":"slide/256","props":{"hidden":true}}]}""" },
        { "pdf", "pdf", """{"ops":[{"set":"document","props":{"info.title":"Edited"}}]}""" },
    };

    [Category(TestCategory.Slow)]
    [Theory]
    [MemberData(nameof(EditCases))]
    public void EditPublishesTheCandidate(string product, string extension, string ops)
    {
        using var workspace = new TempWorkspace();
        string input = CreateInput(workspace, product, extension);
        string output = workspace.File("edited." + extension);
        CliResult edited = workspace.Run([product, "edit", input, "--ops", ops, "--out", output,
            "--output-format", "json", "--max-input-bytes", new FileInfo(input).Length.ToString()]);
        edited.Succeeded();
        Assert.True(File.Exists(output));
        Assert.Equal([output], Directory.GetFiles(workspace.File("."), "edited.*").Select(Path.GetFullPath));
        AssertDescribesThePublishedFile(JsonNode.Parse(edited.StdOut)!["output"]!);
    }

    /// <summary>
    /// An in-place edit whose engine still holds its input open when the edit commits leaves no
    /// staging beside the file.
    /// </summary>
    [Theory]
    [InlineData("slides", "pptx", """{"ops":[{"set":"slide/256","props":{"hidden":true}}]}""")]
    [InlineData("pdf", "pdf", """{"ops":[{"set":"document","props":{"info.title":"Edited"}}]}""")]
    public void InPlaceEdit_WhoseEngineHoldsItsInput_LeavesNoStaging(string product, string extension, string ops)
    {
        using var workspace = new TempWorkspace();
        string input = CreateInput(workspace, product, extension);

        workspace.Run([product, "edit", input, "--ops", ops, "--in-place", "--output-format", "json"]).Succeeded();

        Assert.Empty(Directory.EnumerateDirectories(workspace.Path, ".aspose-publication-*"));
    }

    /// <summary>
    /// A command whose target is a read-only file, its own input or another file it was told to
    /// overwrite, reports that target as unwritable, leaves it as it was and leaves nothing else
    /// in its folder.
    /// </summary>
    [Theory]
    [InlineData("input.docx", """words edit input.docx --in-place --ops {"ops":[{"set":"document","props":{"builtInDocumentProperties.title":"Edited"}}]}""")]
    [InlineData("target.docx", """words edit input.docx --out target.docx --overwrite --ops {"ops":[{"set":"document","props":{"builtInDocumentProperties.title":"Edited"}}]}""")]
    [InlineData("target.pdf", "words convert input.docx --out target.pdf --overwrite")]
    [InlineData("target.png", "words render input.docx --pages 1 --out target.png --overwrite")]
    [InlineData("input.xlsx", """cells edit input.xlsx --in-place --ops {"ops":[{"set":"sheet/Sheet1/cell/A1","props":{"value":1}}]}""")]
    [InlineData("input.pptx", """slides edit input.pptx --in-place --ops {"ops":[{"set":"slide/256","props":{"hidden":true}}]}""")]
    [InlineData("input.pdf", """pdf edit input.pdf --in-place --ops {"ops":[{"set":"document","props":{"info.title":"Edited"}}]}""")]
    public void ReadOnlyTarget_IsUnwritableAndItsFolderHoldsWhatItHeld(string targetName, string commandLine)
    {
        Requires.Windows();
        using var workspace = new TempWorkspace();
        string[] command = commandLine.Split(' ');
        string input = CreateInput(workspace, command[0], Path.GetExtension(command[2])[1..]);
        string target = workspace.File(targetName);
        if (target != input)
        {
            File.WriteAllText(target, "existing");
        }
        byte[] content = File.ReadAllBytes(target);
        File.SetAttributes(target, File.GetAttributes(target) | FileAttributes.ReadOnly);
        FileAttributes attributes = File.GetAttributes(target);
        string[] entries = [.. Directory.EnumerateFileSystemEntries(workspace.Path, "*", SearchOption.AllDirectories).Order()];
        try
        {
            CliResult result = workspace.Run([.. command, "--output-format", "json"]);

            Assert.True(result.ExitCode == 5, $"exit {result.ExitCode}: {result.StdErr}");
            JsonNode error = JsonNode.Parse(result.StdErr)!["error"]!;
            Assert.Equal("OUTPUT_UNWRITABLE", error["code"]!.GetValue<string>());
            Assert.Equal(
                $"Output file could not be written: {target} (the file is read-only or access to it is denied)",
                error["message"]!.GetValue<string>());
            Assert.Equal(content, File.ReadAllBytes(target));
            Assert.Equal(attributes, File.GetAttributes(target));
            Assert.Equal(entries, Directory.EnumerateFileSystemEntries(workspace.Path, "*", SearchOption.AllDirectories).Order());
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(workspace.Path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            }
        }
    }

    /// <summary>
    /// The reported size is that of the published files, for one written file, a page per file
    /// and a deck with its companion files.
    /// </summary>
    [Category(TestCategory.Slow)]
    [Fact]
    public void ReportedOutputsDescribeThePublishedFiles()
    {
        using var workspace = new TempWorkspace();
        string document = CreateInput(workspace, "words", "docx");
        string deck = CreateInput(workspace, "slides", "pptx");

        CliResult converted = workspace.Run(["words", "convert", document, "--to", "pdf", "--out", workspace.File("converted.pdf"),
            "--output-format", "json"]);
        CliResult pages = workspace.Run(["pdf", "render", workspace.File("converted.pdf"), "--out", workspace.File("page.png"),
            "--output-format", "json"]);
        CliResult site = workspace.Run(["slides", "convert", deck, "--to", "html5", "--out", workspace.File(Path.Combine("site", "deck.html")),
            "--output-format", "json"]);

        converted.Succeeded();
        pages.Succeeded();
        site.Succeeded();
        AssertDescribesThePublishedFile(Assert.Single(JsonNode.Parse(converted.StdOut)!["outputs"]!.AsArray())!);
        Assert.All(JsonNode.Parse(pages.StdOut)!["outputs"]!.AsArray(), static output => AssertDescribesThePublishedFile(output!));
        JsonArray files = JsonNode.Parse(site.StdOut)!["outputs"]!.AsArray();
        Assert.True(files.Count > 1, "The HTML5 deck is published with its companion files.");
        Assert.All(files, static output => AssertDescribesThePublishedFile(output!));
    }

    /// <summary>Checks that a reported file object states the path and size of the file on disk.</summary>
    private static void AssertDescribesThePublishedFile(JsonNode file)
    {
        string path = file["path"]!.GetValue<string>();
        Assert.True(File.Exists(path), path);
        Assert.Equal(new FileInfo(path).Length, file["sizeBytes"]!.GetValue<long>());
    }

    [Fact]
    public void SheetsIntoADirectoryThatExists_AreRefusedAndWriteNothing()
    {
        using var workspace = new TempWorkspace();
        workspace.Run("cells", "create", "input.xlsx").Succeeded();
        workspace.Run("cells", "edit", "input.xlsx", "--in-place", "--ops", """
            {"ops":[{"add":"sheet","in":"workbook","args":{"index":1,"sheetType":"Worksheet","sheetName":"Second"}},
            {"set":"sheet/Sheet1/cell/A1","props":{"value":1}},{"set":"sheet/Second/cell/A1","props":{"value":2}}]}
            """).Succeeded();
        Directory.CreateDirectory(workspace.File("render"));
        File.WriteAllText(workspace.File(Path.Combine("render", "input.Second.png")), "existing second sheet");
        CliResult result = workspace.Run(["cells", "render", "input.xlsx", "--sheet", "Sheet1", "--sheet", "Second", "--out-dir", "render", "--output-format", "json"]);
        Assert.Equal(5, result.ExitCode);
        Assert.Equal(["input.Second.png"], Directory.GetFiles(workspace.File("render")).Select(Path.GetFileName));
        Assert.Equal("existing second sheet", File.ReadAllText(workspace.File(Path.Combine("render", "input.Second.png"))));
    }

    [Fact]
    public void SignVerifiesTheCandidate()
    {
        const string certificatePassword = "publication-test-certificate";
        using var workspace = new TempWorkspace();
        string input = CreateInput(workspace, "pdf", "pdf");
        string output = workspace.File("signed.pdf");

        CliResult signed = workspace.RunWithEnv(
            new Dictionary<string, string?> { ["ASPOSE_CLI_TEST_CERT_PASSWORD"] = certificatePassword },
            ["pdf", "sign", input,
             "--certificate", CreateCertificate(workspace, certificatePassword),
             "--certificate-password-env", "ASPOSE_CLI_TEST_CERT_PASSWORD",
             "--page", "1", "--out", output, "--output-format", "json"]);

        signed.Succeeded();
        Assert.True(File.Exists(output));
        JsonNode signature = Assert.Single(JsonNode.Parse(signed.StdOut)!["signatures"]!.AsArray())!;
        Assert.True(signature["verify"]!.GetValue<bool>());
    }

    private static string CreateCertificate(TempWorkspace workspace, string password)
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=Aspose CLI Publication Test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        using X509Certificate2 certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        string path = workspace.File("signing.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, password));
        return path;
    }

    private static string CreateInput(TempWorkspace workspace, string product, string extension)
    {
        string input = workspace.File("input." + extension);
        if (product == "pdf")
        {
            File.WriteAllText(workspace.File("source.html"), "<html><body><p>Anchor</p></body></html>");
            workspace.Run(["pdf", "convert", workspace.File("source.html"), "--out", input]).Succeeded();
            return input;
        }

        workspace.Run([product, "create", input]).Succeeded();
        return input;
    }
}
