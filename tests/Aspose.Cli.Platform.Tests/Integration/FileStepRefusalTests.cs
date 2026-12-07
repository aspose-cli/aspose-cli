using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Tests.IO;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.IntegrationTests;

/// <summary>
/// What a command reports when a file it names cannot be found or the system refuses a step of
/// reading or publishing it: the input document, a JSON source, a license to install and a file
/// of a list, and a target that is replaced, read before it is replaced, or written in a folder
/// that refuses new entries.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class FileStepRefusalTests : IDisposable
{
    private const string Ops = """{"ops":[{"set":"sheet/Sheet1/cell/A1","props":{"value":"x"}}]}""";

    private readonly TempWorkspace _workspace = new();

    public void Dispose() => _workspace.Dispose();

    [Fact]
    public void AMissingInputDocument_IsNotFound()
    {
        JsonNode error = Fail(3, "cells", "read", "missing.xlsx");

        Assert.Equal("FILE_NOT_FOUND", Code(error));
        Assert.Equal($"Input file not found: {_workspace.File("missing.xlsx")}", Message(error));
        Assert.Equal(["subject", "requested", "path", "os"], Keys(error));
        Assert.Equal(2, Os(error));
    }

    /// <summary>
    /// An input on a network share that does not exist: the system says it cannot find the
    /// share's name (67) or its network path (53), so the input is not found.
    /// </summary>
    [Fact]
    public void AnInputOnANetworkShareThatDoesNotExist_IsNotFound()
    {
        Requires.Windows();
        string input = @"\\localhost\aspose-cli-no-such-share\a.xlsx";

        JsonNode error = Fail(3, "cells", "read", input);

        Assert.Equal("FILE_NOT_FOUND", Code(error));
        Assert.Equal($"Input file not found: {input}", Message(error));
        Assert.NotNull(Os(error));
    }

    /// <summary>
    /// An input whose folder can be neither listed nor its attributes read: the system refuses
    /// to tell, which is no missing file.
    /// </summary>
    [Fact]
    public void AnInputTheSystemCannotSee_IsRefused()
    {
        Requires.Windows();
        string folder = Directory.CreateDirectory(_workspace.File("closed")).FullName;
        Create("closed\\book.xlsx");
        string input = Path.Combine(folder, "book.xlsx");

        JsonNode error;
        using (SystemRefusalSitesTests.Deny(input, FileSystemRights.ReadAttributes))
        using (SystemRefusalSitesTests.Deny(folder, FileSystemRights.ListDirectory))
        {
            error = Fail(3, "cells", "read", "closed\\book.xlsx");
        }

        Assert.Equal("FILE_ACCESS_DENIED", Code(error));
        Assert.Equal($"The system refused to read the input file: {input}", Message(error));
        Assert.Equal(5, Os(error));
    }

    [Fact]
    public void AMissingOpsFile_IsTheOptionsFileNotFound()
    {
        Create("book.xlsx");

        JsonNode error = Fail(3, "cells", "edit", "book.xlsx", "--ops", "missing.json", "--out", "out.xlsx");

        Assert.Equal("FILE_NOT_FOUND", Code(error));
        Assert.Equal($"The --ops file was not found: {_workspace.File("missing.json")}", Message(error));
        Assert.Equal("ops file", error["details"]!["subject"]!.GetValue<string>());
        Assert.Equal(2, Os(error));
    }

    [Fact]
    public void AMissingLicenseToInstall_IsNotFound()
    {
        JsonNode error = Fail(3, "license", "install", "missing.lic", "--product", "cells");

        Assert.Equal("FILE_NOT_FOUND", Code(error));
        Assert.Equal($"Input file not found: {_workspace.File("missing.lic")}", Message(error));
        Assert.Equal(2, Os(error));
    }

    [Fact]
    public void AMissingFileOfAList_IsNotFound()
    {
        Assert.Equal(0, _workspace.Run("pdf", "create", "a.pdf").ExitCode);

        JsonNode error = Fail(3, "pdf", "merge", "a.pdf", "missing.pdf", "--out", "merged.pdf");

        Assert.Equal("FILE_NOT_FOUND", Code(error));
        Assert.Equal($"Input file not found: {_workspace.File("missing.pdf")}", Message(error));
        Assert.Equal(2, Os(error));
    }

    /// <summary>A target another program reads without sharing its writing cannot be replaced.</summary>
    [Fact]
    public void ATargetHeldForReading_IsUnwritableWhenReplaced()
    {
        Requires.Windows();
        Create("a.xlsx");
        Create("b.xlsx");
        string target = _workspace.File("b.xlsx");

        JsonNode error;
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            error = Fail(5, "cells", "edit", "a.xlsx", "--ops", Ops, "--out", "b.xlsx", "--overwrite");
        }

        Assert.Equal("OUTPUT_UNWRITABLE", Code(error));
        Assert.Equal($"Output could not be written: {target} (the target could not be replaced)", Message(error));
        Assert.Equal("replace", error["details"]!["phase"]!.GetValue<string>());
        Assert.Equal(32, Os(error));
    }

    /// <summary>A target another program holds without sharing cannot even be read before it is replaced.</summary>
    [Fact]
    public void ATargetHeldWithoutSharing_IsUnwritableWhenRead()
    {
        Requires.Windows();
        Create("a.xlsx");
        Create("b.xlsx");
        string target = _workspace.File("b.xlsx");

        JsonNode error;
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            error = Fail(5, "cells", "edit", "a.xlsx", "--ops", Ops, "--out", "b.xlsx", "--overwrite");
        }

        Assert.Equal("OUTPUT_UNWRITABLE", Code(error));
        Assert.Equal($"Output could not be written: {target} (the target could not be read before it is replaced)", Message(error));
        Assert.Equal(32, Os(error));
    }

    [Fact]
    public void AnOutputInAFolderThatRefusesNewEntries_IsUnwritable()
    {
        Requires.Windows();
        Create("a.xlsx");
        string folder = Directory.CreateDirectory(_workspace.File("closed")).FullName;

        JsonNode error;
        using (SystemRefusalSitesTests.Deny(folder, FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories))
        {
            error = Fail(5, "cells", "convert", "a.xlsx", "--to", "pdf", "--out", "closed\\a.pdf");
        }

        Assert.Equal("OUTPUT_UNWRITABLE", Code(error));
        Assert.Equal($"Output could not be written: {folder} (the transaction directory could not be created)", Message(error));
        Assert.Equal("output-set-admission", error["details"]!["phase"]!.GetValue<string>());
        Assert.Equal(5, Os(error));
    }

    [Fact]
    public void AnOutputDirectoryInAFolderThatRefusesDirectories_IsUnwritable()
    {
        Requires.Windows();
        Create("a.xlsx");
        Assert.Equal(0, _workspace.Run("cells", "edit", "a.xlsx", "--in-place", "--ops", Ops).ExitCode);
        string folder = Directory.CreateDirectory(_workspace.File("closed")).FullName;
        string parts = Path.Combine(folder, "parts");

        JsonNode error;
        using (SystemRefusalSitesTests.Deny(folder, FileSystemRights.CreateDirectories))
        {
            error = Fail(5, "cells", "render", "a.xlsx", "--out-dir", "closed\\parts");
        }

        Assert.Equal("OUTPUT_UNWRITABLE", Code(error));
        Assert.Equal($"Output could not be written: {parts} (the directory could not be created)", Message(error));
        Assert.Equal("directory-create", error["details"]!["phase"]!.GetValue<string>());
        Assert.Equal(5, Os(error));
    }

    private void Create(string name) => Assert.Equal(0, _workspace.Run("cells", "create", name).ExitCode);

    private JsonNode Fail(int exitCode, params string[] args)
    {
        CliResult result = _workspace.Run([.. args, "--output-format", "json"]);
        Assert.True(result.ExitCode == exitCode, $"exit {result.ExitCode}: {result.StdErr}");
        return JsonNode.Parse(result.StdErr)!["error"]!;
    }

    private static string Code(JsonNode error) => error["code"]!.GetValue<string>();

    private static string Message(JsonNode error) => error["message"]!.GetValue<string>();

    private static int? Os(JsonNode error) => error["details"]?["os"]?["error"]?.GetValue<int>();

    private static string[] Keys(JsonNode error) => [.. error["details"]!.AsObject().Select(static member => member.Key)];
}
