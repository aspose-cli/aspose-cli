using System.Text.Json.Nodes;
using Xunit;

namespace Aspose.Cli.TestKit;

/// <summary>
/// A document's references of each kind the CLI does not let an engine read, beside one it does,
/// and the check that a run left out and named each of the first in its REMOTE_RESOURCES_BLOCKED
/// warnings (SECURITY.md, Network), whatever words the warnings name them in.
/// </summary>
public static class UnreadReferences
{
    /// <summary>The file beside the document, which is read and named in no warning.</summary>
    public const string Beside = "beside.png";

    /// <summary>
    /// What the references left out end in: a missing file, a file outside the document's folder,
    /// a network address and a missing file the document names twice.
    /// </summary>
    public static IReadOnlyList<string> Omitted { get; } = ["missing.png", "outside.png", "remote.png", "twice.png"];

    /// <summary>
    /// The document's references, in order: the file beside it, a missing file, a file outside
    /// its folder, a network address on <paramref name="server"/>, and a missing file twice.
    /// </summary>
    public static IReadOnlyList<string> References(string server) =>
        [Beside, "missing.png", "../outside.png", server + "/remote.png", "twice.png", "twice.png"];

    /// <summary>Writes the file beside the document into <paramref name="folder"/> and the one outside it into its parent.</summary>
    public static void WriteFiles(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, Beside), ResourceHttpServer.Image);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(folder))!, "outside.png"), ResourceHttpServer.Image);
    }

    /// <summary>
    /// Asserts that <paramref name="result"/> succeeded with <paramref name="warnings"/>
    /// REMOTE_RESOURCES_BLOCKED warnings, each affecting completeness, that some warning names each
    /// reference left out and no warning names the file beside the document, and that no warning
    /// names the missing file the document names twice more than once.
    /// </summary>
    public static void AssertLeftOutAndNamed(CliResult result, int warnings)
    {
        ArgumentNullException.ThrowIfNull(result);
        Assert.True(result.ExitCode == 0, result.StdErr);
        JsonNode[] omissions = [.. (JsonNode.Parse(result.StdOut)!["warnings"] as JsonArray ?? [])
            .Where(static warning => warning!["code"]!.GetValue<string>() == "REMOTE_RESOURCES_BLOCKED")
            .Select(static warning => warning!)];
        string[] texts = [.. omissions.Select(static warning => warning.ToJsonString())];
        string shown = string.Join(Environment.NewLine, texts);
        Assert.True(omissions.Length == warnings, $"Expected {warnings} REMOTE_RESOURCES_BLOCKED warnings:{Environment.NewLine}{shown}");
        Assert.All(omissions, static warning => Assert.True(warning["affectsCompleteness"]?.GetValue<bool>() == true));
        foreach (string name in Omitted)
        {
            Assert.True(texts.Any(text => text.Contains(name, StringComparison.Ordinal)), $"No warning names {name}:{Environment.NewLine}{shown}");
        }

        Assert.All(texts, text => Assert.DoesNotContain(Beside, text, StringComparison.Ordinal));
        Assert.All(texts, text => Assert.True(Occurrences(text, "twice.png") <= 1, $"A warning names twice.png more than once: {text}"));
    }

    private static int Occurrences(string text, string value) =>
        (text.Length - text.Replace(value, string.Empty, StringComparison.Ordinal).Length) / value.Length;
}
