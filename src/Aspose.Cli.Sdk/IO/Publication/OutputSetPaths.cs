using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Paths;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>Computes a common local directory without changing the filesystem.</summary>
internal static class OutputSetPaths
{
    internal static string CommonDirectory(IEnumerable<string> directories, bool validateDirectories = true)
    {
        ArgumentNullException.ThrowIfNull(directories);
        string[] paths = directories.Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))).ToArray();
        if (paths.Length == 0) { throw new ArgumentException("At least one output directory is required.", nameof(directories)); }
        string root = paths[0];
        foreach (string path in paths)
        {
            if (validateDirectories) { OutputPathValidator.EnsureSafeDirectory(path); }
            if (!FilePaths.Same(Path.GetPathRoot(root), Path.GetPathRoot(path)))
            { throw CliErrors.OutputUnwritable(path, "all outputs in one transaction must share a filesystem root", phase: "output-set-admission"); }
            while (!FilePaths.IsWithin(root, path, allowEqual: true))
            { root = Path.GetDirectoryName(root)!; }
        }
        return root;
    }
}
