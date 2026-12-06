using Aspose.Cli.Sdk.IO.Output;
using Xunit;

namespace Aspose.Cli.Sdk.Tests.IO;

/// <summary>
/// How the files of an output written in parts are named in its directory:
/// <c>&lt;stem&gt;.&lt;n&gt;.&lt;ext&gt;</c>, the number padded to the digits of the highest one.
/// </summary>
public sealed class ResolvedOutputPartTests
{
    [Fact]
    public void DirectoryParts_PadTheNumbersToTheDigitsOfTheHighest()
    {
        var directory = new ResolvedDirectory(Path.Combine(Path.GetTempPath(), "parts"));

        Assert.Equal(
            [Path.Combine(directory.Path, "report.003.png"), Path.Combine(directory.Path, "report.100.png")],
            directory.Parts("report", "png", [3, 100]));
        Assert.Throws<ArgumentOutOfRangeException>(() => directory.Parts("report", "png", [1, 0]));
    }

    [Fact]
    public void DirectoryParts_NameEachPartAfterTheStemInTheDirectory()
    {
        var directory = new ResolvedDirectory(Path.Combine(Path.GetTempPath(), "parts"));

        Assert.Equal(
            [Path.Combine(directory.Path, "report.1.pdf"), Path.Combine(directory.Path, "report.2.pdf")],
            directory.Parts("report", "pdf", [1, 2]));
        Assert.Equal(
            [Path.Combine(directory.Path, "report.1.docx")],
            directory.Parts("report", ".docx", [1]));
        Assert.Equal(
            [Path.Combine(directory.Path, "report.09.pdf"), Path.Combine(directory.Path, "report.10.pdf")],
            directory.Parts("report", "pdf", [9, 10]));
    }

    [Theory]
    [InlineData("a:b", "a-b")]
    [InlineData("  ", "untitled")]
    [InlineData("name.", "name")]
    public void DirectoryParts_ReplaceWhatAFileNameCannotHold(string stem, string expected)
    {
        var directory = new ResolvedDirectory(Path.GetTempPath());

        Assert.Equal([Path.Combine(directory.Path, $"{expected}.1.pdf")], directory.Parts(stem, "pdf", [1]));
    }
}
