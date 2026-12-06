using System.Diagnostics;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.IO.Paths;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>
/// Writes a set of files into a directory it creates at the first file, so that a set never mixes
/// with files it did not write and a failed set can delete exactly what it wrote. What cannot be
/// deleted stays, and the directory is recorded as <see cref="ResourceBudgetLedger.RetainedStaging"/>.
/// </summary>
public sealed class DirectoryOutput : IDisposable
{
    // Hidden and system files an engine writes are the set's too, so a failure deletes them.
    private static readonly EnumerationOptions Entries = new() { AttributesToSkip = 0 };

    private readonly ResourceBudgetLedger _budgets;
    private readonly IPublicationFaultInjector _faults;
    private readonly OwnedOutputDirectories _directories = new();
    private readonly List<string> _written = [];
    private readonly List<string> _subdirectories = [];
    private readonly HashSet<string> _known = new(FilePaths.Comparer);
    private bool _created;
    private bool _committed;
    private bool _disposed;

    /// <summary>Starts a set in <paramref name="directory"/>, which must not exist.</summary>
    public DirectoryOutput(ResourceBudgetLedger budgets, string directory)
        : this(budgets, directory, NoPublicationFaultInjector.Instance) { }

    internal DirectoryOutput(ResourceBudgetLedger budgets, string directory, IPublicationFaultInjector faults)
    {
        _budgets = budgets ?? throw new ArgumentNullException(nameof(budgets));
        _faults = faults ?? throw new ArgumentNullException(nameof(faults));
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        EnsureAbsent(Directory);
    }

    /// <summary>The directory the set is written into.</summary>
    public string Directory { get; }

    /// <summary>
    /// Refuses a path that holds something before the input is read, as the file or the directory
    /// it is (<c>OUTPUT_EXISTS</c>); a path through a link is <c>OUTPUT_UNWRITABLE</c>.
    /// </summary>
    public static void EnsureAbsent(string directory)
    {
        if (File.Exists(directory))
        {
            throw CliErrors.OutputExists(directory);
        }

        if (System.IO.Directory.Exists(directory))
        {
            throw CliErrors.OutputDirectoryExists(directory);
        }

        OutputPathValidator.EnsureSafeDirectory(directory);
    }

    /// <summary>
    /// Writes one file of the set; the name is claimed with <see cref="FileMode.CreateNew"/> first,
    /// so a file another process put there is <c>OUTPUT_EXISTS</c> and never written over.
    /// </summary>
    public PublishedFile Write(string name, Action<string> write)
    {
        // The set writes only inside its directory, whatever name a command derived.
        if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name || OutputPathValidator.IsUnsafeSegment(name))
        {
            throw new ArgumentException($"'{name}' is no plain file name the command chose.", nameof(name));
        }

        string path = Path.Combine(Directory, name);
        if (!_known.Add(path))
        {
            throw new ArgumentException($"'{name}' is already a file of the set.", nameof(name));
        }

        _budgets.EnsureWithin(ResourceBudgetKinds.OutputSetEntries, _known.Count, "items", "output-set-admission");
        Create();
        try
        {
            File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose();
        }
        catch (IOException) when (File.Exists(path) || System.IO.Directory.Exists(path))
        {
            throw CliErrors.OutputExists(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw CliErrors.OutputUnwritable(path, "the file could not be created", exception, "write");
        }

        _written.Add(path);
        try
        {
            write(path);
        }
        catch (Exception exception) when (SafeFileWriter.IsOwnFileFailure(exception))
        {
            throw CliErrors.OutputUnwritable(path, "the output could not be written", exception, "write");
        }

        return Account(path);
    }

    /// <summary>
    /// Writes a file whose engine writes more files beside it, and returns them all, the file
    /// first: the directory was new, so whatever is in it now is this set's.
    /// </summary>
    public IReadOnlyList<PublishedFile> WriteWithCompanions(string name, Action<string> save)
    {
        PublishedFile file;
        int claimed = _written.Count;
        try
        {
            file = Write(name, save);
        }
        catch when (_written.Count > claimed)
        {
            // What the engine wrote before it failed is deleted with the set. Before the file is
            // claimed the engine has not run, and nothing in the directory is the set's.
            Adopt(account: false);
            throw;
        }

        return [file, .. Adopt(account: true)];
    }

