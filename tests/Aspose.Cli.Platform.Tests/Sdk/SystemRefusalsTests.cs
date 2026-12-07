using System.Runtime.Versioning;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Tests.IO;
using Xunit;

namespace Aspose.Cli.Sdk.Tests;

/// <summary>
/// The table of <see cref="SystemRefusals"/>: the code a refusal of each step is, and the system's
/// error number in <c>details.os</c> for an exception of a system call, never for another. The
/// numbers are given, not asked of this machine's Windows, since versions answer some names
/// differently: Windows 10 refuses a device name such as CON with 87, a newer Windows with 2.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SystemRefusalsTests
{
    private const string Path = @"C:\input.doc";

    [Theory]
    [InlineData(2, "FILE_NOT_FOUND")]
    [InlineData(3, "FILE_NOT_FOUND")]
    [InlineData(15, "FILE_NOT_FOUND")]
    [InlineData(53, "FILE_NOT_FOUND")]
    [InlineData(67, "FILE_NOT_FOUND")]
    [InlineData(123, "FILE_NOT_FOUND")]
    [InlineData(206, "FILE_NOT_FOUND")]
    [InlineData(5, "FILE_ACCESS_DENIED")]
    [InlineData(32, "FILE_LOCKED")]
    [InlineData(33, "FILE_LOCKED")]
    [InlineData(21, "FILE_ACCESS_DENIED")]
    [InlineData(87, "FILE_ACCESS_DENIED")]
    [InlineData(1920, "FILE_ACCESS_DENIED")]
    public void ReadingAnInput_IsTheCodeOfTheTableWithTheSystemsError(int error, string code)
    {
        CliException refused = SystemRefusals.Of(FileStep.ReadInput, Path, Refusal(error));

        Assert.Equal(code, refused.Code.Name);
        Assert.Equal(error, SystemRefusalSitesTests.Os(refused));
        Assert.False(string.IsNullOrWhiteSpace(refused.Details!["os"]!["message"]!.GetValue<string>()));
        Assert.Equal(["error", "message"], refused.Details["os"]!.AsObject().Select(static member => member.Key));
    }

    [Theory]
    [InlineData(80, "OUTPUT_UNWRITABLE")]
    [InlineData(183, "OUTPUT_UNWRITABLE")]
    [InlineData(5, "OUTPUT_UNWRITABLE")]
    [InlineData(32, "OUTPUT_UNWRITABLE")]
    [InlineData(112, "OUTPUT_UNWRITABLE")]
    public void WritingAnOutput_IsTheCodeOfTheTableWithTheSystemsError(int error, string code)
    {
        CliException refused = SystemRefusals.Of(FileStep.WriteOutput, Path, Refusal(error), "the output could not be written");

        Assert.Equal(code, refused.Code.Name);
        Assert.Equal(error, SystemRefusalSitesTests.Os(refused));
    }

    [Theory]
    [InlineData(80, "OUTPUT_EXISTS")]
    [InlineData(183, "OUTPUT_EXISTS")]
    [InlineData(5, "OUTPUT_UNWRITABLE")]
    [InlineData(32, "OUTPUT_UNWRITABLE")]
    [InlineData(112, "OUTPUT_UNWRITABLE")]
    public void PublishingATarget_IsTheCodeOfTheTableWithTheSystemsError(int error, string code)
    {
        CliException refused = SystemRefusals.Of(FileStep.PublishTarget, Path, Refusal(error), "the target could not be replaced", "replace");

        Assert.Equal(code, refused.Code.Name);
        Assert.Equal(error, SystemRefusalSitesTests.Os(refused));
        if (code == "OUTPUT_UNWRITABLE")
        {
            Assert.Equal("replace", refused.Details!["phase"]!.GetValue<string>());
            Assert.Equal($"Output could not be written: {Path} (the target could not be replaced)", refused.Message);
        }
    }

    /// <summary>
    /// An exception no system call raised states no <c>os</c>: one the CLI raises carries no
    /// system error, and one .NET raises on its own, such as the end of a stream, is no refusal
    /// whatever its HResult.
    /// </summary>
    [Fact]
    public void AnExceptionOfNoSystemCall_StatesNoOs()
    {
        CliException own = SystemRefusals.Of(FileStep.ReadInput, Path, new IOException("The CLI's own failure."));
        CliException ended = SystemRefusals.Of(FileStep.ReadInput, Path, new EndOfStreamException());

        Assert.Equal(ErrorCodes.FileAccessDenied, own.Code);
        Assert.All([own, ended], static error => Assert.Null(error.Details!["os"]));
        Assert.False(SystemRefusals.IsRefusal(new EndOfStreamException()));
        Assert.False(SystemRefusals.IsRefusal(new IOException("The CLI's own failure.")));
        Assert.True(SystemRefusals.IsRefusal(Refusal(87)));
    }

    [Fact]
    public void AStepsOwnError_KeepsItsCodeAndStatesTheRefusal()
    {
        CliException error = SystemRefusals.Of(CliErrors.LicenseInvalid("flag", "the license file could not be read"), Refusal(32));

        Assert.Equal(ErrorCodes.LicenseInvalid, error.Code);
        Assert.Equal(["source", "os"], error.Details!.Select(static member => member.Key));
        Assert.Equal(32, SystemRefusalSitesTests.Os(error));
    }

    [Fact]
    public void AnErrorWithoutDetails_GetsDetailsWithTheRefusalOnly()
    {
        CliException error = SystemRefusals.Of(CliErrors.FileOperationFailed("Sample", new IOException("x")), Refusal(112));

        Assert.Equal(ErrorCodes.OutputUnwritable, error.Code);
        Assert.Equal(["os"], error.Details!.Select(static member => member.Key));
        Assert.Equal(112, SystemRefusalSitesTests.Os(error));
    }

    [Fact]
    public void TheStatedRefusal_IsTheOneInTheDetails()
    {
        CliException refused = SystemRefusals.Of(CliErrors.LicenseInvalid("flag", "the license file could not be read"), Refusal(32));
        CliException other = CliErrors.LicenseInvalid("flag", "the license exceeds the one MiB limit");

        Assert.Equal(32, SystemRefusals.Stated(refused)?.Error);
        Assert.Null(SystemRefusals.Stated(other));
    }

    private static IOException Refusal(int error) => new($"System error {error}.", unchecked((int)0x80070000) | error);
}
