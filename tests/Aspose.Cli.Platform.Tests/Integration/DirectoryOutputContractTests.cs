using System.Text.Json.Nodes;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.IntegrationTests;

/// <summary>
/// Every command that writes a set of files into <c>--out-dir</c> creates that directory: a
/// directory already there, even an empty one, or a file at its path is refused with
/// <c>OUTPUT_EXISTS</c> and stays as it was, and <c>--overwrite</c> is no option of the command.
/// </summary>
public sealed class DirectoryOutputContractTests
{
    /// <summary>
    /// A deck with two different pictures: two renders of a blank slide at different resolutions, each
    /// added as a picture frame.
    /// </summary>
    private static readonly string[][] SlidesWithTwoPictures =
    [
        ["slides", "create", "blank.pptx"],
        ["slides", "render", "blank.pptx", "--slides", "1", "--dpi", "36", "--out", "a.png"],
        ["slides", "render", "blank.pptx", "--slides", "1", "--dpi", "48", "--out", "b.png"],
        ["slides", "edit", "blank.pptx", "--out", "input.pptx", "--ops", """
            {"ops":[
              {"add":"pictureFrame","in":"slide/256","args":{"image":"a.png","shapeType":"Rectangle","x":10,"y":10,"width":40,"height":30}},
              {"add":"pictureFrame","in":"slide/256","args":{"image":"b.png","shapeType":"Rectangle","x":60,"y":10,"width":60,"height":45}}
            ]}
            """],
    ];

    /// <summary>
    /// A document with two different pictures: the two renders of a blank slide, each added at the
    /// end of the last paragraph of the engine's new document, which read gives.
    /// </summary>
    private static readonly string[][] WordsWithTwoPictures =
    [
        .. SlidesWithTwoPictures[..3],
        ["words", "create", "input.docx"],
        ["words", "edit", "input.docx", "--in-place", "--ops", """
            {"ops":[
              {"add":"image","in":"section/0/body/paragraph/0","args":{"image":"a.png"}},
              {"add":"image","in":"section/0/body/paragraph/0","args":{"image":"b.png"}}
            ]}
            """],
    ];

    private static readonly Dictionary<string, (string[][] Create, string[] Publish)> Cases = new(StringComparer.Ordinal)
    {
        ["pdf split"] = ([["pdf", "convert", "content.html", "--out", "input.pdf"]],
            ["pdf", "split", "input.pdf", "--by", "pages", "--out-dir", "parts"]),
        ["pdf extract"] = ([["pdf", "convert", "content.html", "--out", "input.pdf"]],
            ["pdf", "extract", "input.pdf", "--what", "forms", "--form-format", "json", "--out-dir", "parts"]),
        ["words extract"] = (WordsWithTwoPictures,
            ["words", "extract", "input.docx", "--what", "images", "--out-dir", "parts"]),
        ["slides extract"] = (SlidesWithTwoPictures,
            ["slides", "extract", "input.pptx", "--what", "media", "--out-dir", "parts"]),
    };

    private static void Create(TempWorkspace workspace, string[][] steps)
    {
        foreach (string[] step in steps)
        {
            CliResult created = workspace.Run([.. step, "--output-format", "json"]);
            Assert.True(created.ExitCode == 0, created.StdErr);
        }
    }

    public static TheoryData<string> Commands => [.. Cases.Keys];

    [Category(TestCategory.Slow)]
    [Theory]
    [MemberData(nameof(Commands))]
    public void AnythingAtTheDirectoryIsRefusedAndKept(string command)
    {
        using var workspace = new TempWorkspace();
        File.WriteAllText(workspace.File("content.html"), "<html><body><p>Directory output fixture</p></body></html>");
        (string[][] create, string[] publish) = Cases[command];
        Create(workspace, create);
        CliResult first = workspace.Run([.. publish, "--output-format", "json"]);
        Assert.True(first.ExitCode == 0, first.StdErr);
        string[] published = Directory.GetFiles(workspace.File("parts"));
        Assert.NotEmpty(published);
        foreach (string file in published)
        {
            File.WriteAllText(file, "kept");
        }

        AssertExists(workspace.Run([.. publish, "--output-format", "json"]), workspace.File("parts"));
        Assert.Equal(published.Order(), Directory.GetFiles(workspace.File("parts")).Order());
        Assert.All(published, static file => Assert.Equal("kept", File.ReadAllText(file)));

        foreach (string file in published)
        {
            File.Delete(file);
        }

        AssertExists(workspace.Run([.. publish, "--output-format", "json"]), workspace.File("parts"));
        Assert.Empty(Directory.GetFileSystemEntries(workspace.File("parts")));

        Directory.Delete(workspace.File("parts"));
        File.WriteAllText(workspace.File("parts"), "a file");
        AssertExists(workspace.Run([.. publish, "--output-format", "json"]), workspace.File("parts"));
        Assert.Equal("a file", File.ReadAllText(workspace.File("parts")));

        File.Delete(workspace.File("parts"));
        CliResult overwrite = workspace.Run([.. publish, "--overwrite", "--output-format", "json"]);
        Assert.Equal(2, overwrite.ExitCode);
        Assert.Equal("USAGE_ERROR", JsonNode.Parse(overwrite.StdErr)!["error"]!["code"]!.GetValue<string>());
        Assert.False(Directory.Exists(workspace.File("parts")));
    }

