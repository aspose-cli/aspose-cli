using System.Collections.Immutable;
using Aspose.Cli.Sdk.Analyzers;
using Aspose.Cli.Sdk.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Aspose.Cli.Architecture.Tests;

public sealed class ProductJsonMetadataAnalyzerTests
{
    [Fact]
    public async Task ProductJsonRoot_WithContextMetadata_ReportsNoDiagnostic()
    {
        ImmutableArray<Diagnostic> diagnostics = await Analyze(
            """
            using System.Text.Json.Serialization;
            using Aspose.Cli.Sdk.Serialization;
            namespace Sample.Product;
            [ProductJsonRoot]
            public sealed class Batch;
            [JsonSerializable(typeof(Batch))]
            public partial class ProductJsonContext : JsonSerializerContext;
            """);

        Assert.DoesNotContain(
            diagnostics,
            static diagnostic => diagnostic.Id == "APCLI003");
    }

    [Fact]
    public async Task ProductJsonRoot_WithoutContextMetadata_IsACompileTimeError()
    {
        ImmutableArray<Diagnostic> diagnostics = await Analyze(
            """
            using Aspose.Cli.Sdk.Serialization;
            namespace Sample.Product;
            [ProductJsonRoot]
            public sealed class Batch;
            """);

        Diagnostic diagnostic = Assert.Single(
            diagnostics,
            static item => item.Id == "APCLI003");
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains(
            "Sample.Product.Batch",
            diagnostic.GetMessage(),
            StringComparison.Ordinal);
    }

    private static Task<ImmutableArray<Diagnostic>> Analyze(string source)
    {
        IEnumerable<MetadataReference> references =
            RoslynTestSupport.PlatformReferences()
            .Append(MetadataReference.CreateFromFile(
                typeof(ProductJsonRootAttribute).Assembly.Location));
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Sample.Product",
            [CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return compilation
            .WithAnalyzers([new ProductContractAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();
    }
}
