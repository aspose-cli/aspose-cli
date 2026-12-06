using Aspose.Cli.Sdk.Errors;
using Xunit;

namespace Aspose.Cli.Platform.Tests.Sdk;

/// <summary>
/// A shared code of <see cref="ErrorCodes"/> is built only by an SDK error factory, such as
/// <see cref="CliErrors"/>, so each situation has one message and details shape; a product
/// builds its own codes.
/// </summary>
public sealed class SharedErrorCodeTests
{
    public static TheoryData<string> SharedCodes() => [.. ErrorCodes.All.Select(static code => code.Name)];

    [Theory]
    [MemberData(nameof(SharedCodes))]
    public void Constructor_RefusesASharedCode(string name)
    {
        ErrorCode declared = ErrorCodes.All.Single(code => code.Name == name);

        Assert.Throws<ArgumentException>(() => new CliException(declared, "Built by hand."));
        // A code declared again under a shared name is the same code.
        Assert.Throws<ArgumentException>(() => new CliException(new ErrorCode(name, declared.ExitCode), "Built by hand."));
    }

    /// <summary>
    /// A resource the CLI does not let the engine read is <c>FEATURE_UNSUPPORTED</c> and says so in
    /// <c>details.reason</c>, so a caller can tell it without reading the message, and names the
    /// refused file's absolute path in <c>details.path</c>.
    /// </summary>
    [Fact]
    public void ResourceRefused_StatesItsReasonAndPath()
    {
        CliException error = CliErrors.ResourceRefused("The image is gzip-compressed: image.svgz.", "image.svgz");

        Assert.Equal(ErrorCodes.FeatureUnsupported, error.Code);
        Assert.Equal("resource-refused", error.Details!["reason"]!.GetValue<string>());
        Assert.Equal(Path.GetFullPath("image.svgz"), error.Details!["path"]!.GetValue<string>());
    }

    [Fact]
    public void Constructor_BuildsAProductCode()
    {
        var code = new ErrorCode("RANGE_INVALID", ExitCode.ValidationError);

        Assert.Same(code, new CliException(code, "Invalid range 'A0'.").Code);
    }

    [Fact]
    public void InputUnreadable_AlwaysNamesTheFullPath()
    {
        string path = Path.Combine(Path.GetTempPath(), "missing", "deck.pptx");

        CliException error = CliErrors.InputUnreadable(path, "supported presentation", "detected format is Unknown");

        Assert.Equal(ErrorCodes.FileCorrupt, error.Code);
        Assert.Equal(path, error.Details!["path"]!.GetValue<string>());
        Assert.Equal($"Input is not a valid supported presentation: {path} (detected format is Unknown).", error.Message);
    }
}
