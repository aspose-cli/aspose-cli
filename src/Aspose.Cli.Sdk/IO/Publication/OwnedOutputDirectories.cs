using System.Runtime.InteropServices;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Files;
using Aspose.Cli.Sdk.IO.Paths;

namespace Aspose.Cli.Sdk.IO.Publication;

/// <summary>Tracks explicitly declared output directories and only cleans directories this invocation created.</summary>
internal sealed class OwnedOutputDirectories
{
    private readonly HashSet<string> _declared = new(FilePaths.Comparer);
    private readonly Dictionary<string, FilePhysicalIdentity?> _created = new(FilePaths.Comparer);
    internal IEnumerable<string> Declared => _declared;

    internal void Ensure(string directory)
    {
        string path = Path.GetFullPath(directory);
        OutputPathValidator.EnsureSafeDirectory(path);
        var missing = new Stack<string>();
        for (string? current = path; current is not null && !Directory.Exists(current); current = Path.GetDirectoryName(current))
        { missing.Push(current); }
        string[] additions = missing.Where(item => !_declared.Contains(item)).Distinct(FilePaths.Comparer).ToArray();
        if (additions.Length > PublicationLimits.MaximumDirectories - _declared.Count)
        { throw CliErrors.OutputBudgetExceeded(ResourceBudgetKinds.OutputSetDirectories, _declared.Count + additions.Length, PublicationLimits.MaximumDirectories, "items", "output-set-admission"); }
        _declared.UnionWith(additions);
        while (missing.TryPop(out string? current))
        {
            OutputPathValidator.EnsureSafeDirectory(current);
            if (CreateDirectoryExclusively(current))
            { _created.Add(current, FilePublicationOwnedDelete.TryGetDirectoryIdentity(current)); }
        }
    }

    /// <summary>
    /// Creates <paramref name="directory"/>, whose parent exists, and owns it; false, creating
    /// nothing, when a file or a directory is already at its path.
    /// </summary>
    internal bool CreateNew(string directory)
    {
        string path = Path.GetFullPath(directory);
        if (File.Exists(path) || Directory.Exists(path)) { return false; }
        OutputPathValidator.EnsureSafeDirectory(path);
        if (_declared.Count >= PublicationLimits.MaximumDirectories)
        { throw CliErrors.OutputBudgetExceeded(ResourceBudgetKinds.OutputSetDirectories, _declared.Count + 1, PublicationLimits.MaximumDirectories, "items", "output-set-admission"); }
        if (!CreateDirectory(@"\\?\" + path, IntPtr.Zero))
        {
            int error = Marshal.GetLastPInvokeError();
            if (error == 183) { return false; }
            throw Refused(path, error);
        }
        _declared.Add(path);
        _created.Add(path, FilePublicationOwnedDelete.TryGetDirectoryIdentity(path));
        return true;
    }

    internal void CleanUp()
    {
        foreach ((string path, FilePhysicalIdentity? identity) in _created.OrderByDescending(item => item.Key.Length))
        {
            try
            {
                if (Directory.Exists(path)) { _ = FilePublicationOwnedDelete.TryDeleteDirectory(path, identity); }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { System.Diagnostics.Trace.TraceWarning("An output directory was preserved ({0}).", error.GetType().Name); }
        }
    }

    private static bool CreateDirectoryExclusively(string path)
    {
        // Ensure accepts only normalized local paths. Use extended syntax at the native boundary
        // so directory ownership does not depend on the executable's long-path manifest.
        if (CreateDirectory(@"\\?\" + path, IntPtr.Zero)) { return true; }
        int error = Marshal.GetLastPInvokeError();
        if (error == 183 && Directory.Exists(path)) { return false; }
        throw Refused(path, error);
    }

    // The system's refusal of CreateDirectoryW, with its error in the HResult as .NET states one.
    private static IOException Refused(string path, int error) =>
        new($"The output directory could not be created: '{path}'.", unchecked((int)0x80070000) | error);

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectory(string path, IntPtr securityAttributes);
}
