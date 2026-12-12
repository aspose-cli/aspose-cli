namespace Aspose.Cli.Sdk.Contracts;

/// <summary>
/// One file of an output written as several files, the item of a flat <c>outputs</c> list:
/// <c>{&lt;unit&gt;?, path, format, sizeBytes, encrypted?}</c>. A product derives one record per
/// unit, such as a page, that declares only the unit member, and builds it from the
/// <see cref="OutputInfo"/> <c>FileObjects.Output</c> describes; the record may be inherited
/// across assemblies.
/// </summary>
public abstract record OutputItem
{
    /// <summary>Copies the file facts of <paramref name="file"/>.</summary>
    /// <param name="file">The published file, as <c>FileObjects.Output</c> describes it.</param>
    protected OutputItem(OutputInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);
        Path = file.Path;
        Format = file.Format;
        SizeBytes = file.SizeBytes;
        Encrypted = file.Encrypted;
    }

    /// <summary>Absolute path of the produced file.</summary>
    public string Path { get; init; }

    /// <summary>Format id of the produced file, e.g. <c>png</c>.</summary>
    public string Format { get; init; }

    /// <summary>File size in bytes.</summary>
    [Minimum(0)]
    public long SizeBytes { get; init; }

    /// <summary>
    /// <c>true</c> when the produced file is encrypted, as the engine saved it, also a PDF with
    /// only an owner password, which opens without one; omitted when its format cannot carry a password.
    /// </summary>
    public bool? Encrypted { get; init; }
}
