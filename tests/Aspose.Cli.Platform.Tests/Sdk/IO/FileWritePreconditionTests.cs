using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Sdk.Tests.IO;

public sealed class FileWritePreconditionTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Admit_DescribesTheInput()
    {
        string input = Source("admitted");
        FileWritePrecondition precondition = FileWritePrecondition.Capture(input);

        InputInfo admitted = precondition.Admit("txt", new InputProtection(Encrypted: true));

        Assert.Equal(Path.GetFullPath(input), admitted.Path);
        Assert.Equal("txt", admitted.Format);
        Assert.Equal(8, admitted.SizeBytes);
        Assert.True(admitted.Encrypted);
    }

    /// <summary>
    /// An input that another program replaced, rewrote or touched while the engine loaded it is
    /// refused with what differs; the error names the input and nothing else.
    /// </summary>
    [Theory]
    [InlineData("replaced", "it was replaced by another file")]
    [InlineData("rewritten", "its length changed")]
    [InlineData("touched", "its last write time changed")]
    public void Admit_InputChangedWhileLoading_IsInputChangedAndSaysWhat(string change, string clause)
    {
        string input = Source("admitted");
        FileWritePrecondition precondition = FileWritePrecondition.Capture(input);
        switch (change)
        {
            case "replaced":
                string other = _temp.File("other.txt");
                File.WriteAllText(other, "admitted");
                File.SetLastWriteTimeUtc(other, File.GetLastWriteTimeUtc(input));
                File.Move(other, input, overwrite: true);
                break;
            case "rewritten":
                File.WriteAllText(input, "changed while the engine loaded it");
                break;
            default:
                File.SetLastWriteTimeUtc(input, File.GetLastWriteTimeUtc(input).AddSeconds(-10));
                break;
        }

        CliException error = Assert.Throws<CliException>(() =>
            precondition.Admit("txt", new InputProtection(Encrypted: false)));

        Assert.Equal(ErrorCodes.InputChanged, error.Code);
        Assert.Equal($"Input changed while it was read: {input} ({clause})", error.Message);
        Assert.Equal(["path"], error.Details!.Select(static member => member.Key));
    }

    private string Source(string text)
    {
        string path = _temp.File("input.txt");
        File.WriteAllText(path, text);
        return path;
    }
}
