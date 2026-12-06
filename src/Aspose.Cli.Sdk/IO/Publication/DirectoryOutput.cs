using System.Diagnostics;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.IO.Paths;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>
/// Writes a set of files into a new directory, one that does not exist when the command starts.
/// The directory, and the parents it lacks, are created when the first file is written: the
/// directory exclusively, so one that another process creates first is <c>OUTPUT_EXISTS</c> and
/// stays as it is. Each file is written under its final name, so another process can see part of
/// the set while it is written. A set of no files creates nothing. A set that is not committed
/// deletes the files it wrote and the directories it created; what cannot be deleted stays, and
/// the directory is recorded with the invocation (<see cref="ResourceBudgetLedger.RetainedStaging"/>),
/// which an error names as its <c>directory</c>.
/// </summary>
public sealed class DirectoryOutput : IDisposable
{
    private static readonly EnumerationOptions Entries = new() { AttributesToSkip = 0, RecurseSubdirectories = false };

    private readonly ResourceBudgetLedger _budgets;
    private readonly IPublicationFaultInjector _faults;
    private readonly OwnedOutputDirectories _directories = new();
    private readonly List<string> _written = [];
    private readonly List<string> _subdirectories = [];
    private readonly HashSet<string> _known = new(FilePaths.Comparer);
    private bool _created;
    private bool _committed;
    private bool _disposed;

    /// <summary>Starts a set of files in <paramref name="directory"/>, which must not exist.</summary>
    /// <param name="budgets">The invocation's budgets.</param>
    /// <param name="directory">The directory the set is written into.</param>
    /// <exception cref="CliException"><c>OUTPUT_EXISTS</c> when a file or a directory is at its path.</exception>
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
    /// Refuses a directory output whose path holds something: a file or a directory is
    /// <c>OUTPUT_EXISTS</c>, and a path through a link or a device is <c>OUTPUT_UNWRITABLE</c>.
    /// </summary>
    /// <param name="directory">The absolute path of the directory to create.</param>
    public static void EnsureAbsent(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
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
    /// Writes one file of the set under a name the command chose and returns its facts. The first
    /// file creates the directory.
    /// </summary>
    /// <param name="name">A plain file name, unique in the set.</param>
    /// <param name="write">Writes the file at the path it is given, which exists and is empty.</param>
    /// <exception cref="CliException">
    /// <c>OUTPUT_EXISTS</c> when another process created the directory, or a file of that name in
    /// it, first; <c>OUTPUT_UNWRITABLE</c> when the directory or the file cannot be created.
    /// </exception>
    public PublishedFile Write(string name, Action<string> write)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(write);
        if (_committed)
        {
            throw new InvalidOperationException("The directory output is already committed.");
        }

        if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name || OutputPathValidator.IsUnsafeSegment(name))
        {
            throw new ArgumentException($"'{name}' is no plain file name the command chose.", nameof(name));
        }

        string path = Path.Combine(Directory, name);
        if (!_known.Add(path))
        {
            throw new ArgumentException($"'{name}' is already a file of the set.", nameof(name));
        }

        Admit(_known.Count);
        Create();
        try
        {
            using (new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1))
            {
            }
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
        catch (Exception exception) when (IsOwnFileFailure(exception))
        {
            throw CliErrors.OutputUnwritable(path, "the output could not be written", exception, "write");
        }

