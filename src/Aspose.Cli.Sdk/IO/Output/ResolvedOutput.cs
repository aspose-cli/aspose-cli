using Aspose.Cli.Sdk.Formats;

namespace Aspose.Cli.Sdk.IO.Output;

/// <summary>
/// The one file a command publishes, resolved once per invocation by the command template:
/// its format, its absolute path, whether an existing file may be replaced and, for an edit, the
/// in-place mode. The path always carries one of the format's extensions, and a
/// product writes the output as given.
/// </summary>
public sealed record ResolvedOutput
{
    /// <summary>Describes one resolved output.</summary>
    /// <param name="format">The format the output is written in.</param>
    /// <param name="path">The output path; it is made absolute.</param>
    /// <param name="overwrite">Whether an existing file may be replaced.</param>
    /// <param name="inPlace">Whether the output replaces the edited input itself.</param>
    public ResolvedOutput(FormatDescriptor format, string path, bool overwrite = false, bool inPlace = false)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Format = format;
        Path = System.IO.Path.GetFullPath(path);
        Overwrite = overwrite;
        InPlace = inPlace;
    }

    /// <summary>The format the output is written in.</summary>
    public FormatDescriptor Format { get; }

    /// <summary>The absolute output path.</summary>
    public string Path { get; }

    /// <summary>Whether an existing file at <see cref="Path"/> may be replaced.</summary>
    public bool Overwrite { get; }

    /// <summary>Whether the output replaces the edited input itself.</summary>
    public bool InPlace { get; }

    /// <summary>The directory the output is published in.</summary>
    public string Directory => System.IO.Path.GetDirectoryName(Path)!;
}
