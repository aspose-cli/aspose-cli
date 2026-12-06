using System.Text.Json.Nodes;
using Aspose.Cells;
using Aspose.Cells.Drawing;
using Xunit;

namespace Aspose.Cli.Product.Cells.Tests;

/// <summary>
/// The files a workbook names: a linked picture the engine draws is supplied only from beneath
/// the input's folder, and nothing is fetched over the network.
/// </summary>
public sealed class CellsResourceTests : IDisposable
{
    private readonly TempWorkspace _workspace = new();

    [Fact]
    public void LinkedPicture_BesideTheInput_IsSupplied()
    {
        File.WriteAllBytes(_workspace.File("logo.png"), ResourceHttpServer.Image);
        WriteLinked("linked.xlsx", _workspace.File("logo.png"));

        CliResult converted = _workspace.Run("cells", "convert", "linked.xlsx", "--to", "pdf");

        Assert.True(converted.ExitCode == 0, converted.StdErr);
        Assert.DoesNotContain("REMOTE_RESOURCES_BLOCKED", converted.StdOut, StringComparison.Ordinal);
    }

    /// <summary>
    /// The engine gives a linked picture's target as a path, its escapes decoded once: the picture
    /// supplied is the file of that name, whose name keeps the '%' or '#' the path holds.
    /// </summary>
    [Theory]
    [InlineData("p%2520q.png", "p%20q.png")]
    [InlineData("a%23b.png", "a#b.png")]
    public void LinkedPicture_IsTheFileItsPathNames(string target, string file)
    {
        File.WriteAllBytes(_workspace.File(file), ResourceHttpServer.Image);
        WriteLinked("linked.xlsx", target);

        CliResult converted = _workspace.Run("cells", "convert", "linked.xlsx", "--to", "pdf");

        Assert.True(converted.ExitCode == 0, converted.StdErr);
        Assert.DoesNotContain("REMOTE_RESOURCES_BLOCKED", converted.StdOut, StringComparison.Ordinal);
    }

    /// <summary>
    /// The input folder's file URI names the folder whole, so a picture beside a workbook in a
    /// folder whose name holds an escape is the file beside it, and not one outside the folder.
    /// </summary>
    [Theory]
    [InlineData("in%41")]
    [InlineData("in%E4%B8%AD")]
    public void LinkedPicture_InAFolderWhoseNameHoldsAnEscape_IsTheFileBesideIt(string folder)
    {
        Directory.CreateDirectory(_workspace.File(folder));
        File.WriteAllBytes(_workspace.File(Path.Combine(folder, "logo.png")), ResourceHttpServer.Image);
        WriteLinked(Path.Combine(folder, "linked.xlsx"), "logo.png");

        CliResult converted = _workspace.Run("cells", "convert", Path.Combine(folder, "linked.xlsx"), "--to", "pdf", "--out", "linked.pdf");

        Assert.True(converted.ExitCode == 0, converted.StdErr);
        Assert.DoesNotContain("REMOTE_RESOURCES_BLOCKED", converted.StdOut, StringComparison.Ordinal);
    }

    [Fact]
    public void LinkedPicture_OutsideTheInputsFolder_IsLeftOutAndCounted()
    {
        using var outside = new TempDirectory();
        string picture = outside.File("logo.png");
        File.WriteAllBytes(picture, ResourceHttpServer.Image);
        WriteLinked("linked.xlsx", picture);

        CliResult converted = _workspace.Run("cells", "convert", "linked.xlsx", "--to", "pdf");

        Assert.True(converted.ExitCode == 0, converted.StdErr);
        Assert.Contains(JsonNode.Parse(converted.StdOut)!["warnings"]!.AsArray(),
            warning => warning!["code"]!.GetValue<string>() == "REMOTE_RESOURCES_BLOCKED");
    }

    [Fact]
    public async Task LinkedPicture_OverHttp_IsNotFetched()
    {
        await using var server = new ResourceHttpServer();
        WriteLinked("linked.xlsx", server.Url + "/logo.png");

        CliResult rendered = _workspace.Run("cells", "render", "linked.xlsx", "--sheet", "Data", "--out", "linked.png");

        Assert.True(rendered.ExitCode == 0, rendered.StdErr);
        Assert.Equal(0, server.RequestCount);
    }

    /// <summary>
    /// Each linked picture the CLI does not let the engine read is left out and named in the
    /// loader's warning, the picture beside the workbook is read and not named, and nothing is fetched.
    /// </summary>
    [Fact]
    public async Task LinkedPictures_ThatAreNotRead_AreLeftOutAndNamed()
    {
        await using var server = new ResourceHttpServer();
        string folder = _workspace.File("book");
        UnreadReferences.WriteFiles(folder);
        WriteLinked(Path.Combine("book", "linked.xlsx"), [.. UnreadReferences.References(server.Url)]);

        CliResult converted = _workspace.Run("cells", "convert", Path.Combine(folder, "linked.xlsx"), "--to", "pdf", "--out", Path.Combine(folder, "linked.pdf"));

        Assert.True(server.RequestCount == 0, string.Join("; ", server.Requests));
        UnreadReferences.AssertLeftOutAndNamed(converted, warnings: 1);
    }

    [Theory]
    [InlineData("ods", "FORMAT_UNSUPPORTED")]
    [InlineData("html", "FORMAT_UNSUPPORTED")]
    [InlineData("mhtml", "FORMAT_UNSUPPORTED")]
    public void Read_OfAFormatCellsOnlyWrites_IsRefused(string format, string code)
    {
        CliResult written = _workspace.Run("cells", "create", "book.xlsx");
        Assert.True(written.ExitCode == 0, written.StdErr);
        CliResult converted = _workspace.Run("cells", "convert", "book.xlsx", "--to", format, "--out", "page." + format);
        Assert.True(converted.ExitCode == 0, converted.StdErr);

        CliResult refused = _workspace.Run("cells", "read", "page." + format);

        Assert.NotEqual(0, refused.ExitCode);
        Assert.Equal(code, JsonNode.Parse(refused.StdErr)!["error"]!["code"]!.GetValue<string>());
    }

    private void WriteLinked(string name, params string[] sources)
    {
        using var workbook = new Workbook();
        Worksheet sheet = workbook.Worksheets[0];
        sheet.Name = "Data";
        sheet.Cells["A1"].PutValue("Linked picture");
        for (int index = 0; index < sources.Length; index++)
        {
            using var image = new MemoryStream(ResourceHttpServer.Image, writable: false);
            Picture picture = sheet.Pictures[sheet.Pictures.Add(2 + (index * 3), 1, image)];
            picture.SourceFullName = sources[index];
            picture.IsLink = true;
        }

        workbook.Save(_workspace.File(name), SaveFormat.Xlsx);
    }

    public void Dispose() => _workspace.Dispose();
}
