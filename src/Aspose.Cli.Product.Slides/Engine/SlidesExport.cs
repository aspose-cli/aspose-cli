using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.Licensing;
using Aspose.Cli.Sdk.Rendering;
using Aspose.Cli.Sdk.Results;
using Aspose.Cli.Sdk.Tables;
using Aspose.Slides;
using Aspose.Slides.Export;

namespace Aspose.Cli.Product.Slides.Engine;

/// <summary>
/// Conversion and rendering of a presentation or selected slides: the engine's save and the
/// engine's slide images, with the engine's default options except those a command names.
/// </summary>
internal static class SlidesExport
{
    internal static SlidesConvertResult Convert(SlidesSession session, SlidesConvertRequest request)
    {
        LicenseState state = session.Outputs.License;
        var log = new EngineWarningLog();
        using LoadedPresentation loaded = session.Loader.OpenTable(request.Input, request.Password, log);
        Presentation presentation = loaded.Presentation;
        IReadOnlyList<int>? slides = request.Slides?.Resolve(presentation.Slides.Count, ErrorCodes.AddressNotFound, "slide");
        SaveFormat format = SlidesEngineFormats.SaveFormatOf(request.Output.Format.Id);
        OutputProtection protection = OutputProtection.For(request.Output.Format, request.EncryptPassword, loaded.Protection, request.Password);
        SlidesOutputProtection.Protect(presentation, protection);
        void Write(string temp)
        {
            log.During = "save";
            SlidesDocuments.Save(presentation, temp, format, slides, log);
            loaded.Resources.ThrowIfFailed();
        }

        // A format whose save writes files beside the output, such as HTML5's scripts, goes into a new directory with them.
        IReadOnlyList<OutputInfo> written = request.Directory is { } directory
            ? session.Outputs.WriteWithCompanions(directory, request.Output.Format, request.Input, protection.Encrypted, Write)
            : [session.Outputs.Write(request.Output, protection.Encrypted, Write)];
        return new SlidesConvertResult
        {
            Input = FileObjects.Input(request.Input, loaded.FormatId, loaded),
            Outputs = [.. written.Select(static file => new SlidesConvertOutput(file))],
            Slides = request.Slides?.Text,
            EngineWarnings = log.Warnings.Count == 0 ? null : log.Warnings,
            License = EnvelopeParts.License(state),
            Warnings = loaded.Resources.Warning is { } omitted ? [omitted] : null,
        };
    }

    internal static SlidesRenderResult Render(SlidesSession session, SlidesRenderRequest request)
    {
        LicenseState state = session.Outputs.License;
        var log = new EngineWarningLog();
        using LoadedPresentation loaded = session.Loader.OpenTable(request.Input, request.Password, log);
        IReadOnlyList<int> slides = RenderSelection.Resolve(request.Slides, loaded.Presentation.Slides.Count, ErrorCodes.AddressNotFound, "slide");
        log.During = "save";
        IReadOnlyList<SlidesSlideOutput> outputs = RenderImages(session, loaded, request, slides, log);
        return new SlidesRenderResult
        {
            Input = FileObjects.Input(request.Input, loaded.FormatId, loaded),
            Outputs = outputs,
            Dpi = request.Output.Format.Raster ? request.Dpi : null,
            EngineWarnings = log.Warnings.Count == 0 ? null : log.Warnings,
            License = EnvelopeParts.License(state),
            Warnings = loaded.Resources.Warning is { } omitted ? [omitted] : null,
        };
    }

    private static List<SlidesSlideOutput> RenderImages(
        SlidesSession session,
        LoadedPresentation loaded,
        SlidesRenderRequest request,
        IReadOnlyList<int> slides,
        EngineWarningLog log)
    {
        Presentation presentation = loaded.Presentation;
        float scale = request.Dpi / 72f;
        if (request.Output.Format.Raster)
        {
            long width = (long)Math.Ceiling(presentation.SlideSize.Size.Width * scale);
            long height = (long)Math.Ceiling(presentation.SlideSize.Size.Height * scale);
            RenderPixelGuard.EnsureFits(
                session.Budgets,
                width,
                height,
                request.Dpi);
        }

        ImageFormat? image = SlidesEngineFormats.SlideImageOf(request.Output.Format.Id);
        var warnings = new SlidesWarnings(log);
        var options = new RenderingOptions { WarningCallback = warnings };
        IReadOnlyList<PublishedFile> files = session.Outputs.WriteParts(request.Output, request.Directory, request.Input, slides, "slide", "--slides",
            (index, temp) =>
            {
                ISlide slide = presentation.Slides[slides[index] - 1];
                if (image is not { } bitmap)
                {
                    using FileStream stream = File.Create(temp);
                    slide.WriteAsSvg(stream, new SVGOptions { WarningCallback = warnings });
                }
                else
                {
                    using IImage drawn = slide.GetImage(options, scale, scale);
                    using FileStream outputStream = File.Create(temp);
                    drawn.Save(outputStream, bitmap);
                }

                loaded.Resources.ThrowIfFailed();
            });
        return [.. slides.Select((number, index) => new SlidesSlideOutput(FileObjects.Output(files[index], request.Output.Format, encrypted: false)) { Slide = number })];
    }
}
