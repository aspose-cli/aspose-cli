using System.Collections.Concurrent;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Input;

namespace Aspose.Cli.Sdk.IO.Budgets;

/// <summary>Defaults and hard safety maxima for ordinary CLI input.</summary>
public static class ResourceBudgetDefaults
{
    public const long DefaultInputBytes = 1L << 30;
    public const long MaximumInputBytes = 4L << 30;
    public const long DefaultStandardInputBytes = 16L << 20;
    public const long MaximumStandardInputBytes = 64L << 20;
    public const long DefaultDecodedTextCharacters = 16L << 20;
    public const long MaximumDecodedTextCharacters = 64L << 20;
    public const long DefaultMemoryBufferBytes = 64L << 20;
    public const long MaximumMemoryBufferBytes = 256L << 20;
    public const long DefaultOutputBytes = 512L << 20;
    public const long MaximumOutputBytes = 2L << 30;
    public const long DefaultSecretCharacters = 4L << 10;
    public const long MaximumSecretCharacters = 16L << 10;

    /// <summary>Pixels of one raster image: 256 megapixels, about 1 GiB of 32-bit color.</summary>
    public const long RasterPixels = 256L << 20;

    /// <summary>Public global limits in stable resource-name order.</summary>
    public static IReadOnlyList<ResourceBudget> Global { get; } =
    [
        ResourceBudget.Domain(
            ResourceBudgetKinds.DecodedTextCharacters,
            DefaultDecodedTextCharacters,
            MaximumDecodedTextCharacters,
            "characters",
            "decode"),
        ResourceBudget.Domain(
            ResourceBudgetKinds.InputBytes,
            DefaultInputBytes,
            MaximumInputBytes,
            "bytes",
            "pre-runtime-and-stream",
            GlobalOptionNames.MaxInputBytes,
            InputSizeGuard.BudgetVariable),
        ResourceBudget.Domain(
            ResourceBudgetKinds.MemoryBufferBytes,
            DefaultMemoryBufferBytes,
            MaximumMemoryBufferBytes,
            "bytes",
            "buffer-allocation"),
        ResourceBudget.Domain(
            ResourceBudgetKinds.OutputBytes,
            DefaultOutputBytes,
            MaximumOutputBytes,
            "bytes",
            "output-stream"),
        ResourceBudget.Domain(ResourceBudgetKinds.OutputSetEntries,
            PublicationLimits.MaximumEntries, PublicationLimits.MaximumEntries, "items", "output-set-admission"),
        ResourceBudget.Domain(ResourceBudgetKinds.OutputSetDirectories,
            PublicationLimits.MaximumDirectories, PublicationLimits.MaximumDirectories, "items", "output-directory-admission"),
        ResourceBudget.Domain(ResourceBudgetKinds.RasterPixels,
            RasterPixels, RasterPixels, "pixels", "pre-render"),
        ResourceBudget.Domain(
            ResourceBudgetKinds.SecretCharacters,
            DefaultSecretCharacters,
            MaximumSecretCharacters,
            "characters",
            "secret-read"),
        ResourceBudget.Domain(
            ResourceBudgetKinds.StandardInputBytes,
            DefaultStandardInputBytes,
            MaximumStandardInputBytes,
            "bytes",
            "stdin-stream"),
    ];
}

/// <summary>
/// Invocation-scoped budget ledger shared by every operation in one command.
/// </summary>
public sealed class ResourceBudgetLedger
{
    private readonly IReadOnlyDictionary<string, long> _limits;
    private CliException? _failure;
    private readonly ConcurrentDictionary<string, long> _consumed;
    private readonly ConcurrentDictionary<string, AdmittedFile> _admitted;
    private readonly CancellationToken _cancellation;

    // Written by the thread that commits, read by any thread that checks, such as an engine's callback.
    private volatile bool _outputsCommitted;

    public ResourceBudgetLedger(
        IReadOnlyDictionary<string, long>? limits = null,
        CancellationToken cancellation = default)
    {
        _cancellation = cancellation;
        _limits = NormalizeLimits(limits);
        _consumed = new ConcurrentDictionary<string, long>(
            StringComparer.Ordinal);
        _admitted = new ConcurrentDictionary<string, AdmittedFile>(FilePaths.Comparer);
        Inputs = new InputSource(this);
    }

