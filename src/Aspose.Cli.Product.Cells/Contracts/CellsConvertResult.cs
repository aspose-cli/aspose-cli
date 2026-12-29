using System.Text.Json.Serialization;

namespace Aspose.Cli.Product.Cells.Contracts;

/// <summary>Result of <c>cells convert</c>: the file a workbook, or CSV or TSV text, was converted to.</summary>
public sealed record CellsConvertResult() : EngineResultEnvelope("convert-result")
{
    /// <summary>The converted input file.</summary>
    [JsonPropertyOrder(-50)]
    public required InputInfo Input { get; init; }

    /// <summary>The written files: the one file the input was converted to.</summary>
    [JsonPropertyOrder(-49)]
    [MinItems(1)]
    public required IReadOnlyList<OutputInfo> Outputs { get; init; }

    /// <summary>The sheet names <c>--sheet</c> gave, as it gave them; omitted when it gave none.</summary>
    [MinItems(1)]
    public IReadOnlyList<string>? Sheets { get; init; }

    /// <summary>The warnings Aspose.Cells reported while it loaded the input and wrote the output, as it reported them; omitted when there were none.</summary>
    public IReadOnlyList<EngineWarning>? EngineWarnings { get; init; }
}
