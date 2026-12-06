using System.Collections.Frozen;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.IO.Paths;
using Aspose.Cli.Sdk.IO.Publication;

namespace Aspose.Cli.Sdk.IO.Extraction;

/// <summary>
/// Bounds extracted files and writes them into a new directory (<see cref="DirectoryOutput"/>),
/// each under a plain file name the command chooses and never under one a document gives: a
/// file the document names, such as an attachment, is numbered by its kind instead. The
/// directory is created with the first file, so an extraction of nothing creates none.
/// </summary>
public sealed class ExtractionGuard : IDisposable
{
    /// <summary>
    /// The extensions a file the document names keeps: documents, images and plain text that
    /// open in a viewer, never a program, script, shortcut or shell setting. Any other is
    /// <c>.bin</c>.
    /// </summary>
    private static readonly FrozenSet<string> SafeExtensions = new[]
    {
        ".pdf", ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp", ".rtf",
        ".txt", ".csv", ".md", ".json", ".xml",
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".webp",
    }.ToFrozenSet(StringComparer.Ordinal);

    private readonly ExtractionBudgetLedger _budget;
    private readonly DirectoryOutput _output;
    private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <summary>Creates a guarded extraction into the new directory <paramref name="root"/>.</summary>
    /// <param name="resourceBudgets">The invocation's resource budgets.</param>
    /// <param name="root">The extraction directory, which does not exist yet.</param>
    /// <param name="maxItems">The most files the extraction may create.</param>
    /// <param name="maxBytes">The most bytes the extraction may write.</param>
    public ExtractionGuard(ResourceBudgetLedger resourceBudgets, string root,
        int maxItems = PublicationLimits.MaximumEntries, long maxBytes = 512L * 1024 * 1024)
        : this(resourceBudgets, root, maxItems, maxBytes, NoPublicationFaultInjector.Instance) { }

    internal ExtractionGuard(ResourceBudgetLedger resourceBudgets, string root,
        int maxItems, long maxBytes, IPublicationFaultInjector faults)
    {
        ArgumentNullException.ThrowIfNull(resourceBudgets);
        _budget = new ExtractionBudgetLedger(maxItems,
            Math.Min(maxBytes, resourceBudgets.Remaining(ResourceBudgetKinds.OutputBytes)));
        _output = new DirectoryOutput(resourceBudgets, Path.GetFullPath(root), faults);
    }

    /// <summary>
    /// Writes one file of <paramref name="bytes"/> as <see cref="Stage"/> does and returns the
    /// facts of the file it publishes, from which <c>FileObjects.Companion</c> describes it in a
    /// result.
    /// </summary>
    /// <param name="name">The file name the command chose, such as <c>table-001.csv</c>.</param>
    /// <param name="bytes">The file's content.</param>
    public PublishedFile StageAllBytes(string name, byte[] bytes) =>
        Stage(name, bytes.LongLength, stream => stream.Write(bytes));

    /// <summary>
    /// Writes a file the document names, such as an attachment, as the next of its
    /// <paramref name="kind"/>: <c>&lt;kind&gt;-0001</c> and on, with the extension of
    /// <paramref name="documentName"/> when it is a safe one and <c>.bin</c> otherwise. The
    /// document's name is no part of the path; a result reports it as a value.
    /// </summary>
    /// <param name="kind">What the file is, such as <c>attachment</c>.</param>
    /// <param name="documentName">The name the document gives the file, untrusted; null when it gives none.</param>
    /// <param name="sizeBytes">The size the document declares, reserved against the budget.</param>
    /// <param name="write">Writes the content.</param>
    public PublishedFile StageNamedByDocument(string kind, string? documentName, long sizeBytes, Action<Stream> write)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        int number = _numbers.GetValueOrDefault(kind) + 1;
        _numbers[kind] = number;
        return Stage($"{kind}-{number:0000}{SafeExtension(documentName)}", sizeBytes, write);
    }

    /// <summary>
    /// Writes one file named <paramref name="name"/> into the directory and returns its facts.
    /// </summary>
    /// <param name="name">The plain file name the command chose, never one from the document.</param>
    /// <param name="sizeBytes">The expected size, reserved against the budget.</param>
    /// <param name="write">Writes the content.</param>
    public PublishedFile Stage(string name, long sizeBytes, Action<Stream> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name || OutputPathValidator.IsUnsafeSegment(name))
        {
            throw new ArgumentException($"'{name}' is no plain file name the command chose.", nameof(name));
        }
        try
        {
            _budget.ReserveFile(sizeBytes);
            long reserved = Math.Max(0, sizeBytes);
            long limit = _budget.WriteLimit(reserved);
            return _output.Write(name, path =>
            {
                using var file = new FileStream(path, FileMode.Truncate, FileAccess.ReadWrite, FileShare.None);
                using Stream bounded = _budget.Bound(file, limit, name);
                write(bounded);
                bounded.Flush();
                ByteOrderMarks.Unless(KeepsByteOrderMark, file);
                _budget.Reconcile(reserved, bounded.Length);
            });
        }
        catch { Dispose(); throw; }
    }

    /// <summary>
    /// Whether a file keeps the UTF-8 byte order mark its write starts it with
    /// (<see cref="ByteOrderMarks"/>); the write pipeline decides it for the extraction it begins.
    /// </summary>
    internal bool KeepsByteOrderMark { get; init; } = true;

    public void Commit()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _output.Commit();
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _output.Dispose();
    }

    // The extension of a name the document gave, when it is a safe one; .bin otherwise.
    private static string SafeExtension(string? documentName)
    {
        string extension = Path.GetExtension(documentName ?? string.Empty).ToLowerInvariant();
        return SafeExtensions.Contains(extension) ? extension : ".bin";
    }
}
