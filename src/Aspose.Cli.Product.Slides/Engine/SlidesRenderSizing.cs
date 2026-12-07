using System.Drawing;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.Rendering;
using Aspose.Slides;

namespace Aspose.Cli.Product.Slides.Engine;

/// <summary>The size or scale slides are rendered at and the raster budget the rendered size must fit.</summary>
internal static class SlidesRenderSizing
{
    /// <summary>The scale of a render at <c>--dpi</c>, or at the default resolution.</summary>
    internal static float DpiScale(SlidesRenderRequest request) =>
        (request.Dpi ?? RenderPixelGuard.DefaultDpi) / 72f;

    /// <summary>
    /// The pixel size of a render at an exact <c>--width</c>, passed to the engine as a size rather
    /// than a scale: the engine truncates width times a scale, so a scale can lose a pixel.
    /// </summary>
    internal static Size ExactSize(Presentation presentation, int width)
    {
        SizeF slide = presentation.SlideSize.Size;

        // The height keeps the slide's proportion, rounded down as the engine rounds a scaled
        // render, and is at least one pixel, the smallest image the engine draws.
        int height = (int)Math.Max(1, Math.Floor(width * (double)slide.Height / slide.Width));
        return new Size(width, height);
    }

    internal static void EnsureRasterFits(
        ResourceBudgetLedger resourceBudgets,
        long width,
        long height,
        int? dpi) =>
        RenderPixelGuard.EnsureFits(
            resourceBudgets,
            width,
            height,
            dpi);
}
