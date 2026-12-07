using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.IO.Paths;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>
/// Publishes every staged output in order and, when that fails, puts the targets back in the
/// reverse order.
/// </summary>
internal sealed class AtomicPublicationCommit(AtomicPublicationPlan plan)
{
    public IReadOnlyList<long> Execute()
    {
        Prepare();
        RecordPublicationIntent();
        foreach (PublicationEntry entry in plan.Entries)
        {
            Publish(entry);
        }

        plan.ResourceBudgets.Cancellation.ThrowIfCancellationRequested();
        plan.State = PublicationTransactionState.Committed;
        plan.ResourceBudgets.MarkOutputsCommitted();
        return plan.Entries
            .OrderBy(static entry => entry.Index)
            .Select(static entry => entry.Size)
            .ToArray();
    }

    /// <summary>
    /// Marks every target as possibly published before the first swap. The rollback tells a
    /// target that was never swapped from one that was by the staged and displaced files.
    /// </summary>
    private void RecordPublicationIntent()
    {
        foreach (PublicationEntry entry in plan.Entries)
        {
            entry.PublicationAttempted = true;
        }
    }

    /// <summary>
    /// The one check before the first swap: each input is still the version its edit loaded and
    /// each target the version the set read when it staged it, compared by file identity, length
    /// and last write time.
    /// </summary>
    private void Prepare()
    {
        CreateBackupDirectory();
        foreach (PublicationEntry entry in plan.Entries)
        {
            // An in-place edit's input is its target, so one capture serves both checks.
            FileVersion? target = null;
            if (entry.Input is { } input)
            {
                FileVersion current = FileWritePrecondition.CaptureInput(input.Path);
                input.EnsureUnchanged(current);
                if (input.Targets(entry.Target)) { target = current; }
            }
            plan.ResourceBudgets.Cancellation.ThrowIfCancellationRequested();
            EnsureTargetUnchanged(entry, target);
        }
    }

    /// <summary>Creates the directory that receives the displaced targets.</summary>
    private void CreateBackupDirectory()
    {
        string backups = Path.Combine(plan.StagingDirectory, "backups");
        Directory.CreateDirectory(backups);
    }

    private void Publish(PublicationEntry entry)
    {
        plan.ResourceBudgets.Cancellation.ThrowIfCancellationRequested();
        plan.Faults.Hit(new PublicationFaultPoint(
            PublicationFaultKind.Publish,
            entry.Index,
            entry.Target));
        if (entry.DeleteTarget)
        {
            PublishDeletion(entry);
            return;
        }

        OutputPathValidator.EnsureParentUnchanged(
            entry.Target,
            entry.TargetParentIdentity);
        plan.ResourceBudgets.Cancellation.ThrowIfCancellationRequested();
        // A secret was staged with current-user-only rules (CurrentUserFileAccess), which it keeps
        // wherever it is published. A replacement takes the replaced file's rules, so the file it
        // replaces is given them first.
        bool currentUserOnly = CurrentUserFileAccess.IsCurrentUserOnly(entry.Staged);
        if (currentUserOnly && entry.Original.Exists) { RestrictReplaced(entry.Target); }
        byte[]? originalAccess = entry.Original.Exists && !currentUserOnly
            ? FilePublicationInheritance.TryCaptureAccess(entry.Target)
            : null;
        FilePublicationAtomicSwap.Publish(
            entry.Staged,
            entry.Target,
            entry.Overwrite,
            entry.Original,
            entry.Original.Metadata,
            entry.Displaced);
        // The swap returned, so the staged file is the target and a replaced target is at its
        // displaced path; neither is read again.
        entry.PublishedSnapshot = entry.StagedSnapshot;
        plan.Faults.Hit(new PublicationFaultPoint(PublicationFaultKind.Access, entry.Index, entry.Target));
        // The replacement was staged in the private transaction directory: a new file takes the
        // folder's rules, a replaced file keeps the rules its owner had set.
        if (!currentUserOnly)
        {
            if (entry.Original.Exists) { FilePublicationInheritance.TryApplyAccess(entry.Target, originalAccess); }
            else { FilePublicationInheritance.TryReset(entry.Target); }
        }
        plan.ResourceBudgets.RefreshAdmissionAfterPublication(entry.Target);
    }

