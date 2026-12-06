using System.Text;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Extraction;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Paths;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Sdk.Tests.IO;

public sealed class ExtractionGuardTests
{
    [Theory]
    [InlineData("NUL.tar.gz")]
    [InlineData("con.backup.txt")]
    [InlineData("LPT9.csv.gz")]
    [InlineData("COM1.log.gz")]
    [InlineData("COM\u00B9.txt")]
    [InlineData("LPT\u00B2.log")]
    [InlineData("LPT\u00B3.log")]
    public void Paths_RejectDeviceNamesWithMultipleExtensionsAndSuperscriptDigits(string name) =>
        Assert.Throws<CliException>(() => OutputPathValidator.NormalizeFile(Path.Combine(Path.GetTempPath(), name)));

    [Theory]
    [InlineData("report.tar.gz")]
    [InlineData("COM10.txt")]
    [InlineData("COM0.txt")]
    [InlineData("CONTRACT.backup.txt")]
    [InlineData(".config")]
    public void Paths_PreserveOrdinaryNamesWithDeviceLikePrefixes(string name) =>
        Assert.Equal(Path.Combine(Path.GetTempPath(), name), OutputPathValidator.NormalizeFile(Path.Combine(Path.GetTempPath(), name)));

    [Fact]
    public void Commit_CreatesEveryMissingLevelOfTheExtractionDirectory()
    {
        using var temp = new TempDirectory();
        string root = Path.Combine(temp.Path, "minutes", "2026", "text");

        using (var extraction = new ExtractionGuard(TestBudgets.Create(), root, overwrite: false))
        {
            extraction.Stage("slide-1.txt", sizeBytes: 5, output => output.Write("notes"u8));
            extraction.Commit();
        }

        Assert.Equal("notes", File.ReadAllText(Path.Combine(root, "slide-1.txt")));
    }

    [Fact]
    public void Commit_IntoADriveRoot_WritesTheFilesBelowIt()
    {
        Requires.Windows();
        using var temp = new TempDirectory();
        using var drive = SubstitutedDrive.Map(temp.Path);

        using (var extraction = new ExtractionGuard(TestBudgets.Create(), drive.Root, overwrite: false))
        {
            extraction.Stage("document.txt", sizeBytes: 4, output => output.Write("text"u8));
            extraction.Stage("slide-1.txt", sizeBytes: 5, output => output.Write("notes"u8));
            extraction.Commit();
        }

        Assert.Equal("text", File.ReadAllText(temp.File("document.txt")));
        Assert.Equal("notes", File.ReadAllText(temp.File("slide-1.txt")));
    }

    /// <summary>A free drive letter that <c>subst</c> maps to a directory, so a test can use a drive root it owns.</summary>
    private sealed class SubstitutedDrive : IDisposable
    {
        private SubstitutedDrive(string root) => Root = root;

        public string Root { get; }

        public static SubstitutedDrive Map(string directory)
        {
            for (char letter = 'Z'; letter >= 'H'; letter--)
            {
                string drive = $"{letter}:";
                if (Directory.Exists(drive + Path.DirectorySeparatorChar)) { continue; }
                if (Subst(drive, directory) == 0) { return new SubstitutedDrive(drive + Path.DirectorySeparatorChar); }
            }
            Assert.Skip("No free drive letter for subst.");
            return null!;
        }

        public void Dispose() => Subst(Root[..2], "/d");

        private static int Subst(string drive, string argument)
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("subst.exe")
            {
                ArgumentList = { drive, argument },
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
            process.WaitForExit();
            return process.ExitCode;
        }
    }

    /// <summary>
    /// A file in the directory that another application holds open without sharing it cannot be
    /// read before it is replaced: the extraction names that file and the reason, and the file
    /// stays as it was.
    /// </summary>
    [Fact]
    public void Stage_OverAFileAnotherApplicationHolds_IsUnwritableForThatFile()
    {
        Requires.Windows();

        using var temp = new TempDirectory();
        string held = temp.File("image-001.png");
        File.WriteAllText(held, "old");
        CliException error;
        using (var extraction = new ExtractionGuard(TestBudgets.Create(), temp.Path, overwrite: true))
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            error = Assert.Throws<CliException>(() =>
                extraction.Stage("image-001.png", sizeBytes: 3, output => output.Write("new"u8)));
        }

        Assert.Equal(ErrorCodes.OutputUnwritable, error.Code);
        Assert.Equal($"Output file could not be written: {held} (another application has the file open)", error.Message);
        Assert.Equal("old", File.ReadAllText(held));
        Assert.Equal([held], Directory.EnumerateFileSystemEntries(temp.Path));
    }

    [Fact]
    public void Write_TargetIdentityChangesDuringProduction_PreservesExternalFile()
    {
        Requires.Windows();

        using var temp = new TempDirectory();
        string target = temp.File("report.txt");
        string external = temp.File("external.txt");
        File.WriteAllText(target, "same-content");
        File.WriteAllText(external, "same-content");
        FilePublicationSnapshot expectedExternal =
            FilePublicationSnapshot.Capture(external);
        using var extraction = new ExtractionGuard(
            TestBudgets.Create(),
            temp.Path,
            overwrite: true);

        extraction.Stage(
            "report.txt",
            sizeBytes: 11,
            output =>
            {
                output.Write(Encoding.UTF8.GetBytes("replacement"));
                File.Move(external, target, overwrite: true);
            });

        // The commit compares the file with the one the extraction read before it replaces it.
        CliException error = Assert.Throws<CliException>(extraction.Commit);
        Assert.Equal(ErrorCodes.OutputConflict, error.Code);
        Assert.True(error.Details!["recoveryComplete"]!.GetValue<bool>());
        Assert.Equal("same-content", File.ReadAllText(target));
        Assert.True(expectedExternal.VersionEquals(
            FilePublicationSnapshot.Capture(target)));
        Assert.DoesNotContain(
            Directory.EnumerateFiles(temp.Path),
            path => path.EndsWith(".extracting", StringComparison.Ordinal)
                || path.EndsWith(".rollback", StringComparison.Ordinal));
    }
}
