using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Tables;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Product.Pdf.Tests;

/// <summary>
/// Contract regression tests for PDF: encryption-removal disclosure, non-HTTP remote
/// resource blocking, cyclic AcroForm field traversal, zero-page TIFF conversion, empty /UF
/// attachment fallback, and predefined Document.Info key rejection.
/// </summary>
public sealed class Wave0PdfRegressionTests : IDisposable
{
    private const string CyclicKidsVariable = "ASPOSE_CLI_TEST_WAVE0_CYCLIC_KIDS";
    private readonly TempWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void ConvertOwnerEncryptedPdfToPdfA_DisclosesEncryptionRemoved()
    {
        var passwords = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["PDF_USER_PASSWORD"] = "user-secret",
            ["PDF_OWNER_PASSWORD"] = "owner-secret",
        };
        _workspace.Run("pdf", "create", "plain.pdf", "--output-format", "json").Succeeded();
        File.WriteAllText(
            _workspace.File("encrypt.json"),
            """{"ops":[{"add":"page","in":"document"},{"do":"encrypt","args":{"userPasswordEnv":"PDF_USER_PASSWORD","ownerPasswordEnv":"PDF_OWNER_PASSWORD","permissions":["PrintDocument","ModifyContent","ExtractContent","ModifyTextAnnotations","FillForm","ExtractContentWithDisabilities","AssembleDocument","PrintingQuality"],"cryptoAlgorithm":"AESx256"}}]}""");
        _workspace.RunWithEnv(
            passwords,
            "pdf", "edit", "plain.pdf",
            "--ops", "encrypt.json",
            "--out", "owner-locked.pdf",
            "--output-format", "json").Succeeded();

        JsonNode converted = _workspace.RunWithEnv(
            passwords,
            "pdf", "convert", "owner-locked.pdf",
            "--password-env", "PDF_OWNER_PASSWORD",
            "--to", "pdfa-2b",
            "--convert-error-action", "Delete",
            "--out", "converted.pdf",
            "--output-format", "json").Json();

        JsonNode reopened = _workspace.Run(
            "pdf", "read", "converted.pdf",
            "--kind", "document",
            "--output-format", "json").Json();

