using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Aspose.Cli.Sdk.IO.Files;

/// <summary>Deletes only the physical file admitted by a verified snapshot.</summary>
internal static class FilePublicationOwnedDelete
{
    private const uint DeleteAccess = 0x00010000;
    private const uint FileReadAttributes = 0x00000080;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint FileShareDelete = 0x00000004;
    private const uint OpenExisting = 3;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileWriteAttributes = 0x00000100;
    private const int FileBasicInfoClass = 0;
    private const int FileDispositionInfoClass = 4;
    private const int FileDispositionInfoExClass = 21;
    private const uint FileDispositionFlagDelete = 0x00000001;
    private const uint FileDispositionFlagPosixSemantics = 0x00000002;
    private const int ErrorInvalidFunction = 1;
    private const int ErrorNotSupported = 50;
    private const int ErrorInvalidParameter = 87;

    /// <summary>
    /// Deletes the file at <paramref name="path"/> when it is still the one
    /// <paramref name="expected"/> admitted. With <paramref name="clearReadOnly"/>, which only a
    /// publication passes for a tree its transaction owns, a read-only attribute of the admitted
    /// file is cleared first, through the same handle, so it does not keep the file. Only a file
    /// that is read-only is opened with the right to write its attributes; any other is deleted
    /// with the same rights as without <paramref name="clearReadOnly"/>.
    /// </summary>
    public static bool TryDelete(string path, FilePublicationSnapshot expected, bool clearReadOnly = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(expected);
        FileAttributes? attributes = TryGetAttributesNoFollow(path);
        if (attributes is null)
        {
            return true;
        }
        if (attributes.Value.HasFlag(FileAttributes.Directory)
            || attributes.Value.HasFlag(FileAttributes.ReparsePoint)
            || !File.Exists(path))
        {
            return false;
        }

        return TryDeleteVerified(path, expected, clearReadOnly && attributes.Value.HasFlag(FileAttributes.ReadOnly));
    }

    public static bool TryDelete(string path, FilePhysicalIdentity expectedIdentity)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        FileAttributes? attributes = TryGetAttributesNoFollow(path);
        if (attributes is null)
        {
            return true;
        }
        if (attributes.Value.HasFlag(FileAttributes.Directory)
            || attributes.Value.HasFlag(FileAttributes.ReparsePoint)
            || !File.Exists(path))
        {
            return false;
        }

        using SafeFileHandle deleteHandle = OpenDeleteHandle(path);
        if (deleteHandle.IsInvalid
            || TryGetIdentity(deleteHandle) != expectedIdentity)
        {
            return false;
        }

