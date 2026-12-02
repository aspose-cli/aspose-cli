using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using System.Runtime.ExceptionServices;
using Aspose.Cli.Sdk.IO.Budgets;

namespace Aspose.Cli.Sdk.IO.Input;

/// <summary>A resource a document names that was left out of the output, and why.</summary>
/// <param name="Reference">
/// The address the engine asked for the resource by. A local path below the input folder is named
/// relative to it, and any other one by its full path. The name is whole: a warning or an error's
/// details write a long one shortened (<see cref="LocalDocumentResourceLoader.Shortened"/>).
/// </param>
/// <param name="Reason">Why it was left out, such as <c>not found</c> or <c>outside the input folder</c>.</param>
public sealed record OmittedResource(string Reference, string Reason);

/// <summary>Owns one document's external resource policy, budgets and callback lifetime.</summary>
public sealed class LocalDocumentResourceLoader : IDisposable
{
    /// <summary>The most omitted resources an omission warning names; it counts the rest.</summary>
    public const int ListedResources = 10;

    private const int ReferenceLength = 120;
    private readonly Uri _baseUri;
    private readonly string _root;
    private readonly VerifiedFileBoundary _boundary;
    private readonly ResourceBudgetLedger _budgets;
    private readonly int _maximumItems;
    private readonly long _maximumItemBytes;
    private readonly long _maximumTotalBytes;
    private readonly object _gate = new();
    private readonly SortedDictionary<string, string> _omitted = new(StringComparer.Ordinal);
    // The name of every address the engine gave when it asked for an omitted resource, which a
    // request with no address is matched against.
    private readonly HashSet<string> _addresses = new(StringComparer.Ordinal);
    private int _items;
    private long _totalBytes;
    private bool _disposed;
    private ExceptionDispatchInfo? _failure;
    private Exception? _refusedImage;

