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
    /// target at <paramref name="displacedPath"/>, a path the caller owns.
    /// </summary>
    public static void Publish(
        string temporary,
        string target,
        bool overwrite,
        FilePublicationSnapshot expectedTarget,
        FilePublicationSnapshot metadataSource,
        string? displacedPath,
        FilePublicationSnapshot expectedStage)
    {
        ArgumentException.ThrowIfNullOrEmpty(temporary);
        ArgumentException.ThrowIfNullOrEmpty(target);
        ArgumentNullException.ThrowIfNull(expectedTarget);
        ArgumentNullException.ThrowIfNull(metadataSource);
        ArgumentNullException.ThrowIfNull(expectedStage);
        OutputPathValidator.EnsureSafeFile(target);
        metadataSource.Metadata?.Apply(temporary);
        FilePublicationSnapshot staged = FilePublicationSnapshot.Capture(temporary);
        if (!expectedStage.VersionEquals(staged))
        {
            throw new IOException(
                $"Staged file '{temporary}' changed after verification.");
        }

        if (!expectedTarget.Exists)
        {
            File.Move(temporary, target, overwrite: false);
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
        catch (IOException exception) when (FileAccessProbe.IsSharingViolation(exception))
        {
            throw CliErrors.OutputUnwritable(
                target, "another application has the file open", exception, "replace");
        }
        catch (UnauthorizedAccessException exception)
        {
            throw CliErrors.OutputUnwritable(
                target, "the file is read-only or access to it is denied", exception, "replace");
        }
    }
}