    /// <summary>
    /// Gives a file a secret replaces current-user-only rules and the current user as its owner,
    /// since an owner of another account could change the rules back and read the secret. Setting
    /// the owner takes the right to take ownership, which rules that only let the file be modified
    /// do not grant; a file the system refuses is <c>OUTPUT_UNWRITABLE</c> for it.
    /// </summary>
    private static void RestrictReplaced(string target)
    {
        try
        {
            CurrentUserFileAccess.Restrict(target);
        }
        catch (UnauthorizedAccessException exception) when (SystemRefusals.IsRefusal(exception))
        {
            throw SystemRefusals.Of(FileStep.PublishTarget, target, exception, "its access could not be limited to the current user", "replace");
        }
    }

    /// <summary>
    /// Moves a target the set deletes to its displaced path, where it stays until the set commits.
    /// The target was checked before the first swap; the move is not checked again.
    /// </summary>
    private void PublishDeletion(PublicationEntry entry)
    {
        if (entry.Displaced is null)
        {
            throw new InvalidOperationException(
                $"Deletion transaction for '{entry.Target}' has no displaced path.");
        }
        OutputPathValidator.EnsureParentUnchanged(
            entry.Target,
            entry.TargetParentIdentity);
        plan.ResourceBudgets.Cancellation.ThrowIfCancellationRequested();
        File.Move(entry.Target, entry.Displaced, overwrite: false);
        entry.PublishedSnapshot = FileVersion.Missing;
    }

    private static void EnsureTargetUnchanged(PublicationEntry entry, FileVersion? captured)
    {
        OutputPathValidator.EnsureParentUnchanged(
            entry.Target,
            entry.TargetParentIdentity);
        FileVersion actual =
            captured ?? AtomicOutputSetWriter.CaptureTarget(entry.Target);
        if (entry.Original.Change(actual) is { } change)
        {
            throw PublicationErrors.OutputConflict(
                entry.Target,
                entry.Original,
                actual,
                change);
        }
    }

    /// <summary>
    /// Puts every target back, last first, and reports what it did to each. A target that was
    /// not put back names where its original now is, when the publication moved it aside.
    /// </summary>
    public PublicationRecoveryReport RollBack()
    {
        var items = new List<PublicationRecoveryItem>();
        foreach (PublicationEntry entry in plan.Entries
                     .OrderByDescending(static item => item.Index))
        {
            items.Add(Located(RestoreOrReport(entry), entry));
        }

        items.Reverse();
        bool complete = items.All(static item =>
            item.Status is "restored" or "unchanged"
            && item.IsOriginal
            && item.MetadataVerified);
        plan.State = complete
            ? PublicationTransactionState.RolledBack
            : PublicationTransactionState.Partial;
        return new PublicationRecoveryReport(complete, items);
    }

    /// <summary>
    /// The item of a target that was not put back, with the path of its original when the swap
    /// moved the original aside and it is still there unchanged.
    /// </summary>
    internal static PublicationRecoveryItem Located(PublicationRecoveryItem item, PublicationEntry entry)
    {
        if (item.Status is "restored" or "unchanged" || entry.Displaced is null || !entry.Original.Exists)
        {
            return item;
        }
        try
        {
            return entry.Original.IsSameFile(FileVersion.Capture(entry.Displaced))
                ? item with { OriginalPath = entry.Displaced }
                : item;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return item;
        }
    }

