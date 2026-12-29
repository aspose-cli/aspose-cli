using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aspose.Cli.Host.Output;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Serialization;

namespace Aspose.Cli.Host.Invocation;

/// <summary>
/// Final process boundary for failures that occur outside a command execution
/// pipeline, including late worker-thread crashes.
/// </summary>
internal static class ProcessFailureBoundary
{
    private const string BootstrapFallbackLine =
        "error INTERNAL_ERROR: The CLI could not complete process startup. "
        + "Diagnostic id: " + HostDiagnosticIds.BootstrapFailure + ".";

    private static int _unhandledHandlerInstalled;

    private static OutputMode ResolveErrorOutput(
        HostContext host, IReadOnlyList<string> args)
    {
        try { return host.Parser.ResolveErrorOutput(args); }
        catch
        {
            // Only bootstrap error presentation may use the emergency formatter.
            return GlobalOptions.ResolveForProcessFailure(args);
        }
    }

    public static int Run(
        HostContext host,
        string[] args,
        Func<string[], int> execute)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(execute);

        WindowsProcessErrorMode.SuppressNativeErrorUi();
        InstallUnhandledExceptionLog();
        return Execute(
            () => execute(args),
            exception => ReportCaughtFailure(host, args, exception));
    }

    internal static int Execute(
        Func<int> execute,
        Func<Exception, int> report)
    {
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(report);

        try
        {
            return execute();
        }
        catch (Exception exception)
        {
            return report(exception);
        }
    }

    internal static int RenderBootstrapFailure(
        Exception exception,
        TextWriter errorOutput)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(errorOutput);
        ProcessFailureLog.Write("bootstrap", exception);
        try
        {
            // The catalog may be what failed, so the envelope uses only the SDK's own contracts.
            errorOutput.WriteLine(JsonSerializer.Serialize(
                new ErrorEnvelope
                {
                    Error = new ErrorPayload
                    {
                        Code = ErrorCodes.Internal.Name,
                        Message = "The CLI could not complete process startup.",
                        Details = new JsonObject { ["diagnosticId"] = HostDiagnosticIds.BootstrapFailure },
                    },
                },
                SdkJsonContext.Default.ErrorEnvelope));
            errorOutput.Flush();
        }
        catch (Exception reportingFailure)
        {
            ProcessFailureLog.Write("bootstrap-console", reportingFailure);
            try
            {
                // The SDK's static state may be what failed, so this line uses only constants.
                errorOutput.WriteLine(BootstrapFallbackLine);
            }
            catch (Exception consoleFailure)
            {
                // Last resort: nothing is left to report to, and startup must still exit.
                ProcessFailureLog.Write("console", consoleFailure);
            }
        }

        return (int)ExitCode.Internal;
    }

    private static int ReportCaughtFailure(
        HostContext host,
        string[] args,
        Exception exception)
    {
        // An error the CLI states, such as a usage error, is reported to the caller alone; the log
        // holds the failures it reports as internal errors, as the command pipeline's does.
        if (exception is not CliException)
        {
            ProcessFailureLog.Write("caught", exception);
        }

        return RenderCaughtFailure(host, args, exception, Console.Error);
    }

    internal static int RenderCaughtFailure(
        HostContext host,
        IReadOnlyList<string> args,
        Exception exception,
        TextWriter errorOutput)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(errorOutput);
        CliException error = exception as CliException
            ?? CliErrors.Internal(
                exception,
                HostDiagnosticIds.ProcessUnhandled);
        try
        {
            OutputMode output = ResolveErrorOutput(host, args);
            var writer = new JsonOutputWriter(host.ContractJson, output, errorOutput);
            writer.WriteError(error.ToEnvelope());
            errorOutput.Flush();
        }
        catch (Exception reportingFailure)
        {
            ProcessFailureLog.Write("reporting", reportingFailure);
            try
            {
                errorOutput.WriteLine(
                    $"error INTERNAL_ERROR: Unexpected internal error. " +
                    $"Diagnostic id: {HostDiagnosticIds.ReportingFailure}.");
            }
            catch (Exception consoleFailure) when (
                consoleFailure is IOException
                    or ObjectDisposedException
                    or InvalidOperationException)
            {
                ProcessFailureLog.Write("console", consoleFailure);
            }
        }

        return (int)error.ExitCode;
    }

    private static void InstallUnhandledExceptionLog()
    {
        if (Interlocked.Exchange(
                ref _unhandledHandlerInstalled,
                1) != 0)
        {
            return;
        }

        AppDomain.CurrentDomain.UnhandledException +=
            static (_, eventArgs) =>
            {
                if (eventArgs.ExceptionObject is Exception exception)
                {
                    ProcessFailureLog.Write("unhandled", exception);
                }
                else
                {
                    ProcessFailureLog.Write(
                        "unhandled",
                        new InvalidOperationException(
                            "The runtime reported a non-Exception failure."));
                }
            };
    }

}

/// <summary>Best-effort bounded diagnostics for process and control-request failures.</summary>
internal static class ProcessFailureLog
{
    private const long MaximumBytes = 512 * 1024;
    private const int MaximumEntryCharacters = 32 * 1024;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly object Gate = new();

    public static void Write(
        string phase,
        Exception exception)
    {
        try
        {
            string directory =
                Aspose.Cli.Sdk.Configuration.ConfigurationPaths.EnsureUserDirectory();
            string path = Path.Combine(
                directory,
                "process-errors.log");
            string details = Format(exception);
            if (details.Length > MaximumEntryCharacters)
            {
                details = details[..MaximumEntryCharacters] + "...";
            }

            lock (Gate)
            {
                string timestamp = DateTimeOffset.UtcNow.ToString(
                    "O",
                    CultureInfo.InvariantCulture);
                var existing = new FileInfo(path);
                FileMode mode = existing.Exists && existing.Length > MaximumBytes
                    ? FileMode.Create
                    : FileMode.Append;
                string entry =
                    $"{timestamp} pid={Environment.ProcessId} " +
                    $"phase={phase} hresult=0x{exception.HResult:X8} " +
                    details + Environment.NewLine;
                using var stream = new FileStream(path, mode, FileAccess.Write, FileShare.Read);
                stream.Write(Utf8NoBom.GetBytes(entry));
                stream.Flush(flushToDisk: true);
            }
        }
        catch (Exception)
        {
        }
    }

    internal static string Format(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var summaries = new List<string>();
        for (Exception? current = exception;
             current is not null && summaries.Count < 8;
             current = current.InnerException)
        {
            string target = current.TargetSite is null
                ? "(unknown)"
                : $"{current.TargetSite.DeclaringType?.FullName}.{current.TargetSite.Name}";
            string stack = current.StackTrace?
                .ReplaceLineEndings(" ")
                .Trim() ?? "(unavailable)";
            summaries.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"type={current.GetType().FullName} " +
                    $"hresult=0x{current.HResult:X8} target={target} stack={stack}"));
        }

        string details = DiagnosticRedactor.Redact(
            string.Join(" inner=", summaries));
        return details.Length <= MaximumEntryCharacters
            ? details
            : details[..MaximumEntryCharacters] + "...";
    }
}