        return MarkFileForDeletion(deleteHandle);
    }

    /// <summary>
    /// Deletes the empty directory at <paramref name="path"/> when it is still the one
    /// <paramref name="expectedIdentity"/> names, as <see cref="TryDelete(string, FilePublicationSnapshot, bool)"/>
    /// deletes a file: its name goes at once even while another handle has it open, and with
    /// <paramref name="clearReadOnly"/> a read-only attribute is cleared first, through the same
    /// handle, which then also takes the right to write the attributes.
    /// </summary>
    public static bool TryDeleteDirectory(
        string path,
        FilePhysicalIdentity? expectedIdentity,
        bool clearReadOnly = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        FileAttributes? attributes = TryGetAttributesNoFollow(path);
        if (attributes is null)
        {
            return true;
        }
        if (!attributes.Value.HasFlag(FileAttributes.Directory)
            || attributes.Value.HasFlag(FileAttributes.ReparsePoint)
            || !Directory.Exists(path))
        {
            return false;
        }
        if (expectedIdentity is null)
        {
            return false;
        }

        clearReadOnly &= attributes.Value.HasFlag(FileAttributes.ReadOnly);
        using SafeFileHandle handle = CreateFile(
            ToWin32Path(path),
            DeleteAccess | FileReadAttributes | (clearReadOnly ? FileWriteAttributes : 0),
            FileShareRead | FileShareWrite | FileShareDelete,
            IntPtr.Zero,
            OpenExisting,
            FileFlagOpenReparsePoint | FileFlagBackupSemantics,
            IntPtr.Zero);
        if (handle.IsInvalid
            || TryGetIdentity(handle) != expectedIdentity)
        {
            return false;
        }
        return Delete(handle, clearReadOnly);
    }

    public static SafeFileHandle OpenIdentityHandle(string path)
    {
        return CreateFile(
            ToWin32Path(path),
            desiredAccess: 0,
            FileShareRead | FileShareWrite | FileShareDelete,
            IntPtr.Zero,
            OpenExisting,
            FileFlagOpenReparsePoint,
            IntPtr.Zero);
    }

    public static FilePhysicalIdentity? TryGetIdentity(SafeFileHandle handle)
    {
        return OpenedFileBoundary.GetInformation(handle)?.Identity;
    }

    /// <summary>
    /// The identity of the file or directory at <paramref name="path"/>, opened without following
    /// a link it ends in; null when nothing is there or it cannot be opened.
    /// </summary>
    public static FilePhysicalIdentity? TryGetIdentity(string path)
    {
        using SafeFileHandle handle = OpenIdentityHandle(path);
        return TryGetIdentity(handle);
    }

    public static FilePhysicalIdentity? TryGetDirectoryIdentity(string path)
    {
        using SafeFileHandle handle = CreateFile(
            ToWin32Path(path),
            desiredAccess: 0,
            FileShareRead | FileShareWrite | FileShareDelete,
            IntPtr.Zero,
            OpenExisting,
            FileFlagOpenReparsePoint | FileFlagBackupSemantics,
            IntPtr.Zero);
        return TryGetIdentity(handle);
    }

    public static FileAttributes? TryGetAttributesNoFollow(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        using SafeFileHandle handle = CreateFile(
            ToWin32Path(path),
            desiredAccess: 0,
            FileShareRead | FileShareWrite | FileShareDelete,
            IntPtr.Zero,
            OpenExisting,
            FileFlagOpenReparsePoint | FileFlagBackupSemantics,
            IntPtr.Zero);
        return OpenedFileBoundary.GetInformation(handle)?.Attributes;
    }

    private static bool TryDeleteVerified(
        string path,
        FilePublicationSnapshot expected,
        bool clearReadOnly)
    {
        if (expected.PhysicalIdentity is not { } expectedIdentity)
        {
            return false;
        }

        SafeFileHandle? readHandle = null;
        SafeFileHandle? deleteHandle = null;
        try
        {
            readHandle = File.OpenHandle(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                FileOptions.SequentialScan);
            deleteHandle = OpenDeleteHandle(path, clearReadOnly ? FileWriteAttributes : 0);
            if (deleteHandle.IsInvalid)
            {
                return false;
            }

            FilePhysicalIdentity? readIdentity = TryGetIdentity(readHandle);
            FilePhysicalIdentity? deleteIdentity = TryGetIdentity(deleteHandle);
            if (readIdentity is null
                || deleteIdentity is null
                || readIdentity.Value != deleteIdentity.Value
                || readIdentity.Value != expectedIdentity)
            {
                return false;
            }

            long length = RandomAccess.GetLength(readHandle);
            string hash;
            using (var stream = new FileStream(readHandle, FileAccess.Read))
            {
                readHandle = null;
                hash = Convert.ToHexString(SHA256.HashData(stream));
            }

            if (length != expected.Length
                || !string.Equals(hash, expected.Sha256, StringComparison.Ordinal))
            {
                return false;
            }

            return Delete(deleteHandle, clearReadOnly);
        }
        catch (FileNotFoundException)
        {
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            readHandle?.Dispose();
            deleteHandle?.Dispose();
        }
    }

    // With clearReadOnly, the handle may write the attributes, and an entry that stays keeps the
    // attribute it had.
    private static bool Delete(SafeFileHandle handle, bool clearReadOnly)
    {
        FileAttributes? attributes = clearReadOnly
            ? OpenedFileBoundary.GetInformation(handle)?.Attributes : null;
        bool cleared = attributes is { } readOnly && readOnly.HasFlag(FileAttributes.ReadOnly)
            && SetAttributes(handle, readOnly & ~FileAttributes.ReadOnly);
        if (MarkFileForDeletion(handle))
        {
            return true;
        }
        if (cleared) { SetAttributes(handle, attributes!.Value); }
        return false;
    }

    /// <summary>
    /// Deletes the opened file or directory with POSIX semantics, which take its name away at once
    /// even while another handle keeps it open, such as the reader of an in-place edit's input, so
    /// the directory that held it can be removed. As the system's <c>DeleteFile</c> does, a volume
    /// that refuses them gets the plain disposition, which takes the name away only when the last
    /// handle closes. The refusals are Win32 error 87, invalid parameter (the system or the file
    /// system does not know the extended class or its flags), 50, not supported (a file system
    /// without POSIX deletion, such as FAT), and 1, invalid function (a redirector that does not
    /// pass the class on); any other failure fails the deletion.
    /// </summary>
    private static bool MarkFileForDeletion(SafeFileHandle handle)
    {
        var posix = new FileDispositionInfoEx { Flags = FileDispositionFlagDelete | FileDispositionFlagPosixSemantics };
        if (SetFileInformationByHandle(handle, FileDispositionInfoExClass, ref posix, Marshal.SizeOf<FileDispositionInfoEx>()))
        {
            return true;
        }
        if (Marshal.GetLastPInvokeError() is not (ErrorInvalidParameter or ErrorNotSupported or ErrorInvalidFunction))
        {
            return false;
        }
        var disposition = new FileDispositionInfo { DeleteFile = true };
        return SetFileInformationByHandle(handle, FileDispositionInfoClass, ref disposition, Marshal.SizeOf<FileDispositionInfo>());
    }

    // Zero times leave the file's times unchanged; zero attributes would too, so none is Normal.
    private static bool SetAttributes(SafeFileHandle handle, FileAttributes attributes)
    {
        var info = new FileBasicInfo
        {
            FileAttributes = attributes == 0 ? (uint)FileAttributes.Normal : (uint)attributes,
        };
        return SetFileInformationByHandle(handle, FileBasicInfoClass, ref info, Marshal.SizeOf<FileBasicInfo>());
    }

    // Shares reading and deleting, never writing: another handle that may only read the file or
    // delete it does not keep the file, and no handle that may write it is open beside this one,
    // so the bytes a snapshot checked cannot change before the deletion.
    private static SafeFileHandle OpenDeleteHandle(string path, uint additionalAccess = 0) =>
        CreateFile(
            ToWin32Path(path),
            DeleteAccess | FileReadAttributes | additionalAccess,
            FileShareRead | FileShareDelete,
            IntPtr.Zero,
            OpenExisting,
            FileFlagOpenReparsePoint,
            IntPtr.Zero);

    private static string ToWin32Path(string path)
    {
        string full = Path.GetFullPath(path);
        if (full.StartsWith("\\\\?\\", StringComparison.Ordinal))
        {
            return full;
        }
        return FilePaths.IsRemoteOrDevice(full)
            ? "\\\\?\\UNC\\" + full[2..]
            : "\\\\?\\" + full;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle file,
        int informationClass,
        ref FileDispositionInfo information,
        int bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle file,
        int informationClass,
        ref FileDispositionInfoEx information,
        int bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle file,
        int informationClass,
        ref FileBasicInfo information,
        int bufferSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileDispositionInfo
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool DeleteFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileDispositionInfoEx
    {
        public uint Flags;
    }

}
