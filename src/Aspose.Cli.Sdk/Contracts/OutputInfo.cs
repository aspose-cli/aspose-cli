namespace Aspose.Cli.Sdk.Contracts;

/// <summary>Describes a file a command produced.</summary>
/// <remarks>
/// Products build it only with <c>FileObjects.Output</c>, which makes the path absolute and takes
/// the size from the file its publication wrote.
/// </remarks>
[SchemaId("output")]
public sealed record OutputInfo
{
    /// <summary>Absolute path of the produced file.</summary>
    public required string Path { get; init; }

    /// <summary>
    /// Format id of the produced file, e.g. <c>pdf</c>; for a companion file the engine writes
    /// beside it, such as a script of an HTML5 deck, the companion's file extension.
    /// </summary>
    public required string Format { get; init; }

    /// <summary>File size in bytes.</summary>
    [Minimum(0)]
    public required long SizeBytes { get; init; }

    /// <summary>
    /// <c>true</c> when the produced file is encrypted, as the engine saved it, also a PDF with
    /// only an owner password, which opens without one; omitted when its format cannot carry a password.
    /// </summary>
    public bool? Encrypted { get; init; }
}
