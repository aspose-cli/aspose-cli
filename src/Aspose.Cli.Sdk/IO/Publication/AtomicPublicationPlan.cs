using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Paths;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>Owns one immutable publication location and the entries staged there.</summary>
internal sealed class AtomicPublicationPlan
{
    private bool _sealed;

    /// <summary>
    /// Every file the transaction staged, each in a directory of its own, including one whose
    /// producer failed; the cleanup deletes them by these paths.
    /// </summary>
    internal List<string> StagedFiles { get; } = [];
    private readonly OwnedOutputDirectories _outputDirectories;
    internal IEnumerable<string> OutputDirectories => _outputDirectories.Declared;

    private AtomicPublicationPlan(
        string stagingDirectory,
        IPublicationFaultInjector faults,
        string targetDirectory,
        OwnedOutputDirectories outputDirectories,
        ResourceBudgetLedger resourceBudgets)
    {
        StagingDirectory = stagingDirectory;
        Faults = faults;
        _outputDirectories = outputDirectories;
        ResourceBudgets = resourceBudgets;
        TargetDirectory = targetDirectory;
        _initialDirectoryIdentity = FilePublicationOwnedDelete.TryGetDirectoryIdentity(targetDirectory);
    }

    private readonly FilePhysicalIdentity? _initialDirectoryIdentity;
    public string TargetDirectory { get; }
    public string StagingDirectory { get; }

    public List<PublicationEntry> Entries { get; } = [];

    public PublicationTransactionState State { get; set; } = PublicationTransactionState.Staging;

    public IPublicationFaultInjector Faults { get; }

    internal ResourceBudgetLedger ResourceBudgets { get; }

    public string StagedPath(string target, int index) => StagedPath(StagingDirectory, target, index);

    public string DisplacedPath(int index) =>
        Path.Combine(StagingDirectory, "backups", $"{index + 1:000000}.displaced");

    public bool IsTerminal =>
        State is PublicationTransactionState.Committed
            or PublicationTransactionState.RolledBack
            or PublicationTransactionState.Partial;

    public bool CanCleanUp =>
        State is PublicationTransactionState.Committed or PublicationTransactionState.RolledBack;

    public static AtomicPublicationPlan Create(
        string targetDirectory,
        IPublicationFaultInjector faults, ResourceBudgetLedger resourceBudgets)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetDirectory);
        string root = Path.GetFullPath(targetDirectory);
        var directories = new OwnedOutputDirectories();
        try
        {
            directories.Ensure(root);
            string stagingDirectory = CreateLocalStagingDirectory(root);
            return new AtomicPublicationPlan(
                stagingDirectory,
                faults,
                root,
                directories,
                resourceBudgets);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            directories.CleanUp();
            throw Aspose.Cli.Sdk.Errors.SystemRefusals.Of(Aspose.Cli.Sdk.Errors.FileStep.PublishTarget, root, error,
                "the transaction directory could not be created", "output-set-admission");
        }
    }

    internal static string StagedPath(
        string transactionDirectory,
        string target,
        int index)
    {
        return Path.Combine(transactionDirectory, $"output-{index + 1:000000}", Path.GetFileName(target));
    }

    internal void EnsureTarget(string target)
    {
        string parent = Path.GetDirectoryName(Path.GetFullPath(target))!;
        if (!FilePaths.IsWithin(TargetDirectory, parent, allowEqual: true))
        {
            throw new FileStateException($"Publication target '{target}' is outside '{TargetDirectory}'.");
        }
        OutputPathValidator.EnsureSafeFile(target);
    }

    internal void EnsureOutputDirectory(string path)
    {
        if (_sealed) { throw new InvalidOperationException("The output set is sealed."); }
        string full = Path.GetFullPath(path);
        string relative = Path.GetRelativePath(TargetDirectory, full);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        { throw new FileStateException("The output directory is outside the transaction root."); }
        ResourceBudgets.Cancellation.ThrowIfCancellationRequested();
        _outputDirectories.Ensure(full);
    }

    internal void CleanUpOutputDirectories()
    {
        if (State != PublicationTransactionState.Committed && CanCleanUp)
        { _outputDirectories.CleanUp(); }
    }

    internal void Seal()
    {
        if (_sealed) { throw new InvalidOperationException("The output set is already sealed."); }
        ResourceBudgets.EnsureWithin(ResourceBudgetKinds.OutputSetDirectories, OutputDirectories.Count(), "items", "output-directory-admission");
        _sealed = true;
    }

    internal void EnsureCapacityForEntry()
    {
        if (_sealed || State != PublicationTransactionState.Staging)
        { throw new InvalidOperationException("The output set is sealed."); }
        ResourceBudgets.EnsureWithin(ResourceBudgetKinds.OutputSetEntries, Entries.Count + 1L, "items", "output-set-admission");
        if (Entries.Count >= PublicationLimits.MaximumEntries)
        { throw Aspose.Cli.Sdk.Errors.CliErrors.OutputBudgetExceeded(ResourceBudgetKinds.OutputSetEntries, Entries.Count + 1L, PublicationLimits.MaximumEntries, "items", "output-set-admission"); }
    }

    internal void BeginCommit()
    {
        ResourceBudgets.Cancellation.ThrowIfCancellationRequested();
        if (_initialDirectoryIdentity != FilePublicationOwnedDelete.TryGetDirectoryIdentity(TargetDirectory))
        {
            throw new FileStateException("The publication root changed during production.");
        }
    }

    /// <summary>
    /// Ends the transaction: cleans it up when that leaves every target as the transaction
    /// decided it, committed or put back, and records its staging directory with the invocation
    /// when the directory is still there, as it is after a partial recovery, which keeps the
    /// originals in it.
    /// </summary>
    internal void Close()
    {
        if (CanCleanUp) { CleanUp(); }
        if (Directory.Exists(StagingDirectory)) { ResourceBudgets.RetainStaging(StagingDirectory); }
    }

    /// <summary>
    /// Deletes the files the transaction created by their paths, then its directories, each only
    /// when it is empty. A file that cannot be deleted stays, as does a file the transaction did
    /// not create, and with either the directories that hold it.
    /// </summary>
    internal void CleanUp()
    {
        try
        {
            Faults.Hit(new PublicationFaultPoint(
                PublicationFaultKind.Cleanup,
                -1,
                StagingDirectory));
        }
        catch (IOException)
        {
            return;
        }
        foreach (string file in StagedFiles.Concat(Entries.Select(static entry => entry.Displaced).OfType<string>()))
        {
            DeleteFile(file);
        }
        foreach (string directory in StagedFiles.Select(static file => Path.GetDirectoryName(file)!).Distinct(FilePaths.Comparer))
        {
            DeleteEmptyDirectory(directory);
        }
        DeleteEmptyDirectory(Path.Combine(StagingDirectory, "backups"));
        DeleteEmptyDirectory(StagingDirectory);
    }

    // The swap gives a staged file the attributes of the target it replaces, so a staged file
    // may be read-only.
    private static void DeleteFile(string path)
    {
        try
        {
            FileAttributes attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReadOnly))
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void DeleteEmptyDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string CreateLocalStagingDirectory(string root)
    {
        string stagingDirectory = Path.Combine(
            root,
            $".aspose-publication-{Guid.NewGuid():N}");
        return PublicationTransactionDirectory.Create(stagingDirectory);
    }
}
