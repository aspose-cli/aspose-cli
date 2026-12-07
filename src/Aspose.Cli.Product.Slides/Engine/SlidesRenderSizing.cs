using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.Rendering;

namespace Aspose.Cli.Product.Slides.Engine;

/// <summary>The scale slides are rendered at and the raster budget the rendered size must fit.</summary>
internal static class SlidesRenderSizing
{
    internal static float RenderScale(SlidesRenderRequest request) => request.Dpi / 72f;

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
