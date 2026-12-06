using System.Text.Json;
using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Serialization;
using Xunit;

namespace Aspose.Cli.Sdk.Tests;

public sealed class WarningContractTests
{
    [Fact]
    public void OptionalVisualFields_AreOmittedByDefault()
    {
        var warning = new Warning(new WarningCode("TEST_WARNING"), "A bounded warning.");

        JsonObject json = Serialize(warning);

        Assert.Equal(["code", "message"], json.Select(static item => item.Key));
        Assert.DoesNotContain("location", json);
        Assert.DoesNotContain("affectsCompleteness", json);
    }

    [Fact]
    public void VisualFields_SerializeAfterTheExistingContract()
    {
        var warning = new Warning(new WarningCode("TEST_WARNING"), "A bounded warning.")
        {
            Location = "page:2",
            AffectsCompleteness = true,
        };

        JsonObject json = Serialize(warning);

        Assert.Equal(
            ["code", "message", "location", "affectsCompleteness"],
            json.Select(static item => item.Key));
        Assert.Equal("page:2", json["location"]!.GetValue<string>());
        Assert.True(json["affectsCompleteness"]!.GetValue<bool>());
    }

    [Fact]
    public void ExplicitFalse_RoundTripsAsTheOmittedDefault()
    {
        Warning warning = JsonSerializer.Deserialize(
            """{"code":"TEST_WARNING","message":"A bounded warning.","affectsCompleteness":false}""",
            SdkJsonContext.Default.Warning)!;

        Assert.False(warning.AffectsCompleteness);
        Assert.DoesNotContain("affectsCompleteness", Serialize(warning));
    }

    /// <summary>
    /// The warning for omitted resources lists the first 20 distinct addresses in ordinal order,
    /// as given, after the fields every warning has, and counts every distinct one; its message
    /// lists none. With none there is no warning.
    /// </summary>
    [Fact]
    public void OmittedResources_ListsTheFirst20DistinctAddressesAndCountsThemAll()
    {
        string[] addresses = [.. Enumerable.Range(0, 25).Reverse().Select(static index => $"https://example.invalid/{index:D2}.png?token=t{index}")];

        Warning warning = Assert.IsType<Warning>(OmittedResources.Report([.. addresses, .. addresses]));

        JsonObject json = Serialize(warning);
        Assert.Equal(["code", "message", "affectsCompleteness", "resources", "count"], json.Select(static item => item.Key));
        Assert.Equal("REMOTE_RESOURCES_BLOCKED", json["code"]!.GetValue<string>());
        Assert.True(json["affectsCompleteness"]!.GetValue<bool>());
        Assert.Equal(addresses.Order(StringComparer.Ordinal).Take(20), json["resources"]!.AsArray().Select(static item => item!.GetValue<string>()));
        Assert.Equal(25, json["count"]!.GetValue<int>());
        Assert.DoesNotContain("example.invalid", warning.Message, StringComparison.Ordinal);
        Assert.Null(OmittedResources.Report([]));
    }

    /// <summary>
    /// An address longer than 120 characters is written as its first 60 and its last 60 with
    /// "..." between them, so its file name stays; one of 120 is written whole. Two that share
    /// their first 120 characters are two.
    /// </summary>
    [Fact]
    public void OmittedResources_WritesALongAddressAsItsStartAndItsEnd()
    {
        string region = $@"D:\reports\{new string('d', 100)}\quarterly-2026\figures\revenue-by-region.png";
        string product = $@"D:\reports\{new string('d', 100)}\quarterly-2026\figures\revenue-by-product.png";
        string whole = new('w', 120);

        (IReadOnlyList<string> listed, int count) = OmittedResources.List([whole, region, product]);

        Assert.Equal(
            [
                $@"D:\reports\{new string('d', 49)}...{new string('d', 14)}\quarterly-2026\figures\revenue-by-product.png",
                $@"D:\reports\{new string('d', 49)}...{new string('d', 15)}\quarterly-2026\figures\revenue-by-region.png",
                whole,
            ],
            listed);
        Assert.Equal(3, count);
    }

    /// <summary>
    /// A cut that would fall inside a surrogate pair, such as an emoji's, leaves the pair out
    /// whole, so no half of a character is written: that side keeps one character fewer.
    /// </summary>
    [Fact]
    public void OmittedResources_LeavesOutASurrogatePairACutWouldSplit()
    {
        const string Emoji = "\U0001F600";
        string atHead = new string('h', 59) + Emoji + new string('t', 89);
        string atTail = new string('h', 89) + Emoji + new string('t', 59);

        Assert.Equal(
            [new string('h', 60) + "..." + new string('t', 59), new string('h', 59) + "..." + new string('t', 60)],
            OmittedResources.List([atHead, atTail]).Listed);
    }

    private static JsonObject Serialize(Warning warning) =>
        JsonNode.Parse(JsonSerializer.Serialize(
            warning,
            SdkJsonContext.Default.Warning))!.AsObject();
}
