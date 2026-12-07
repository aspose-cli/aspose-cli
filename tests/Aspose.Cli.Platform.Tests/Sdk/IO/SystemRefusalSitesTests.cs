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

        CliException[] errors = [Read(_temp.File("missing.doc")), Read(_temp.File(Path.Combine("no-folder", "missing.doc"))), Read(_temp.File("a<b.doc"))];

        Assert.All(errors, static error =>
        {
            Assert.Equal(ErrorCodes.FileNotFound, error.Code);
            Assert.Equal(ExitCode.InputError, error.ExitCode);
            Assert.StartsWith("Input file not found: ", error.Message, StringComparison.Ordinal);
        });
        Assert.Equal([2, 3, 123], errors.Select(Os));
    }

    [Fact]
    public void AnAuxiliaryRead_OfAFolder_IsDenied()
    {
        Requires.Windows();
        string folder = Directory.CreateDirectory(_temp.File("folder")).FullName;

        CliException error = Read(folder);

        Assert.Equal(ErrorCodes.FileAccessDenied, error.Code);
        Assert.Equal(ExitCode.InputError, error.ExitCode);
        Assert.Equal($"The system refused to read the input file: {folder}", error.Message);
        Assert.Equal(5, Os(error));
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
        using (RangeLocked(path))
        {
            range = Read(path);
        }

        Assert.All([held, range], error =>
        {
            Assert.Equal(ErrorCodes.FileLocked, error.Code);
            Assert.Equal(ExitCode.InputError, error.ExitCode);
            Assert.Equal($"File is in use by another process: {path}", error.Message);
        });
        Assert.Equal([32, 33], new[] { held, range }.Select(Os));
    }

    /// <summary>
    /// An I/O failure that carries no system error, inside a read of a file another program
    /// holds: it is no refusal of the system, so it passes unchanged, and no probe of the file
    /// guesses why.
    /// </summary>
    [Fact]
    public void AnAuxiliaryRead_ThatFailsWithoutASystemError_WhileTheFileIsHeld_PassesUnchanged()
    {
        Requires.Windows();
        string path = Present("held.doc");
        var own = new IOException("no system call");

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Same(own, Assert.Throws<IOException>(() => InputFailures.Read<int>(path, () => throw own)));
        }
    }

    /// <summary>
    /// A seek of the input before its start, which an engine makes in a damaged package, calls no
    /// system: .NET raises error 87 itself, so it is the engine's failure, a damaged input.
    /// </summary>
    [Fact]
    public void AnEngineLoad_ThatSeeksBeforeTheStart_IsCorrupt()
    {
        string path = Present("short.doc");

        CliException error = Assert.Throws<CliException>(() => Loading.Load(path, default, () =>
        {
            using FileStream input = InputFiles.OpenRead(path);
            return input.Seek(-1, SeekOrigin.Begin);
        }));

        Assert.Equal(ErrorCodes.FileCorrupt, error.Code);
        Assert.Null(error.Details!["os"]);
    }

    [Fact]
    public void AnEngineLoad_ThatMeetsALockedRange_IsLocked()
    {
        Requires.Windows();
        string path = Present("range.doc");

        CliException error;
        using (RangeLocked(path))
        {
            error = Assert.Throws<CliException>(() => Loading.Load(path, default, () =>
            {
                using FileStream input = InputFiles.OpenRead(path);
                return input.ReadByte();
            }));
        }

        Assert.Equal(ErrorCodes.FileLocked, error.Code);
        Assert.Equal(ExitCode.InputError, error.ExitCode);
        Assert.Equal(33, Os(error));
    }

    /// <summary>
    /// A read of the input the system refuses inside an engine that wraps the failure in its own
    /// exception: the input's refusal, as the system stated it.
    /// </summary>
    [Fact]
    public void AnEngineLoad_ThatWrapsARefusedRead_IsTheRefusal()
    {
        Requires.Windows();
        string path = Present("wrapped.doc");

        CliException error;
        using (RangeLocked(path))
        {
            error = Assert.Throws<CliException>(() => Loading.Load(path, default, () =>
            {
                using FileStream input = InputFiles.OpenRead(path);
                try
                {
                    return input.Read(new byte[4], 0, 4);
                }
                catch (IOException exception)
                {
                    throw new InvalidOperationException("The engine could not read the stream.", exception);
                }
            }));
        }

        Assert.Equal(ErrorCodes.FileLocked, error.Code);
        Assert.Equal(33, Os(error));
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
        Assert.Null(error.Details!["os"]);
    }

    /// <summary>
    /// An input document that is no file, missing or named CON, is not found before any system
    /// call: <see cref="Aspose.Cli.Sdk.IO.Paths.PathResolver.ResolveInput"/> asks whether the file
    /// exists and throws itself, so the error states no <c>os</c>. That holds on every Windows,
    /// whichever reading of CON it makes: Windows 10 reads it as the console device, a newer
    /// Windows as a file of that name in the folder. The same names given in an operation reach the
    /// system and state its error (2 for a missing file; for CON, 87 on Windows 10 and 2 on a newer
    /// Windows). The step that removes this existence check makes an input document state the
    /// system's error too: then this test asserts that an os is there, and no number for CON.
    /// </summary>
    [Fact]
    public void AnInputDocumentThatIsNoFile_IsNotFoundByTheExistenceCheck()
    {
        Requires.Windows();
        var paths = new Aspose.Cli.Sdk.IO.Paths.PathResolver(_temp.Path);

        CliException[] errors = [.. new[] { "missing.doc", "CON" }.Select(name => Assert.Throws<CliException>(() => paths.ResolveInput(name, "file")))];

        Assert.All(errors, static error =>
        {
            Assert.Equal(ErrorCodes.FileNotFound, error.Code);
            Assert.Null(Os(error));
        });
    }

    [Fact]
    public void Admission_OfAMissingFileOrFolder_IsNotFound()
    {
        string folder = Directory.CreateDirectory(_temp.File("folder")).FullName;

        string[] paths = [_temp.File("missing.doc"), _temp.File(Path.Combine("no-folder", "missing.doc")), folder];
        CliException[] errors = [.. paths.Select(path => Assert.Throws<CliException>(() => TestBudgets.Create().AdmitFile(path)))];

        Assert.All(errors.Zip(paths), static pair =>
        {
            Assert.Equal(ErrorCodes.FileNotFound, pair.First.Code);
            Assert.Equal(ExitCode.InputError, pair.First.ExitCode);
            Assert.Equal($"Input file not found: {pair.Second}", pair.First.Message);
        });
        // The system finds a folder; that it is no file is the CLI's finding, with no os.
        Assert.Equal([2, 3, null], errors.Select(Os));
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
        Assert.Equal(5, Os(error));
    }

    [Fact]
    public void ALicenseFileHeldWithoutSharing_IsAnInvalidLicenseWithTheSystemsRefusal()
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
        Assert.Equal("The license configured via flag was rejected: the license file could not be read", error.Message);
        Assert.Equal(["source", "os"], error.Details!.Select(static member => member.Key));
        Assert.Equal(32, Os(error));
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
        Assert.Equal(["option", "os"], error.Details!.Select(static member => member.Key));
        Assert.Equal(5, Os(error));
    }

    /// <summary>
    /// A holder that only reads <paramref name="path"/>, as the CLI's own read lets another
    /// reader, and locks all its bytes, so the CLI opens the file and the system refuses its read.
    /// </summary>
    private static FileStream RangeLocked(string path)
    {
        var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        holder.Lock(0, holder.Length);
        return holder;
    }

    /// <summary>The Win32 error number of <c>details.os</c>; null when there is no <c>os</c>.</summary>
    internal static int? Os(CliException error) => error.Details?["os"]?["error"]?.GetValue<int>();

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
