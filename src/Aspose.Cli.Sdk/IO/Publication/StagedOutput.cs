using Aspose.Cli.Sdk.IO.Output;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>The exact staged file produced for one final output, before publication.</summary>
public sealed class StagedOutput
{
    private readonly PublicationEntry _entry;

    internal StagedOutput(PublicationEntry entry) => _entry = entry;

    public string Path => _entry.Staged;
    public string TargetPath => _entry.Target;
    public long SizeBytes => _entry.Size;

    /// <summary>The facts of the file this output publishes.</summary>
    public PublishedFile Published => new(TargetPath, SizeBytes);

    /// <summary>
    /// Inspects the staged file before it is published, such as by opening it again with the
    /// engine. It is in the transaction's private directory, so it is not compared before or after.
    /// </summary>
    public T Read<T>(Func<string, T> inspect)
    {
        ArgumentNullException.ThrowIfNull(inspect);
        return inspect(Path);
    }
}