    private static void AssertExists(CliResult result, string path)
    {
        Assert.Equal(5, result.ExitCode);
        JsonNode error = JsonNode.Parse(result.StdErr)!["error"]!;
        Assert.Equal("OUTPUT_EXISTS", error["code"]!.GetValue<string>());
        Assert.Equal(path, error["details"]!["path"]!.GetValue<string>());
    }

    /// <summary>
    /// A directory output named like a file of a format some command writes, such as
    /// <c>parts.pdf</c> or <c>images.png</c>, is refused before anything is created, with the
    /// name without that extension as the fix; a directory name with a dot in it that names no
    /// format still works.
    /// </summary>
    [Theory]
    [InlineData("pdf split input.pdf --by pages --out-dir parts.pdf", "--out-dir", "parts.pdf")]
    [InlineData("pdf extract input.pdf --what images --out-dir images.png", "--out-dir", "images.png")]
    public void ADirectoryNamedLikeAFile_IsRefused(string commandLine, string option, string directory)
    {
        using var workspace = new TempWorkspace();
        File.WriteAllText(workspace.File("content.html"), "<html><body><p>Directory output fixture</p></body></html>");
        CliResult created = workspace.Run("pdf", "convert", "content.html", "--out", "input.pdf", "--output-format", "json");
        Assert.True(created.ExitCode == 0, created.StdErr);

        CliResult result = workspace.Run([.. commandLine.Split(' '), "--output-format", "json"]);

        Assert.Equal(2, result.ExitCode);
        JsonNode error = JsonNode.Parse(result.StdErr)!["error"]!;
        Assert.Equal("OPTION_INVALID", error["code"]!.GetValue<string>());
        Assert.Equal(option, error["details"]!["option"]!.GetValue<string>());
        Assert.False(Directory.Exists(workspace.File(directory)));
        Assert.False(File.Exists(workspace.File(directory)));
    }

    [Theory]
    [InlineData("pdf split input.pdf --by pages --out-dir parts.v1")]
    public void ADirectoryNameWithADotNamingNoFormat_IsAccepted(string commandLine)
    {
        using var workspace = new TempWorkspace();
        File.WriteAllText(workspace.File("content.html"), "<html><body><p>Directory output fixture</p></body></html>");
        CliResult created = workspace.Run("pdf", "convert", "content.html", "--out", "input.pdf", "--output-format", "json");
        Assert.True(created.ExitCode == 0, created.StdErr);

        CliResult result = workspace.Run([.. commandLine.Split(' '), "--output-format", "json"]);

        Assert.True(result.ExitCode == 0, result.StdErr);
    }

    /// <summary>
    /// An extraction that finds nothing writes nothing: neither the directory nor the parents it
    /// would have created.
    /// </summary>
    [Theory]
    [InlineData("words create input.docx", "words extract input.docx --what images --out-dir parts/deep")]
    [InlineData("pdf convert content.html --out input.pdf", "pdf extract input.pdf --what images --out-dir parts/deep")]
    public void AnExtractionOfNothing_CreatesNoDirectory(string create, string extract)
    {
        using var workspace = new TempWorkspace();
        File.WriteAllText(workspace.File("content.html"), "<html><body><p>Directory output fixture</p></body></html>");
        CliResult created = workspace.Run([.. create.Split(' '), "--output-format", "json"]);
        Assert.True(created.ExitCode == 0, created.StdErr);

        CliResult result = workspace.Run([.. extract.Split(' '), "--output-format", "json"]);

        Assert.True(result.ExitCode == 0, result.StdErr);
        Assert.Empty(JsonNode.Parse(result.StdOut)!["outputs"]!.AsArray());
        Assert.False(Directory.Exists(workspace.File("parts")));
    }
}