    /// <summary>
    /// Keeps the set. A failure the ledger recorded, or a cancellation, still deletes it, since
    /// the command then fails.
    /// </summary>
    public void Commit()
    {
        _budgets.ThrowIfFailed();
        _budgets.Cancellation.ThrowIfCancellationRequested();
        _committed = true;
        _budgets.MarkOutputsCommitted();
    }

    /// <summary>
    /// Without a commit, deletes the set's files, then the directories it created when they are
    /// empty, and records the directory when something stays in it.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_committed)
        {
            return;
        }

        foreach (string file in Enumerable.Reverse(_written))
        {
            TryDelete(file, directory: false);
        }

        foreach (string directory in _subdirectories.OrderByDescending(static directory => directory.Length))
        {
            TryDelete(directory, directory: true);
        }

        _directories.CleanUp();
        if (_created && System.IO.Directory.Exists(Directory))
        {
            _budgets.RetainStaging(Directory);
        }
    }

    // Creates the missing parents, then the directory itself exclusively, so one another process
    // created first is OUTPUT_EXISTS and stays as it is.
    private void Create()
    {
        if (_created)
        {
            return;
        }

        // A drive root that does not exist passes EnsureAbsent and has no parent.
        string parent = Path.GetDirectoryName(Directory)
            ?? throw CliErrors.OutputUnwritable(Directory, "the directory has no parent", phase: "directory-create");
        try
        {
            _directories.Ensure(parent);
            _faults.Hit(new PublicationFaultPoint(PublicationFaultKind.Publish, 0, Directory));
            if (!_directories.CreateNew(Directory))
            {
                throw File.Exists(Directory) ? CliErrors.OutputExists(Directory) : CliErrors.OutputDirectoryExists(Directory);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw CliErrors.OutputUnwritable(Directory, "the directory could not be created", exception, "directory-create");
        }

        _created = true;
    }

    private PublishedFile Account(string path)
    {
        long size = new FileInfo(path).Length;
        _budgets.Consume(ResourceBudgetKinds.OutputBytes, size, "bytes", "output-set-stage");
        return new PublishedFile(path, size);
    }

    // Takes every entry the engine wrote into the directory as the set's, so a failure deletes it,
    // without following a link; when accounting, refuses a link and returns the new files in
    // ordinal order of their relative paths.
    private List<PublishedFile> Adopt(bool account)
    {
        var found = new List<string>();
        var pending = new Stack<string>();
        string? link = null;
        if (_created)
        {
            pending.Push(Directory);
        }

        while (pending.TryPop(out string? directory))
        {
            foreach (FileSystemInfo entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", Entries))
            {
                bool isDirectory = entry is DirectoryInfo;
                if (_known.Add(entry.FullName))
                {
                    (isDirectory ? _subdirectories : found).Add(entry.FullName);
                }

                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    link ??= entry.FullName;
                }
                else if (isDirectory)
                {
                    pending.Push(entry.FullName);
                }
            }
        }

        _written.AddRange(found);
        if (!account)
        {
            return [];
        }

        if (link is not null)
        {
            throw CliErrors.OutputUnwritable(link, "the directory holds a link, which is not published", phase: "directory-seal");
        }

        _budgets.EnsureWithin(ResourceBudgetKinds.OutputSetDirectories, _subdirectories.Count, "items", "output-directory-admission");
        _budgets.EnsureWithin(ResourceBudgetKinds.OutputSetEntries, _written.Count, "items", "output-set-admission");
        return [.. found
            .OrderBy(path => Path.GetRelativePath(Directory, path).Replace('\\', '/'), StringComparer.Ordinal)
            .Select(Account)];
    }

    // Deletes a file, a directory when it is empty, or a link the engine wrote, never what a link
    // names; what cannot be deleted keeps the directory, which Dispose then records.
    private static void TryDelete(string path, bool directory)
    {
        try
        {
            if (directory)
            {
                System.IO.Directory.Delete(path, recursive: false);
                return;
            }

            if (FilePublicationOwnedDelete.TryGetAttributesNoFollow(path) is { } attributes && attributes.HasFlag(FileAttributes.ReadOnly))
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }

            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Part of a set that failed stays ({0}).", exception.GetType().Name);
        }
    }
}