    private PublicationRecoveryItem RestoreOrReport(
        PublicationEntry entry)
    {
        // A target whose publication was never attempted was not touched, so it is not read again.
        if (!entry.PublicationAttempted)
        {
            return Unchanged(entry);
        }
        try
        {
            return RestoreEntry(entry);
        }
        catch (Exception exception) when (
            exception is IOException
                or UnauthorizedAccessException
                or CliException)
        {
            (string failure, OsRefusal? os) = RecoveryFailure(exception, entry.Target, "restore-failed");
            return new PublicationRecoveryItem(
                entry.Target,
                entry.Original.Exists,
                Published: true,
                "unknown",
                IsOriginal: false,
                MetadataVerified: false,
                Failure: failure,
                Os: os);
        }
    }

    /// <summary>
    /// What a rollback item states for the failure that kept <paramref name="target"/> from being
    /// put back: a CLI error's code, with the system's refusal it states; for the system's own
    /// refusal, the code <see cref="SystemRefusals"/> gives publishing a target, with the refusal;
    /// for what the CLI found itself, its reason; otherwise <paramref name="step"/>, the step that
    /// failed. Never a .NET type name.
    /// </summary>
    internal static (string Failure, OsRefusal? Os) RecoveryFailure(Exception exception, string target, string step)
    {
        if (exception is CliException cli)
        {
            return (cli.Code.Name, SystemRefusals.Stated(cli));
        }
        if (SystemRefusals.IsRefusal(exception))
        {
            CliException refused = SystemRefusals.Of(FileStep.PublishTarget, target, exception, "the target could not be put back", "rollback");
            return (refused.Code.Name, SystemRefusals.Stated(refused));
        }
        return (exception is FileStateException { Reason: { } reason } ? reason : step, null);
    }

    private PublicationRecoveryItem RestoreEntry(
        PublicationEntry entry)
    {
        FileVersion current =
            FileVersion.Capture(entry.Target);
        if (SwapNeverStarted(entry, current))
        {
            return Unchanged(entry);
        }

        if (entry.Original.IsSameFile(current))
        {
            if (!MetadataMatches(entry))
            {
                entry.Original.Metadata?.Apply(entry.Target);
            }
            bool metadataVerified = MetadataMatches(entry);
            return RecoveryItem(
                entry,
                published: true,
                "restored",
                isOriginal: true,
                metadataVerified,
                metadataVerified ? null : "metadata-mismatch");
        }

        FileVersion published = entry.PublishedSnapshot
            ?? RecognizeInterruptedPublication(entry, current);
        if (!published.IsSameFile(current))
        {
            throw new FileStateException("target-replaced",
                $"Target '{entry.Target}' is neither the original nor the file this transaction published.");
        }

        RestoreOriginal(entry, current);
        entry.Original.Metadata?.Apply(entry.Target);
        bool isOriginal = entry.Original.IsSameFile(FileVersion.Capture(entry.Target));
        bool restoredMetadata = MetadataMatches(entry);
        bool restored = isOriginal && restoredMetadata;
        return RecoveryItem(
            entry,
            published: true,
            restored ? "restored" : "unknown",
            isOriginal,
            restoredMetadata,
            restored ? null : "verification-failed");
    }

    private static PublicationRecoveryItem Unchanged(PublicationEntry entry) =>
        RecoveryItem(
            entry,
            published: false,
            "unchanged",
            isOriginal: true,
            metadataVerified: true);

    /// <summary>
    /// Every swap first moves the target to its displaced path or moves the staged file onto
    /// the target. With no displaced file and the staged path still occupied, the target was
    /// never touched by this transaction when it is still the original file, or when the staged
    /// path still holds the staged file, which a move never leaves at both paths: the staging
    /// directory is beside the target, on its volume, so the move is a rename and never a copy.
    /// </summary>
    private static bool SwapNeverStarted(PublicationEntry entry, FileVersion current)
    {
        if ((entry.Displaced is not null && FilePublicationOwnedDelete.TryGetAttributesNoFollow(entry.Displaced) is not null)
            || !File.Exists(entry.Staged))
        {
            return false;
        }
        return entry.Original.IsSameFile(current)
            || entry.StagedSnapshot.IsSameFile(FileVersion.Capture(entry.Staged));
    }

