using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Contracts;

namespace Aspose.Cli.Sdk.Errors;

/// <summary>The step of a command a file operation belongs to, which names the code of its refusal.</summary>
public enum FileStep
{
    /// <summary>Reading an input: <c>FILE_NOT_FOUND</c>, <c>FILE_LOCKED</c> or <c>FILE_ACCESS_DENIED</c>.</summary>
    ReadInput,

    /// <summary>
    /// Writing an output that is no publication of a command's target, such as an installed
    /// license or Skill or a staged file: <c>OUTPUT_UNWRITABLE</c>, whatever the system's error.
    /// </summary>
    WriteOutput,

    /// <summary>
    /// Publishing a command's target: reading it before it is replaced, creating its folder or
    /// file, and moving the staged output into its place. <c>OUTPUT_EXISTS</c> when the system
    /// says something is already there, <c>OUTPUT_UNWRITABLE</c> otherwise.
    /// </summary>
    PublishTarget,
}

/// <summary>
/// The one translation of the operating system's refusal of a file operation. The code says which
/// step was refused, by the closed table of <see cref="Of(FileStep, string, Exception, string?, string?)"/>;
/// <c>details.os</c> says why, in the system's own terms: the Win32 error number and the system's
/// message for it, in English, or in the system's language when it has no English one. The caller
/// wraps only the system call it makes, so the exception it passes is the system's; one that is no
/// <see cref="IsRefusal"/>, as one the CLI raises itself is, gets no <c>os</c>.
/// </summary>
public static class SystemRefusals
{
    /// <summary>The details key of the refusal.</summary>
    public const string DetailsKey = "os";

    private const uint FormatMessageFromSystem = 0x1000;
    private const uint FormatMessageIgnoreInserts = 0x200;
    private const uint EnglishUnitedStates = 0x409;

    /// <summary>
    /// The error for the system's refusal of a file operation of <paramref name="step"/> on
    /// <paramref name="path"/>. Reading an input: errors 2, 3, 15, 53, 67, 123 and 206 are
    /// <c>FILE_NOT_FOUND</c>, 32 and 33 <c>FILE_LOCKED</c>, every other <c>FILE_ACCESS_DENIED</c>.
    /// Writing an output: every error is <c>OUTPUT_UNWRITABLE</c> with <paramref name="reason"/>.
    /// Publishing a target: errors 80 and 183 are <c>OUTPUT_EXISTS</c>, every other
    /// <c>OUTPUT_UNWRITABLE</c> with <paramref name="reason"/>.
    /// </summary>
    /// <param name="step">The step the operation belongs to.</param>
    /// <param name="path">The file or directory the operation was refused on.</param>
    /// <param name="refusal">The exception the system call raised.</param>
    /// <param name="reason">What could not be written, completing the message of <c>OUTPUT_UNWRITABLE</c>.</param>
    /// <param name="phase">The stage of the output's processing, as <c>OUTPUT_UNWRITABLE</c> states it; <c>prepare</c> when null.</param>
    public static CliException Of(FileStep step, string path, Exception refusal, string? reason = null, string? phase = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(refusal);
        int? error = IsRefusal(refusal) ? Win32Error(refusal) : null;
        CliException refused = step switch
        {
            FileStep.ReadInput => error switch
            {
                2 or 3 or 15 or 53 or 67 or 123 or 206 => CliErrors.FileNotFound(path),
                32 or 33 => CliErrors.FileLocked(path),
                _ => CliErrors.FileAccessDenied(path),
            },
            FileStep.WriteOutput => Unwritable(path, reason, refusal, phase),
            FileStep.PublishTarget => error is 80 or 183 ? CliErrors.OutputExists(path) : Unwritable(path, reason, refusal, phase),
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Unknown file step."),
        };
        return With(refused, error);
    }

