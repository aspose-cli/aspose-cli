using Microsoft.Win32.SafeHandles;

namespace Aspose.Cli.Sdk.IO.Files;

/// <summary>
/// The file at a path as a file publication compares it, read without its content: whether it
/// exists, which file it is (its volume and file number), its length, its last write time and the
/// attributes a publication restores with it.
/// </summary>
internal sealed record FileVersion(
    bool Exists,
    long Length,
    long LastWriteUtcTicks,
    FilePublicationMetadata? Metadata,
    FilePhysicalIdentity? Identity)
{
    public static FileVersion Missing { get; } = new(false, 0, 0, null, null);

    /// <summary>
    /// Reads the version of the file at <paramref name="path"/> through a handle that may read
    /// it and shares reading and deleting, as a reader of the file opens it: a file another
    /// program holds without sharing reading, or holds for writing, is refused here.
    /// </summary>
    public static FileVersion Capture(string path)
    {
        if (!File.Exists(path))
        {
            return Missing;
        }

        try
        {
            using SafeFileHandle handle = File.OpenHandle(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete);
            FilePhysicalIdentity identity = FilePublicationOwnedDelete.TryGetIdentity(handle)
                ?? throw new FileStateException("identity-unavailable", $"Could not establish the physical identity of '{path}'.");
            return new FileVersion(
                true,
                RandomAccess.GetLength(handle),
                File.GetLastWriteTimeUtc(handle).Ticks,
                FilePublicationMetadata.Capture(handle),
                identity);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return Missing;
        }
    }

    /// <summary>Whether <paramref name="other"/> is the same file: both missing, or one identity.</summary>
    public bool IsSameFile(FileVersion other) =>
        Exists == other.Exists
        && (!Exists || (Identity is not null && Identity == other.Identity));

    /// <summary>
    /// What differs in <paramref name="current"/>, as the clause an error states it with: the file
    /// was created or deleted, replaced by another file, or its length or last write time changed;
    /// null when none did.
    /// </summary>
    public string? Change(FileVersion current) =>
        Exists != current.Exists ? (Exists ? "it was deleted" : "it was created")
        : !Exists ? null
        : Identity != current.Identity ? "it was replaced by another file"
        : Length != current.Length ? "its length changed"
        : LastWriteUtcTicks != current.LastWriteUtcTicks ? "its last write time changed"
        : null;
}
