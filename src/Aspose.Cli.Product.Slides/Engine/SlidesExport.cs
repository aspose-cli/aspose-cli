using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.Licensing;
using Aspose.Cli.Sdk.Results;
using Aspose.Cli.Sdk.Tables;
using Aspose.Slides;
using Aspose.Slides.Export;
using static Aspose.Cli.Product.Slides.Engine.SlidesRenderSizing;
using static Aspose.Cli.Product.Slides.Engine.SlidesResultParts;
using static Aspose.Cli.Product.Slides.Engine.SlidesSlideSelection;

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
        IReadOnlyList<int>? slides = request.Slides is null ? null : ResolveSlideRange(request.Slides, presentation.Slides.Count);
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
            Input = Source(request.Input, loaded),
            Outputs = [.. written.Select(static file => new SlidesConvertOutput(file))],
            Slides = request.Slides?.Text,
            EngineWarnings = log.Warnings.Count == 0 ? null : log.Warnings,
            License = EnvelopeParts.License(state),
            Warnings = InputWarnings(loaded),
        };
    }

    internal static SlidesRenderResult Render(SlidesSession session, SlidesRenderRequest request)
    {
        LicenseState state = session.Outputs.License;
        var log = new EngineWarningLog();
        using LoadedPresentation loaded = session.Loader.OpenTable(request.Input, request.Password, log);
        IReadOnlyList<int> slides = RenderSelection.Resolve(request.Slides, loaded.Presentation.Slides.Count, Sdk.Errors.ErrorCodes.AddressNotFound, "slide");
        log.During = "save";
        IReadOnlyList<SlidesSlideOutput> outputs = RenderImages(session, loaded, request, slides, log);
        return new SlidesRenderResult
        {
            Input = Source(request.Input, loaded),
            Outputs = outputs,
            Dpi = request.Output.Format.Raster ? request.Dpi : null,
            EngineWarnings = log.Warnings.Count == 0 ? null : log.Warnings,
            License = EnvelopeParts.License(state),
            Warnings = InputWarnings(loaded),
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
        float scale = RenderScale(request);
        if (request.Output.Format.Raster)
        {
            long width = (long)Math.Ceiling(presentation.SlideSize.Size.Width * scale);
            long height = (long)Math.Ceiling(presentation.SlideSize.Size.Height * scale);
            EnsureRasterFits(
                session.Budgets,
                width,
                height,
                request.Dpi);
        }

        ImageFormat? image = SlidesEngineFormats.SlideImageOf(request.Output.Format.Id);
        var options = new RenderingOptions { WarningCallback = new SlidesWarnings(log) };
        IReadOnlyList<PublishedFile> files = session.Outputs.WriteParts(request.Output, request.Directory, request.Input, slides, "slide", "--slides",
            (index, temp) =>
            {
                ISlide slide = presentation.Slides[slides[index] - 1];
                if (image is not { } bitmap)
                {
                    using FileStream stream = File.Create(temp);
                    slide.WriteAsSvg(stream);
                }
                else
                {
                    using IImage drawn = slide.GetImage(options, scale, scale);
                    using FileStream outputStream = File.Create(temp);
                    drawn.Save(outputStream, bitmap, quality: 92);
                }

                loaded.Resources.ThrowIfFailed();
            });
        return [.. slides.Select((number, index) => new SlidesSlideOutput(FileObjects.Output(files[index], request.Output.Format, encrypted: false)) { Slide = number })];
    }
}
