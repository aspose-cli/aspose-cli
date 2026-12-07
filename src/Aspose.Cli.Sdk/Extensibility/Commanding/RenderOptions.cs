using System.CommandLine;
using System.Globalization;
using Aspose.Cli.Sdk.Addressing;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Formats;
using Aspose.Cli.Sdk.Rendering;

namespace Aspose.Cli.Sdk.Extensibility.Commanding;

/// <summary>
/// The one <c>--dpi</c> option: the shared range and default of every raster output, and the
/// one decision that a vector output, such as svg, refuses a pixel size.
/// </summary>
public sealed class DpiOption
{
    private readonly Option<int> _dpi = new Option<int>("--dpi")
    {
        Description = "Raster resolution; refused for vector output such as svg.",
        DefaultValueFactory = _ => RenderPixelGuard.DefaultDpi,
    }.InRange(RenderPixelGuard.MinimumDpi, RenderPixelGuard.MaximumDpi);

    /// <summary>Creates the option.</summary>
    public DpiOption()
    {
        Options = [_dpi];
    }

    /// <summary>The option, for a product command's option list.</summary>
    public IReadOnlyList<Option> Options { get; }

    /// <summary>
    /// Returns the validated resolution of an output in <paramref name="format"/>. A vector
    /// format has no pixel size, so a typed <c>--dpi</c> is refused rather
    /// than ignored; the default resolution of a vector output is unused.
    /// </summary>
    /// <exception cref="CliException">
    /// <c>OPTION_INVALID</c> outside the shared range, or for a pixel size of a vector output.
    /// </exception>
    public int Read(ParseResult parse, FormatDescriptor format)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(format);
        if (!format.Raster && parse.GetResult(_dpi) is { Implicit: false })
        {
            throw CliErrors.OptionInvalid(
                _dpi.Name,
                $"{format.Id} output is vector and has no pixel size");
        }

        return parse.GetInRange(_dpi);
    }
}

/// <summary>
/// The shared part selection of a render command: the <see cref="PartRangeOption"/>
/// <c>--{part}s</c> for a product-supplied part noun. Omitting it renders every part; one run
/// renders at most <see cref="RenderSelection.MaximumParts"/>.
/// </summary>
public sealed class PartSelectionOptions
{
    private readonly PartRangeOption _range;

    /// <summary>Creates the option for a product-supplied part noun, such as <c>page</c>.</summary>
    public PartSelectionOptions(string part)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(part);
        _range = new PartRangeOption(part, string.Create(CultureInfo.InvariantCulture, $"every {part}; at most {RenderSelection.MaximumParts} per run"));
        Options = _range.Options;
    }

    /// <summary>The option, for a product command's option list.</summary>
    public IReadOnlyList<Option> Options { get; }

    /// <summary>
    /// The selected parts, or null when the option is omitted, which selects every part; the
    /// engine resolves them with <see cref="RenderSelection.Resolve"/>.
    /// </summary>
    /// <exception cref="CliException"><c>OPTION_INVALID</c> when the value is not a selection.</exception>
    public PageRange? Read(ParseResult parse) => _range.ReadRange(parse);
}
