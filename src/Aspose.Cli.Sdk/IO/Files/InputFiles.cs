using System.Runtime.CompilerServices;
using Aspose.Cli.Sdk.Errors;

namespace Aspose.Cli.Sdk.IO.Files;

/// <summary>The one open policy for reading an input file.</summary>
public static class InputFiles
{
    /// <summary>
    /// The size of the buffer <see cref="OpenRead"/> gives its stream. The stream serves a read
    /// that asks for fewer bytes through that buffer, which keeps them after the stream is
    /// closed; a read that asks for at least this many goes straight into the caller's memory.
    /// </summary>
    internal const int BufferSize = 64 * 1024;

    private static readonly ConditionalWeakTable<Exception, CliException> Refusals = [];

    /// <summary>
    /// Opens a file for reading without blocking other readers or a writer that replaces or
    /// deletes it, as another command's in-place edit does; this read keeps the bytes it opened.
    /// An open the system refuses is the error <see cref="SystemRefusals"/> names for reading an
    /// input. A read or a length the system refuses later raises the system's exception
    /// unchanged, so the document engine that reads the stream sees what it always saw, and
    /// <see cref="Refusal"/> finds the error for it.
    /// </summary>
    /// <exception cref="CliException">The system refused the open.</exception>
    public static FileStream OpenRead(string path, FileOptions options = FileOptions.SequentialScan)
    {
        try
        {
            return new InputFileStream(path, options);
        }
        catch (Exception exception) when (SystemRefusals.IsRefusal(exception))
        {
            throw SystemRefusals.Of(FileStep.ReadInput, path, exception);
        }
    }

    /// <summary>
    /// The error for a read of a stream <see cref="OpenRead"/> opened that the system refused,
    /// when <paramref name="exception"/> or an exception inside it is that refusal; null otherwise.
    /// </summary>
    public static CliException? Refusal(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (Refusals.TryGetValue(current, out CliException? error))
            {
                return error;
            }
        }
        return null;
    }

    /// <summary>
    /// A stream of an input file that records the system's refusal of a read or of its length. A
    /// seek calls no system: .NET keeps the position, and itself raises the system's error 87 for a
    /// seek before the start, which a damaged package makes an engine do, so a seek is not recorded.
    /// </summary>
    private sealed class InputFileStream(string path, FileOptions options)
        : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, BufferSize, options)
    {
        public override long Length
        {
            get
            {
                try { return base.Length; }
                catch (Exception exception) when (Refused(exception)) { throw; }
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            try { return base.Read(buffer, offset, count); }
            catch (Exception exception) when (Refused(exception)) { throw; }
        }

        public override int Read(Span<byte> buffer)
        {
            try { return base.Read(buffer); }
            catch (Exception exception) when (Refused(exception)) { throw; }
        }

        public override int ReadByte()
        {
            try { return base.ReadByte(); }
            catch (Exception exception) when (Refused(exception)) { throw; }
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            try { return await base.ReadAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false); }
            catch (Exception exception) when (Refused(exception)) { throw; }
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try { return await base.ReadAsync(buffer, cancellationToken).ConfigureAwait(false); }
            catch (Exception exception) when (Refused(exception)) { throw; }
        }

        // Records the system's refusal and lets the exception pass on with its stack.
        private bool Refused(Exception exception)
        {
            if (SystemRefusals.IsRefusal(exception))
            {
                Refusals.AddOrUpdate(exception, SystemRefusals.Of(FileStep.ReadInput, Name, exception));
            }
            return false;
        }
    }
}
