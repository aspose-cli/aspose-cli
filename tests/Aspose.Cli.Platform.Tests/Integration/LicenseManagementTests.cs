using Aspose.Cli.TestKit;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace Aspose.Cli.Platform.Tests.Integration;

[Collection("License storage worker")]
public sealed class LicenseManagementTests
{
    [Fact]
    public void InvalidProductSource_DoesNotHideOtherStatusesOrClaimGlobalSuccess()
    {
        using var workspace = new TempWorkspace();
        string invalid = workspace.File(".aspose/licenses/pdf.lic");
        Directory.CreateDirectory(Path.GetDirectoryName(invalid)!);
        File.WriteAllText(invalid, "not a license");
        CliResult result = workspace.Run("license", "status", "--output-format", "json");
        Assert.Equal(0, result.ExitCode);
        JsonNode status = JsonNode.Parse(result.StdOut)!;
        Assert.Null(status["mode"]);
        Assert.Null(status["source"]);
        Assert.Null(status["license"]);
        JsonNode pdf = Assert.Single(status["products"]!.AsArray(), product => product!["product"]!.GetValue<string>() == "pdf")!;
        Assert.Equal("invalid", pdf["mode"]!.GetValue<string>());
        Assert.NotNull(pdf["problem"]);
        Assert.All(status["products"]!.AsArray().Where(product => product != pdf),
            product => Assert.Equal("evaluation", product!["mode"]!.GetValue<string>()));
    }

    /// <summary>
    /// What a license file holds never reaches a result or a diagnostic, from any source the CLI
    /// reads a license from, in results or in what --verbose adds.
    /// </summary>
    [Fact]
    public void LicenseContents_NeverEnterResultsOrDiagnostics()
    {
        using var workspace = new TempWorkspace();
        string marker = "LICENSE-CONTENT-" + Guid.NewGuid().ToString("N");
        string license =
            $"<License><Data><LicensedTo>{marker}</LicensedTo><SerialNumber>{marker}</SerialNumber>"
            + $"<Products><Product>Aspose.Total for .NET</Product></Products></Data><Signature>{marker}</Signature></License>";
        string base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(license));
        File.WriteAllText(workspace.File("fake.lic"), license);
        File.WriteAllText(workspace.File("input.csv"), "Name,Value\nA,42\n");
        string stored = workspace.File(".aspose/licenses/pdf.lic");
        Directory.CreateDirectory(Path.GetDirectoryName(stored)!);
        File.WriteAllText(stored, license);

        // JSON mode keeps stderr to one envelope, so the diagnostics --verbose adds are read in text mode.
        foreach (string[] mode in new[] { new[] { "--output-format", "json" }, new[] { "--verbose", "--output-format", "text" } })
        {
            Unseen(workspace.Run(["license", "install", "fake.lic", .. mode]));
            Unseen(workspace.Run(["license", "status", .. mode]));
            Unseen(workspace.Run(["cells", "read", "input.csv", "--license", "fake.lic", .. mode]));
            Unseen(workspace.RunWithEnv(
                new Dictionary<string, string?> { ["ASPOSE_LICENSE_PATH"] = workspace.File("fake.lic") },
                ["license", "status", .. mode]));
            Unseen(workspace.RunWithEnv(
                new Dictionary<string, string?> { ["ASPOSE_LICENSE_B64"] = base64 },
                ["cells", "read", "input.csv", .. mode]));
        }