        return Account(path);
    }

    /// <summary>
    /// Writes a file whose engine also writes files of its own beside it, such as the images of a
    /// Markdown document, and returns every file of the set: the file first, then the others in
    /// ordinal order of their paths in the directory. The directory was empty before, so every
    /// file in it now is counted as written by this set.
    /// </summary>
    /// <param name="name">The file's plain name.</param>
    /// <param name="save">Saves the file at the path it is given.</param>
    /// <exception cref="CliException">
    /// What <see cref="Write"/> reports; <c>OUTPUT_UNWRITABLE</c> when the engine wrote a link.
    /// </exception>
    public IReadOnlyList<PublishedFile> WriteWithCompanions(string name, Action<string> save)
    {
        PublishedFile file;
        try
        {
            file = Write(name, save);
        }
        catch
        {
            // What the engine wrote before it failed is deleted with the set.
            Adopt(account: false);
            throw;
        }

        return [file, .. Adopt(account: true)];
    }

    /// <summary>
    /// Ends the set: its files stay. From here on the invocation no longer listens to the
    /// caller's cancellation.
    /// </summary>
    public void Commit()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _budgets.ThrowIfFailed();
        _budgets.Cancellation.ThrowIfCancellationRequested();
        _committed = true;
        _budgets.MarkOutputsCommitted();
    }

    /// <summary>
    /// Deletes what a set that was not committed wrote: its files, then the directories it
    /// created, each only when it is empty.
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

        if (!_created)
        {
            // Parents created for a directory that another process created first.
            _directories.CleanUp();
            return;
        }

        bool complete = true;
        try
        {
            _faults.Hit(new PublicationFaultPoint(PublicationFaultKind.Cleanup, -1, Directory));
            foreach (string file in Enumerable.Reverse(_written))
            {
                complete &= TryDeleteFile(file);
            }

            foreach (string directory in _subdirectories.OrderByDescending(static directory => directory.Length))
            {
                complete &= TryDeleteDirectory(directory);
            }
        }
        catch (IOException)
        {
            complete = false;
        }

        _directories.CleanUp();
        if (!complete || System.IO.Directory.Exists(Directory))
        {
            _budgets.RetainStaging(Directory);
        }
    }

    // Creates the directory before the first file: its missing parents, then itself, exclusively.
    private void Create()
    {
        if (_created)
        {
            return;
        }

        string parent = Path.GetDirectoryName(Directory)
            ?? throw CliErrors.OutputUnwritable(Directory, "the directory has no parent", phase: "directory-create");
        try
        {
            OutputPathValidator.EnsureSafeDirectory(Directory);
            _directories.Ensure(parent);
            _faults.Hit(new PublicationFaultPoint(PublicationFaultKind.Publish, 0, Directory));
            if (!_directories.CreateNew(Directory))
            {
                EnsureAbsent(Directory);
                throw CliErrors.OutputDirectoryExists(Directory);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw CliErrors.OutputUnwritable(Directory, "the directory could not be created", exception, "directory-create");
        }

        _created = true;
    }

    // Counts one more file of the set against the budgets.
    private void Admit(long count)
    {
        _budgets.EnsureWithin(ResourceBudgetKinds.OutputSetEntries, count, "items", "output-set-admission");
        if (count > PublicationLimits.MaximumEntries)
        {
            throw CliErrors.OutputBudgetExceeded(ResourceBudgetKinds.OutputSetEntries, count, PublicationLimits.MaximumEntries, "items", "output-set-admission");
        }
    }

    // The facts of a written file, whose bytes count against the output budget.
    private PublishedFile Account(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.Directory) || attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw CliErrors.OutputUnwritable(path, "the producer did not leave a regular file", phase: "write");
        }

        long size = new FileInfo(path).Length;
        _budgets.Consume(ResourceBudgetKinds.OutputBytes, size, "bytes", "output-set-stage");
        return new PublishedFile(path, size);
    }

    // Records every entry of the directory the set has not written itself, as an engine writes
    // them beside its file, and, when accounting, refuses a link and returns the files.
    private List<PublishedFile> Adopt(bool account)
    {
        var found = new List<string>();
        var pending = new Stack<string>();
        if (System.IO.Directory.Exists(Directory))
        {
            pending.Push(Directory);
        }

        string? link = null;
        while (pending.TryPop(out string? directory))
        {
            foreach (FileSystemInfo entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", Entries))
            {
                bool isLink = entry.Attributes.HasFlag(FileAttributes.ReparsePoint);
                if (entry is DirectoryInfo && !isLink)
                {
                    if (_known.Add(entry.FullName))
                    {
                        _subdirectories.Add(entry.FullName);
                    }

                    pending.Push(entry.FullName);
                    continue;
                }

                if (_known.Add(entry.FullName))
                {
                    if (entry is DirectoryInfo)
                    {
                        _subdirectories.Add(entry.FullName);
                    }
                    else
                    {
                        _written.Add(entry.FullName);
                        found.Add(entry.FullName);
                    }
                }

                if (isLink)
                {
                    link ??= entry.FullName;
                }
            }
        }

        if (!account)
        {
            return [];
        }

        if (link is not null)
        {
            throw CliErrors.OutputUnwritable(link, "the engine wrote a link, which is not published", phase: "directory-seal");
        }

        _budgets.EnsureWithin(ResourceBudgetKinds.OutputSetDirectories, _subdirectories.Count, "items", "output-directory-admission");
        Admit(_written.Count);
        return [.. found
            .OrderBy(path => Path.GetRelativePath(Directory, path).Replace('\\', '/'), StringComparer.Ordinal)
            .Select(Account)];
    }

    // A file failure the engine raised while it wrote is the engine's, which passes as it was thrown.
    private static bool IsOwnFileFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException && !ExceptionOrigin.FromEngine(exception);

    // Deletes a file of the set, or a link the engine wrote, never what a link names.
    private static bool TryDeleteFile(string path)
    {
        try
        {
            FileAttributes? attributes = FilePublicationOwnedDelete.TryGetAttributesNoFollow(path);
            if (attributes is null)
            {
                return true;
            }

            if (attributes.Value.HasFlag(FileAttributes.ReadOnly))
            {
                File.SetAttributes(path, attributes.Value & ~FileAttributes.ReadOnly);
            }

            File.Delete(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("A file of a set that failed stays ({0}).", exception.GetType().Name);
            return false;
        }
    }

    // Deletes a directory the engine created in the set, or a directory link, when it is empty.
    private static bool TryDeleteDirectory(string path)
    {
        try
        {
            if (FilePublicationOwnedDelete.TryGetAttributesNoFollow(path) is null)
            {
                return true;
            }

            System.IO.Directory.Delete(path, recursive: false);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("A directory of a set that failed stays ({0}).", exception.GetType().Name);
            return false;
        }
    }
}
