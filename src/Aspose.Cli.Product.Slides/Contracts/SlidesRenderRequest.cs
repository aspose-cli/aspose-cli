using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.Rendering;

namespace Aspose.Cli.Product.Slides.Contracts;

/// <summary>Options for rendering one or more slides.</summary>
public sealed record SlidesRenderRequest
{
    /// <summary>The presentation the command reads.</summary>
    public required string Input { get; init; }
    /// <summary>The resolved output: its format, path and overwrite permission.</summary>
    public required ResolvedOutput Output { get; init; }

    /// <summary>
    /// The new directory <c>--out-dir</c> names, which takes an image of every slide selected;
    /// null to write the one slide selected to <see cref="Output"/>.
    /// </summary>
    public ResolvedDirectory? Directory { get; init; }
    /// <summary>The slides to render, or null for every slide.</summary>
    public PageRange? Slides { get; init; }
    /// <summary>Raster resolution in dots per inch; unused for a vector format.</summary>
    public int Dpi { get; init; } = RenderPixelGuard.DefaultDpi;
    public Secret? Password { get; init; }
}
