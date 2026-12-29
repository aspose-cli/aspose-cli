using System.Diagnostics;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Paths;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>
/// Publishes one immutable directory with complete-or-absent visibility: a new one, or, in
/// replacement mode, one that replaces the directory at the target. A replaced directory is
/// moved into the publication's transaction directory before the candidate takes its place and
/// is deleted only after that rename commits; a publication that fails before then puts it back.
/// The caller owns the candidate contents; mixed file/directory output sets are unsupported.
/// </summary>
public sealed class AtomicNewDirectoryWriter : IDisposable
{
    private readonly ResourceBudgetLedger _budgets;
    private readonly IPublicationFaultInjector _faults;
    private readonly OwnedOutputDirectories _parents;
    private readonly string _transaction;
    private readonly FilePhysicalIdentity? _transactionIdentity;
    private readonly FilePhysicalIdentity? _candidateIdentity;
    private readonly string _anchor;
    private readonly FilePhysicalIdentity? _anchorIdentity;
    private readonly bool _replace;
    private readonly string? _transactionParent;
    // The candidate tree as it was sealed and, when the publication replaces a directory, the tree
    // it replaces, recorded before that directory moves into the transaction.
    private DirectoryTreeSnapshot? _tree;
    private DirectoryTreeSnapshot? _previous;
    private bool _completed;
    private bool _disposed;

    /// <summary>Starts the publication of a directory at <paramref name="targetDirectory"/>.</summary>
    /// <param name="budgets">The invocation's budgets.</param>
    /// <param name="targetDirectory">The directory to publish.</param>
    /// <param name="replace">
    /// Whether the publication replaces a directory that exists at the target (<c>--overwrite</c>);
    /// otherwise an existing target is refused with <c>OUTPUT_EXISTS</c>. A file at the target is
    /// refused either way.
    /// </param>
    /// <param name="transactionParent">
    /// The directory that holds the publication's transaction: by default the target's parent, or
    /// a farther ancestor of the target on the same volume, for a parent whose readers treat every
    /// directory in it as content.
    /// </param>
    public AtomicNewDirectoryWriter(ResourceBudgetLedger budgets, string targetDirectory, bool replace = false,
        string? transactionParent = null)
        : this(budgets, targetDirectory, NoPublicationFaultInjector.Instance, replace, transactionParent) { }

