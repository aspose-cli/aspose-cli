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
    /// An address of an ordinary length, such as a 370-character URL, is written whole, and so is
    /// one of the longest length written whole. A longer one is written as its first and its last
    /// half of that length with "..." between them, so its file name stays; two that share their
    /// first so many characters are two.
    /// </summary>
    [Fact]
    public void OmittedResources_WritesAnAddressWholeUpToItsLimit_AndALongerOneAsItsStartAndItsEnd()
    {
        const int Half = OmittedResources.Length / 2;
        string url = "http://127.0.0.1:9/" + new string('a', 300) + ".png?sig=" + new string('b', 50);
        string longest = "w" + new string('x', OmittedResources.Length - 1);
        string folder = @"D:\reports\" + new string('d', OmittedResources.Length);
        string region = folder + @"\revenue-by-region.png";
        string product = folder + @"\revenue-by-product.png";

        (IReadOnlyList<string> listed, int count) = OmittedResources.List([url, longest, region, product]);

        Assert.Equal(
            [
                product[..Half] + "..." + product[^Half..],
                region[..Half] + "..." + region[^Half..],
                url,
                longest,
            ],
            listed);
        Assert.EndsWith(@"\revenue-by-region.png", listed[1], StringComparison.Ordinal);
        Assert.Equal(4, count);
    }

    /// <summary>
    /// A cut that would fall inside a surrogate pair, such as an emoji's, leaves the pair out
    /// whole, so no half of a character is written: that side keeps one character fewer.
    /// </summary>
    [Fact]
    public void OmittedResources_LeavesOutASurrogatePairACutWouldSplit()
    {
        const string Emoji = "\U0001F600";
        const int Half = OmittedResources.Length / 2;
        string atHead = new string('h', Half - 1) + Emoji + new string('t', Half + 29);
        string atTail = new string('h', Half + 29) + Emoji + new string('t', Half - 1);

        Assert.Equal(
            [new string('h', Half) + "..." + new string('t', Half - 1), new string('h', Half - 1) + "..." + new string('t', Half)],
            OmittedResources.List([atHead, atTail]).Listed);
    }

    private static JsonObject Serialize(Warning warning) =>
        JsonNode.Parse(JsonSerializer.Serialize(
            warning,
            SdkJsonContext.Default.Warning))!.AsObject();
}
