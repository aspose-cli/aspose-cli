namespace Aspose.Cli.Sdk.Contracts;

/// <summary>Describes a file a command read.</summary>
/// <remarks>
/// Products build it only with <c>FileObjects.Input</c>, which makes the path absolute and reads
/// the size from the file itself.
/// </remarks>
[SchemaId("input")]
public sealed record InputInfo
{
    /// <summary>Absolute path of the file.</summary>
    public required string Path { get; init; }

    /// <summary>Detected format id, e.g. <c>xlsx</c>.</summary>
    public required string Format { get; init; }

    /// <summary>File size in bytes.</summary>
    [Minimum(0)]
    public required long SizeBytes { get; init; }

    /// <summary><c>true</c> when the engine reports the file encrypted, also a PDF with only an owner password, which opens without one.</summary>
    public required bool Encrypted { get; init; }
}