    internal AtomicNewDirectoryWriter(ResourceBudgetLedger budgets, string targetDirectory,
        IPublicationFaultInjector faults, bool replace = false, string? transactionParent = null)
    {
        _budgets = budgets ?? throw new ArgumentNullException(nameof(budgets));
        _faults = faults ?? throw new ArgumentNullException(nameof(faults));
        budgets.ThrowIfFailed();
        budgets.Cancellation.ThrowIfCancellationRequested();
        TargetDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetDirectory));
        _replace = replace;
        if (replace) { OutputPathValidator.EnsureSafeDirectory(TargetDirectory); }
        else { NewDirectoryPublication.EnsureAbsent(TargetDirectory); }
        string parent = Path.GetDirectoryName(TargetDirectory)
            ?? throw CliErrors.OutputUnwritable(TargetDirectory, "the directory has no parent");
        _transactionParent = transactionParent is null ? null : TransactionParent(parent, transactionParent);
        _anchor = parent;
        while (!Directory.Exists(_anchor)) { _anchor = Path.GetDirectoryName(_anchor)!; }
        _anchorIdentity = FilePublicationOwnedDelete.TryGetDirectoryIdentity(_anchor);
        NewDirectoryPublication.EnsureAnchor(_anchor, _anchorIdentity);
        _parents = new OwnedOutputDirectories();
        try
        {
            _parents.Ensure(parent);
            _transaction = PublicationTransactionDirectory.Create(Path.Combine(_transactionParent ?? parent,
                $".aspose-publication-{Guid.NewGuid():N}"));
            _transactionIdentity = FilePublicationOwnedDelete.TryGetDirectoryIdentity(_transaction);
            StagingDirectory = Directory.CreateDirectory(Path.Combine(_transaction, "directory")).FullName;
            _candidateIdentity = FilePublicationOwnedDelete.TryGetDirectoryIdentity(StagingDirectory);
        }
        catch
        {
            if (_transaction is not null)
            {
                try { NewDirectoryPublication.DeleteTransaction(_transaction, _transactionIdentity); }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or CliException)
                {
                    _budgets.RetainStaging(_transaction);
                }
            }
            _parents.CleanUp();
            throw;
        }
    }

    public string TargetDirectory { get; }
    public string StagingDirectory { get; }

    // An ancestor of the target's parent on the same volume, so the renames between it and the
    // target stay on one volume.
    private static string TransactionParent(string parent, string transactionParent)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(transactionParent));
        if (NewDirectoryPublication.Escapes(Path.GetRelativePath(full, parent))
            || !FilePaths.Same(Path.GetPathRoot(full), Path.GetPathRoot(parent)))
        {
            throw new ArgumentException("The transaction parent must be an ancestor of the target on its volume.", nameof(transactionParent));
        }
        OutputPathValidator.EnsureSafeDirectory(full);
        return full;
    }

    // Where a replaced directory waits, inside the transaction, until the replacement commits.
    private string PreviousDirectory => NewDirectoryPublication.PreviousPath(_transaction);

    /// <summary>Seals the candidate and publishes it once.</summary>
    public void Commit() => CommitAdmitting(admitPrevious: null);

    /// <summary>
    /// Seals the candidate and publishes it once, over a target that
    /// <paramref name="admitPrevious"/> admits.
    /// </summary>
    /// <param name="admitPrevious">
    /// Decides, given the target path, whether the publication may take the place of what the
    /// target holds, and throws to refuse it. It runs after the directory to replace is captured,
    /// so the tree it admits is the one replaced.
    /// </param>
    public void Commit(Action<string> admitPrevious) =>
        CommitAdmitting(admitPrevious ?? throw new ArgumentNullException(nameof(admitPrevious)));

    private void CommitAdmitting(Action<string>? admitPrevious)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_completed) { throw new InvalidOperationException("The directory output is already committed."); }
        _budgets.ThrowIfFailed();
        _budgets.Cancellation.ThrowIfCancellationRequested();
        NewDirectoryPublication.EnsureAnchor(_transaction, _transactionIdentity);
        NewDirectoryPublication.EnsureAnchor(StagingDirectory, _candidateIdentity);
        DirectoryTreeSnapshot tree = NewDirectoryPublication.Capture(StagingDirectory, _budgets);
        _tree = tree;
        _budgets.Consume(ResourceBudgetKinds.OutputSetEntries, 1, "items", "directory-seal");
        _budgets.Consume(ResourceBudgetKinds.OutputSetDirectories, tree.Directories.Count + _parents.Declared.Count(), "items", "directory-seal");
        _budgets.Consume(ResourceBudgetKinds.OutputBytes, tree.Files.Sum(file => file.Snapshot.Length), "bytes", "directory-seal");
        NewDirectoryPublication.EnsureAnchor(_anchor, _anchorIdentity);
        DirectoryTreeSnapshot? previous = Admit(admitPrevious);
        NewDirectoryPublication.ValidateTree(StagingDirectory, tree, _budgets.Cancellation);
        // The cleanup deletes the replaced tree by this snapshot once the candidate takes its place.
        _previous = previous;

        _faults.Hit(new PublicationFaultPoint(PublicationFaultKind.Publish, 0, TargetDirectory));
        _budgets.Cancellation.ThrowIfCancellationRequested();
        NewDirectoryPublication.EnsureAnchor(_anchor, _anchorIdentity);
        if (previous is null) { NewDirectoryPublication.EnsureAbsent(TargetDirectory); }
        else { NewDirectoryPublication.ValidateTree(TargetDirectory, previous, _budgets.Cancellation); }
        NewDirectoryPublication.ValidateTree(StagingDirectory, tree, _budgets.Cancellation);
        _budgets.Cancellation.ThrowIfCancellationRequested();
        try
        {
            if (previous is not null)
            {
                Directory.Move(TargetDirectory, PreviousDirectory);
                _faults.Hit(new PublicationFaultPoint(PublicationFaultKind.Publish, 1, TargetDirectory));
            }

            Directory.Move(StagingDirectory, TargetDirectory);
        }
        catch (Exception error) when (previous is not null)
        {
            // The candidate did not take the target's place, so the replaced directory returns;
            // one that cannot stays in the transaction, and the error names where it is.
            if (TryRestorePrevious())
            {
                if (SystemRefusals.IsRefusal(error)) { throw Refused(error); }
                throw;
            }
            CliException stranded = CliErrors.OutputUnwritable(TargetDirectory,
                "the directory it replaces could not be moved back", error, "directory-rename");
            stranded.Details!["originalPath"] = PreviousDirectory;
            throw stranded;
        }

        catch (Exception error) when (SystemRefusals.IsRefusal(error))
        {
            throw Refused(error);
        }

        // Rename is the commit point: later cancellation or cleanup failure cannot undo success.
        _completed = true;
        FilePublicationInheritance.TryReset(TargetDirectory);
        _budgets.MarkOutputsCommitted();
        CleanUp();
    }

    // The system's refusal to move the candidate into the target's place.
    private CliException Refused(Exception error) =>
        SystemRefusals.Of(FileStep.PublishTarget, TargetDirectory, error, "the directory could not be moved into place", "directory-rename");

    // Captures what the target holds, refuses what this publication may not take the place of, and
    // returns the directory the candidate replaces, or null when the target does not exist.
    private DirectoryTreeSnapshot? Admit(Action<string>? admitPrevious)
    {
        DirectoryTreeSnapshot? previous = _replace ? CapturePrevious() : null;
        if (previous is null) { NewDirectoryPublication.EnsureAbsent(TargetDirectory); }
        foreach (DirectoryOutputFile file in previous?.Files ?? [])
        {
            _budgets.EnsureNotInput(Path.Combine(TargetDirectory, file.Path), file.Snapshot.PhysicalIdentity);
        }
        admitPrevious?.Invoke(TargetDirectory);
        return previous;
    }

    // The directory the candidate replaces, or null when the target does not exist.
    private DirectoryTreeSnapshot? CapturePrevious()
    {
        if (!Directory.Exists(TargetDirectory)) { return null; }
        try { return NewDirectoryPublication.Capture(TargetDirectory, cancellation: _budgets.Cancellation); }
        catch (InvalidDataException error)
        {
            throw CliErrors.OutputUnwritable(TargetDirectory, $"the existing directory cannot be replaced: {error.Message}", error);
        }
    }

    // Moves a replaced directory back to the target the candidate did not take; false when it stays displaced.
    private bool TryRestorePrevious()
    {
        if (!Directory.Exists(PreviousDirectory)) { return true; }
        try
        {
            if (Directory.Exists(TargetDirectory) || File.Exists(TargetDirectory)) { return false; }
            Directory.Move(PreviousDirectory, TargetDirectory);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("A replaced directory stays in its publication transaction ({0}).", error.GetType().Name);
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        CleanUp();
        if (!_completed) { _parents.CleanUp(); }
    }

    private void CleanUp()
    {
        try
        {
            _faults.Hit(new PublicationFaultPoint(PublicationFaultKind.Cleanup, -1, _transaction));
            // A replaced directory that cannot return stays in the transaction with the candidate.
            if (!_completed && !TryRestorePrevious()) { return; }
            if (Directory.Exists(StagingDirectory))
            {
                NewDirectoryPublication.EnsureAnchor(_transaction, _transactionIdentity);
                NewDirectoryPublication.EnsureAnchor(StagingDirectory, _candidateIdentity);
                DirectoryTreeSnapshot tree = _tree ?? NewDirectoryPublication.Capture(StagingDirectory);
                NewDirectoryPublication.DeleteTree(StagingDirectory, tree);
            }
            if (_completed && _previous is { } previous && Directory.Exists(PreviousDirectory))
            {
                NewDirectoryPublication.DeleteTree(PreviousDirectory, previous);
            }
            NewDirectoryPublication.DeleteTransaction(_transaction, _transactionIdentity);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or CliException)
        { Trace.TraceWarning("Directory publication retained unverified staging ({0}).", error.GetType().Name); }
        finally
        {
            if (Directory.Exists(_transaction)) { _budgets.RetainStaging(_transaction); }
        }
    }
}

