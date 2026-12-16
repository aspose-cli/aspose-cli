using Aspose.Cli.Sdk.Extensibility.Commanding;
using Aspose.Cli.Sdk.IO.Publication;
using Aspose.Cli.Sdk.Results;
using Aspose.Cli.Sdk.Tables;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Xunit;

namespace Aspose.Cli.Architecture.Tests;

public sealed class EditPublicationOwnershipTests
{
    [Fact]
    public void EachRegisteredEdit_LeavesPublicationToTableEdit()
    {
        foreach (string product in OwnershipSourceFiles.ProductIds)
        {
            var models = SourceSemantics.Models.Value.Where(m => m.Compilation.AssemblyName == $"Aspose.Cli.Product.{product}");
            IMethodSymbol edit = Assert.Single(models.SelectMany(EditHandlers));
            SyntaxReference declaration = Assert.Single(edit.DeclaringSyntaxReferences);
            SemanticModel model = models.Single(m => m.SyntaxTree == declaration.SyntaxTree);
            Assert.True(DelegatesPublication(model, declaration.GetSyntax()),
                $"{edit} must publish through TableEdit.Run and leave staging and commit to the SDK.");
        }
    }

    // Follow the registered handler, so a call in another method cannot satisfy the rule.
    private static IEnumerable<IMethodSymbol> EditHandlers(SemanticModel model)
    {
        foreach (InvocationExpressionSyntax call in model.SyntaxTree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (OwnershipSourceFiles.InvokedName(call) == nameof(ProductMenu.Command)
                && model.GetOperation(call) is IInvocationOperation registration
                && registration.TargetMethod.ContainingType.ToDisplayString() == typeof(ProductMenu).FullName
                && registration.TargetMethod.TypeArguments[1].ToDisplayString() == typeof(TableEditRequest).FullName)
            {
                var run = registration.Arguments.Single(static arg => arg.Parameter?.Name == "run");
                yield return Assert.IsAssignableFrom<IMethodReferenceOperation>(
                    Assert.IsAssignableFrom<IDelegateCreationOperation>(run.Value).Target).Method;
            }
        }
    }

    private static bool DelegatesPublication(SemanticModel model, SyntaxNode handler)
    {
        int edits = 0;
        foreach (InvocationExpressionSyntax call in handler.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (model.GetSymbolInfo(call).Symbol is not IMethodSymbol method)
            {
                return false;
            }

            string owner = method.ContainingType.ToDisplayString();
            if (owner == typeof(TableEdit).FullName && method.Name == nameof(TableEdit.Run)
                && method.ContainingAssembly.Name == typeof(TableEdit).Assembly.GetName().Name)
            {
                edits++;
            }
            else if (owner == typeof(OutputPipeline).FullName || owner == typeof(OutputSet).FullName
                || owner == typeof(DirectorySet).FullName || owner == typeof(AtomicOutputSetWriter).FullName)
            {
                return false;
            }
        }

        return edits == 1;
    }

    [Theory]
    [InlineData("return Edit.Run(outputs, docs, request);", true)]
    [InlineData("return TableEdit.Run(outputs, docs, request);", false)]
    [InlineData("outputs.BeginSet([]).Commit(); return Edit.Run(outputs, docs, request);", false)]
    public void PublicationRule_BindsTheSdkCallRegardlessOfFileOrAlias(string body, bool allowed)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText($$"""
            using Aspose.Cli.Sdk.Contracts;
            using Aspose.Cli.Sdk.Results;
            using Aspose.Cli.Sdk.Tables;
            using Edit = Aspose.Cli.Sdk.Tables.TableEdit;

            static class TableEdit
            {
                static TableEditOutcome Run(OutputPipeline outputs, ITableDocuments<object> docs, TableEditRequest request)
                {
                    {{body}}
                }
            }
            """, SourceSemantics.ParseOptions, "Renamed.cs");
        var compilation = SourceSemantics.Compile("Fixture", [tree], [MetadataReference.CreateFromFile(typeof(TableEdit).Assembly.Location)]);
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        var handler = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        Assert.Equal(allowed, DelegatesPublication(compilation.GetSemanticModel(tree), handler));
    }
}