    public LocalDocumentResourceLoader(
        string documentPath,
        ResourceBudgetLedger budgets,
        int maximumItems = 256,
        long maximumItemBytes = 32L * 1024 * 1024,
        long maximumTotalBytes = 128L * 1024 * 1024)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentPath);
        _budgets = budgets ?? throw new ArgumentNullException(nameof(budgets));
        if (maximumItems < 1 || maximumItemBytes < 1 || maximumTotalBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumItems),
                "Local resource limits must be positive.");
        }
        _root = Path.GetDirectoryName(Path.GetFullPath(documentPath))!;
        _baseUri = FolderUri(_root);
        _boundary = new VerifiedFileBoundary(_root);
        // The gate names the files it blocks for this document as this loader names them.
        NetworkGate.NameFilesBelow(_root);
        _maximumItems = maximumItems;
        _maximumItemBytes = maximumItemBytes;
        _maximumTotalBytes = maximumTotalBytes;
    }

    /// <summary>
    /// The input folder's file URI, which names the folder whole (<see cref="FileUri"/>): the base
    /// native importers resolve relative resource references against.
    /// </summary>
    public string BaseUri => _baseUri.AbsoluteUri;

    /// <summary>
    /// The resources left out so far, in ordinal order of their names, each once with the first
    /// reason it was left out for: an engine that asks for one resource again, by its name or with
    /// no address by an address it gave for it before, leaves it out once, and one that asks on
    /// several threads asks in no fixed order.
    /// </summary>
    public IReadOnlyList<OmittedResource> Omitted
    {
        get { lock (_gate) { return [.. _omitted.Select(static item => new OmittedResource(item.Key, item.Value))]; } }
    }

    public int OmittedCount { get { lock (_gate) { return _omitted.Count; } } }

    /// <summary>
    /// The completeness warning for external resources a document engine was denied, known only
    /// by their number, or null when none were.
    /// </summary>
    public static Warning? OmissionWarning(int omitted) => omitted <= 0 ? null : new Warning(WarningCodes.RemoteResourcesBlocked, $"{omitted} resource(s) the document references were omitted.")
    {
        AffectsCompleteness = true,
    };

    /// <summary>
    /// The completeness warning naming the resources left out and why, at most
    /// <see cref="ListedResources"/> of them, or null when none were. Every product reports
    /// omitted resources through this one warning; a reference several loaders left out is
    /// named once.
    /// </summary>
    public static Warning? OmissionWarning(IEnumerable<OmittedResource> omitted)
    {
        ArgumentNullException.ThrowIfNull(omitted);
        OmittedResource[] distinct = [.. omitted.DistinctBy(static item => item.Reference, StringComparer.Ordinal)];
        if (distinct.Length == 0)
        {
            return null;
        }

        return new Warning(WarningCodes.RemoteResourcesBlocked, $"{distinct.Length} resource(s) the document references were omitted: {Describe(distinct)}.")
        {
            AffectsCompleteness = true,
        };
    }

    /// <summary>
    /// Names the first <see cref="ListedResources"/> omitted resources with their reasons, as
    /// the omission warning does, and counts the rest.
    /// </summary>
    public static string Describe(IReadOnlyCollection<OmittedResource> omitted)
    {
        ArgumentNullException.ThrowIfNull(omitted);
        string listed = string.Join(", ", omitted.Take(ListedResources).Select(static item => $"{Shortened(item.Reference)} ({item.Reason})"));
        return omitted.Count > ListedResources ? $"{listed}, and {omitted.Count - ListedResources} more" : listed;
    }

    /// <summary>The completeness warning for this document's omitted resources, after any fatal callback failure.</summary>
    public Warning? Warning
    {
        get
        {
            ThrowIfFailed();
            return OmissionWarning(Omitted);
        }
    }

    /// <summary>
    /// Propagates a fatal callback failure even if an engine caught it internally, and the
    /// refusal of an image once: it fails the load that read the image, not the document.
    /// </summary>
    public void ThrowIfFailed()
    {
        lock (_gate)
        {
            _failure?.Throw();
            if (_refusedImage is { } refused)
            {
                _refusedImage = null;
                throw refused;
            }

            _budgets.Cancellation.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// Reads a verified local resource in full. Rejected resources return an empty result and
    /// are recorded with their reason; shared budget failures and cancellation abort
    /// the operation. An image that
    /// <see cref="ImageInput"/> refuses, when the caller reads an image, fails the load that
    /// reads it: it is thrown here and once more by the next <see cref="ThrowIfFailed"/>, in case
    /// the engine swallowed it. An admitted SVG image comes back with only what it holds itself
    /// (<see cref="ImageInput"/>), and one that does not parse as XML is omitted.
    /// </summary>
    /// <param name="reference">
    /// The address the engine asks for the resource by, resolved against the input folder: it is
    /// read, and it names an omitted resource.
    /// </param>
    /// <param name="data">The resource's bytes, or empty when it was rejected.</param>
    /// <param name="image">Whether the document embeds the resource as an image, which must then be intact.</param>
    /// <param name="original">
    /// The other address the engine gives for the resource, such as Aspose.Words' OriginalUri,
    /// which is never read. When <paramref name="reference"/> is empty it names an omitted
    /// resource, and the request is the resource an earlier request gave that address for.
    /// Given beside a reference, it is kept for such a later request, so a caller gives it only
    /// when the engine asks again by it.
    /// </param>
    /// <param name="asPath">
    /// Whether the engine gives <paramref name="reference"/> as a file path rather than a URI
    /// reference: one that is no absolute URI then names the file of that name, its <c>%</c>,
    /// <c>#</c> and <c>?</c> included. A Windows path on a drive is read as a path either way, and
    /// any other absolute URI as a URI.
    /// </param>
    public bool TryRead(string? reference, out byte[] data, bool image = false, string? original = null, bool asPath = false)
    {
        data = [];
        Exception? refused;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            try
            {
                ThrowIfFailed();
                if (_items >= _maximumItems) { return Omit(reference, original, asPath, $"over the limit of {_maximumItems} resources"); }
                _items++;
                if (Resolve(reference, asPath, out string? path) is { } unresolved)
                {
                    return Omit(reference, original, asPath, unresolved);
                }
                if (!FilePaths.IsWithin(_root, path!, allowEqual: false))
                {
                    return Omit(reference, original, asPath, "outside the input folder");
                }
                using VerifiedReadLease? stream = _boundary.TryOpenRead(path!);
                if (stream is null)
                {
                    return Omit(reference, original, asPath, File.Exists(path) || Directory.Exists(path) ? "not an ordinary file" : "not found");
                }
                long length = stream.Length;
                if (length > _maximumItemBytes || length > Array.MaxLength)
                {
                    return Omit(reference, original, asPath, "too large");
                }
                if (length > _maximumTotalBytes - _totalBytes)
                {
                    return Omit(reference, original, asPath, "over the total size limit for resources");
                }
                _totalBytes += length;
                // Reserve before allocating or reading; failed attempts cannot reclaim a budget.
                _budgets.Consume(ResourceBudgetKinds.InputBytes, length, "bytes", "document-resource");
                _budgets.Consume(ResourceBudgetKinds.MemoryBufferBytes, length, "bytes", "document-resource");
                byte[] buffer = new byte[(int)length];
                int offset = 0;
                while (offset < buffer.Length)
                {
                    _budgets.Cancellation.ThrowIfCancellationRequested();
                    int read = stream.Read(buffer, offset, Math.Min(64 * 1024, buffer.Length - offset));
                    if (read == 0)
                    {
                        return Omit(reference, original, asPath, "changed while it was read");
                    }
                    offset += read;
                }
                _budgets.Cancellation.ThrowIfCancellationRequested();
                if (stream.ReadByte() != -1 || stream.Length != length)
                {
                    return Omit(reference, original, asPath, "changed while it was read");
                }
                refused = image ? ImageInput.Refusal(buffer, _budgets, path!, ImageInput.Corrupt) : null;
                byte[]? content = image && refused is null ? ImageInput.KeepInternal(buffer) : buffer;
                if (content is null)
                {
                    // An SVG that cannot be cleaned is left out like any refused resource.
                    return Omit(reference, original, asPath, "not a supported image");
                }

                if (refused is null)
                {
                    NetworkGate.Permit(path!);
                    data = content;
                    return true;
                }
            }
            catch (Exception exception) when (exception is CliException or OperationCanceledException)
            {
                _failure ??= ExceptionDispatchInfo.Capture(exception);
                throw;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Omit(reference, original, asPath, "unreadable");
            }

            _refusedImage = refused;
        }

        throw refused;
    }

    /// <summary>
    /// Resolves a reference to a local path (<see cref="Locate"/>), or returns why it names none.
    /// The boundary validates the path as resolved, ADS and Win32 aliases included.
    /// </summary>
    private string? Resolve(string? reference, bool asPath, out string? path)
    {
        path = null;
        if (string.IsNullOrWhiteSpace(reference))
        {
            // As Aspose.Words asks for a linked image (WORDS-RESOURCE-EMPTY-URI); another address
            // the engine gives is not resolved in its place.
            return "no address from the engine";
        }
        if (FilePaths.IsRemoteOrDevice(reference))
        {
            return "network address";
        }
        try
        {
            return Locate(reference, _baseUri, asPath, out path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            path = null;
            return "not a file reference";
        }
    }

    /// <summary>
    /// The local path a reference names, which the loader reads and a local address that is
    /// absolute is named by, or why it names none: a Windows path on a drive as the path it is
    /// (<see cref="IsDrivePath"/>), any other reference as a URI reference against
    /// <paramref name="baseUri"/>, the input folder's file URI, and a relative path given as one
    /// (<paramref name="asPath"/>) as the URI reference that spells it. With no base, only an
    /// absolute reference names a path.
    /// </summary>
    private static string? Locate(string reference, Uri? baseUri, bool asPath, out string? path)
    {
        path = null;
        if (IsDrivePath(reference, out string? local))
        {
            path = local;
            return local is null ? "not a file reference" : null;
        }

        // A path is spelled with its '%', '#' and '?' escaped, which keeps them in the file's
        // name: unescaped, the first starts an escape and the others end it.
        string address = asPath && !Uri.TryCreate(reference, UriKind.Absolute, out _) ? Escaped(reference) : reference;
        if (!(baseUri is null ? Uri.TryCreate(address, UriKind.Absolute, out Uri? resolved) : Uri.TryCreate(baseUri, address, out resolved)))
        {
            return "not a file reference";
        }
        if (!resolved.IsFile || resolved.IsUnc)
        {
            return "network address";
        }
        if (!string.IsNullOrEmpty(resolved.Query) || !string.IsNullOrEmpty(resolved.Fragment))
        {
            return "not a file reference";
        }
        path = resolved.LocalPath;
        return null;
    }

    /// <summary>The file URI of a folder (<see cref="FileUri"/>), which relative references resolve against.</summary>
    private static Uri FolderUri(string folder) =>
        new(FileUri(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar));

    /// <summary>
    /// Leaves out the resource the engine asked for by <paramref name="reference"/>, or by
    /// <paramref name="original"/> when that is empty, which names it. A resource is listed once,
    /// with the first reason. A request with an address is the resource of its name. One with
    /// none is the resource an earlier request gave its other address for, as Aspose.Words asks
    /// again at the save with no address and an address of the load (WORDS-RESOURCE-EMPTY-URI);
    /// only such a request is matched so, since another address, as an HTML reference relative to
    /// the page or its base, can be the name of another resource.
    /// </summary>
    private bool Omit(string? reference, string? original, bool asPath, string reason)
    {
        bool addressed = !string.IsNullOrWhiteSpace(reference);
        string name = addressed ? ReferenceName(reference!, asPath) : ReferenceName(original ?? string.Empty);
        if (addressed || !_addresses.Contains(name))
        {
            _omitted.TryAdd(name, reason);
        }

        if (addressed)
        {
            _addresses.Add(name);
        }
        if (!string.IsNullOrWhiteSpace(original))
        {
            _addresses.Add(ReferenceName(original));
        }

        return false;
    }

    /// <summary>
    /// How a warning names a reference: a local address that is absolute (a Windows path, a file
    /// URI, a path rooted on no drive) by the path the loader reads for it (<see cref="Locate"/>),
    /// relative to the input folder when below it and whole otherwise; any other as given, but a
    /// network address loses its query. The name is whole; only what writes it shortens it
    /// (<see cref="Shortened"/>).
    /// </summary>
    /// <param name="reference">The address the engine asked for a resource by.</param>
    /// <param name="asPath">Whether the engine gives the address as a file path, as <see cref="TryRead"/> takes it.</param>
    public string ReferenceName(string reference, bool asPath = false) => NameOf(reference, _root, asPath);

    /// <inheritdoc cref="ReferenceName(string, bool)"/>
    /// <param name="reference">The address the engine asked for a resource by.</param>
    /// <param name="root">The input folder, or null when there is none: a local file is then named by its full path.</param>
    /// <param name="asPath">Whether the engine gives the address as a file path.</param>
    internal static string NameOf(string reference, string? root, bool asPath = false)
    {
        ArgumentNullException.ThrowIfNull(reference);
        string named = reference.Trim();
        if (named.Length == 0)
        {
            return "(empty)";
        }

        try
        {
            if ((Path.IsPathRooted(named) || Uri.TryCreate(named, UriKind.Absolute, out _))
                && Locate(reference, root is null ? null : FolderUri(root), asPath, out string? path) is null)
            {
                // A path that holds a NUL, which no Windows path can, is named as unreadable.
                return path!.Contains('\0', StringComparison.Ordinal) ? "(unreadable reference)"
                    : root is not null && FilePaths.IsWithin(root, path, allowEqual: false)
                        ? path[(Path.EndsInDirectorySeparator(root) ? root.Length : root.Length + 1)..]
                    : path;
            }

            // What names no path the loader reads is named as before.
            string? local = Uri.TryCreate(named, UriKind.Absolute, out Uri? uri)
                ? uri.IsFile ? uri.LocalPath : null
                : Path.IsPathFullyQualified(named) || named.StartsWith('\\') || named.StartsWith('/') ? named : null;
            if (local is not null)
            {
                // A path rooted on no drive is on the input folder's, as the loader resolves it.
                string full = root is null ? Path.GetFullPath(local) : Path.GetFullPath(local, root);
                named = root is not null && FilePaths.IsWithin(root, full, allowEqual: false)
                    ? Path.GetRelativePath(root, full)
                    : full;
            }
            else if (uri is not null && !string.IsNullOrEmpty(uri.Query))
            {
                named = uri.GetLeftPart(UriPartial.Path);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            named = "(unreadable reference)";
        }

        return named;
    }

    /// <summary>
    /// Whether a reference is a Windows path on a drive, such as <c>D:\x</c> or <c>D:/x</c>, and if
    /// so the one local path that is both read and named: the path its file URI
    /// (<see cref="FileUri"/>) holds, with its dot segments removed as a URI removes them, or null
    /// when that is no URI or holds a NUL, which no Windows path can. White space before the drive
    /// is no part of the path, as a URI drops it; white space after it is, so the boundary judges
    /// an alias such as <c>x.png </c> itself.
    /// </summary>
    private static bool IsDrivePath(string reference, out string? path)
    {
        string spelled = reference.TrimStart();
        path = null;
        if (spelled is not [var drive, ':', '\\' or '/', ..] || !char.IsAsciiLetter(drive))
        {
            return false;
        }

        path = Uri.TryCreate(FileUri(spelled), UriKind.Absolute, out Uri? uri) && !uri.LocalPath.Contains('\0', StringComparison.Ordinal)
            ? uri.LocalPath
            : null;
        return true;
    }

    /// <summary>
    /// The file URI that names a full local path whole, which the URI of a Windows path read as
    /// one does not: that decodes escapes the path's names hold, such as <c>%41</c> and UTF-8's.
    /// The path's <c>%</c>, <c>#</c> and <c>?</c> are escaped (<see cref="Escaped"/>), and its
    /// spaces, which a URI drops at its end; a share, <c>\\server\share\x</c>, is
    /// <c>file://server/share/x</c>.
    /// </summary>
    private static string FileUri(string path)
    {
        string spelled = Escaped(path).Replace(" ", "%20", StringComparison.Ordinal).Replace('\\', '/');
        return spelled.StartsWith("//", StringComparison.Ordinal) ? "file:" + spelled : "file:///" + spelled;
    }

    /// <summary>
    /// A path as a URI reference: its <c>%</c>, <c>#</c> and <c>?</c> escaped, which a URI reads
    /// as an escape, a fragment and a query.
    /// </summary>
    private static string Escaped(string path) => path
        .Replace("%", "%25", StringComparison.Ordinal)
        .Replace("#", "%23", StringComparison.Ordinal)
        .Replace("?", "%3F", StringComparison.Ordinal);

    /// <summary>
    /// A resource's name as a warning or an error's details writes it: when it is longer than 120
    /// characters, its first 60 and its last 60 with "..." between them, so its file name stays.
    /// A cut that would fall inside a surrogate pair leaves the pair out whole. Resources are
    /// listed and told apart by their whole names.
    /// </summary>
    public static string Shortened(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length <= ReferenceLength)
        {
            return name;
        }

        const int Half = ReferenceLength / 2;
        int head = char.IsHighSurrogate(name[Half - 1]) ? Half - 1 : Half;
        int tail = char.IsLowSurrogate(name[^Half]) ? Half - 1 : Half;
        return name[..head] + "..." + name[^tail..];
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }
    }
}
