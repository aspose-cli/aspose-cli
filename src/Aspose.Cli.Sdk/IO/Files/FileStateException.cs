namespace Aspose.Cli.Sdk.IO.Files;

/// <summary>
/// A file failure the CLI finds itself, such as a file that changed, vanished or lost its
/// identity while a command published it. It is an <see cref="IOException"/>, so it fails what an
/// I/O failure fails, but no system call raised it: <see cref="Errors.SystemRefusals"/> never reads
/// it as the system's refusal.
/// </summary>
internal sealed class FileStateException : IOException
{
    public FileStateException(string message)
        : base(message)
    {
    }

    public FileStateException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
