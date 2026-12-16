using System.CommandLine;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Extensibility.Commanding;
using Aspose.Cli.Sdk.Formats;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.IO.Paths;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Platform.Tests.Sdk;

/// <summary>The files a command names are admitted once its command line has passed, before any is read.</summary>
public sealed class InputAdmissionTests
{
    private static readonly FormatDescriptor[] Out = [FormatDescriptor.Declare("out", FormatUse.Convert, ".out")];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Admission_ChecksAbsoluteAndRelativeInputsBeforeRuntime(bool absolute)
    {
        using var directory = new TempDirectory();
        string input = directory.File("large.bin");
        File.WriteAllBytes(input, new byte[128]);
        var standard = new StandardOptions(new CommandTraits { Input = new InputDocument("The file.", "the file") });
        Command inspect = standard.CreateCommand("inspect", "Inspects.", []);

        CliException error = Assert.Throws<CliException>(() => Bind(standard, inspect, directory.Path, absolute ? input : "large.bin").Checked());

        Assert.Equal(ErrorCodes.FileTooLarge, error.Code);
    }

    [Theory]
    [InlineData("--out", false)]
    [InlineData("--out", true)]
    [InlineData("-o", false)]
    [InlineData("-o", true)]
    public void Admission_UsesTheParsedOutputOptionIdentity(string name, bool equals)
    {
        using var directory = new TempDirectory();
        string output = directory.File("large.out");
        File.WriteAllBytes(output, new byte[128]);
        var standard = new StandardOptions(new CommandTraits { Output = OutputTarget.File("Output.", Out) });
        Command convert = standard.CreateCommand("convert", "Converts.", []);
        string[] option = equals ? [name + "=" + output] : [name, output];

        Bind(standard, convert, directory.Path, option).Checked();
    }

    private static StandardInvocation Bind(StandardOptions standard, Command command, string workDirectory, params string[] arguments)
    {
        ParseResult parse = command.Parse(arguments);
        Assert.Empty(parse.Errors);
        var budgets = new ResourceBudgetLedger(new Dictionary<string, long> { [ResourceBudgetKinds.InputBytes] = 64 });
        return standard.Bind(parse, new PathResolver(workDirectory), new InputSource(budgets), static _ => null);
    }
}
