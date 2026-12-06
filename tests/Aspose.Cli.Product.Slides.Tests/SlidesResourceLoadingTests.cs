using System.IO.Compression;
using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Tables;
using Aspose.Slides;
using Aspose.Slides.Export;
using Xunit;

namespace Aspose.Cli.Product.Slides.Tests;

/// <summary>A presentation that links external media never makes the CLI reach the network.</summary>
public sealed class SlidesResourceLoadingTests
{
    // Authoring a link makes the SDK itself try the address, so the deck names an address
    // nothing listens on and only its saved relationships are pointed at the counting server.
    private const string Unreachable = "http://127.0.0.1:9";

    [Fact]
    public async Task LinkedPictureAndVideo_AreNeverFetchedWhileReadingEditingRenderingOrConverting()
    {
        using var fixture = new SlidesEngineFixture();
        await using var server = new ResourceHttpServer();
        string input = fixture.File("linked.pptx");
        using (var presentation = new Presentation())
        {
            ISlide slide = presentation.Slides[0];
            IPPImage image = presentation.Images.AddImage(ResourceHttpServer.Image);
            IPictureFrame picture = slide.Shapes.AddPictureFrame(ShapeType.Rectangle, 20, 20, 120, 120, image);
            picture.PictureFormat.Picture.LinkPathLong = $"{Unreachable}/linked.png";
            slide.Shapes.AddVideoFrame(200, 20, 160, 120, $"{Unreachable}/clip.mp4");
            presentation.Save(input, SaveFormat.Pptx);
        }
        Assert.True(Relink(input, Unreachable, server.Url) >= 2, "The deck must keep both external links.");

        SlidesReadResult read = SlidesRead.Run(fixture.Session, new TableReadRequest { Input = input });
        SlidesEditResult edited = SlidesEdit.Run(fixture.Session, new TableEditRequest
        {
            Input = input,
            Batch = TestBatch.Parse([new JsonObject { ["set"] = "presentation", ["props"] = new JsonObject { ["title"] = "Linked" } }]),
            Output = new EditOutput(fixture.File("linked.edited.pptx")),
        });
        SlidesRenderResult rendered = SlidesExport.Render(fixture.Session, new SlidesRenderRequest
        {
            Input = input,
            Output = TestOutput.At(fixture.File("slide.png"), format: "png"),
        });
        SlidesConvertResult converted = SlidesExport.Convert(fixture.Session, new SlidesConvertRequest
        {
            Input = input,
            Output = TestOutput.At(fixture.File("linked.pdf"), format: "pdf"),
        });

        Assert.True(server.RequestCount == 0, string.Join("; ", server.Requests));
        Assert.Equal(
            ["IPictureFrame", "IVideoFrame"],
            read.Objects.Where(static item => item.Kind == "shape").Select(static item => item.Props["type"]!.GetValue<string>()).Where(static type => type != "IAutoShape"));
        // An edit leaves a link it did not load a link.
        Assert.True(Links(fixture.File("linked.edited.pptx"), server.Url) >= 2, "The edited deck must keep both external links.");
        Assert.Contains(edited.Warnings ?? [], IsOmission);
        Assert.All(rendered.Outputs, static item => Assert.True(item.SizeBytes > 0));
        Assert.All(converted.Outputs, static output => Assert.True(new FileInfo(output.Path).Length > 0));
        // Output that needed the linked picture discloses that it was left out.
        Assert.Contains(rendered.Warnings!, IsOmission);
        Assert.Contains(converted.Warnings!, IsOmission);
    }

    [Fact]
    public void LinkedPictureBesideTheDeck_IsSuppliedAndOneOutsideItIsOmitted()
    {
        using var fixture = new SlidesEngineFixture();
        string directory = Directory.CreateDirectory(fixture.File("deck")).FullName;
        string input = Path.Combine(directory, "local.pptx");
        File.WriteAllBytes(Path.Combine(directory, "beside.png"), ResourceHttpServer.Image);
        File.WriteAllBytes(fixture.File("outside.png"), ResourceHttpServer.Image);
        using (var presentation = new Presentation())
        {
            ISlide slide = presentation.Slides[0];
            IPPImage image = presentation.Images.AddImage(ResourceHttpServer.Image);
            slide.Shapes.AddPictureFrame(ShapeType.Rectangle, 20, 20, 120, 120, image)
                .PictureFormat.Picture.LinkPathLong = "beside.png";
            presentation.Save(input, SaveFormat.Pptx);
        }

        SlidesRenderResult beside = SlidesExport.Render(fixture.Session, new SlidesRenderRequest
        {
            Input = input,
            Output = TestOutput.At(fixture.File("beside.png"), format: "png"),
        });
        Assert.DoesNotContain(beside.Warnings ?? [], IsOmission);

        using (var presentation = new Presentation(input))
        {
            ((IPictureFrame)presentation.Slides[0].Shapes[0]).PictureFormat.Picture.LinkPathLong = "../outside.png";
            presentation.Save(input, SaveFormat.Pptx);
        }
        SlidesRenderResult outside = SlidesExport.Render(fixture.Session, new SlidesRenderRequest
        {
            Input = input,
            Output = TestOutput.At(fixture.File("outside-render.png"), format: "png"),
        });
        Assert.Contains(outside.Warnings!, IsOmission);
    }

