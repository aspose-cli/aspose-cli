using System.Text;

namespace Aspose.Cli.TestKit;

/// <summary>
/// Refreshes a committed snapshot. A snapshot whose content is unchanged, compared with LF line
/// endings, is not written, so it stays as Git checked it out and a refresh shows only the
/// snapshots that changed.
/// </summary>
public static class SnapshotFile
{
    /// <summary>Writes <paramref name="content"/>, whose line endings are LF, to <paramref name="path"/> unless the file already holds it.</summary>
    public static void Update(string path, string content)
    {
        if (File.Exists(path)
            && string.Equals(File.ReadAllText(path, Encoding.UTF8).ReplaceLineEndings("\n"), content, StringComparison.Ordinal))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }
}
