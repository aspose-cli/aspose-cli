using Aspose.Cli.Sdk.Errors;

namespace Aspose.Cli.Product.Slides.Engine;

/// <summary>The slides a range selects.</summary>
internal static class SlidesSlideSelection
{
    /// <summary>The slide numbers, from 1, a range selects; a presentation without slides has none to select.</summary>
    internal static IReadOnlyList<int> ResolveSlideRange(PageRange range, int slideCount) =>
        range.Resolve(slideCount, ErrorCodes.AddressNotFound, "slide");
}
