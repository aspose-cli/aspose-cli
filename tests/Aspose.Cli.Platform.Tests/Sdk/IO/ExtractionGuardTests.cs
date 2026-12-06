using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Extraction;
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

        using (var extraction = new ExtractionGuard(TestBudgets.Create(), root))
        {
            extraction.Stage("slide-1.txt", sizeBytes: 5, output => output.Write("notes"u8));
            extraction.Commit();
        }

        Assert.Equal("notes", File.ReadAllText(Path.Combine(root, "slide-1.txt")));
    }

    /// <summary>A drive root always exists, so an extraction, which creates its directory, refuses it.</summary>
    [Fact]
    public void Constructor_ForADriveRoot_IsOutputExists()
    {
        Requires.Windows();
        using var temp = new TempDirectory();
        using var drive = SubstitutedDrive.Map(temp.Path);

        CliException error = Assert.Throws<CliException>(() => new ExtractionGuard(TestBudgets.Create(), drive.Root));

        Assert.Equal(ErrorCodes.OutputExists, error.Code);
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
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
}
