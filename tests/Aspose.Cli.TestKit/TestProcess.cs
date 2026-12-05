using System.Diagnostics;
using Xunit;

namespace Aspose.Cli.TestKit;

/// <summary>
/// Runs one test in a new process of its test assembly, the executable xunit builds it as: for a
/// test that changes what a process cannot undo, or whose subject ends the process. The test
/// tells the run apart by the environment variable it is given.
/// </summary>
public static class TestProcess
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Runs <paramref name="method"/> of <paramref name="testClass"/> alone with
    /// <paramref name="variable"/> set to <paramref name="value"/>, and returns the process's exit
    /// code with its stdout followed by its stderr. A process that has not exited within two
    /// minutes is ended with the processes it started, and the test fails.
    /// </summary>
    public static (int ExitCode, string Output) RunAlone(Type testClass, string method, string variable, string value)
    {
        ArgumentNullException.ThrowIfNull(testClass);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(variable);
        var start = new ProcessStartInfo(Path.ChangeExtension(testClass.Assembly.Location, ".exe"))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("-method");
        start.ArgumentList.Add($"{testClass.FullName}.{method}");
        start.Environment[variable] = value;
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(Timeout))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            Assert.Fail($"The test process of {method} did not exit within {Timeout.TotalMinutes:N0} minutes and was ended with its child processes.");
        }

        return (process.ExitCode, output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult());
    }
}
