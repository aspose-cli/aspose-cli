using System.CommandLine;
using System.Globalization;
using System.Text.Json.Nodes;
using Aspose.Cli.Host.Commands;
using Aspose.Cli.Host.Contracts;
using Aspose.Cli.Host.Invocation;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Publication;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Host.Tests;

/// <summary>A command answers with exactly one result or one error, never both.</summary>
[Collection(ProcessRedirectionCollection.Name)]
public sealed class CommandExecutorOutcomeTests
{
    [Fact]
    public void ForeignCancellation_IsAnInternalErrorWithAnEnvelope()
    {
        Outcome outcome = Invoke((executor, globals) => new Command("cancel-test")
            .WithAction(parse => executor.RunLightweight(parse, globals,
                static (_, _) => throw new TaskCanceledException("an SDK call gave up"))),
            "cancel-test", "--output-format", "json");

        Assert.Equal((int)ExitCode.Internal, outcome.ExitCode);
        Assert.Empty(outcome.StdOut);
        Assert.Equal(
            ErrorCodes.Internal.Name,
            JsonNode.Parse(outcome.StdErr)!["error"]!["code"]!.GetValue<string>());
    }

    /// <summary>
    /// A publication whose staging directory holds a file it did not create keeps the directory:
    /// the result that follows warns of it by its path.
    /// </summary>
    [Fact]
    public void RetainedStaging_IsAWarningOfTheResult()
    {
        using var temp = new TempDirectory();
        string target = temp.File("out.txt");
        string? staging = null;
        Outcome outcome = Invoke((executor, globals) => new Command("publish-test")
            .WithAction(parse => executor.RunLightweight(parse, globals, (_, budgets) =>
            {
                using var set = new AtomicOutputSetWriter(new SafeFileWriter(budgets), temp.Path);
                set.Stage(target, overwrite: false, staged =>
                {
                    File.WriteAllText(staged, "published");
                    staging = Path.GetDirectoryName(Path.GetDirectoryName(staged))!;
                    File.WriteAllText(Path.Combine(staging, "foreign.txt"), "kept");
                });
                set.Commit();
                return new SkillListResult { Skills = [] };
            })),
            "publish-test", "--output-format", "json");

        Assert.Equal((int)ExitCode.Success, outcome.ExitCode);
        Assert.Equal("published", File.ReadAllText(target));
        JsonObject warning = Assert.IsType<JsonObject>(Assert.Single(Assert.IsType<JsonArray>(JsonNode.Parse(outcome.StdOut)!["warnings"])));
        Assert.Equal("STAGING_DIRECTORY_RETAINED", warning["code"]!.GetValue<string>());
        Assert.Equal($"A staging directory could not be removed: {staging}", warning["message"]!.GetValue<string>());
        Assert.Equal("kept", File.ReadAllText(Path.Combine(staging!, "foreign.txt")));
    }

    /// <summary>
    /// A publication that fails and cannot remove its staging directory names it as the
    /// directory of the error, whatever the error.
    /// </summary>
    [Fact]
    public void RetainedStaging_IsTheDirectoryOfTheError()
    {
        using var temp = new TempDirectory();
        string target = temp.File("out.txt");
        string? staging = null;
        Outcome outcome = Invoke((executor, globals) => new Command("publish-test")
            .WithAction(parse => executor.RunLightweight(parse, globals, (_, budgets) =>
            {
                using var set = new AtomicOutputSetWriter(new SafeFileWriter(budgets), temp.Path);
                set.Stage(target, overwrite: false, staged =>
                {
                    staging = Path.GetDirectoryName(Path.GetDirectoryName(staged))!;
                    File.WriteAllText(Path.Combine(staging, "foreign.txt"), "kept");
                    throw CliErrors.OutputExists(target);
                });
                return new SkillListResult { Skills = [] };
            })),
            "publish-test", "--output-format", "json");

        JsonNode error = JsonNode.Parse(outcome.StdErr)!["error"]!;
        Assert.Equal(ErrorCodes.OutputExists.Name, error["code"]!.GetValue<string>());
        Assert.Equal(target, error["details"]!["path"]!.GetValue<string>());
        Assert.Equal(staging, error["details"]!["directory"]!.GetValue<string>());
        Assert.False(File.Exists(target));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(staging!, "foreign.txt")));
    }

    private static Outcome Invoke(
        Func<CommandExecutor, GlobalOptions, Command> command,
        params string[] arguments)
    {
        HostContext host = ActualCommandTree.Host;
        RootCommand root = RootCommandFactory.Create(host, out GlobalOptions globals);
        root.Subcommands.Add(command(new CommandExecutor(host), globals));
        TextWriter originalOutput = Console.Out;
        TextWriter originalError = Console.Error;
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            Console.SetOut(output);
            Console.SetError(error);
            int exitCode = root.Parse(arguments).Invoke();
            return new Outcome(exitCode, output.ToString(), error.ToString());
        }
        finally
        {
            Console.SetOut(originalOutput);
            Console.SetError(originalError);
        }
    }

    private sealed record Outcome(int ExitCode, string StdOut, string StdErr);
}

internal static class CommandActionExtensions
{
    public static Command WithAction(this Command command, Func<ParseResult, int> action)
    {
        command.SetAction(action);
        return command;
    }
}
