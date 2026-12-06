using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.Licensing;
using Aspose.Cli.Sdk.Rendering;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Sdk.Tests.IO;

/// <summary>
/// What each place that reads a file reports when the operating system refuses the read: the
/// code, its exit code and the message, for an input, the input's admission, a license and a
/// font directory.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SystemRefusalSitesTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void AnAuxiliaryRead_OfAMissingFileOrFolderOrANameNoFileHas_IsNotFound()
    {
        Requires.Windows();

        Assert.All(
            [Read(_temp.File("missing.doc")), Read(_temp.File(Path.Combine("no-folder", "missing.doc"))), Read(_temp.File("a<b.doc"))],
            static error =>
            {
                Assert.Equal(ErrorCodes.FileNotFound, error.Code);
                Assert.Equal(ExitCode.InputError, error.ExitCode);
                Assert.StartsWith("Input file not found: ", error.Message, StringComparison.Ordinal);
            });
    }

    [Fact]
    public void AnAuxiliaryRead_OfAFolder_IsDenied()
    {
        Requires.Windows();
        string folder = Directory.CreateDirectory(_temp.File("folder")).FullName;

        CliException error = Read(folder);

        Assert.Equal(ErrorCodes.FileAccessDenied, error.Code);
        Assert.Equal(ExitCode.InputError, error.ExitCode);
        Assert.Equal($"Access to the input file was denied: {folder}", error.Message);
    }

    [Fact]
    public void AnAuxiliaryRead_OfAFileHeldWithoutSharingOrWithALockedRange_IsLocked()
    {
        Requires.Windows();
        string path = Present("held.doc");

        CliException held;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            held = Read(path);
        }
        CliException range;
        using (var holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            holder.Lock(0, holder.Length);
            range = Read(path);
        }

        Assert.All([held, range], error =>
        {
            Assert.Equal(ErrorCodes.FileLocked, error.Code);
            Assert.Equal(ExitCode.InputError, error.ExitCode);
            Assert.Equal($"File is in use by another process: {path}", error.Message);
        });
    }

    /// <summary>An I/O failure no system call raised, inside a read of a file another program holds.</summary>
    [Fact]
    public void AnAuxiliaryRead_ThatFailsWithoutASystemError_WhileTheFileIsHeld_IsLocked()
    {
        Requires.Windows();
        string path = Present("held.doc");

        CliException error;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            error = Assert.Throws<CliException>(() => InputFailures.Read<int>(path, static () => throw new IOException("no system call")));
        }

        Assert.Equal(ErrorCodes.FileLocked, error.Code);
    }

    [Fact]
    public void AnEngineLoad_ThatMeetsALockedRange_IsLocked()
    {
        Requires.Windows();
        string path = Present("range.doc");

        CliException error;
        using (var holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            holder.Lock(0, holder.Length);
            error = Assert.Throws<CliException>(() => Loading.Load(path, default, () =>
            {
                using FileStream input = InputFiles.OpenRead(path);
                return input.ReadByte();
            }));
        }

        Assert.Equal(ErrorCodes.FileLocked, error.Code);
        Assert.Equal(ExitCode.InputError, error.ExitCode);
    }

    /// <summary>A system error the engine load meets that names no missing, denied or locked file.</summary>
    [Fact]
    public void AnEngineLoad_ThatFailsWithAnotherSystemError_IsCorrupt()
    {
        string path = Present("crc.doc");

        CliException error = Assert.Throws<CliException>(() => Loading.Load<int>(path, default,
            static () => throw new IOException("Data error (cyclic redundancy check).", unchecked((int)0x80070017))));

        Assert.Equal(ErrorCodes.FileCorrupt, error.Code);
        Assert.Equal(ExitCode.InputError, error.ExitCode);
        Assert.Equal($"Input is not a valid test document: {path} (Data error (cyclic redundancy check).).", error.Message);
    }

    [Fact]
    public void Admission_OfAMissingFileOrFolder_IsNotFound()
    {
        string folder = Directory.CreateDirectory(_temp.File("folder")).FullName;

        Assert.All([_temp.File("missing.doc"), _temp.File(Path.Combine("no-folder", "missing.doc")), folder], path =>
        {
            CliException error = Assert.Throws<CliException>(() => TestBudgets.Create().AdmitFile(path));
            Assert.Equal(ErrorCodes.FileNotFound, error.Code);
            Assert.Equal(ExitCode.InputError, error.ExitCode);
            Assert.Equal($"Input file not found: {path}", error.Message);
        });
    }

    [Fact]
    public void Admission_OfAFileWhoseAttributesAreDenied_IsDenied()
    {
        Requires.Windows();
        string folder = Directory.CreateDirectory(_temp.File("closed")).FullName;
        string path = Path.Combine(folder, "input.doc");
        File.WriteAllText(path, "0123456789");

        CliException error;
        using (Deny(path, FileSystemRights.ReadAttributes))
        using (Deny(folder, FileSystemRights.ListDirectory))
        {
            error = Assert.Throws<CliException>(() => TestBudgets.Create().AdmitFile(path));
        }

        Assert.Equal(ErrorCodes.FileAccessDenied, error.Code);
        Assert.Equal(ExitCode.InputError, error.ExitCode);
    }

    [Fact]
    public void ALicenseFileHeldWithoutSharing_IsAnInvalidLicenseThatRepeatsTheExceptionMessage()
    {
        Requires.Windows();
        string path = Present("held.lic");
        var gate = new LicenseGate(new LicenseResolution(LicenseSourceKind.Flag, path), static _ => null, static _ => { });

        CliException error;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            error = Assert.Throws<CliException>(() => gate.EnsureApplied());
        }

        Assert.Equal(ErrorCodes.LicenseInvalid, error.Code);
        Assert.Equal(ExitCode.LicenseError, error.ExitCode);
        Assert.StartsWith("The license configured via flag was rejected: the license file could not be read (The process cannot access the file ", error.Message, StringComparison.Ordinal);
        Assert.Equal(["source"], error.Details!.Select(static member => member.Key));
    }

    [Fact]
    public void AFontDirectoryThatCannotBeListed_IsAnInvalidFontDirectory()
    {
        Requires.Windows();
        string folder = Directory.CreateDirectory(_temp.File("fonts")).FullName;

        CliException error;
        using (Deny(folder, FileSystemRights.ListDirectory))
        {
            error = Assert.Throws<CliException>(() => FontSearchProfile.Explicit([folder]));
        }

        Assert.Equal(ErrorCodes.OptionInvalid, error.Code);
        Assert.Equal(ExitCode.Usage, error.ExitCode);
        Assert.Equal("Invalid use of --font-dir: the font directories could not be read", error.Message);
        Assert.Equal(["option"], error.Details!.Select(static member => member.Key));
    }

    private static readonly InputLoading Loading = new("test document", static _ => LoadFailureKind.Other);

    private string Present(string name)
    {
        string path = _temp.File(name);
        File.WriteAllText(path, "0123456789");
        return path;
    }

    private static CliException Read(string path) => Assert.Throws<CliException>(() => InputFailures.Read(path, () =>
    {
        using FileStream stream = InputFiles.OpenRead(path);
        return stream.ReadByte();
    }));

    /// <summary>Denies the current user <paramref name="rights"/> on a file or folder until disposed.</summary>
    internal static IDisposable Deny(string path, FileSystemRights rights)
    {
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, rights, AccessControlType.Deny);
        FileSystemInfo item = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        Apply(item, security => security.AddAccessRule(rule));
        return new Restore(() => Apply(item, security => security.RemoveAccessRuleSpecific(rule)));
    }

    private static void Apply(FileSystemInfo item, Action<FileSystemSecurity> change)
    {
        if (item is DirectoryInfo directory)
        {
            DirectorySecurity security = directory.GetAccessControl(AccessControlSections.Access);
            change(security);
            directory.SetAccessControl(security);
            return;
        }
        var file = (FileInfo)item;
        FileSecurity rules = file.GetAccessControl(AccessControlSections.Access);
        change(rules);
        file.SetAccessControl(rules);
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}
