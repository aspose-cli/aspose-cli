using System.Text.Json.Serialization;

namespace Aspose.Cli.Product.Words.Contracts;

/// <summary>Result of <c>words convert</c>.</summary>
public sealed record WordsConvertResult() : EngineResultEnvelope("convert-result")
{
    /// <summary>The converted document.</summary>
    [JsonPropertyOrder(-50)]
    public required InputInfo Input { get; init; }

    /// <summary>The written files: the one file the document was converted to.</summary>
    [JsonPropertyOrder(-49)]
    [MinItems(1)]
    public required IReadOnlyList<OutputInfo> Outputs { get; init; }

    /// <summary>The 1-based pages the output holds, as <c>--pages</c> selected them; absent for every page.</summary>
    public string? Pages { get; init; }

    /// <summary>The warnings Aspose.Words reported, as it reported them; omitted when there were none.</summary>
    public IReadOnlyList<EngineWarning>? EngineWarnings { get; init; }
}
