using System.Text.Json.Nodes;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Invariants.Tests;

/// <summary>
/// Each part of an object table's schema, as <c>aspose-cli schema &lt;id&gt;/&lt;part&gt;</c>
/// prints it, stands on its own: every <c>$ref</c> in it names a definition in its own
/// <c>$defs</c>. The parts are the directory and each kind, add and action it lists.
/// </summary>
public sealed class OpsViewTests
{
    private const string Definitions = "#/$defs/";

    [Fact]
    public void EveryReference_InEveryPart_NamesADefinitionOfThatPart()
    {
        string[] ids = [.. PublishedSchemas.Ids.Where(PublishedSchema.IsObjectTable)];
        using var workspace = new TempWorkspace();
        var failures = new List<string>();
        foreach (string id in ids)
        {
            JsonObject directory = Part(workspace, id, "directory");
            string[] names =
            [
                "directory",
                .. Keys(directory["kinds"]),
                .. Keys(directory["adds"]).Select(static name => "add." + name),
                .. Keys(directory["actions"]).Select(static name => "do." + name),
            ];
            Assert.True(names.Length > 1, $"{id}/directory lists no kind, add or action.");
            foreach (string name in names)
            {
                JsonObject part = Part(workspace, id, name);
                JsonObject? defined = part["$defs"] as JsonObject;
                failures.AddRange(References(part)
                    .Where(reference => !reference.StartsWith(Definitions, StringComparison.Ordinal)
                        || defined?.ContainsKey(Unescape(reference[Definitions.Length..])) != true)
                    .Select(reference => $"{id}/{name}: {reference}"));
            }
        }

        Assert.NotEmpty(ids);
        Assert.True(failures.Count == 0, "References a part does not define:" + Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    private static JsonObject Part(TempWorkspace workspace, string id, string name)
    {
        CliResult result = workspace.Run("schema", $"{id}/{name}");
        Assert.True(result.ExitCode == 0, $"schema {id}/{name} exited {result.ExitCode}: {result.StdErr}");
        return JsonNode.Parse(result.StdOut)!.AsObject();
    }

    private static IEnumerable<string> Keys(JsonNode? listing) =>
        listing is JsonObject names ? names.Select(static pair => pair.Key) : [];

    /// <summary>Every <c>$ref</c> value anywhere in <paramref name="node"/>.</summary>
    private static IEnumerable<string> References(JsonNode? node) => node switch
    {
        JsonObject members => members.SelectMany(static pair => pair.Key == "$ref" && pair.Value is JsonValue value
            ? [value.GetValue<string>()]
            : References(pair.Value)),
        JsonArray items => items.SelectMany(References),
        _ => [],
    };

    /// <summary>A JSON Pointer reference token as the name it escapes.</summary>
    private static string Unescape(string token) => token.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
}
