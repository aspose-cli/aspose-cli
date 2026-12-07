using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.IO.Paths;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>Validates and stages unique publication targets.</summary>
internal sealed class AtomicPublicationStaging(
    AtomicPublicationPlan plan,
    SafeFileWriter writer)
{
    public StagedOutput StagePrepared(
        string target,
        bool overwrite,
        FileVersion original,
        Action<string> write,
        FileWritePrecondition? inputPrecondition = null,
        Action<string>? verify = null)
    {
        ArgumentNullException.ThrowIfNull(write);
        plan.EnsureTarget(target);
        target = OutputPathValidator.NormalizeFile(target);
        EnsureUnique(target);
        plan.EnsureCapacityForEntry();
        // Only an in-place edit, whose precondition names the target, replaces an input.
        if (inputPrecondition?.Targets(target) is not true)
        {
            writer.ResourceBudgets.EnsureNotInput(target, original.Identity);
        }
        if (!overwrite && original.Exists)
        {
            throw CliErrors.OutputExists(target);
        }
        plan.EnsureOutputDirectory(Path.GetDirectoryName(target)!);
        FilePhysicalIdentity? targetParentIdentity = Directory.Exists(Path.GetDirectoryName(target))
            ? OutputPathValidator.CaptureParentIdentity(target) : null;

        int index = plan.Entries.Count;
        string staged = plan.StagedPath(target, index);
        plan.StagedFiles.Add(staged);
        Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
        FileVersion stagedSnapshot = Produce(staged, write, verify);
        writer.ConsumeOutput(stagedSnapshot.Length, "output-set-stage");

        long size = stagedSnapshot.Length;
        OutputPathValidator.EnsureParentUnchanged(
            target,
            targetParentIdentity);
        plan.Entries.Add(new PublicationEntry
        {
            Index = index,
            Target = target,
            Staged = staged,
            Overwrite = overwrite,
            Input = inputPrecondition,
            Original = original,
            StagedSnapshot = stagedSnapshot,
            TargetParentIdentity = targetParentIdentity,
            Displaced = original.Exists
                ? plan.DisplacedPath(index)
                : null,
            Size = size,
        });
        return new StagedOutput(plan.Entries[^1]);
    }

    public void StageDeletionPrepared(
        string target,
        FileVersion original)
    {
        if (!original.Exists)
        {
            throw new InvalidOperationException(
                $"Cannot stage deletion of missing target '{target}'.");
        }

        plan.EnsureTarget(target);
        target = OutputPathValidator.NormalizeFile(target);
        EnsureUnique(target);
        plan.EnsureCapacityForEntry();
        plan.EnsureOutputDirectory(Path.GetDirectoryName(target)!);
        FilePhysicalIdentity? targetParentIdentity = Directory.Exists(Path.GetDirectoryName(target))
            ? OutputPathValidator.CaptureParentIdentity(target) : null;
        int index = plan.Entries.Count;
        string staged = plan.StagedPath(target, index);
        plan.StagedFiles.Add(staged);
        Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
        FileVersion stagedSnapshot = Produce(staged, write: null, verify: null);
        OutputPathValidator.EnsureParentUnchanged(
            target,
            targetParentIdentity);

        plan.Entries.Add(new PublicationEntry
        {
            Index = index,
            Target = target,
            Staged = staged,
            Overwrite = true,
            Original = original,
            StagedSnapshot = stagedSnapshot,
            TargetParentIdentity = targetParentIdentity,
            Displaced = plan.DisplacedPath(index),
            DeleteTarget = true,
            Size = 0,
        });
    }

    /// <summary>
    /// Creates the staged file, which a producer that only opens an existing file needs, lets
    /// <paramref name="write"/> produce it and <paramref name="verify"/> check it, flushes it to
    /// the disk and returns its version. It is in the transaction's private directory, so it is not
    /// compared again before it is published.
    /// </summary>
    private static FileVersion Produce(string staged, Action<string>? write, Action<string>? verify)
    {
        using (new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1))
        {
        }
        write?.Invoke(staged);
        FileAttributes? attributes = FilePublicationOwnedDelete.TryGetAttributesNoFollow(staged);
        if (attributes is null || attributes.Value.HasFlag(FileAttributes.Directory))
        {
            throw new FileStateException($"The producer did not leave a regular temporary file at '{staged}'.");
        }
        if (attributes.Value.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new FileStateException($"The producer left a link or reparse point at '{staged}'.");
        }
        verify?.Invoke(staged);
        using (var stream = new FileStream(staged, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            stream.Flush(flushToDisk: true);
        }
        return FileVersion.Capture(staged);
    }

    private void EnsureUnique(string target)
    {
        if (plan.Entries.Any(item => FilePaths.Same(item.Target, target)))
        {
            throw CliErrors.DuplicateOutput(target);
        }
    }
}
