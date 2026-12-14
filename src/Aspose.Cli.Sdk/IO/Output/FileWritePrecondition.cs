using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Input;

namespace Aspose.Cli.Sdk.IO.Output;

/// <summary>
/// Binds the input an edit loads to its later atomic publication. Product edit engines capture
/// it before loading the document and pass it to the writer. The input is compared, by its file
/// identity, length and last write time, after the engine loaded it and again immediately
/// before the staged output is published.
/// </summary>
public sealed class FileWritePrecondition
{
    private FileWritePrecondition(string path, FileVersion version)
    {
        Path = path;
        Version = version;
    }

    /// <summary>The absolute source path captured for this edit.</summary>
    public string Path { get; }

    internal FileVersion Version { get; }

    /// <summary>Captures an existing source before a product engine loads it.</summary>
    public static FileWritePrecondition Capture(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fullPath = System.IO.Path.GetFullPath(path);
        return new FileWritePrecondition(fullPath, CaptureInput(fullPath));
    }

    /// <summary>
    /// Admits the source a product engine has just loaded: describes it as it was captured, and
    /// refuses it when it changed while the engine loaded it.
    /// </summary>
    /// <param name="format">The format id the product detected.</param>
    /// <param name="protection">How the loaded document is protected.</param>
    /// <returns>The <c>input</c> object the edit result reports.</returns>
    public InputInfo Admit(string format, InputProtection protection)
    {
        ArgumentNullException.ThrowIfNull(protection);
        EnsureUnchanged(CaptureInput(Path));
        return FileObjects.Input(Path, format, protection.Encrypted, Version.Length);
    }

    internal bool Targets(string targetPath) => FilePaths.Same(Path, System.IO.Path.GetFullPath(targetPath));

    /// <summary>
    /// Refuses the input with <c>INPUT_CHANGED</c> when <paramref name="current"/> is not the
    /// version it was captured as, and says what differs.
    /// </summary>
    internal void EnsureUnchanged(FileVersion current)
    {
        if (Version.Change(current) is { } change)
        {
            throw CliErrors.InputChanged(Path, change);
        }
    }

    /// <summary>
    /// The version of the input at <paramref name="path"/>: a read the system refuses is the error
    /// <see cref="SystemRefusals"/> names for reading an input, and an input that is gone is not found.
    /// </summary>
    internal static FileVersion CaptureInput(string path)
    {
        FileVersion version;
        try
        {
            version = FileVersion.Capture(path);
        }
        catch (Exception exception) when (SystemRefusals.IsRefusal(exception))
        {
            throw SystemRefusals.Of(FileStep.ReadInput, path, exception);
        }
        return version.Exists ? version : throw CliErrors.FileNotFound(path);
    }
}
