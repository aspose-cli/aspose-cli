using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.IO.Paths;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>
/// Stages a bounded output set, publishes each target with atomic visibility,
/// and puts the targets back if publication does not finish.
/// Multi-file visibility is not atomic: the transaction guarantee is an explicit
/// rollback with a machine-readable partial-state report.
/// </summary>
public sealed class AtomicOutputSetWriter : IDisposable
{
    private readonly AtomicPublicationPlan _plan;
    private readonly AtomicPublicationStaging _staging;
    private readonly AtomicPublicationCommit _commit;
    private bool _disposed;

    /// <summary>Creates a staging area beneath the target directory.</summary>
    public AtomicOutputSetWriter(
        SafeFileWriter writer,
        string targetDirectory)
        : this(
            writer,
            targetDirectory,
            NoPublicationFaultInjector.Instance)
    {
    }

    /// <summary>Creates one transaction spanning directories on the same filesystem.</summary>
    public AtomicOutputSetWriter(SafeFileWriter writer, IEnumerable<string> targetDirectories)
        : this(writer, OutputSetPaths.CommonDirectory(targetDirectories)) { }

    internal AtomicOutputSetWriter(
        SafeFileWriter writer,
        string targetDirectory,
        IPublicationFaultInjector faults)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(faults);
        _plan = AtomicPublicationPlan.Create(
            targetDirectory,
            faults, writer.ResourceBudgets);
        _staging = new AtomicPublicationStaging(_plan, writer);
        _commit = new AtomicPublicationCommit(_plan);
    }

    /// <summary>Admits a directory and owns only directories this transaction actually creates.</summary>
    public void EnsureDirectory(string path)
    {
        ThrowIfDisposed();
        _plan.EnsureOutputDirectory(path);
    }

    /// <summary>Stages one unique target without making it user-visible.</summary>
    public StagedOutput Stage(string targetPath, bool overwrite, Action<string> write) =>
        Stage(targetPath, overwrite, inputPrecondition: null, write);

    /// <summary>Stages an output, binding its input and check.</summary>
    public StagedOutput Stage(string targetPath, bool overwrite,
        FileWritePrecondition? inputPrecondition, Action<string> write,
        Action<string>? verify = null)
    {
        ThrowIfDisposed();
        string target = OutputPathValidator.NormalizeFile(targetPath);
        FileVersion expected = inputPrecondition?.Targets(target) is true
            ? inputPrecondition.Version : CaptureTarget(target);
        return _staging.StagePrepared(target, overwrite, expected, write,
            inputPrecondition, verify);
    }

    /// <summary>
    /// Stages a target the caller has already read as <paramref name="expectedTarget"/>, which the
    /// commit compares the target with before it is replaced.
    /// </summary>
    internal StagedOutput StagePrepared(string targetPath, bool overwrite,
        FileVersion expectedTarget, Action<string> write,
        FileWritePrecondition? inputPrecondition = null)
    {
        ThrowIfDisposed();
        return _staging.StagePrepared(Path.GetFullPath(targetPath), overwrite, expectedTarget, write, inputPrecondition);
    }

    /// <summary>
    /// Stages the deletion of a target the caller has read as <paramref name="expectedTarget"/>,
    /// which the commit compares the target with before it is moved aside.
    /// </summary>
    internal void StageDeletionPrepared(
        string targetPath,
        FileVersion expectedTarget) =>
        _staging.StageDeletionPrepared(Path.GetFullPath(targetPath), expectedTarget);

    /// <summary>
    /// Reads an output target as it is before it is replaced or removed: the version the
    /// publication compares the target with before its swap. A target that cannot be opened for
    /// reading is <c>OUTPUT_UNWRITABLE</c> for that target, with the reason the system gave.
    /// </summary>
    internal static FileVersion CaptureTarget(string target)
    {
        try
        {
            return FileVersion.Capture(target);
        }
        catch (IOException exception) when (FileAccessProbe.IsSharingViolation(exception))
        {
            throw CliErrors.OutputUnwritable(target, "another application has the file open", exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw CliErrors.OutputUnwritable(target, "access to the file is denied", exception);
        }
    }

    /// <summary>
    /// Publishes all staged outputs and returns their sizes in stage order.
    /// A failed commit is rolled back and reported as a stable publication error;
    /// an incomplete rollback is OUTPUT_PUBLICATION_PARTIAL.
    /// </summary>
    public IReadOnlyList<long> Commit()
    {
        ThrowIfDisposed();
        try
        {
            _plan.Seal();
            _plan.BeginCommit();
            return _commit.Execute();
        }
        catch (Exception commitFailure)
        {
            (PublicationRecoveryReport recovery, Exception? recoveryFailure) =
                RollBackSafely();
            if (recovery.RecoveryComplete && commitFailure is OperationCanceledException) { throw; }
            throw PublicationErrors.OutputPublicationFailure(
                recoveryFailure is null
                    ? commitFailure
                    : new AggregateException(commitFailure, recoveryFailure),
                recovery);
        }
        finally
        {
            _plan.Close();
            _disposed = true;
            _plan.CleanUpOutputDirectories();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (!_plan.IsTerminal)
            {
                (PublicationRecoveryReport recovery, Exception? failure) =
                    RollBackSafely();
                if (!recovery.RecoveryComplete)
                {
                    throw PublicationErrors.OutputPublicationFailure(
                        failure is null
                            ? new IOException(
                                "The output transaction was disposed before commit.")
                            : new AggregateException(
                                "The output transaction recovery failed during disposal.",
                                failure),
                        recovery);
                }
            }
        }
        finally
        {
            _plan.Close();
            _plan.CleanUpOutputDirectories();
        }
    }

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(_disposed, this);

    private (PublicationRecoveryReport Report, Exception? Failure)
        RollBackSafely()
    {
        try
        {
            return (_commit.RollBack(), null);
        }
        catch (Exception exception)
        {
            _plan.State = PublicationTransactionState.Partial;
            PublicationRecoveryItem[] items = _plan.Entries
                .OrderBy(static entry => entry.Index)
                .Select(entry => AtomicPublicationCommit.Located(new PublicationRecoveryItem(
                    entry.Target,
                    entry.Original.Exists,
                    Published: entry.PublicationAttempted,
                    Status: "unknown",
                    IsOriginal: false,
                    MetadataVerified: false,
                    Failure: exception.GetType().Name), entry))
                .ToArray();
            return (new PublicationRecoveryReport(false, items), exception);
        }
    }
}