    /// <summary>
    /// The one answer to whether this invocation still listens to the caller's cancellation.
    /// Until its outputs are committed it is the caller's token: <see cref="Consume"/>,
    /// <see cref="EnsureWithin"/> and each step that checks it throw once the caller cancels,
    /// and the command leaves nothing behind. Once the outputs are committed it is a token that
    /// is never cancelled: the command finishes and reports what it wrote.
    /// </summary>
    public CancellationToken Cancellation => _outputsCommitted ? CancellationToken.None : _cancellation;

    /// <summary>
    /// Records that this invocation's outputs are in their final place, which nothing undoes:
    /// from here on <see cref="Cancellation"/> is never cancelled.
    /// </summary>
    internal void MarkOutputsCommitted() => _outputsCommitted = true;

    /// <summary>Bounded file/stdin/text reader backed by this ledger.</summary>
    public InputSource Inputs { get; }

    private readonly ConcurrentQueue<string> _retainedStaging = new();

    /// <summary>
    /// The staging directories of this invocation's publications that are still there after they
    /// ended, in the order they ended: one holding a file or directory that could not be deleted,
    /// or the originals a recovery could not put back. A result reports each with a warning and an
    /// error names the first (<c>RetainedStagingReport</c>).
    /// </summary>
    public IReadOnlyList<string> RetainedStaging => [.. _retainedStaging];

    /// <summary>Records a staging directory a publication left when it ended.</summary>
    internal void RetainStaging(string directory)
    {
        if (!_retainedStaging.Contains(directory, FilePaths.Comparer)) { _retainedStaging.Enqueue(directory); }
    }

    /// <summary>Rethrows a resource failure even if an engine caught the original read exception.</summary>
    public void ThrowIfFailed()
    {
        if (Volatile.Read(ref _failure) is { } failure) { throw failure; }
    }

    private CliException Reject(CliException failure)
    {
        Interlocked.CompareExchange(ref _failure, failure, null);
        return _failure!;
    }

    /// <summary>Returns the active limit for one stable resource name.</summary>
    public long Limit(string kind) =>
        _limits.TryGetValue(kind, out long value)
            ? value
            : throw new KeyNotFoundException(
                $"Resource budget '{kind}' is not registered.");

    /// <summary>Returns the currently unconsumed amount for one resource.</summary>
    public long Remaining(string kind)
    {
        long limit = Limit(kind);
        long consumed = _consumed.GetValueOrDefault(kind);
        return Math.Max(0, limit - consumed);
    }

