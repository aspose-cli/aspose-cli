namespace Aspose.Cli.Sdk.IO.Output;

/// <summary>
/// The new directory a command writes a set of files into, resolved once per invocation by the
/// command template: its absolute path, where nothing exists when the command starts.
/// </summary>
public sealed record ResolvedDirectory
{
    /// <summary>Describes one resolved output directory.</summary>
    /// <param name="path">The directory; it is made absolute.</param>
    public ResolvedDirectory(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    /// <summary>The absolute directory path.</summary>
    public string Path { get; }

    /// <summary>
    /// The paths of the parts numbered <paramref name="numbers"/>, such as the parts a split
    /// writes: <c>&lt;stem&gt;.&lt;n&gt;.&lt;extension&gt;</c> in the directory, with <c>n</c> padded to
    /// the digits of the highest number, as <c>report.01.pdf</c> through <c>report.12.pdf</c>.
    /// </summary>
    /// <param name="stem">The file name stem, usually the input's; characters no file name takes become <c>-</c>.</param>
    /// <param name="extension">The extension, with or without its dot.</param>
    /// <param name="numbers">The part numbers, each at least 1.</param>
    public IReadOnlyList<string> Parts(string stem, string extension, IReadOnlyList<int> numbers)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);
        string name = PartNames.SafeStem(stem);
        string dotted = extension.StartsWith('.') ? extension : "." + extension;
        return [.. PartNames.Numbered(numbers).Select(label => System.IO.Path.Combine(Path, $"{name}.{label}{dotted}"))];
    }
}