    /// <summary>
    /// <paramref name="error"/>, the error of a step whose code the refusal does not change, such
    /// as a license that cannot be read, with the system's refusal in <c>details.os</c>; an error
    /// without details gets details that hold only <c>os</c>.
    /// </summary>
    /// <param name="error">The step's error.</param>
    /// <param name="refusal">The exception the system call raised.</param>
    public static CliException Of(CliException error, Exception refusal)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(refusal);
        return With(error, IsRefusal(refusal) ? Win32Error(refusal) : null);
    }

    private static CliException Unwritable(string path, string? reason, Exception refusal, string? phase) =>
        CliErrors.OutputUnwritable(path, reason ?? throw new ArgumentNullException(nameof(reason)), refusal, phase ?? "prepare");

    /// <summary>The system's refusal <paramref name="error"/> states in <c>details.os</c>; null when it states none.</summary>
    public static OsRefusal? Stated(CliException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Details?[DetailsKey] is JsonObject os
            ? new OsRefusal { Error = os["error"]!.GetValue<int>(), Message = os["message"]!.GetValue<string>() }
            : null;
    }

    /// <summary>
    /// Whether <paramref name="exception"/> is what .NET raises for the error of a system call:
    /// <see cref="IOException"/> itself, <see cref="FileNotFoundException"/>,
    /// <see cref="DirectoryNotFoundException"/>, <see cref="PathTooLongException"/> or
    /// <see cref="UnauthorizedAccessException"/>, carrying a Win32 error in its HResult. A type .NET
    /// raises on its own, such as <see cref="EndOfStreamException"/>, and an exception with no Win32
    /// error, such as one the CLI raises or .NET's refusal to seek before the start of a stream,
    /// are no refusal.
    /// </summary>
    public static bool IsRefusal(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return (exception.GetType() == typeof(IOException)
                || exception is FileNotFoundException or DirectoryNotFoundException or PathTooLongException or UnauthorizedAccessException)
            && Win32Error(exception) is not null;
    }

    /// <summary>
    /// <paramref name="error"/>, which restates <paramref name="cause"/> in other words, such as a
    /// missing file a command names after its option, with the refusal <paramref name="cause"/>
    /// states, so the system's words survive the restatement.
    /// </summary>
    public static CliException Restated(CliException error, CliException cause)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(cause);
        return Stated(cause) is { } os ? With(error, os.Error, os.Message) : error;
    }

    private static CliException With(CliException error, int? number) =>
        number is { } code ? With(error, code, Message(code)) : error;

    private static CliException With(CliException error, int code, string message)
    {
        var os = new JsonObject
        {
            ["error"] = code,
            ["message"] = message,
        };
        if (error.Details is not { } details)
        {
            return CliException.Create(error.Code, error.Message, new JsonObject { [DetailsKey] = os }, error.InnerException, error.Explanation);
        }
        details[DetailsKey] = os;
        return error;
    }

    /// <summary>The Win32 error an exception carries in its HResult; null when it carries none.</summary>
    private static int? Win32Error(Exception refusal) =>
        (refusal.HResult & 0xFFFF0000) == 0x80070000 && (refusal.HResult & 0xFFFF) != 0
            ? refusal.HResult & 0xFFFF
            : null;

    /// <summary>The system's message for <paramref name="error"/>: its English one, or the one in the system's language.</summary>
    private static string Message(int error)
    {
        char[] buffer = new char[1024];
        int length = FormatMessageW(FormatMessageFromSystem | FormatMessageIgnoreInserts, IntPtr.Zero,
            (uint)error, EnglishUnitedStates, buffer, buffer.Length, IntPtr.Zero);
        return length > 0
            ? new string(buffer, 0, length).TrimEnd()
            : Marshal.GetPInvokeErrorMessage(error).TrimEnd();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern int FormatMessageW(
        uint flags,
        IntPtr source,
        uint messageId,
        uint languageId,
        [Out] char[] buffer,
        int size,
        IntPtr arguments);
}
