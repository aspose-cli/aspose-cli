using Aspose.Cli.Sdk.Configuration;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Platform.Tests.Sdk;

/// <summary>
/// The CLI writes into a configuration directory only when it is its own. One chosen through the
/// environment that already holds someone else's files and no marker is refused: the CLI writes
/// no marker into it and leaves its files as they were.
/// </summary>
[Collection(ProcessLicenseEnvironmentCollection.Name)]
public sealed class ConfigurationPathsTests
{
    [Fact]
    public void SelectedConfigurationDirectoryWithForeignFiles_IsRefusedAndLeftUntouched()
    {
        using var root = new TempDirectory();
        string selected = Directory.CreateDirectory(root.File("config")).FullName;
        string foreign = Path.Combine(selected, "notes.txt");
        File.WriteAllText(foreign, "user data");
        string? saved = Environment.GetEnvironmentVariable(ConfigurationPaths.EnvironmentVariableName);
        CliException refused;
        try
        {
            Environment.SetEnvironmentVariable(ConfigurationPaths.EnvironmentVariableName, selected);
            refused = Assert.Throws<CliException>(ConfigurationPaths.EnsureUserDirectory);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ConfigurationPaths.EnvironmentVariableName, saved);
        }

        Assert.Equal(ErrorCodes.OptionInvalid, refused.Code);
        Assert.Equal(2, (int)refused.ExitCode);
        Assert.Equal("user data", File.ReadAllText(foreign));
        Assert.False(File.Exists(Path.Combine(selected, ".aspose-cli-config.json")));
        Assert.Equal([foreign], Directory.GetFileSystemEntries(selected));
    }

    /// <summary>A marker the system refuses to read is one whose ownership cannot be verified.</summary>
    [Fact]
    public void AMarkerHeldWithoutSharing_IsAnOwnershipThatCannotBeVerified()
    {
        Requires.Windows();
        using var root = new TempDirectory();
        string selected = Directory.CreateDirectory(root.File("config")).FullName;
        string marker = Path.Combine(selected, ".aspose-cli-config.json");
        File.WriteAllText(marker, """{"schemaVersion":1,"productId":"aspose-cli"}""");
        string? saved = Environment.GetEnvironmentVariable(ConfigurationPaths.EnvironmentVariableName);
        CliException refused;
        try
        {
            Environment.SetEnvironmentVariable(ConfigurationPaths.EnvironmentVariableName, selected);
            using (new FileStream(marker, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                refused = Assert.Throws<CliException>(ConfigurationPaths.UserDirectory);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(ConfigurationPaths.EnvironmentVariableName, saved);
        }

        Assert.Equal(ErrorCodes.OptionInvalid, refused.Code);
        Assert.Equal(ExitCode.Usage, refused.ExitCode);
        Assert.Equal($"Invalid use of {ConfigurationPaths.EnvironmentVariableName}: configuration ownership could not be verified for this application", refused.Message);
        Assert.Equal(["argument", "os"], refused.Details!.Select(static member => member.Key));
        Assert.Equal(32, refused.Details!["os"]!["error"]!.GetValue<int>());
    }
}