    /// <summary>
    /// Each linked picture the CLI does not let the engine read is left out and named in the
    /// loader's warning, the picture beside the deck is read and not named, and nothing is fetched.
    /// </summary>
    [Fact]
    public async Task LinkedPictures_ThatAreNotRead_AreLeftOutAndNamed()
    {
        using var workspace = new TempWorkspace();
        await using var server = new ResourceHttpServer();
        string folder = workspace.File("deck");
        UnreadReferences.WriteFiles(folder);
        string input = Path.Combine(folder, "linked.pptx");
        using (var presentation = new Presentation())
        {
            IPPImage image = presentation.Images.AddImage(ResourceHttpServer.Image);
            int left = 0;
            foreach (string target in UnreadReferences.References(Unreachable))
            {
                presentation.Slides[0].Shapes.AddPictureFrame(ShapeType.Rectangle, left += 40, 20, 30, 30, image)
                    .PictureFormat.Picture.LinkPathLong = target;
            }

            presentation.Save(input, SaveFormat.Pptx);
        }
        Assert.Equal(1, Relink(input, Unreachable, server.Url));

        CliResult converted = workspace.Run("slides", "convert", input, "--to", "pdf", "--out", Path.Combine(folder, "linked.pdf"));

        Assert.True(server.RequestCount == 0, string.Join("; ", server.Requests));
        UnreadReferences.AssertLeftOutAndNamed(converted, warnings: 1);
    }

    /// <summary>
    /// The input folder's file URI names the folder whole, so a picture beside a deck in a folder
    /// whose name holds an escape is the file beside it, and not one outside the folder.
    /// </summary>
    [Fact]
    public void LinkedPicture_InAFolderWhoseNameHoldsAnEscape_IsTheFileBesideIt()
    {
        using var fixture = new SlidesEngineFixture();
        string directory = Directory.CreateDirectory(fixture.File("deck%41")).FullName;
        string input = Path.Combine(directory, "local.pptx");
        File.WriteAllBytes(Path.Combine(directory, "beside.png"), ResourceHttpServer.Image);
        LinkPicture(input, "beside.png");

        SlidesRenderResult rendered = SlidesExport.Render(fixture.Session, new SlidesRenderRequest
        {
            Input = input,
            Output = TestOutput.At(fixture.File("beside-render.png"), format: "png"),
        });

        Assert.DoesNotContain(rendered.Warnings ?? [], IsOmission);
    }

    /// <summary>
    /// The engine gives a picture's file: target as a Windows path, its escapes decoded: the
    /// picture supplied is the file of that name, whose name keeps the escape the path holds.
    /// </summary>
    [Fact]
    public void LinkedPicture_OfAFileUri_IsTheFileItsPathNames()
    {
        using var fixture = new SlidesEngineFixture();
        string input = fixture.File("local.pptx");
        File.WriteAllBytes(fixture.File("x%41.png"), ResourceHttpServer.Image);
        LinkPicture(input, "placeholder.png");
        string target = "file:///" + fixture.File("x%41.png").Replace('\\', '/').Replace("%", "%25", StringComparison.Ordinal);
        Assert.Equal(1, Relink(input, "placeholder.png", target));

        SlidesRenderResult rendered = SlidesExport.Render(fixture.Session, new SlidesRenderRequest
        {
            Input = input,
            Output = TestOutput.At(fixture.File("render.png"), format: "png"),
        });

        Assert.DoesNotContain(rendered.Warnings ?? [], IsOmission);
    }

    /// <summary>Writes a deck with one picture linked to <paramref name="target"/>.</summary>
    private static void LinkPicture(string input, string target)
    {
        using var presentation = new Presentation();
        IPPImage image = presentation.Images.AddImage(ResourceHttpServer.Image);
        presentation.Slides[0].Shapes.AddPictureFrame(ShapeType.Rectangle, 20, 20, 120, 120, image)
            .PictureFormat.Picture.LinkPathLong = target;
        presentation.Save(input, SaveFormat.Pptx);
    }

    private static bool IsOmission(Warning warning) =>
        warning.Code == WarningCodes.RemoteResourcesBlocked && warning.AffectsCompleteness;

    /// <summary>How many times the relationships of a package name <paramref name="origin"/>.</summary>
    private static int Links(string package, string origin)
    {
        using ZipArchive archive = ZipFile.OpenRead(package);
        int count = 0;
        foreach (ZipArchiveEntry entry in archive.Entries.Where(static entry => entry.FullName.EndsWith(".rels", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(entry.Open());
            string xml = reader.ReadToEnd();
            count += (xml.Length - xml.Replace(origin, string.Empty, StringComparison.Ordinal).Length) / origin.Length;
        }

        return count;
    }

    /// <summary>Points the external relationships of a package at another origin; returns how many changed.</summary>
    private static int Relink(string package, string from, string to)
    {
        int changed = 0;
        using ZipArchive archive = ZipFile.Open(package, ZipArchiveMode.Update);
        foreach (ZipArchiveEntry entry in archive.Entries.Where(static entry => entry.FullName.EndsWith(".rels", StringComparison.Ordinal)).ToArray())
        {
            string xml;
            using (var reader = new StreamReader(entry.Open()))
            {
                xml = reader.ReadToEnd();
            }
            int count = (xml.Length - xml.Replace(from, string.Empty, StringComparison.Ordinal).Length) / from.Length;
            if (count == 0)
            {
                continue;
            }
            changed += count;
            using var writer = new StreamWriter(entry.Open());
            writer.BaseStream.SetLength(0);
            writer.Write(xml.Replace(from, to, StringComparison.Ordinal));
        }
        return changed;
    }
}
