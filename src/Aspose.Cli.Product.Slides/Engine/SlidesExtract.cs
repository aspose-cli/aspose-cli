using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Extraction;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.Licensing;
using Aspose.Cli.Sdk.Results;
using Aspose.Cli.Sdk.Tables;
using Aspose.Slides;

namespace Aspose.Cli.Product.Slides.Engine;

/// <summary>Bounded extraction of the media a presentation embeds, byte for byte.</summary>
internal static class SlidesExtract
{
    internal static SlidesExtractResult Run(SlidesSession session, SlidesExtractRequest request)
    {
        LicenseState state = session.Outputs.License;
        var log = new EngineWarningLog();
        using LoadedPresentation loaded = session.Loader.OpenTable(request.Input, request.Password, log);
        IReadOnlyList<int>? slides = request.Slides?.Resolve(loaded.Presentation.Slides.Count, ErrorCodes.AddressNotFound, "slide");
        // Media is copied as the presentation stores it.
        using ExtractionGuard guard = session.Outputs.BeginExtraction(request.Output, ExtractionContent.EmbeddedFiles);
        var items = new List<SlidesExtractedOutput>();
        ExtractMedia(loaded.Presentation, slides, guard, items);
        loaded.Resources.ThrowIfFailed();
        guard.Commit();
        return new SlidesExtractResult
        {
            Input = FileObjects.Input(request.Input, loaded.FormatId, loaded),
            What = request.What,
            Outputs = items,
            EngineWarnings = log.Warnings.Count == 0 ? null : log.Warnings,
            License = EnvelopeParts.License(state),
            Warnings = loaded.Resources.Warning is { } omitted ? [omitted] : null,
        };
    }
    /// <summary>
    /// Extracts embedded media, each file named media.&lt;kind&gt;.N, N the item's position in the
    /// engine's collection of its kind, and an image by its address, image/N, too. With a slide
    /// selection only the media those slides show (pictures, picture fills, backgrounds, audio and
    /// video) is extracted, by the same positions.
    /// </summary>
    private static void ExtractMedia(
        Presentation presentation,
        IReadOnlyList<int>? slides,
        ExtractionGuard guard,
        List<SlidesExtractedOutput> items)
    {
        HashSet<object>? shown = slides is null ? null : ShownMedia(presentation, slides);
        void Add(object media, string kind, int position, string? contentType, Func<byte[]> read, string? at = null)
        {
            if (shown?.Contains(media) != false)
            {
                items.Add(new SlidesExtractedOutput(FileObjects.Companion(guard.StageAllBytes($"media.{kind}.{position}{ContentExtension(contentType, ".bin")}", read())))
                {
                    At = at,
                });
            }
        }

        for (int position = 0; position < presentation.Images.Count; position++)
        {
            IPPImage image = presentation.Images[position];
            Add(image, "image", position, image.ContentType, () => image.BinaryData, $"image/{position}");
        }

        for (int position = 0; position < presentation.Audios.Count; position++)
        {
            IAudio audio = presentation.Audios[position];
            Add(audio, "audio", position, audio.ContentType, () => audio.BinaryData);
        }

        for (int position = 0; position < presentation.Videos.Count; position++)
        {
            IVideo video = presentation.Videos[position];
            Add(video, "video", position, video.ContentType, () => video.BinaryData);
        }
    }

    /// <summary>
    /// The media the slides show, each once: the pictures, picture fills and own background of each
    /// slide, a group's included, and its audio and video, but not what its layout or master shows.
    /// </summary>
    internal static HashSet<object> ShownMedia(Presentation presentation, IReadOnlyList<int> slides)
    {
        var shown = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (int number in slides)
        {
            ISlide slide = presentation.Slides[number - 1];
            AddPicture(shown, slide.Background.FillFormat);
            foreach (IShape shape in slide.Shapes)
            {
                AddShown(shown, shape);
            }
        }

        return shown;
    }

    private static void AddShown(HashSet<object> shown, IShape shape)
    {
        if (shape is IGroupShape group)
        {
            foreach (IShape child in group.Shapes)
            {
                AddShown(shown, child);
            }
        }
        else if (shape is ITable table)
        {
            foreach (IRow row in table.Rows)
            {
                foreach (ICell cell in row)
                {
                    AddPicture(shown, cell.CellFormat.FillFormat);
                }
            }
        }

        if (shape is IAudioFrame { EmbeddedAudio: { } audio })
        {
            shown.Add(audio);
        }

        if (shape is IVideoFrame { EmbeddedVideo: { } video })
        {
            shown.Add(video);
        }

        // Audio and video frames inherit from IPictureFrame for their poster image.
        if (shape is IPictureFrame { PictureFormat.Picture.Image: { } image })
        {
            shown.Add(image);
        }

        AddPicture(shown, shape.FillFormat);
    }

    private static void AddPicture(HashSet<object> shown, IFillFormat? fill)
    {
        if (fill is { FillType: FillType.Picture, PictureFillFormat.Picture.Image: { } image })
        {
            shown.Add(image);
        }
    }

    private static string ContentExtension(string? contentType, string fallback) =>
        contentType?.ToLowerInvariant() switch
        {
            "image/png" => ".png",
            "image/jpeg" => ".jpg",
            "image/gif" => ".gif",
            "image/bmp" => ".bmp",
            "image/tiff" => ".tiff",
            "image/svg+xml" => ".svg",
            "image/x-emf" => ".emf",
            "image/x-wmf" => ".wmf",
            "audio/mpeg" => ".mp3",
            "audio/wav" or "audio/x-wav" => ".wav",
            "audio/x-ms-wma" => ".wma",
            "video/mp4" => ".mp4",
            "video/mpeg" => ".mpeg",
            "video/x-ms-wmv" => ".wmv",
            "video/avi" => ".avi",
            _ => fallback,
        };
}