        void Unseen(CliResult result)
        {
            string output = result.StdOut + result.StdErr;
            Assert.DoesNotContain(marker, output, StringComparison.Ordinal);
            Assert.DoesNotContain(base64[..32], output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void InstallOfAFileThatIsNoLicense_StatesTheReasonOnce()
    {
        using var workspace = new TempWorkspace();
        File.WriteAllText(workspace.File("bad.lic"), "not a license");

        CliResult result = workspace.Run("license", "install", "bad.lic", "--output-format", "json");

        JsonNode error = JsonNode.Parse(result.StdErr)!["error"]!;
        Assert.Equal("LICENSE_INVALID", error["code"]!.GetValue<string>());
        string message = error["message"]!.GetValue<string>();
        Assert.StartsWith("The license configured via file was rejected: it is not an Aspose license", message, StringComparison.Ordinal);
        Assert.Equal(2, message.Split("was rejected").Length);
    }

    /// <summary>
    /// A saved license another program holds open without sharing it could not be read, which is
    /// what a command and `license status` say; the engine never saw it, so neither calls it damaged.
    /// </summary>
    [Fact]
    public void SavedLicenseAnotherProgramHolds_IsALicenseFileThatCouldNotBeRead()
    {
        Requires.Windows();
        using var workspace = new TempWorkspace();
        File.WriteAllText(workspace.File("input.csv"), "Name,Value\nA,42\n");
        string saved = Path.GetFullPath(Path.Combine(workspace.ConfigDirectory, "licenses/cells.lic"));
        Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
        File.WriteAllText(saved, "a saved license");

        CliResult read, status;
        using (new FileStream(saved, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            read = workspace.Run("cells", "read", "input.csv", "--output-format", "json");
            status = workspace.Run("license", "status", "--product", "cells", "--output-format", "json");
        }

        Assert.True(read.ExitCode == 7, read.StdErr);
        JsonNode error = JsonNode.Parse(read.StdErr)!["error"]!;
        Assert.Equal("LICENSE_INVALID", error["code"]!.GetValue<string>());
        Assert.Equal("The license configured via user:cells was rejected: the license file could not be read",
            error["message"]!.GetValue<string>());
        Assert.Equal(32, error["details"]!["os"]!["error"]!.GetValue<int>());
        Assert.True(status.ExitCode == 0, status.StdErr);
        JsonNode cells = Assert.Single(JsonNode.Parse(status.StdOut)!["products"]!.AsArray())!;
        Assert.Equal("invalid", cells["mode"]!.GetValue<string>());
        Assert.Equal("the license file could not be read", cells["problem"]!.GetValue<string>());
        Assert.Equal(["product", "name", "mode", "source", "path", "problem", "os", "userLicenseInstalled"],
            cells.AsObject().Select(static member => member.Key));
        Assert.Equal(32, cells["os"]!["error"]!.GetValue<int>());
    }

    /// <summary>
    /// `license remove` of a saved license another program holds open without sharing it: the
    /// system refused to read it, so that license is unwritable and the directory holds what it
    /// held before.
    /// </summary>
    [Theory]
    [InlineData("license.lic")]
    [InlineData("licenses/words.lic")]
    public void RemoveOfASavedLicenseAnotherProgramHolds_IsUnwritableAndLeavesIt(string held)
    {
        Requires.Windows();
        using var workspace = new TempWorkspace();
        string saved = Path.GetFullPath(Path.Combine(workspace.ConfigDirectory, held));
        Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
        File.WriteAllText(saved, "a saved license");

        CliResult result;
        using (new FileStream(saved, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = workspace.Run("license", "remove", "--output-format", "json");
        }

        Assert.True(result.ExitCode == 5, result.StdErr);
        JsonNode error = JsonNode.Parse(result.StdErr)!["error"]!;
        Assert.Equal("OUTPUT_UNWRITABLE", error["code"]!.GetValue<string>());
        Assert.Equal(saved, error["details"]!["path"]!.GetValue<string>());
        Assert.Equal($"Output could not be written: {saved} (the target could not be read before it is replaced)",
            error["message"]!.GetValue<string>());
        Assert.Equal("a saved license", File.ReadAllText(saved));
        Assert.Equal([saved], Directory.GetFiles(workspace.ConfigDirectory, "*", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetDirectories(workspace.ConfigDirectory, ".aspose-publication-*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void EmptyLicenseOption_IsRefusedAsEmptyInsteadOfNamingTheWorkDirectory(string value)
    {
        using var workspace = new TempWorkspace();
        File.WriteAllText(workspace.File("input.csv"), "Name,Value\nA,42\n");

        CliResult result = workspace.Run("cells", "read", "input.csv", "--license", value, "--output-format", "json");

        Assert.Equal(2, result.ExitCode);
        JsonNode error = JsonNode.Parse(result.StdErr)!["error"]!;
        Assert.Equal("OPTION_INVALID", error["code"]!.GetValue<string>());
        Assert.Equal("--license", error["details"]!["option"]!.GetValue<string>());
        Assert.Contains("value is empty", error["message"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void LicenseOptionNamingADirectory_SaysItIsADirectory()
    {
        using var workspace = new TempWorkspace();
        File.WriteAllText(workspace.File("input.csv"), "Name,Value\nA,42\n");
        string directory = workspace.File("licenses");
        Directory.CreateDirectory(directory);

        CliResult result = workspace.Run("cells", "read", "input.csv", "--license", "licenses", "--output-format", "json");

        Assert.Equal(7, result.ExitCode);
        JsonNode error = JsonNode.Parse(result.StdErr)!["error"]!;
        Assert.Equal("LICENSE_FILE_NOT_FOUND", error["code"]!.GetValue<string>());
        Assert.Contains("is a directory, not a license file", error["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(directory, error["details"]!["path"]!.GetValue<string>());
    }

    /// <summary>
    /// `license install` leaves every copy of the license readable only by the current user, even
    /// in a configuration directory that lets everyone read what is created inside it: installed
    /// as new files and as replacements.
    /// </summary>
    [LicensedFact]
    public void InstalledLicense_InASharedConfigurationDirectory_IsReadableOnlyByTheCurrentUser()
    {
        Requires.Windows();
        using var workspace = new TempWorkspace();
        AccessRules.ShareForReading(workspace.ConfigDirectory);

        // New copies, then replacements.
        for (int run = 0; run < 2; run++)
        {
            CliResult installed = workspace.Run(["license", "install", TestLicense.Path!, "--output-format", "json"]);

            Assert.True(installed.ExitCode == 0, installed.StdErr);
            string[] copies = [.. JsonNode.Parse(installed.StdOut)!["products"]!.AsArray()
                .Select(static product => product!["path"]!.GetValue<string>())
                .Distinct(StringComparer.OrdinalIgnoreCase)];
            Assert.NotEmpty(copies);
            Assert.All(copies, copy =>
            {
                Assert.StartsWith(Path.GetFullPath(workspace.ConfigDirectory), Path.GetFullPath(copy), StringComparison.OrdinalIgnoreCase);
                AccessRules.AssertCurrentUserOnly(copy);
            });
        }
    }

    [LicensedFact]
    public void ValidatedTotalLicense_InstallsAndRemovesAtomically()
    {
        using var workspace = new TempWorkspace();
        string source = TestLicense.Path!;
        string sourceHash = FileHashes.Sha256(source);
        DateTime sourceTime = File.GetLastWriteTimeUtc(source);
        CliResult selected = workspace.Run("license", "install", source, "--product", "words", "--output-format", "json");
        Assert.True(selected.ExitCode == 0, selected.StdErr);
        JsonNode selectedStatus = JsonNode.Parse(selected.StdOut)!;
        Assert.All(selectedStatus["products"]!.AsArray(), product =>
            Assert.Equal(product!["product"]!.GetValue<string>() == "words" ? "licensed" : "evaluation",
                product["mode"]!.GetValue<string>()));

        CliResult installed = workspace.Run("license", "install", source, "--output-format", "json");
        Assert.True(installed.ExitCode == 0, installed.StdErr);
        Assert.All(JsonNode.Parse(installed.StdOut)!["products"]!.AsArray(), product =>
        {
            Assert.Equal("licensed", product!["mode"]!.GetValue<string>());
            Assert.True(product["userLicenseInstalled"]!.GetValue<bool>());
            Assert.Equal(sourceHash, FileHashes.Sha256(product["path"]!.GetValue<string>()));
        });
        Assert.Equal(sourceHash, FileHashes.Sha256(source));
        Assert.Equal(sourceTime, File.GetLastWriteTimeUtc(source));

        string invalid = workspace.File("invalid.lic");
        File.WriteAllText(invalid, "not a license", Encoding.UTF8);
        CliResult rejected = workspace.Run("license", "install", invalid, "--output-format", "json");
        Assert.Equal(7, rejected.ExitCode);
        Assert.All(Directory.GetFiles(Path.Combine(workspace.ConfigDirectory, "licenses")), path =>
            Assert.Equal(sourceHash, FileHashes.Sha256(path)));

        CliResult removed = workspace.Run("license", "remove", "--output-format", "json");
        Assert.True(removed.ExitCode == 0, removed.StdErr);
        Assert.All(JsonNode.Parse(removed.StdOut)!["products"]!.AsArray(), product =>
        {
            Assert.Equal("evaluation", product!["mode"]!.GetValue<string>());
            Assert.False(product["userLicenseInstalled"]!.GetValue<bool>());
        });
        Assert.Empty(Directory.GetFiles(Path.Combine(workspace.ConfigDirectory, "licenses"), "*.lic"));
        Assert.Equal(0, workspace.Run("license", "remove", "--output-format", "json").ExitCode);
    }

    /// <summary>
    /// `license install` of a file another program holds open without sharing it is an input in
    /// use, as it is for every command that reads a file, and nothing is logged as an internal
    /// error.
    /// </summary>
    [Fact]
    public void InstallOfAFileAnotherProgramHolds_IsALockedInput()
    {
        Requires.Windows();
        using var workspace = new TempWorkspace();
        string source = workspace.File("held.lic");
        File.WriteAllText(source, "not a license");

        CliResult result;
        using (new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = workspace.Run("license", "install", "held.lic", "--output-format", "json");
        }

        Assert.True(result.ExitCode == 3, result.StdErr);
        JsonNode error = JsonNode.Parse(result.StdErr)!["error"]!;
        Assert.Equal("FILE_LOCKED", error["code"]!.GetValue<string>());
        Assert.Equal(source, error["details"]!["path"]!.GetValue<string>());
        Assert.False(File.Exists(Path.Combine(workspace.ConfigDirectory, "process-errors.log")));
    }
}