    /// <summary>
    /// Whether a replacement moved the target to its displaced path and then could not put the
    /// staged file in its place, as ReplaceFile does when it fails with Win32 error 1177: the
    /// target is gone and the staged file is still the admitted one.
    /// </summary>
    private static bool ReplacementStoppedHalfway(PublicationEntry entry, FileVersion current) =>
        !entry.DeleteTarget
        && !current.Exists
        && entry.StagedSnapshot.IsSameFile(FileVersion.Capture(entry.Staged));

    private static FileVersion RecognizeInterruptedPublication(
        PublicationEntry entry,
        FileVersion current)
    {
        bool displacedOriginal = entry.Original.Exists
            && entry.Displaced is not null
            && entry.Original.IsSameFile(
                FileVersion.Capture(entry.Displaced));
        if (displacedOriginal && ReplacementStoppedHalfway(entry, current))
        {
            // Nothing was published, so no published snapshot is recorded.
            return current;
        }

        bool recognized = entry.DeleteTarget
            ? !current.Exists && displacedOriginal
            : entry.StagedSnapshot.IsSameFile(current)
                && (!entry.Original.Exists || displacedOriginal);
        if (!recognized)
        {
            throw new FileStateException("publication-unrecognized",
                $"Target '{entry.Target}' has no durable publication evidence.");
        }

        entry.PublishedSnapshot = current;
        return current;
    }

    private void RestoreOriginal(
        PublicationEntry entry,
        FileVersion publishedTarget)
    {
        plan.Faults.Hit(new PublicationFaultPoint(
            PublicationFaultKind.Rollback,
            entry.Index,
            entry.Target));
        if (!entry.Original.Exists)
        {
            // The target is the user's path: what is deleted there is the file this publication put there.
            if (publishedTarget.Identity is not { } published
                || !FilePublicationOwnedDelete.TryDelete(entry.Target, published))
            {
                throw new FileStateException("published-target-changed",
                    $"Published target '{entry.Target}' changed and was not deleted during recovery.");
            }
            return;
        }

        if (entry.Displaced is null
            || !entry.Original.IsSameFile(
                FileVersion.Capture(entry.Displaced)))
        {
            throw new FileStateException("original-unavailable",
                $"Verified displaced target is unavailable for '{entry.Target}'.");
        }

        plan.Faults.Hit(new PublicationFaultPoint(
            PublicationFaultKind.Metadata,
            entry.Index,
            entry.Target));
        if (!publishedTarget.Exists)
        {
            if (File.Exists(entry.Target) || Directory.Exists(entry.Target))
            {
                throw new FileStateException("target-recreated",
                    $"Deleted target '{entry.Target}' was recreated during recovery.");
            }
            File.Move(entry.Displaced, entry.Target, overwrite: false);
            return;
        }

        if (FilePublicationOwnedDelete.TryGetAttributesNoFollow(entry.Staged)
            is not null)
        {
            throw new FileStateException("staging-occupied",
                $"Publication staging path '{entry.Staged}' is occupied during recovery.");
        }

        FilePublicationAtomicSwap.Publish(
            entry.Displaced,
            entry.Target,
            overwrite: true,
            expectedTarget: publishedTarget,
            metadata: entry.Original.Metadata,
            displacedPath: entry.Staged);
    }

    private static bool MetadataMatches(PublicationEntry entry) =>
        !entry.Original.Exists
        || entry.Original.Metadata is null
        || entry.Original.Metadata.Matches(entry.Target);

    private static PublicationRecoveryItem RecoveryItem(
        PublicationEntry entry,
        bool published,
        string status,
        bool isOriginal,
        bool metadataVerified,
        string? failure = null) =>
        new(
            entry.Target,
            entry.Original.Exists,
            published,
            status,
            isOriginal,
            metadataVerified,
            failure);
}