        Assert.True(converted["converted"]?.GetValue<bool>() == true);
        Assert.False(reopened["input"]!["encrypted"]!.GetValue<bool>());
        Assert.Contains("ENCRYPTION_REMOVED", ResultWarnings.Codes(converted));
    }

    [Fact]
    public void ConvertHtmlWithFtpsAndWsUrls_DisclosesRemoteResourcesBlocked()
    {
        File.WriteAllText(
            _workspace.File("input.html"),
            """<html><head><link rel="stylesheet" href="ws://127.0.0.1:9/a.css"></head><body><p>Local</p><img src="ftps://127.0.0.1:9/c.png"></body></html>""");

        JsonNode converted = _workspace.Run(
            "pdf", "convert", "input.html",
            "--to", "pdf",
            "--out", "output.pdf",
            "--output-format", "json").Json();

        Assert.Contains("REMOTE_RESOURCES_BLOCKED", ResultWarnings.Codes(converted));
    }

    [Fact]
    public void ReadFields_WithCyclicAcroFormKids_DoesNotOverflowStack()
    {
        if (Environment.GetEnvironmentVariable(CyclicKidsVariable) is { Length: > 0 } path)
        {
            using var fixture = new PdfEngineFixture();
            try
            {
                PdfRead.Run(fixture.Session, new TableReadRequest { Input = path, Kinds = ["field"] });
            }
            catch (CliException)
            {
                // A bounded refusal or clean traversal are both valid; crashing the process is not.
            }

            return;
        }

        string input = _workspace.File("cyclic-kids.pdf");
        PdfEngineFixture.WriteRawPdf(
            input,
            [
                "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [4 0 R] >> >>",
                "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
                "<< /FT /Tx /T (self) /Kids [4 0 R] >>",
            ]);

        (int exitCode, string output) = TestProcess.RunAlone(
            typeof(Wave0PdfRegressionTests),
            nameof(ReadFields_WithCyclicAcroFormKids_DoesNotOverflowStack),
            CyclicKidsVariable,
            input);

        const int StackOverflow = unchecked((int)0xC00000FD);
        Assert.NotEqual(StackOverflow, exitCode);
        Assert.True(
            exitCode == 0 && output.Contains("Total: 1, Errors: 0, Failed: 0, Skipped: 0,", StringComparison.Ordinal),
            $"Child process exited with 0x{exitCode:X8}: {output[..Math.Min(output.Length, 2000)]}");
    }

    [Fact]
    public void ConvertZeroPagePdfToTiff_ReturnsPageNotFound()
    {
        _workspace.Run("pdf", "create", "empty.pdf", "--output-format", "json").Succeeded();

        CliResult result = _workspace.Run(
            "pdf", "convert", "empty.pdf",
            "--to", "tiff",
            "--out", "empty.tiff",
            "--output-format", "json");

        Assert.Equal((int)ErrorCodes.PageNotFound.ExitCode, result.ExitCode);
        Assert.Equal(ErrorCodes.PageNotFound.Name, Error(result)["code"]!.GetValue<string>());
        Assert.False(File.Exists(_workspace.File("empty.tiff")));
    }

    [Fact]
    public void ExtractAttachments_WithEmptyUfAndNonEmptyF_PreservesFilenameAndExtension()
    {
        string input = _workspace.File("empty-uf.pdf");
        const string content = "a,b\n1,2\n";
        PdfEngineFixture.WriteRawPdf(
            input,
            [
                "<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles << /Names [(data.csv) 5 0 R] >> >> >>",
                "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R >>",
                "<< /Length 0 >>\nstream\n\nendstream",
                "<< /Type /Filespec /F (data.csv) /UF () /EF << /F 6 0 R >> >>",
                $"<< /Type /EmbeddedFile /Length {content.Length} >>\nstream\n{content}\nendstream",
            ]);

        JsonNode result = _workspace.Run(
            "pdf", "extract", "empty-uf.pdf",
            "--what", "attachments",
            "--out-dir", "files",
            "--output-format", "json").Json();

        JsonNode output = Assert.Single(result["outputs"]!.AsArray())!;
        string extractedPath = output["path"]!.GetValue<string>();
        Assert.Equal("data.csv", output["name"]?.GetValue<string>());
        Assert.Equal("attachment-0001.csv", Path.GetFileName(extractedPath));
        Assert.Equal(content, File.ReadAllText(extractedPath));
    }

    [Fact]
    public void Edit_AddPredefinedInfoKey_ReturnsOpsInvalid()
    {
        string input = _workspace.File("doc.pdf");
        PdfEngineFixture.WriteRawPdf(
            input,
            [
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R >>",
                "<< /Length 0 >>\nstream\n\nendstream",
            ]);
        File.WriteAllText(
            _workspace.File("ops.json"),
            """{"ops":[{"add":"info","in":"document","args":{"key":"Title","value":"X"}}]}""");

        CliResult result = _workspace.Run(
            "pdf", "edit", "doc.pdf",
            "--ops", "ops.json",
            "--out", "out.pdf",
            "--output-format", "json");

        Assert.Equal((int)ErrorCodes.OpsInvalid.ExitCode, result.ExitCode);
        Assert.Equal(ErrorCodes.OpsInvalid.Name, Error(result)["code"]!.GetValue<string>());
        Assert.False(File.Exists(_workspace.File("out.pdf")));
    }

    [Fact]
    public void ConvertHtml_WithPassword_IsRefused()
    {
        File.WriteAllText(_workspace.File("page.html"), "<html><body><p>Hello</p></body></html>");
        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["PDF_PASSWORD"] = "secret",
        };

        CliResult result = _workspace.RunWithEnv(
            env,
            "pdf", "convert", "page.html",
            "--to", "pdf",
            "--out", "out.pdf",
            "--password-env", "PDF_PASSWORD",
            "--output-format", "json");

        Assert.Equal((int)ErrorCodes.OptionInvalid.ExitCode, result.ExitCode);
        JsonNode error = Error(result);
        Assert.Equal(ErrorCodes.OptionInvalid.Name, error["code"]!.GetValue<string>());
        Assert.Equal("--password-env", error["details"]!["option"]!.GetValue<string>());
        Assert.False(File.Exists(_workspace.File("out.pdf")));
    }

    private static JsonNode Error(CliResult result)
    {
        Assert.NotEqual(0, result.ExitCode);
        return JsonNode.Parse(result.StdErr)!["error"]!;
    }
}