    /// <summary>
    /// Atomically consumes a positive amount or raises the resource's budget error
    /// (<see cref="CliErrors.ResourceBudgetExceeded"/>).
    /// </summary>
    public void Consume(
        string kind,
        long amount,
        string unit,
        string phase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(unit);
        ArgumentException.ThrowIfNullOrWhiteSpace(phase);
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount));
        }

        ThrowIfFailed();
        Cancellation.ThrowIfCancellationRequested();
        long limit = Limit(kind);
        while (true)
        {
            bool exists = _consumed.TryGetValue(kind, out long current);
            if (amount > limit - current)
            {
                long observed = amount > long.MaxValue - current
                    ? long.MaxValue
                    : current + amount;
                throw Reject(CliErrors.ResourceBudgetExceeded(
                    kind, observed, limit, unit, phase));
            }

            long updated = current + amount;
            if (exists
                ? _consumed.TryUpdate(kind, updated, current)
                : _consumed.TryAdd(kind, updated))
            {
                return;
            }
        }
    }

    /// <summary>Checks one observed domain count without changing cumulative counters.</summary>
    public void EnsureWithin(
        string kind,
        long observed,
        string unit,
        string phase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(unit);
        ArgumentException.ThrowIfNullOrWhiteSpace(phase);
        if (observed < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(observed));
        }
        ThrowIfFailed();
        Cancellation.ThrowIfCancellationRequested();
        long limit = Limit(kind);
        if (observed > limit)
        {
            throw Reject(CliErrors.ResourceBudgetExceeded(
                kind, observed, limit, unit, phase));
        }
    }

    /// <summary>Admits a file before runtime or license initialization.</summary>
    public void AdmitFile(string path)
    {
        string full = Path.GetFullPath(path);
        FileInfo info = InputSizeGuard.ReadInfo(full);
        long limit = Limit(ResourceBudgetKinds.InputBytes);
        if (info.Length > limit)
        {
            // The input's bytes are FILE_TOO_LARGE whether its size or its read shows it.
            throw Reject(CliErrors.FileTooLarge(info.Length, limit));
        }
        _admitted[full] = new AdmittedFile(
            info.Length,
            info.LastWriteTimeUtc,
            info.CreationTimeUtc,
            FilePublicationOwnedDelete.TryGetIdentity(full));
    }

    /// <summary>
    /// Refuses a publication target that is one of this invocation's admitted inputs, compared
    /// by file identity, so no other spelling of the input (a case variant, a hard link, a
    /// junction or a short 8.3 name) lets an output replace it. The publication transaction
    /// asks it about every file it writes and every file a directory it replaces holds; an
    /// in-place edit's own input is the one target it does not ask about.
    /// </summary>
    /// <param name="target">The target path, for the error.</param>
    /// <param name="identity">The identity of the file at the target; null when there is none.</param>
    /// <exception cref="CliException"><c>OPTION_INVALID</c> when the target is an input.</exception>
    internal void EnsureNotInput(string target, FilePhysicalIdentity? identity)
    {
        if (identity is { } file && _admitted.Values.Any(input => input.Identity == file))
        {
            throw CliErrors.OutputIsInput(target);
        }
    }

    /// <summary>Rejects a file that changed after its pre-runtime admission.</summary>
    internal void VerifyAdmission(string path)
    {
        string full = Path.GetFullPath(path);
        if (!_admitted.TryGetValue(full, out AdmittedFile? expected))
        {
            AdmitFile(full);
            return;
        }

        FileInfo info = InputSizeGuard.ReadInfo(full);
        if (info.Length != expected.Length
            || info.LastWriteTimeUtc != expected.LastWriteTimeUtc
            || info.CreationTimeUtc != expected.CreationTimeUtc)
        {
            throw CliErrors.InputChanged(
                full,
                expected.Length,
                info.Length);
        }
    }

    /// <summary>
    /// Refreshes an existing admission after this invocation has successfully
    /// published the file itself. Outputs that were never admitted remain
    /// outputs; they are not silently promoted to trusted inputs.
    /// </summary>
    internal void RefreshAdmissionAfterPublication(string path)
    {
        string full = Path.GetFullPath(path);
        if (!_admitted.ContainsKey(full))
        {
            return;
        }

        FileInfo info = InputSizeGuard.ReadInfo(full);
        _admitted[full] = new AdmittedFile(
            info.Length,
            info.LastWriteTimeUtc,
            info.CreationTimeUtc,
            FilePublicationOwnedDelete.TryGetIdentity(full));
    }

    private static IReadOnlyDictionary<string, long> NormalizeLimits(
        IReadOnlyDictionary<string, long>? overrides)
    {
        var result = ResourceBudgetDefaults.Global.ToDictionary(
            static item => item.Kind,
            static item => item.Default,
            StringComparer.Ordinal);
        if (overrides is null)
        {
            return result;
        }

        foreach ((string kind, long value) in overrides)
        {
            ResourceBudget? descriptor =
                ResourceBudgetDefaults.Global.SingleOrDefault(item =>
                    string.Equals(item.Kind, kind, StringComparison.Ordinal));
            if (value <= 0
                || (descriptor is not null && value > descriptor.Maximum))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(overrides),
                    descriptor is null
                        ? $"Budget '{kind}' must be positive."
                        : $"Budget '{kind}' must be between 1 and {descriptor.Maximum}.");
            }
            result[kind] = value;
        }
        return result;
    }

    private sealed record AdmittedFile(
        long Length,
        DateTime LastWriteTimeUtc,
        DateTime CreationTimeUtc,
        FilePhysicalIdentity? Identity);
}
