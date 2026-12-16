using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Formats;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.Licensing;
using Aspose.Cli.Sdk.Results;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Sdk.Tests;

/// <summary>
/// <see cref="OutputPipeline.PublishEdit"/> publishes an edited document as every
/// product edit does: an in-place edit backs up the file it replaces,
/// the read-back sees the staged file before anything is published, a read-back that fails
/// publishes nothing, and the output reports the encryption the product gave.
/// </summary>
public sealed class OutputPipelineEditPublicationTests
{
    private const string Original = "original";
    private const string Edited = "edited";

    [Fact]
    public void InPlaceEdit_PublishesTheEdit()
    {
        using var temp = new TempDirectory();
        string input = Input(temp);

        var publication = Pipeline().PublishEdit(
            InPlace(input), FileWritePrecondition.Capture(input), encrypted: false,
            Save, File.ReadAllText);

        Assert.Equal(Edited, File.ReadAllText(input));
        Assert.Equal(input, publication.Output.Path);
        Assert.Equal(Edited, publication.ReadBack);
    }

    [Fact]
    public void ReadBack_SeesTheStagedOutputBeforeItIsPublished()
    {
        using var temp = new TempDirectory();
        string input = Input(temp);
        string? targetDuringReadBack = null;

        var publication = Pipeline().PublishEdit(
            InPlace(input), FileWritePrecondition.Capture(input), encrypted: false,
            Save,
            candidate =>
            {
                targetDuringReadBack = File.ReadAllText(input);
                return File.ReadAllText(candidate);
            });

        Assert.Equal(Original, targetDuringReadBack);
        Assert.Equal(Edited, publication.ReadBack);
        Assert.Equal(Edited, File.ReadAllText(input));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailingSaveOrReadBack_PublishesNothing(bool failSave)
    {
        using var temp = new TempDirectory();
        string input = Input(temp);

        var failure = Assert.Throws<InvalidOperationException>(() => Pipeline().PublishEdit<string>(
            InPlace(input), FileWritePrecondition.Capture(input), encrypted: false,
            failSave ? static _ => throw new InvalidOperationException("save failed") : Save,
            static _ => throw new InvalidOperationException("read-back failed")));

        Assert.Equal(failSave ? "save failed" : "read-back failed", failure.Message);
        Assert.Equal(Original, File.ReadAllText(input));
        Assert.Equal([input], Directory.GetFiles(temp.Path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EncryptedFlag_IsReportedOnTheOutputAndDecidesEncryptionRemoved(bool encrypted)
    {
        using var temp = new TempDirectory();
        string input = Input(temp);
        OutputPipeline pipeline = Pipeline();
        pipeline.Opened(new InputProtection(true));

        var publication = pipeline.PublishEdit(
            InPlace(input), FileWritePrecondition.Capture(input), encrypted,
            Save, File.ReadAllText);

        Assert.Equal(encrypted, publication.Output.Encrypted);
        Assert.Equal(encrypted ? null : WarningCodes.EncryptionRemoved, pipeline.EncryptionRemoved()?.Code);
    }

    private static readonly FormatDescriptor Pdf = new("pdf", FormatUse.Input, ".pdf") { Protectable = true };

    private static string Input(TempDirectory temp)
    {
        string input = temp.File("book.pdf");
        File.WriteAllText(input, Original);
        return input;
    }

    private static ResolvedOutput InPlace(string input) =>
        new(Pdf, input, overwrite: true, inPlace: true);

    private static void Save(string path) => File.WriteAllText(path, Edited);

    private static OutputPipeline Pipeline() =>
        new(new LicensedGate(), new NoMarks(), TestBudgets.Writer());

    private sealed class NoMarks : IEvaluationProfile
    {
        public string Engine => "Aspose.Test";
    }

    private sealed class LicensedGate : ILicenseGate
    {
        public LicenseResolution Resolution => LicenseResolution.None;

        public string Identity => "test";

        public LicenseState EnsureApplied() => LicenseState.Licensed;
    }
}
