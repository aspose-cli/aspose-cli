using System.Reflection;
using System.Text.RegularExpressions;
using Aspose.Cli.Host.Invocation;
using Aspose.Cli.Sdk.Errors;
using Xunit;
using Xunit.Sdk;

namespace Aspose.Cli.Host.Tests;

public sealed class EngineFailureTranslatorTests
{
    // This test assembly plays a product; xunit.assert plays its third-party engine.
    private static readonly EngineFailureTranslator Translator = new(
        new Dictionary<Assembly, string> { [typeof(EngineFailureTranslatorTests).Assembly] = "Sample" });

    [Fact]
    public void FailureRaisedByAThirdPartyEngine_IsAnEngineFailure()
    {
        CliException? error = Translator.Translate(Caught(static () => Assert.Fail("engine choked")));

        Assert.Equal(ErrorCodes.EngineError, error?.Code);
        Assert.StartsWith("Sample: the engine threw", error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FailureRaisedByCliCode_StaysInternal() =>
        Assert.Null(Translator.Translate(Caught(static () => throw new InvalidOperationException("our defect"))));

    [Fact]
    public void FileFailureInsideAProduct_IsAnUnwritableOutput() =>
        Assert.Equal(ErrorCodes.OutputUnwritable,
            Translator.Translate(Caught(static () => throw new IOException("disk full")))?.Code);

    /// <summary>
    /// A file failure inside a product that the system raised states the system's refusal and
    /// nothing else: the message names no reason, and the details hold only <c>os</c>.
    /// </summary>
    [Fact]
    public void SystemFileFailureInsideAProduct_StatesTheRefusalOnly()
    {
        CliException? error = Translator.Translate(Caught(static () => throw new IOException("disk full", unchecked((int)0x80070070))));

        Assert.Equal(ExitCode.OutputError, error?.ExitCode);
        Assert.Equal("Sample could not complete a file operation", error!.Message);
        Assert.Equal(["os"], error.Details!.Select(static member => member.Key));
        Assert.Equal(112, error.Details!["os"]!["error"]!.GetValue<int>());
    }

    /// <summary>A file failure inside a product that carries no system error has no details.</summary>
    [Fact]
    public void OtherFileFailureInsideAProduct_HasNoDetails()
    {
        CliException? own = Translator.Translate(Caught(static () => throw new IOException("disk full")));
        CliException? ended = Translator.Translate(Caught(static () => throw new EndOfStreamException()));

        Assert.All([own, ended], static error =>
        {
            Assert.Equal("Sample could not complete a file operation", error!.Message);
            Assert.Null(error.Details);
        });
    }

    [Fact]
    public void FailureOutsideEveryProduct_IsNotTranslated()
    {
        var translator = new EngineFailureTranslator(new Dictionary<Assembly, string>());

        Assert.Null(translator.Translate(Caught(static () => Assert.Fail("anything"))));
    }

    [Fact]
    public void RegularExpressionTimeout_IsAnOperationTimeout() =>
        Assert.Equal(ErrorCodes.OperationTimeout,
            Translator.Translate(new RegexMatchTimeoutException("a+", "aaaa", TimeSpan.FromSeconds(1)))?.Code);

    private static Exception Caught(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            return exception;
        }
        throw new XunitException("The action did not throw.");
    }
}
