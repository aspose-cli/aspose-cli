namespace Aspose.Cli.Sdk.Contracts;

/// <summary>
/// Describes a file a command read as the value of one of its options, such as the template or
/// the content a file is created from: its path, format, size and encryption, and the option.
/// </summary>
/// <remarks>
/// Products build it only with <c>FileObjects.Sources</c>, which makes the path absolute, takes
/// the size from the stream the engine read the file from and keeps the order of the command line.
/// </remarks>
[SchemaId("source-input")]
public sealed record SourceInput
{
    /// <summary>Absolute path of the file.</summary>
    public required string Path { get; init; }

    /// <summary>Format id the file was read as, e.g. <c>md</c>.</summary>
    public required string Format { get; init; }

    /// <summary>File size in bytes.</summary>
    [Minimum(0)]
    public required long SizeBytes { get; init; }

    /// <summary><c>true</c> when the engine reports the file encrypted, also a PDF with only an owner password, which opens without one.</summary>
    public required bool Encrypted { get; init; }

    /// <summary>The option that named the file, e.g. <c>--template</c>.</summary>
    [MinLength(1)]
    public required string Option { get; init; }
}
