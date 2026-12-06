using Aspose.Cli.Host.Contracts;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Formats;
using Aspose.Cli.Sdk.IO.Extraction;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.Licensing;
using Aspose.Cli.Sdk.Results;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Sdk.Tests;

/// <summary>
/// The write pipeline alone discloses <c>ENCRYPTION_REMOVED</c>: when the command opened an
/// encrypted document and published a copy of it without encryption, in any of the ways a
/// product publishes, and never for an encrypted copy, an image, a data file or a command that
/// published nothing. The output's format decides what a copy is, not how a product publishes it.
/// </summary>
public sealed class OutputPipelineEncryptionTests
{
    [Fact]
    public void PlainCopyOfAnEncryptedInput_IsDisclosedOnceNamingItsFormat()
    {
        using var temp = new TempDirectory();
        OutputPipeline pipeline = Pipeline();
        pipeline.Opened(new InputProtection(false));
        pipeline.Opened(new InputProtection(true));

        pipeline.Write(temp.File("out.txt"), Txt, false, Save);
        pipeline.Write(temp.File("other.txt"), Txt, false, Save);
        ResultEnvelope result = pipeline.Disclose(new SkillListResult { Skills = [], Warnings = [Other] });

        Assert.Equal([WarningCodes.EncryptionRemoved, Other.Code], result.Warnings!.Select(static warning => warning.Code));
        Assert.Contains("'txt' output is not encrypted", result.Warnings![0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PlainCopyInAnOutputSet_IsDisclosed()
    {
        using var temp = new TempDirectory();
        OutputPipeline pipeline = Pipeline();
        pipeline.Opened(new InputProtection(true));

        using (OutputSet set = pipeline.BeginSet([temp.Path]))
        {
            set.Stage(temp.File("part.1.pdf"), Pdf, false, Save, encrypted: true);
            set.Stage(temp.File("part.2.pdf"), Pdf, false, Save);
            set.Commit();
        }

        Assert.Equal(WarningCodes.EncryptionRemoved, pipeline.EncryptionRemoved()?.Code);
    }

    [Fact]
    public void PlainCopyInADirectorySet_IsDisclosed()
    {
        using var temp = new TempDirectory();
        OutputPipeline pipeline = Pipeline();
        pipeline.Opened(new InputProtection(true));

        using (DirectorySet set = pipeline.BeginDirectory(new ResolvedDirectory(temp.File("parts"))))
        {
            set.Write("part.1.pdf", Pdf, Save, encrypted: true);
            set.Write("part.2.pdf", Pdf, Save);
            Assert.Null(pipeline.EncryptionRemoved());
            set.Commit();
        }

        Assert.Equal(WarningCodes.EncryptionRemoved, pipeline.EncryptionRemoved()?.Code);
    }

    [Fact]
    public void TextRenderedFromAnEncryptedInput_IsACopy()
    {
        using var temp = new TempDirectory();
        OutputPipeline pipeline = Pipeline();
        pipeline.Opened(new InputProtection(true));

        pipeline.Write(temp.File("pages.txt"), Txt, false, Save);

        Assert.Equal(WarningCodes.EncryptionRemoved, pipeline.EncryptionRemoved()?.Code);
    }

    [Fact]
    public void EncryptedCopiesImagesDataAndPlainInputs_DiscloseNothing()
    {
        using var temp = new TempDirectory();
        OutputPipeline encrypted = Pipeline();
        encrypted.Opened(new InputProtection(true));
        encrypted.Write(temp.File("kept.pdf"), Pdf, false, Save, encrypted: true);
        encrypted.Write(temp.File("page.png"), Png, false, Save);
        // Images saved without rendering, in a render format and in a declared image format,
        // whatever the case of their extension, and an extraction of what the engine derives.
        encrypted.Write(temp.File("sheet.png"), Png, false, Save);
        encrypted.Write(temp.File("photo.JPG"), Jpeg, false, Save);
        encrypted.Write(temp.File("pages.TIF"), Tiff, false, Save);
        using (ExtractionGuard extraction = encrypted.BeginExtraction(new ResolvedDirectory(temp.File("extracted"))))
        {
            extraction.StageAllBytes("fields.json", [1]);
            extraction.Commit();
        }

        using (OutputSet set = encrypted.BeginSet([temp.Path]))
        {
            set.Stage(temp.File("page.2.png"), Png, false, Save);
            set.Stage(temp.File("page.3.tiff"), Tiff, false, Save);
            set.Commit();
        }

        OutputPipeline plain = Pipeline();
        plain.Opened(new InputProtection(false));
        plain.Write(temp.File("plain.pdf"), Pdf, false, Save);

        Assert.Null(encrypted.EncryptionRemoved());
        Assert.Null(plain.EncryptionRemoved());
    }

    [Fact]
    public void AFormatNotDeclaredAnImage_IsACopy()
    {
        using var temp = new TempDirectory();
        OutputPipeline pipeline = Pipeline();
        pipeline.Opened(new InputProtection(true));

        // Only the format the product declares decides; this gif is not declared an image.
        pipeline.Write(temp.File("slide.gif"), Gif, false, Save);

        Assert.Contains("'gif'", pipeline.EncryptionRemoved()?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NothingPublished_DisclosesNothing()
    {
        using var temp = new TempDirectory();
        OutputPipeline pipeline = Pipeline();
        pipeline.Opened(new InputProtection(true));
        using (OutputSet set = pipeline.BeginSet([temp.Path]))
        {
            // A set that does not commit, as a failed or dry run leaves it, publishes nothing.
            set.Stage(temp.File("part.pdf"), Pdf, false, Save);
        }

        SkillListResult result = new() { Skills = [] };
        Assert.Same(result, pipeline.Disclose(result));
    }

    private static readonly Warning Other = new(WarningCodes.RemoteResourcesBlocked, "Other.");

    private static void Save(string path) => File.WriteAllText(path, "saved");

    private static readonly FormatDescriptor Pdf = new("pdf", FormatUse.Input, ".pdf");

    private static readonly FormatDescriptor Txt = new("txt", FormatUse.Convert, ".txt");

    private static readonly FormatDescriptor Png = new("png", FormatUse.Render, ".png");

    private static readonly FormatDescriptor Jpeg = new("jpeg", FormatUse.Render, ".jpg", ".jpeg");

    private static readonly FormatDescriptor Tiff = new("tiff", FormatUse.Convert, ".tiff", ".tif") { Image = true };

    // An image format a product converts to but does not declare an image.
    private static readonly FormatDescriptor Gif = new("gif", FormatUse.Convert, ".gif");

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