internal sealed record DirectoryOutputFile(string Path, FilePublicationSnapshot Snapshot);
internal sealed record DirectoryOutputDirectory(string Path, FilePhysicalIdentity? Identity);
internal sealed record DirectoryTreeSnapshot(
    IReadOnlyList<DirectoryOutputFile> Files, IReadOnlyList<DirectoryOutputDirectory> Directories);

/// <summary>Bounded tree validation of directory production.</summary>
internal static class NewDirectoryPublication
{
    /// <summary>Where a replaced directory waits inside its publication transaction.</summary>
    internal static string PreviousPath(string transaction) => Path.Combine(transaction, "previous");

    internal static DirectoryTreeSnapshot Capture(string root, ResourceBudgetLedger? budgets = null, CancellationToken cancellation = default)
    {
        OutputPathValidator.EnsureSafeDirectory(root);
        var files = new List<DirectoryOutputFile>();
        var directories = new List<DirectoryOutputDirectory>();
        var pending = new Stack<string>();
        pending.Push(root);
        long bytes = 0;
        while (pending.TryPop(out string? directory))
        {
            (budgets?.Cancellation ?? cancellation).ThrowIfCancellationRequested();
            OutputPathValidator.EnsureSafeDirectory(directory);
            if (directories.Count >= PublicationLimits.MaximumDirectories)
            { throw new InvalidDataException("The directory output exceeds its directory limit."); }
            directories.Add(new DirectoryOutputDirectory(Path.GetRelativePath(root, directory),
                FilePublicationOwnedDelete.TryGetDirectoryIdentity(directory)));
            foreach (FileSystemInfo item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                (budgets?.Cancellation ?? cancellation).ThrowIfCancellationRequested();
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0 || item.LinkTarget is not null)
                { throw new InvalidDataException("Directory outputs cannot contain links."); }
                if (item is DirectoryInfo)
                {
                    if (directories.Count + pending.Count >= PublicationLimits.MaximumDirectories)
                    { throw new InvalidDataException("The directory output exceeds its directory limit."); }
                    pending.Push(item.FullName); continue;
                }
                if (item is not FileInfo file || files.Count >= PublicationLimits.MaximumDirectoryFiles)
                { throw new InvalidDataException("The directory output exceeds its file limit."); }
                bytes = checked(bytes + file.Length);
                if (bytes > ResourceBudgetDefaults.MaximumOutputBytes)
                { throw new InvalidDataException("The directory output exceeds its byte limit."); }
                budgets?.EnsureWithin(ResourceBudgetKinds.OutputBytes, bytes, "bytes", "directory-snapshot");
                OutputPathValidator.EnsureSafeFile(file.FullName);
                FilePublicationSnapshot snapshot = FilePublicationSnapshot.Capture(file.FullName);
                if (!snapshot.Exists) { throw new FileStateException("A directory output file disappeared."); }
                using (var handle = OpenedFileBoundary.OpenNoFollow(file.FullName, directory: false))
                {
                    if (!OpenedFileBoundary.IsRegularSingleLinkFile(handle))
                    { throw new InvalidDataException("Directory output files must be regular single-link files."); }
                }
                files.Add(new DirectoryOutputFile(Path.GetRelativePath(root, file.FullName), snapshot));
            }
        }
        return new DirectoryTreeSnapshot(files.OrderBy(file => file.Path, FilePaths.Comparer).ToArray(),
            directories.OrderBy(directory => directory.Path, FilePaths.Comparer).ToArray());
    }

    internal static bool Escapes(string relative) => Path.IsPathRooted(relative) || relative == ".."
        || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    internal static void EnsureAnchor(string anchor, FilePhysicalIdentity? identity)
    {
        OutputPathValidator.EnsureSafeDirectory(anchor);
        if (!Directory.Exists(anchor)
            || identity is null || identity != FilePublicationOwnedDelete.TryGetDirectoryIdentity(anchor))
        { throw new FileStateException("The directory output parent changed during production."); }
    }

    internal static void EnsureAbsent(string target)
    {
        OutputPathValidator.EnsureSafeDirectory(target);
        if (File.Exists(target) || Directory.Exists(target))
        { throw CliErrors.OutputExists(target); }
    }

    internal static void ValidateTree(string root, DirectoryTreeSnapshot expected, CancellationToken cancellation = default)
    {
        DirectoryTreeSnapshot actual = Capture(root, cancellation: cancellation);
        if (actual.Files.Count != expected.Files.Count || actual.Directories.Count != expected.Directories.Count)
        { throw new FileStateException("The directory output tree changed after sealing."); }
        var files = expected.Files.ToDictionary(file => file.Path, FilePaths.Comparer);
        var dirs = expected.Directories.ToDictionary(directory => directory.Path, FilePaths.Comparer);
        if (actual.Files.Any(file => !files.TryGetValue(file.Path, out DirectoryOutputFile? was)
                || !was.Snapshot.VersionEquals(file.Snapshot) || !was.Snapshot.Metadata!.Matches(Path.Combine(root, file.Path)))
            || actual.Directories.Any(directory => !dirs.TryGetValue(directory.Path, out DirectoryOutputDirectory? was)
                || was.Identity != directory.Identity))
        { throw new FileStateException("The directory output tree changed after sealing."); }
        cancellation.ThrowIfCancellationRequested();
    }

    // Deletes a candidate or replaced tree that the publication's transaction owns; a read-only
    // file or directory in it, admitted by the snapshot, goes too.
    internal static void DeleteTree(string root, DirectoryTreeSnapshot tree)
    {
        ValidateTree(root, tree);
        foreach (DirectoryOutputFile file in tree.Files)
        {
            if (!FilePublicationOwnedDelete.TryDelete(Path.Combine(root, file.Path), file.Snapshot, clearReadOnly: true))
            { throw new FileStateException("A changed directory output file was preserved."); }
        }
        foreach (DirectoryOutputDirectory directory in tree.Directories.OrderByDescending(directory => directory.Path == "." ? -1 : directory.Path.Length))
        {
            if (!FilePublicationOwnedDelete.TryDeleteDirectory(Path.Combine(root, directory.Path), directory.Identity, clearReadOnly: true))
            { throw new FileStateException("A replaced directory output directory was preserved."); }
        }
    }

    internal static void DeleteTransaction(string transaction, FilePhysicalIdentity? identity)
    {
        if (!Directory.Exists(transaction)) { return; }
        EnsureAnchor(transaction, identity);
        if (Directory.EnumerateFileSystemEntries(transaction).Any())
        { throw new FileStateException("Unknown directory publication staging was preserved."); }
        if (!FilePublicationOwnedDelete.TryDeleteDirectory(transaction, identity))
        { throw new FileStateException("A replaced directory publication transaction was preserved."); }
    }
}