using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Aspose.Cli.Architecture.Tests;

/// <summary>
/// C-R28: every error and warning code the CLI emits belongs to the SDK (<c>CommonDiagnostics.All</c>).
/// Products and the Host declare no <see cref="Sdk.Errors.ErrorCode"/> or
/// <see cref="Sdk.Contracts.WarningCode"/> of their own.
/// </summary>
public sealed class ProductDiagnosticDeclarationTests
{
    [Fact]
    public void C_R28_ErrorAndWarningCodes_AreDeclaredOnlyInTheSdk()
    {
        string[] loose =
        [
            .. OwnershipSourceFiles.All
                .Where(static file => !file.IsUnder(OwnershipSourceFiles.SdkRoot))
                .SelectMany(file => file.Root.DescendantNodes()
                    .Where(IsDiagnosticCodeCreation)
                    .Select(node => file.At(node, node.ToString()))),
        ];
        OwnershipSourceFiles.AssertNone(loose,
            "All error and warning codes belong to Aspose.Cli.Sdk (CommonDiagnostics.All); products and the Host must not construct their own:");
    }

    [Fact]
    public void C_R28_Rule_FindsErrorAndWarningCodeCreations()
    {
        const string Source = """
            internal sealed class Emitter
            {
                private static readonly ErrorCode Explicit = new ErrorCode("LOOSE", ExitCode.ValidationError);
                private static readonly ErrorCode Implicit = new("IMPLICIT", ExitCode.ValidationError);
                private static readonly WarningCode Warn = new("WARN");
                internal static ErrorCode Missing() => ErrorCode.NotFound("LOOSE_NOT_FOUND");
            }
            """;
        SyntaxNode root = CSharpSyntaxTree.ParseText(Source).GetRoot();

        Assert.Equal(
            [
                "new ErrorCode(\"LOOSE\", ExitCode.ValidationError)",
                "new(\"IMPLICIT\", ExitCode.ValidationError)",
                "new(\"WARN\")",
                "ErrorCode.NotFound(\"LOOSE_NOT_FOUND\")",
            ],
            root.DescendantNodes().Where(IsDiagnosticCodeCreation).Select(static node => node.ToString()));
    }

    private static bool IsDiagnosticCodeCreation(SyntaxNode node) => node switch
    {
        ObjectCreationExpressionSyntax creation => creation.Type.ToString() is
            "ErrorCode" or "Aspose.Cli.Sdk.Errors.ErrorCode"
            or "WarningCode" or "Aspose.Cli.Sdk.Contracts.WarningCode",
        ImplicitObjectCreationExpressionSyntax implicitCreation => implicitCreation.Parent is EqualsValueClauseSyntax
        {
            Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Type: var type } },
        } && type.ToString() is
            "ErrorCode" or "Aspose.Cli.Sdk.Errors.ErrorCode"
            or "WarningCode" or "Aspose.Cli.Sdk.Contracts.WarningCode",
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } =>
            (access.Expression.ToString(), access.Name.Identifier.ValueText) is
                ("ErrorCode" or "Aspose.Cli.Sdk.Errors.ErrorCode", "NotFound"),
        _ => false,
    };
}
