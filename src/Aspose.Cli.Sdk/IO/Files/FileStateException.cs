namespace Aspose.Cli.Sdk.IO.Files;

/// <summary>
/// A file failure the CLI finds itself, such as a file that changed, vanished or lost its
/// identity while a command published it. It is an <see cref="IOException"/>, so it fails what an
/// I/O failure fails, but no system call raised it: <see cref="Errors.SystemRefusals"/> never reads
/// it as the system's refusal. <see cref="Reason"/>, when there is one, names what was found as a
/// kebab-case token, which a rollback report states.
/// </summary>
internal sealed class FileStateException : IOException
{
    public FileStateException(string message)
        : base(message)
    {
    }

    /// <param name="reason">What was found, as a kebab-case token such as <c>target-replaced</c>.</param>
    /// <param name="message">The same, as a sentence.</param>
    public FileStateException(string reason, string message)
        : base(message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    public FileStateException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>What was found, as a kebab-case token; null when the failure states none.</summary>
    public string? Reason { get; }
}
