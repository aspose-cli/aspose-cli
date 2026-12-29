using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Tables;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Product.Pdf.Tests;

/// <summary>Applies the shared product autonomy contract to PDF.</summary>
public sealed class PdfModuleTests
    : ProductContractTests<PdfModule>
{
    [Fact]
    public void ListedWhenNamed_MatchesPdfTableDefinition()
    {
        JsonObject kinds = JsonNode.Parse(TableSchema.Of(PdfModule.Manifest.Id, PdfTable.Definition).Views[TableSchema.DirectoryView])!["kinds"]!.AsObject();
        string[] actual =
        [
            .. kinds
                .Where(static entry => entry.Value?["listedWhenNamed"]?.GetValue<bool>() == true)
                .Select(static entry => entry.Key)
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(actual, PdfKinds.ListedWhenNamed.Order(StringComparer.Ordinal));
    }
}
