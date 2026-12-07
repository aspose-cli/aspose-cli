using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Paths;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>Publishes one staged file with one system call, which a successful return completes.</summary>
internal static class FilePublicationAtomicSwap
{
    /// <summary>
    /// Moves <paramref name="temporary"/> onto <paramref name="target"/>: a new target by a move
    /// that never replaces a file, an existing one by <c>ReplaceFile</c>, which keeps the replaced
    /// target at <paramref name="displacedPath"/>, a path the caller owns. The staged file first
    /// takes the attributes of <paramref name="metadata"/>. A move or a replacement the system
    /// refuses is the error <see cref="SystemRefusals"/> names for publishing the target.
    /// </summary>
    public static void Publish(
        string temporary,
        string target,
        bool overwrite,
        FileVersion expectedTarget,
        FilePublicationMetadata? metadata,
        string? displacedPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(temporary);
        ArgumentException.ThrowIfNullOrEmpty(target);
        ArgumentNullException.ThrowIfNull(expectedTarget);
        OutputPathValidator.EnsureSafeFile(target);
        metadata?.Apply(temporary);
        if (!expectedTarget.Exists)
        {
            try
            {
                File.Move(temporary, target, overwrite: false);
            }
            catch (Exception exception) when (SystemRefusals.IsRefusal(exception))
            {
                throw SystemRefusals.Of(FileStep.PublishTarget, target, exception, "the output could not be moved into place", "replace");
            }
            return;
        }

        if (!overwrite)
        {
            throw CliErrors.OutputExists(target);
        }

        ArgumentException.ThrowIfNullOrEmpty(displacedPath);
        try
        {
            File.Replace(
                temporary,
                target,
                displacedPath,
                ignoreMetadataErrors: false);
        }
        catch (Exception exception) when (SystemRefusals.IsRefusal(exception))
        {
            throw SystemRefusals.Of(FileStep.PublishTarget, target, exception, "the target could not be replaced", "replace");
        }
    }
}
