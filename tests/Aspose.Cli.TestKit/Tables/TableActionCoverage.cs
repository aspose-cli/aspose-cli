using System.Text.RegularExpressions;
using Aspose.Cli.Sdk.Tables;
using Xunit;

namespace Aspose.Cli.TestKit.Tables;

/// <summary>
/// Whether a product's tests run every action of its table. A row gets a generated round trip
/// (<see cref="TableRoundTrip"/>); an action takes arguments only a test can choose, so each one
/// is run by a test written for it, and an action no test names in an operation,
/// <c>{"do":"name"}</c>, is reported by name.
/// </summary>
public static class TableActionCoverage
{
    /// <summary>
    /// Fails naming every action of <paramref name="table"/>, in declared order, that no C# source
    /// of the test project <paramref name="testProject"/> names in an operation.
    /// </summary>
    public static void AssertEveryActionIsRun(DocumentTable table, string testProject)
    {
        ArgumentNullException.ThrowIfNull(table);
        string sources = string.Join('\n', Directory
            .EnumerateFiles(Path.Combine(RepositoryPaths.Root, "tests", testProject), "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText));
        string[] notRun = [.. table.Actions
            .Select(static action => action.Name)
            .Where(name => !Regex.IsMatch(sources, $$"""\\?"do\\?"\s*:\s*\\?"{{Regex.Escape(name)}}(?![a-z0-9_])"""))];
        Assert.True(notRun.Length == 0,
            $"{notRun.Length} action(s) of the table are run by no test of {testProject}: {string.Join(", ", notRun)}.");
    }
}
