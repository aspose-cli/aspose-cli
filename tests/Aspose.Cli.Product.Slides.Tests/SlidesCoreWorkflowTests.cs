using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Tables;
using Aspose.Slides;
using Aspose.Slides.Export;
using Xunit;

namespace Aspose.Cli.Product.Slides.Tests;

public sealed class SlidesCoreWorkflowTests
{
    [Fact]
    public void CreateSearchAndExtract_CoverCoreArtifactFlows()
    {
        using var fixture = new SlidesEngineFixture();
        string presentation = fixture.File("briefing.pptx");

        SlidesCreateResult created = SlidesCreate.Run(fixture.Session, new SlidesCreateRequest
        {
            Output = TestOutput.At(presentation),
        });

        Assert.True(File.Exists(presentation));
        Assert.Equal(1, created.SlideCount);
        Assert.Empty(created.Inputs);

        string searchable = fixture.CreatePresentation("searchable.pptx", slides: 1);

        SlidesSearchResult search = SlidesSearch.Run(
            fixture.Session,
            new TableSearchRequest
            {
                Input = searchable,
                Query = new SearchQuery(TextSearch.Create("Slide", regex: false, caseSensitive: true), 1),
            });
        TableHit hit = Assert.Single(search.Hits);
        Assert.Equal("Slide", hit.Text);
        Assert.Equal("text", hit.Row);

        string media = fixture.File("media.pptx");
        using (var deck = new Presentation())
        {
            IPPImage image = deck.Images.AddImage(SlidesEngineFixture.Png(16));
            deck.Slides[0].Shapes.AddPictureFrame(ShapeType.Rectangle, 10, 10, 50, 50, image);
            deck.Slides[0].Shapes.AddAudioFrameEmbedded(100, 10, 50, 50, deck.Audios.AddAudio(new byte[64]));
            using var video = new MemoryStream(new byte[64]);
            deck.Slides[0].Shapes.AddVideoFrame(200, 10, 50, 50, deck.Videos.AddVideo(video, LoadingStreamBehavior.ReadStreamAndRelease));
            deck.Save(media, SaveFormat.Pptx);
        }

        SlidesExtractResult extracted = SlidesExtract.Run(
            fixture.Session,
            new SlidesExtractRequest
            {
                Input = media,
                Output = new ResolvedDirectory(fixture.File("media")),
                What = SlidesExtractKinds.Media,
            });

        // Each file is named by its item's position in the engine's collection of its kind, and an
        // image by the address read gives it too. The engine stores pictures of its own for the
        // audio and video frames.
        int images;
        using (var saved = new Presentation(media))
        {
            images = saved.Images.Count;
        }

        (string? At, string Name)[] expected =
        [
            .. Enumerable.Range(0, images).Select(static position => ((string?)$"image/{position}", $"media.image.{position}")),
            (null, "media.audio.0"),
            (null, "media.video.0"),
        ];
        Assert.Equal(expected, extracted.Outputs.Select(static item => (item.At, Path.GetFileNameWithoutExtension(item.Path))));
        Assert.All(extracted.Outputs, static item => Assert.True(File.Exists(item.Path)));
    }

    /// <summary>
    /// A search its hit budget cuts short names, in <c>window.next</c>, the <c>--skip</c> that
    /// continues it: the matches passed over and the hits returned.
    /// </summary>
    [Fact]
    public void Search_CutShort_NamesTheSkipThatContinuesIt()
    {
        using var fixture = new SlidesEngineFixture();
        string input = fixture.CreatePresentation("deck.pptx", slides: 3);

        SlidesSearchResult cut = SlidesSearch.Run(fixture.Session, Search(input, skip: 1));
        SlidesSearchResult last = SlidesSearch.Run(fixture.Session, Search(input, skip: 2));

        Assert.True(cut.Window.Truncated);
        Assert.Equal(new Dictionary<string, string> { ["skip"] = "2" }, cut.Window.Next);
        Assert.False(last.Window.Truncated);
        Assert.Null(last.Window.Next);

        static TableSearchRequest Search(string input, int skip) => new()
        {
            Input = input,
            Query = new SearchQuery(TextSearch.Create("Slide", regex: false, caseSensitive: true), 1, skip),
        };
    }

