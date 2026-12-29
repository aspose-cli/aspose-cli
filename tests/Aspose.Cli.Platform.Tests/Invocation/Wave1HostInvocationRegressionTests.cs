using System.Text.Json;
using System.Text.Json.Nodes;
using Aspose.Cli.Host.Commands;
using Aspose.Cli.Sdk;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Platform.Tests.Invocation;

/// <summary>
/// Regression tests for Host/SDK invocation: lazy config directory loading with corrupt owner
/// marker, --help and --verbose with invalid --max-input-bytes, skill install option combinations
/// and user profile resolution, and --workdir validation on lightweight commands.
/// </summary>
public sealed class Wave1HostInvocationRegressionTests : IDisposable
{
    private readonly TempWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void CorruptOwnerFile_FontsList_ExitsZero()
    {
        WriteCorruptOwnerFile();

        CliResult result = _workspace.Run("fonts", "list", "--output-format", "json");

        Assert.True(result.ExitCode == 0, result.StdErr);
    }

    [Fact]
    public void CorruptOwnerFile_CellsReadWithEvaluationLicenseMode_ExitsZero()
    {
        _workspace.Run("cells", "create", "valid.xlsx", "--output-format", "json").Succeeded();
        WriteCorruptOwnerFile();

        CliResult result = _workspace.Run(
            "cells", "read", "valid.xlsx",
            "--license-mode", "evaluation",
            "--output-format", "json");

        Assert.True(result.ExitCode == 0, result.StdErr);
    }

    [Fact]
    public void CorruptOwnerFile_CellsReadWithExplicitLicense_ReportsMissingLicenseNotCorruptConfig()
    {
        _workspace.Run("cells", "create", "valid.xlsx", "--output-format", "json").Succeeded();
        WriteCorruptOwnerFile();

        CliResult result = _workspace.Run(
            "cells", "read", "valid.xlsx",
            "--license", "missing.lic",
            "--output-format", "json");

        Assert.Equal((int)ErrorCodes.LicenseFileNotFound.ExitCode, result.ExitCode);
        JsonNode error = JsonNode.Parse(result.StdErr)!["error"]!;
        Assert.Equal(ErrorCodes.LicenseFileNotFound.Name, error["code"]!.GetValue<string>());
    }

    [Fact]
    public void HelpWithZeroMaxInputBytes_ExitsZeroAndPrintsHelp()
    {
        CliResult result = _workspace.Run("cells", "read", "--help", "--max-input-bytes", "0");

        Assert.True(result.ExitCode == 0, result.StdErr);
        Assert.Contains("Usage:", result.StdOut, StringComparison.Ordinal);
    }

    [Fact]
    public void ZeroMaxInputBytesWithVerboseJson_EmitsFailedJsonlEventOnStdErr()
    {
        using var configRoot = new TempDirectory();
        var process = new CliProcess(CliRunner.ExecutablePath, CliEnvironment.Evaluation(configRoot.Path));

        CliResult result = process.Run(
            _workspace.Path,
            standardInput: null,
            "cells", "read", "missing.xlsx",
            "--max-input-bytes", "0",
            "--verbose",
            "--output-format", "json");

        Assert.Equal((int)ErrorCodes.OptionInvalid.ExitCode, result.ExitCode);
        Assert.True(
            HasJsonlEvent(result.StdErr, "failed"),
            $"Expected stderr to contain a JSONL 'failed' event, got:{Environment.NewLine}{result.StdErr}");
    }

    [Fact]
    public void SkillInstall_TargetCombinedWithUser_ReturnsOptionInvalid()
    {
        CliResult result = _workspace.Run(
            "skill", "install", "aspose-cli-platform",
            "--target", "claude",
            "--user",
            "--output-format", "json");

        AssertOptionInvalid(result);
    }

    [Fact]
    public void SkillInstall_EmptyDirOption_ReturnsOptionInvalid()
    {
        CliResult result = _workspace.Run(
            "skill", "install", "aspose-cli-platform",
            "--host", "codex",
            "--dir", string.Empty,
            "--output-format", "json");

        AssertOptionInvalid(result);
    }

    [Fact]
    public void SkillInstall_UserHostParent_UsesSpecialFolderUserProfile()
    {
        string expected = Path.Combine(
            Path.GetFullPath(Environment.GetFolderPath(
                Environment.SpecialFolder.UserProfile,
                Environment.SpecialFolderOption.DoNotVerify)),
            ".agents",
            "skills");

        string actual = SkillCommandGroup.ResolveHostParent(
            "codex",
            user: true,
            projectDirectory: null,
            baseDirectory: _workspace.Path);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Schema_NonexistentWorkdir_ReturnsOptionInvalid()
    {
        string missing = _workspace.File("nonexistent-workdir");

        CliResult result = _workspace.Run(
            "schema",
            "--workdir", missing,
            "--output-format", "json");

        AssertOptionInvalid(result);
    }

    [Fact]
    public void SkillList_NonexistentWorkdir_ReturnsOptionInvalid()
    {
        string missing = _workspace.File("nonexistent-workdir");

        CliResult result = _workspace.Run(
            "skill", "list",
            "--workdir", missing,
            "--output-format", "json");

        AssertOptionInvalid(result);
    }

    private void WriteCorruptOwnerFile()
    {
        Directory.CreateDirectory(_workspace.ConfigDirectory);
        File.WriteAllText(
            Path.Combine(_workspace.ConfigDirectory, DistributionInfo.ConfigurationOwnerName),
            "{not json");
    }

    private static void AssertOptionInvalid(CliResult result)
    {
        Assert.Equal((int)ErrorCodes.OptionInvalid.ExitCode, result.ExitCode);
        JsonNode error = JsonNode.Parse(result.StdErr)!["error"]!;
        Assert.Equal(ErrorCodes.OptionInvalid.Name, error["code"]!.GetValue<string>());
    }

    private static bool HasJsonlEvent(string stderr, string eventName)
    {
        foreach (string rawLine in stderr.Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] != '{')
            {
                continue;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("event", out JsonElement value)
                    && value.ValueKind == JsonValueKind.String
                    && string.Equals(value.GetString(), eventName, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            catch (JsonException)
            {
                // Ignore non-single-line JSON envelope lines.
            }
        }

        return false;
    }
}
