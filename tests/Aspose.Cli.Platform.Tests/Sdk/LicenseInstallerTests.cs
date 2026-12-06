using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Paths;
using Aspose.Cli.Sdk.IO.Publication;
using Aspose.Cli.Sdk.Licensing;
using Aspose.Cli.TestKit;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Xunit;

namespace Aspose.Cli.Sdk.Tests.Licensing;

[CollectionDefinition("License storage worker", DisableParallelization = true)]
public sealed class LicenseStorageWorkerCollection;

[Collection("License storage worker")]
public sealed class LicenseInstallerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstallMany_ValidatesOneSnapshotAndPreservesSource(bool replacing)
    {
        using var temp = new TempDirectory();
        string source = temp.File("source.lic");
        byte[] contents = [0, 1, 2, 3, 254, 255];
        File.WriteAllBytes(source, contents);
        DateTime modified = File.GetLastWriteTimeUtc(source);
        string directory = Directory.CreateDirectory(temp.File("licenses")).FullName;
        string[] destinations = [Path.Combine(directory, "alpha.lic"), Path.Combine(directory, "beta.lic")];
        if (replacing)
        {
            foreach (string destination in destinations)
            {
                WriteFile(destination, "previous license");
            }
        }
        string? snapshotPath = null;
        int validations = 0;

        IReadOnlyList<string> installed = LicenseInstaller.InstallMany(TestBudgets.Create(), source, snapshot =>
        {
            validations++;
            snapshotPath = snapshot;
            Assert.NotEqual(source, snapshot);
            Assert.Equal(contents, File.ReadAllBytes(snapshot));
            return destinations;
        });

        Assert.Equal(1, validations);
        Assert.Equal(destinations, installed);
        Assert.Equal(contents, File.ReadAllBytes(source));
        Assert.Equal(modified, File.GetLastWriteTimeUtc(source));
        Assert.False(Directory.Exists(Path.GetDirectoryName(snapshotPath!)));
        foreach (string destination in destinations)
        {
            Assert.Equal(contents, File.ReadAllBytes(destination));
        }
        Assert.Equal(destinations.Order(), Directory.GetFileSystemEntries(directory).Order());
    }

    [Fact]
    public void InstallMany_SourceReplacementAfterValidationCannotChangePublishedBytes()
    {
        using var temp = new TempDirectory();
        string source = temp.File("source.lic");
        string replacement = temp.File("replacement.lic");
        File.WriteAllText(source, "validated bytes");
        File.WriteAllText(replacement, "different bytes");
        string directory = temp.File("licenses");
        string[] destinations = [Path.Combine(directory, "alpha.lic"), Path.Combine(directory, "beta.lic")];

        LicenseInstaller.InstallMany(TestBudgets.Create(), source, snapshot =>
        {
            Assert.Equal("validated bytes", File.ReadAllText(snapshot));
            File.Move(replacement, source, overwrite: true);
            return destinations;
        });

        Assert.Equal("different bytes", File.ReadAllText(source));
        Assert.All(destinations, path => Assert.Equal("validated bytes", File.ReadAllText(path)));
    }

    [Fact]
    public void InstallMany_ValidationFailurePreservesTargetsAndRemovesSnapshot()
    {
        using var temp = new TempDirectory();
        string source = temp.File("source.lic");
        File.WriteAllText(source, "unvalidated bytes");
        string target = Path.Combine(Directory.CreateDirectory(temp.File("licenses")).FullName, "alpha.lic");
        WriteFile(target, "previous license");
        FilePublicationSnapshot original = FilePublicationSnapshot.Capture(target);
        string? snapshotPath = null;

        CliException error = Assert.Throws<CliException>(() => LicenseInstaller.InstallMany(
            TestBudgets.Create(), source, snapshot =>
            {
                snapshotPath = snapshot;
                throw CliErrors.LicenseInvalid("file", "test validation rejected the candidate");
            }));

        Assert.Equal(ErrorCodes.LicenseInvalid, error.Code);
        Assert.True(original.VersionEquals(FilePublicationSnapshot.Capture(target)));
        Assert.True(original.Metadata!.Matches(target));
        Assert.False(Directory.Exists(Path.GetDirectoryName(snapshotPath!)));
    }

    [Fact]
    public void InstallMany_OneMiBLimitIsCheckedBeforeValidation()
    {
        using var temp = new TempDirectory();
        string source = temp.File("large.lic");
        using (FileStream stream = File.Create(source))
        {
            stream.SetLength(LicenseInstaller.MaximumBytes + 1L);
        }
        bool validated = false;
        string target = temp.File("licenses/alpha.lic");

        CliException error = Assert.Throws<CliException>(() => LicenseInstaller.InstallMany(
            TestBudgets.Create(), source, _ => { validated = true; return [target]; }));

        Assert.Equal(ErrorCodes.FileTooLarge, error.Code);
        Assert.False(validated);
        Assert.False(Directory.Exists(Path.GetDirectoryName(target)));
    }

    /// <summary>
    /// A source another program holds open without sharing it, holds open for writing or has
    /// locked the bytes of is an input in use, as any input a command reads is: nothing
    /// validates it and nothing is installed. The first two refuse the open; the locked bytes
    /// let the file open and refuse the read.
    /// </summary>
    [Theory]
    [InlineData(FileAccess.Read, FileShare.None, false)]
    [InlineData(FileAccess.Write, FileShare.ReadWrite, false)]
    [InlineData(FileAccess.Read, FileShare.ReadWrite, true)]
    [SupportedOSPlatform("windows")]
    public void InstallMany_SourceHeldByAnotherProgram_IsALockedInput(FileAccess access, FileShare share, bool lockBytes)
    {
        Requires.Windows();
        using var temp = new TempDirectory();
        string source = temp.File("source.lic");
        File.WriteAllText(source, "candidate");
        string target = temp.File("licenses/alpha.lic");
        bool validated = false;

        CliException error;
        using (var holder = new FileStream(source, FileMode.Open, access, share))
        {
            if (lockBytes) { holder.Lock(0, holder.Length); }
            error = Assert.Throws<CliException>(() => LicenseInstaller.InstallMany(
                TestBudgets.Create(), source, _ => { validated = true; return [target]; }));
        }

        Assert.Equal(ErrorCodes.FileLocked, error.Code);
        Assert.Equal(source, error.Details!["path"]!.GetValue<string>());
        Assert.False(validated);
        Assert.False(Directory.Exists(Path.GetDirectoryName(target)));
    }

    /// <summary>A source whose access rules deny reading it is an input that access is denied to.</summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void InstallMany_SourceThatDeniesReading_IsAnInputAccessIsDeniedTo()
    {
        Requires.Windows();
        using var temp = new TempDirectory();
        string source = temp.File("source.lic");
        File.WriteAllText(source, "candidate");
        string target = temp.File("licenses/alpha.lic");
        var deny = new FileSystemAccessRule(
            WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);
        FileSecurity denying = new FileInfo(source).GetAccessControl(AccessControlSections.Access);
        denying.AddAccessRule(deny);
        new FileInfo(source).SetAccessControl(denying);
        try
        {
            CliException error = Assert.Throws<CliException>(() =>
                LicenseInstaller.InstallMany(TestBudgets.Create(), source, _ => [target]));

            Assert.Equal(ErrorCodes.FileAccessDenied, error.Code);
            Assert.Equal(source, error.Details!["path"]!.GetValue<string>());
            Assert.False(Directory.Exists(Path.GetDirectoryName(target)));
        }
        finally
        {
            FileSecurity rules = new FileInfo(source).GetAccessControl(AccessControlSections.Access);
            rules.RemoveAccessRuleSpecific(deny);
            new FileInfo(source).SetAccessControl(rules);
        }
    }

    [Fact]
    public void InstallMany_LaterInvalidDestinationPreservesExistingAndMissingTargets()
    {
        using var temp = new TempDirectory();
        string source = temp.File("source.lic");
        File.WriteAllText(source, "new license");
        string directory = Directory.CreateDirectory(temp.File("licenses")).FullName;
        string existing = Path.Combine(directory, "existing.lic");
        string missing = Path.Combine(directory, "missing.lic");
        string occupied = Path.Combine(directory, "occupied.lic");
        Directory.CreateDirectory(occupied);
        WriteFile(existing, "previous license");
        File.WriteAllText(Path.Combine(occupied, "keep.txt"), "user file");

        CliException error = Assert.Throws<CliException>(() => LicenseInstaller.InstallMany(
            TestBudgets.Create(), source, _ => [existing, missing, occupied]));

        Assert.Equal(ErrorCodes.OutputUnwritable, error.Code);
        Assert.Equal("previous license", File.ReadAllText(existing));
        Assert.False(File.Exists(missing));
        Assert.Equal("user file", File.ReadAllText(Path.Combine(occupied, "keep.txt")));
    }

    /// <summary>
    /// A saved license another program holds open without sharing it is one the system refuses
    /// to open. Installing over it and removing it report that license as unwritable, because
    /// another application has it open; every saved license stays as it was and nothing is left
    /// beside them.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SupportedOSPlatform("windows")]
    public void SavedLicenseHeldByAnotherProgram_IsUnwritableAndLeavesEverySavedLicense(bool removing)
    {
        Requires.Windows();
        using var temp = new TempDirectory();
        string directory = Directory.CreateDirectory(temp.File("licenses")).FullName;
        string first = Path.Combine(directory, "alpha.lic");
        string held = Path.Combine(directory, "beta.lic");
        WriteFile(first, "old alpha");
        WriteFile(held, "old beta");
        string source = temp.File("source.lic");
        File.WriteAllText(source, "new license");

        CliException error;
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            error = removing
                ? Assert.Throws<CliException>(() => LicenseInstaller.RemoveMany(TestBudgets.Create(), [first, held]))
                : Assert.Throws<CliException>(() => LicenseInstaller.InstallMany(TestBudgets.Create(), source, _ => [first, held]));
        }

        Assert.Equal(ErrorCodes.OutputUnwritable, error.Code);
        Assert.Equal($"Output file could not be written: {held} (another application has the file open)", error.Message);
        Assert.Equal(held, error.Details!["path"]!.GetValue<string>());
        Assert.Equal("old alpha", File.ReadAllText(first));
        Assert.Equal("old beta", File.ReadAllText(held));
        Assert.Equal([first, held], Directory.GetFileSystemEntries(directory).Order());
    }

    /// <summary>
    /// A file that stands where the directory of the licenses belongs is a directory the system
    /// refuses to create: the installation reports that path as unwritable and leaves the file.
    /// </summary>
    [Fact]
    public void InstallMany_WhereAFileStandsForTheLicensesDirectory_IsUnwritableAndLeavesTheFile()
    {
        using var temp = new TempDirectory();
        string source = temp.File("source.lic");
        File.WriteAllText(source, "new license");
        string occupied = temp.File("licenses");
        File.WriteAllText(occupied, "user file");

        CliException error = Assert.Throws<CliException>(() => LicenseInstaller.InstallMany(
            TestBudgets.Create(), source, _ => [Path.Combine(occupied, "alpha.lic")]));

        Assert.Equal(ErrorCodes.OutputUnwritable, error.Code);
        Assert.Equal(occupied, error.Details!["path"]!.GetValue<string>());
        Assert.Equal(183, Aspose.Cli.Sdk.Tests.IO.SystemRefusalSitesTests.Os(error));
        Assert.Equal("user file", File.ReadAllText(occupied));
    }

    /// <summary>
    /// A folder the system refuses to create the licenses' directory in: the installation reports
    /// that directory as unwritable, and nothing is left in the folder.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void InstallMany_InAFolderThatRefusesANewDirectory_IsUnwritableForTheDirectory()
    {
        Requires.Windows();
        using var temp = new TempDirectory();
        string source = temp.File("source.lic");
        File.WriteAllText(source, "new license");
        string closed = Directory.CreateDirectory(temp.File("closed")).FullName;
        string directory = Path.Combine(closed, "licenses");

        CliException error;
        using (Aspose.Cli.Sdk.Tests.IO.SystemRefusalSitesTests.Deny(closed, FileSystemRights.CreateDirectories))
        {
            error = Assert.Throws<CliException>(() => LicenseInstaller.InstallMany(
                TestBudgets.Create(), source, _ => [Path.Combine(directory, "alpha.lic")]));
        }

        Assert.Equal(ErrorCodes.OutputUnwritable, error.Code);
        Assert.Equal(ExitCode.OutputError, error.ExitCode);
        Assert.Equal($"Output file could not be written: {directory} (the license could not be installed)", error.Message);
        Assert.Equal(["path", "phase", "os"], error.Details!.Select(static member => member.Key));
        Assert.Equal("prepare", error.Details!["phase"]!.GetValue<string>());
        Assert.Equal(5, Aspose.Cli.Sdk.Tests.IO.SystemRefusalSitesTests.Os(error));
        Assert.Empty(Directory.EnumerateFileSystemEntries(closed));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SupportedOSPlatform("windows")]
    public void ExistingTargetWithABroaderAclIsReplacedOrRemoved(bool removing)
    {
        Requires.Windows();
        using var temp = new TempDirectory();
        string directory = Directory.CreateDirectory(temp.File("licenses")).FullName;
        string target = Path.Combine(directory, "alpha.lic");
        WriteFile(target, "existing license");
        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        FileSecurity acl = new FileInfo(target).GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.ReadData, AccessControlType.Allow));
        new FileInfo(target).SetAccessControl(acl);
        string source = temp.File("source.lic");
        File.WriteAllText(source, "replacement");

        if (removing)
        {
            LicenseInstaller.RemoveMany(TestBudgets.Create(), [target]);
            Assert.False(File.Exists(target));
        }
        else
        {
            Assert.Equal([target], LicenseInstaller.InstallMany(TestBudgets.Create(), source, _ => [target]));
            Assert.Equal("replacement", File.ReadAllText(target));
            // A license is a secret: the replacement does not keep the broader rule.
            AccessRules.AssertCurrentUserOnly(target);
        }
    }

    /// <summary>
    /// An installed license is readable only by the current user, whatever its folder lets
    /// others read, both as a new file and as the replacement of an existing one.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void InstalledLicense_InASharedFolder_IsReadableOnlyByTheCurrentUser()
    {
        Requires.Windows();
        using var temp = new TempDirectory();
        string directory = Directory.CreateDirectory(temp.File("licenses")).FullName;
        AccessRules.ShareForReading(directory);
        string created = Path.Combine(directory, "alpha.lic");
        string replaced = Path.Combine(directory, "beta.lic");
        WriteFile(replaced, "existing license");
        string source = temp.File("source.lic");
        File.WriteAllText(source, "replacement");

        Assert.Equal(2, LicenseInstaller.InstallMany(TestBudgets.Create(), source, _ => [created, replaced]).Count);
        Assert.Equal("replacement", File.ReadAllText(replaced));

        AccessRules.AssertCurrentUserOnly(created);
        AccessRules.AssertCurrentUserOnly(replaced);
    }

    /// <summary>
    /// A saved license written by another program into a folder that lets the current user only
    /// modify what it holds cannot be given the current user as its owner, which its
    /// replacement's current-user-only rules need. Installing over it reports that license as
    /// unwritable, with the reason and the targets put back, and the license stays as it was.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void InstallMany_OverALicenseWhoseOwnerCannotBeSet_IsUnwritableForThatLicense()
    {
        Requires.Windows();
        using var temp = new TempDirectory();
        string directory = Directory.CreateDirectory(temp.File("licenses")).FullName;
        using WindowsIdentity current = WindowsIdentity.GetCurrent();
        var modifyOnly = new DirectorySecurity();
        modifyOnly.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        modifyOnly.AddAccessRule(new FileSystemAccessRule(current.User!, FileSystemRights.Modify,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(directory).SetAccessControl(modifyOnly);
        string saved = Path.Combine(directory, "alpha.lic");
        File.WriteAllText(saved, "old alpha");
        string source = temp.File("source.lic");
        File.WriteAllText(source, "new license");

        CliException error = Assert.Throws<CliException>(() =>
            LicenseInstaller.InstallMany(TestBudgets.Create(), source, _ => [saved]));

        Assert.Equal(ErrorCodes.OutputUnwritable, error.Code);
        Assert.Equal($"Output file could not be written: {saved} (its access could not be limited to the current user)", error.Message);
        Assert.Equal(saved, error.Details!["path"]!.GetValue<string>());
        Assert.Equal("replace", error.Details!["phase"]!.GetValue<string>());
        Assert.True(error.Details!["recoveryComplete"]!.GetValue<bool>());
        Assert.Equal("old alpha", File.ReadAllText(saved));
        Assert.Equal([saved], Directory.GetFileSystemEntries(directory));
    }

    [Fact]
    public void InstallMany_CommitFailureRollsBackEveryPublishedTarget()
    {
        using var temp = new TempDirectory();
        string directory = Directory.CreateDirectory(temp.File("licenses")).FullName;
        string first = Path.Combine(directory, "alpha.lic");
        string second = Path.Combine(directory, "beta.lic");
        WriteFile(first, "old alpha");
        WriteFile(second, "old beta");
        string source = temp.File("source.lic");
        File.WriteAllText(source, "new license");

        CliException error = Assert.Throws<CliException>(() => LicenseInstaller.InstallMany(
            TestBudgets.Create(), source, _ => [first, second], new FailSecondPublication()));

        Assert.Equal(ErrorCodes.OutputPublicationFailed, error.Code);
        Assert.True(error.Details!["recoveryComplete"]!.GetValue<bool>());
        Assert.Equal("old alpha", File.ReadAllText(first));
        Assert.Equal("old beta", File.ReadAllText(second));
    }

    [Fact]
    public void RemoveMany_CommitFailureRestoresAnEarlierDeletion()
    {
        using var temp = new TempDirectory();
        string directory = Directory.CreateDirectory(temp.File("licenses")).FullName;
        string first = Path.Combine(directory, "alpha.lic");
        string second = Path.Combine(directory, "beta.lic");
        WriteFile(first, "old alpha");
        WriteFile(second, "old beta");
        FilePublicationSnapshot original = FilePublicationSnapshot.Capture(first);

        CliException error = Assert.Throws<CliException>(() => LicenseInstaller.RemoveMany(
            TestBudgets.Create(), [first, second], new FailSecondPublication()));

        Assert.Equal(ErrorCodes.OutputPublicationFailed, error.Code);
        Assert.True(error.Details!["recoveryComplete"]!.GetValue<bool>());
        Assert.Equal("old alpha", File.ReadAllText(first));
        Assert.Equal("old beta", File.ReadAllText(second));
        Assert.True(original.Metadata!.Matches(first));
    }

    [Fact]
    public void RemoveMany_DeduplicatesTargetsAndTreatsMissingFilesAsNoOp()
    {
        using var temp = new TempDirectory();
        string directory = Directory.CreateDirectory(temp.File("licenses")).FullName;
        string first = Path.Combine(directory, "alpha.lic");
        string second = Path.Combine(directory, "beta.lic");
        string missing = Path.Combine(directory, "missing.lic");
        WriteFile(first, "alpha");
        WriteFile(second, "beta");

        LicenseInstaller.RemoveMany(TestBudgets.Create(), [first, first, missing, second]);
        Assert.Empty(Directory.GetFileSystemEntries(directory));
        LicenseInstaller.RemoveMany(TestBudgets.Create(), [first, second]);
        Assert.Empty(Directory.GetFileSystemEntries(directory));
        string absentDirectory = temp.File("absent");
        LicenseInstaller.RemoveMany(TestBudgets.Create(), [Path.Combine(absentDirectory, "none.lic")]);
        Assert.False(Directory.Exists(absentDirectory));
    }

    /// <summary>
    /// An install over a saved license that is read-only reports that license as unwritable,
    /// leaves it as it was and leaves nothing else beside it.
    /// </summary>
    [Fact]
    public void InstallMany_OverAReadOnlyLicense_IsUnwritableAndLeavesItsFolderAsItWas()
    {
        Requires.Windows();
        using var temp = new TempDirectory();
        string source = temp.File("source.lic");
        File.WriteAllText(source, "new license");
        string directory = Directory.CreateDirectory(temp.File("licenses")).FullName;
        string target = Path.Combine(directory, "alpha.lic");
        WriteFile(target, "previous license");
        File.SetAttributes(target, File.GetAttributes(target) | FileAttributes.ReadOnly);
        FileAttributes attributes = File.GetAttributes(target);
        try
        {
            CliException error = Assert.Throws<CliException>(() =>
                LicenseInstaller.InstallMany(TestBudgets.Create(), source, _ => [target]));

            Assert.Equal(ErrorCodes.OutputUnwritable, error.Code);
            Assert.Equal(target, error.Details!["path"]!.GetValue<string>());
            Assert.Equal("previous license", File.ReadAllText(target));
            Assert.Equal(attributes, File.GetAttributes(target));
            Assert.Equal([target], Directory.GetFileSystemEntries(directory));
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(temp.Path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            }
        }
    }

    /// <summary>
    /// A removed license that was read-only is gone with its transaction: the original the
    /// removal moved aside is not kept beside the licenses.
    /// </summary>
    [Fact]
    public void RemoveMany_OfAReadOnlyLicense_LeavesNothingInItsFolder()
    {
        Requires.Windows();
        using var temp = new TempDirectory();
        string directory = Directory.CreateDirectory(temp.File("licenses")).FullName;
        string target = Path.Combine(directory, "alpha.lic");
        WriteFile(target, "alpha");
        File.SetAttributes(target, File.GetAttributes(target) | FileAttributes.ReadOnly);
        try
        {
            LicenseInstaller.RemoveMany(TestBudgets.Create(), [target]);

            Assert.Empty(Directory.GetFileSystemEntries(directory));
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(temp.Path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            }
        }
    }

    [Fact]
    public void InstallMany_ExactMaximumIsAccepted()
    {
        using var temp = new TempDirectory();
        string source = temp.File("source.lic");
        File.WriteAllBytes(source, new byte[LicenseInstaller.MaximumBytes]);
        string target = temp.File("licenses/alpha.lic");
        LicenseInstaller.InstallMany(TestBudgets.Create(), source, snapshot =>
        {
            Assert.Equal(LicenseInstaller.MaximumBytes, new FileInfo(snapshot).Length);
            return [target];
        });
        Assert.Equal(LicenseInstaller.MaximumBytes, new FileInfo(target).Length);
    }

    [Fact]
    public void InstallMany_CannotPublishInsideItsTemporarySnapshotDirectory()
    {
        using var temp = new TempDirectory();
        string source = temp.File("source.lic");
        File.WriteAllText(source, "candidate");
        string? snapshotPath = null;
        Assert.Throws<ArgumentException>(() => LicenseInstaller.InstallMany(
            TestBudgets.Create(), source, snapshot =>
            {
                snapshotPath = snapshot;
                return [Path.Combine(Path.GetDirectoryName(snapshot)!, "installed.lic")];
            }));
        Assert.False(Directory.Exists(Path.GetDirectoryName(snapshotPath!)));
    }
    [Fact]
    public void RemoveMany_SharedAndProductLicensesCommitInOneTransaction()
    {
        using var temp = new TempDirectory();
        string root = Directory.CreateDirectory(temp.File("config")).FullName;
        string shared = Path.Combine(root, "license.lic");
        string product = Path.Combine(root, "licenses", "alpha.lic");
        string missing = Path.Combine(root, "licenses", "absent.lic");
        WriteFile(shared, "shared");
        WriteFile(product, "product");

        LicenseInstaller.RemoveMany(TestBudgets.Create(), [shared, product, missing]);
        Assert.False(File.Exists(shared));
        Assert.False(File.Exists(product));
        LicenseInstaller.RemoveMany(TestBudgets.Create(), [shared, product, missing]);
        string absentRoot = temp.File("absent-config");
        LicenseInstaller.RemoveMany(TestBudgets.Create(),
            [Path.Combine(absentRoot, "license.lic"), Path.Combine(absentRoot, "licenses", "alpha.lic")]);
        Assert.False(Directory.Exists(absentRoot));
    }

    [Fact]
    public void RemoveMany_FailureRestoresSharedAndProductPathsAcrossTwoLevels()
    {
        using var temp = new TempDirectory();
        string root = Directory.CreateDirectory(temp.File("config")).FullName;
        string shared = Path.Combine(root, "license.lic");
        string product = Path.Combine(root, "licenses", "alpha.lic");
        WriteFile(shared, "shared");
        WriteFile(product, "product");
        FilePublicationSnapshot sharedBefore = FilePublicationSnapshot.Capture(shared);
        FilePublicationSnapshot productBefore = FilePublicationSnapshot.Capture(product);

        CliException error = Assert.Throws<CliException>(() => LicenseInstaller.RemoveMany(
            TestBudgets.Create(), [shared, product], new FailSecondPublication()));

        Assert.Equal(ErrorCodes.OutputPublicationFailed, error.Code);
        Assert.True(error.Details!["recoveryComplete"]!.GetValue<bool>());
        Assert.Equal("shared", File.ReadAllText(shared));
        Assert.Equal("product", File.ReadAllText(product));
        Assert.True(sharedBefore.Metadata!.Matches(shared));
        Assert.True(productBefore.Metadata!.Matches(product));
    }
    private static void WriteFile(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }

    private sealed class FailSecondPublication : IPublicationFaultInjector
    {
        public void Hit(PublicationFaultPoint point)
        {
            if (point.Kind == PublicationFaultKind.Publish && point.EntryIndex == 1)
            {
                throw new IOException("test second-publication failure");
            }
        }
    }
}