    /// <summary>An EMF and a WMF picture are written under the extension of the content type the engine gives them.</summary>
    [Fact]
    public void ExtractMedia_NamesAMetafileByItsContentType()
    {
        using var fixture = new SlidesEngineFixture();
        string input = fixture.File("metafiles.pptx");
        using (var deck = new Presentation())
        {
            using var emf = new MemoryStream();
            deck.Slides[0].WriteAsEmf(emf);
            byte[] wmf = Convert.FromHexString(
                "d7cdc69a000000000000640064006000000000007157010009000003" +
                "1e000000010007000000000007000000fc020000ff00000000000400" +
                "00002d01000007000000" + "1b0450005a000a000a0003000000" + "0000");
            foreach (byte[] picture in new[] { emf.ToArray(), wmf })
            {
                deck.Slides[0].Shapes.AddPictureFrame(ShapeType.Rectangle, 10, 10, 50, 50, deck.Images.AddImage(picture));
            }

            deck.Save(input, SaveFormat.Pptx);
        }

        SlidesExtractResult extracted = SlidesExtract.Run(fixture.Session, new SlidesExtractRequest
        {
            Input = input,
            Output = new ResolvedDirectory(fixture.File("media")),
            What = SlidesExtractKinds.Media,
        });

        Assert.Equal([".emf", ".wmf"], extracted.Outputs.Select(static item => Path.GetExtension(item.Path)).Order(StringComparer.Ordinal));
        Assert.Equal(["emf", "wmf"], extracted.Outputs.Select(static item => item.Format).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A WMA audio, and a WMV and an AVI video, are written under the extension of the content
    /// type the engine gives them, from the headers of their containers.
    /// </summary>
    [Fact]
    public void ExtractMedia_NamesAWindowsMediaOrAviFileByItsContentType()
    {
        using var fixture = new SlidesEngineFixture();
        string input = fixture.File("windows-media.pptx");
        byte[] asf = [.. Convert.FromHexString("3026B2758E66CF11A6D900AA0062CE6C"), .. new byte[200]];
        byte[] avi = [.. "RIFF"u8, .. BitConverter.GetBytes(400), .. "AVI LIST"u8, .. BitConverter.GetBytes(4), .. "hdrl"u8, .. new byte[380]];
        using (var deck = new Presentation())
        {
            deck.Slides[0].Shapes.AddAudioFrameEmbedded(10, 10, 50, 50, deck.Audios.AddAudio(asf));
            foreach (byte[] video in new[] { asf, avi })
            {
                using var stream = new MemoryStream(video);
                deck.Slides[0].Shapes.AddVideoFrame(10, 10, 50, 50, deck.Videos.AddVideo(stream, LoadingStreamBehavior.ReadStreamAndRelease));
            }

            deck.Save(input, SaveFormat.Pptx);
        }

        SlidesExtractResult extracted = SlidesExtract.Run(fixture.Session, new SlidesExtractRequest
        {
            Input = input,
            Output = new ResolvedDirectory(fixture.File("media")),
            What = SlidesExtractKinds.Media,
        });

        string[] media = [.. extracted.Outputs.Where(static item => item.At is null).Select(static item => item.Format).Order(StringComparer.Ordinal)];
        Assert.Equal(["avi", "wma", "wmv"], media);
    }

    [Fact]
    public void ExtractMedia_WithSlides_WritesOnlyTheMediaThoseSlidesShow()
    {
        using var fixture = new SlidesEngineFixture();
        string input = fixture.CreatePresentation("media.pptx", slides: 2);
        byte[] first = SlidesEngineFixture.Png(100);
        byte[] second = SlidesEngineFixture.Png(200);
        using (var deck = new Presentation(input))
        {
            IPPImage picture = deck.Images.AddImage(first);
            deck.Slides[0].Shapes.AddPictureFrame(ShapeType.Rectangle, 10, 10, 50, 50, picture);
            IPPImage background = deck.Images.AddImage(second);
            deck.Slides[1].Background.Type = BackgroundType.OwnBackground;
            deck.Slides[1].Background.FillFormat.FillType = FillType.Picture;
            deck.Slides[1].Background.FillFormat.PictureFillFormat.Picture.Image = background;
            deck.Save(input, SaveFormat.Pptx);
        }

        SlidesExtractResult all = SlidesExtract.Run(fixture.Session, new SlidesExtractRequest
        {
            Input = input,
            Output = new ResolvedDirectory(fixture.File("all")),
            What = SlidesExtractKinds.Media,
        });
        SlidesExtractResult selected = SlidesExtract.Run(fixture.Session, new SlidesExtractRequest
        {
            Input = input,
            Output = new ResolvedDirectory(fixture.File("selected")),
            What = SlidesExtractKinds.Media,
            Slides = PageRange.Parse("2"),
        });

        Assert.Equal(2, all.Outputs.Count);
        SlidesExtractedOutput item = Assert.Single(selected.Outputs);
        Assert.Equal("image/1", item.At);
        Assert.Equal(File.ReadAllBytes(all.Outputs[1].Path), File.ReadAllBytes(item.Path));
    }

    [Theory]
    [InlineData("pptx")]
    [InlineData("pdf")]
    [InlineData("gif")]
    [InlineData("md")]
    public void Convert_ProducesOneRepresentativeFromEachExporterFamily(string format)
    {
        using var fixture = new SlidesEngineFixture();
        string input = fixture.CreatePresentation("convert.pptx", slides: 2);
        string output = fixture.File("converted" + SlidesFormats.Definitions.ExtensionOf(format));

        SlidesConvertResult result = fixture.Disclosed(session => SlidesExport.Convert(
            session,
            new SlidesConvertRequest
            {
                Input = input,
                Output = TestOutput.At(output, format: format),
                Slides = PageRange.Parse("1"),
            }));

        SlidesConvertOutput artifact = Assert.Single(result.Outputs);
        Assert.Equal(format, artifact.Format);
        Assert.True(File.Exists(artifact.Path));
        Assert.True(artifact.SizeBytes > 0);
        if (fixture.LicenseState != Sdk.Licensing.LicenseState.Licensed)
        {
            Assert.Equal(LicenseModes.Evaluation, result.License?.Mode);
        }
    }
}
