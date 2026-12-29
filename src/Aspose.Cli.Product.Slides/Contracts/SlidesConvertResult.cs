using System.Text.Json.Serialization;

namespace Aspose.Cli.Product.Slides.Contracts;

/// <summary>Result of <c>slides convert</c>: the file a presentation or its selected slides were converted to.</summary>
public sealed record SlidesConvertResult() : EngineResultEnvelope("convert-result")
{
    /// <summary>The converted presentation.</summary>
    [JsonPropertyOrder(-50)]
    public required InputInfo Input { get; init; }

    /// <summary>The written files: the one file the presentation was converted to, then any companion files its format needs, as HTML5's scripts, in the <c>--out-dir</c> directory.</summary>
    [JsonPropertyOrder(-49)]
    [MinItems(1)]
    public required IReadOnlyList<OutputInfo> Outputs { get; init; }

    /// <summary>The <c>--slides</c> selection that was converted, normalized; omitted when every slide was.</summary>
    public string? Slides { get; init; }

    /// <summary>The warnings Aspose.Slides reported while it loaded the presentation and wrote the output, as it reported them; omitted when there were none.</summary>
    public IReadOnlyList<EngineWarning>? EngineWarnings { get; init; }
}
