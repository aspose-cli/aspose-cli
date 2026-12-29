using System.Text.RegularExpressions;
using Aspose.Cli.TestKit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Aspose.Cli.Architecture.Tests;

/// <summary>
/// SECURITY.md stays true: each boundary it states ends with a <c>Checked by:</c> line naming the
/// test classes or <c>Class.Method</c> tests that check it, and each name is an active test in a
/// test project of this repository, so a boundary cannot be stated without a check or outlive the
/// check it names.
/// </summary>
public sealed partial class SecurityClaimsTests
{
    private static readonly string Security = File.ReadAllText(Path.Combine(RepositoryPaths.Root, "SECURITY.md"));

    // Only real test projects (*.Tests), excluding shared helpers such as Aspose.Cli.TestKit.
    private static readonly Lazy<Dictionary<string, HashSet<string>>> TestIndex = new(static () =>
        IndexTests(
            Directory.EnumerateDirectories(Path.Combine(RepositoryPaths.Root, "tests"), "*.Tests")
                .SelectMany(static project => Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories))
                .Where(static file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .Select(File.ReadAllText)));

    [Fact]
    public void EveryBoundaryNamesTheTestsThatCheckIt()
    {
        string[] boundaries = Boundaries(Security);

        Assert.NotEmpty(boundaries);
        Assert.All(boundaries, static boundary =>
        {
            string title = Title(boundary);
            string[] checks = Checks(boundary);
            Assert.True(checks.Length > 0, $"SECURITY.md boundary '{title}' has no 'Checked by:' line naming a test.");
            Assert.All(checks, check => Assert.True(
                Exists(check, TestIndex.Value),
                $"SECURITY.md boundary '{title}' names '{check}', which is no active test class or Class.Method test under tests/*.Tests/."));
        });
    }

    [Fact]
    public void ABoundaryWithoutACheckOrWithAMissingTestIsCaught()
    {
        string[] boundaries = Boundaries(
            """
            ## Boundaries

            - **Linked.** A claim.
              Checked by: `SecurityClaimsTests.EveryBoundaryNamesTheTestsThatCheckIt`, `SecurityClaimsTests`.
            - **Unlinked.** A claim
              that wraps.
            - **Missing.** A claim.
              Checked by: `SecurityClaimsTests.NoSuchTest`, `NoSuchTests`.

            ## Releases
            """);

        Assert.Equal(["Linked.", "Unlinked.", "Missing."], boundaries.Select(Title));
        Assert.All(Checks(boundaries[0]), static check => Assert.True(Exists(check, TestIndex.Value), check));
        Assert.Empty(Checks(boundaries[1]));
        Assert.All(Checks(boundaries[2]), static check => Assert.False(Exists(check, TestIndex.Value), check));
    }

    [Fact]
    public void CommentsHelpersWrongClassSkippedAndTestKitAreNotCountedAsTests()
    {
        Dictionary<string, HashSet<string>> index = IndexTests(
        [
            """
            using Xunit;
            // public class CommentedTests { [Fact] public void Ghost() { } }
            public sealed class RealTests
            {
                [Fact]
                public void ActiveFact() { }

                [Xunit.TheoryAttribute]
                public void ActiveTheory() { }

                [LicensedFact]
                public void ActiveLicensedFact() { }

                [Fact(Skip = "temporarily disabled")]
                public void SkippedFact() { }

                public void HelperMethod() { }
            }

            public sealed class OtherTests
            {
                [Fact]
                public void BelongsToOther() { }
            }

            public sealed class OnlySkippedTests
            {
                [Theory(Skip = "disabled")]
                public void SkippedTheory() { }
            }
            """,
        ]);

        Assert.True(Exists("RealTests", index));
        Assert.True(Exists("RealTests.ActiveFact", index));
        Assert.True(Exists("RealTests.ActiveTheory", index));
        Assert.True(Exists("RealTests.ActiveLicensedFact", index));
        Assert.False(Exists("CommentedTests", index));
        Assert.False(Exists("CommentedTests.Ghost", index));
        Assert.False(Exists("RealTests.SkippedFact", index));
        Assert.False(Exists("RealTests.HelperMethod", index));
        Assert.False(Exists("RealTests.BelongsToOther", index));
        Assert.False(Exists("OnlySkippedTests", index));
        // A TestKit helper class is never indexed as a test project class.
        Assert.False(Exists(nameof(RepositoryPaths), TestIndex.Value));
    }

    private static string[] Boundaries(string markdown)
    {
        Match section = BoundariesSection().Match(markdown);
        Assert.True(section.Success, "SECURITY.md has no '## Boundaries' section.");
        return [.. BoundaryItem().Matches(section.Groups["body"].Value).Select(static match => match.Value)];
    }

    private static string Title(string boundary) => BoundaryTitle().Match(boundary).Groups["title"].Value;

    private static string[] Checks(string boundary) =>
        [.. CheckedBy().Matches(boundary)
            .SelectMany(static line => CheckName().Matches(line.Groups["names"].Value))
            .Select(static name => name.Groups["name"].Value)];

    private static Dictionary<string, HashSet<string>> IndexTests(IEnumerable<string> sources)
    {
        var index = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (string source in sources)
        {
            SyntaxNode root = CSharpSyntaxTree.ParseText(source).GetRoot();
            foreach (ClassDeclarationSyntax type in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                if (type.Modifiers.Any(SyntaxKind.AbstractKeyword))
                {
                    continue;
                }
                string className = type.Identifier.ValueText;
                foreach (MethodDeclarationSyntax method in type.Members.OfType<MethodDeclarationSyntax>())
                {
                    if (!method.AttributeLists.SelectMany(static list => list.Attributes).Any(IsUnskippedTestAttribute))
                    {
                        continue;
                    }
                    if (!index.TryGetValue(className, out HashSet<string>? methods))
                    {
                        index[className] = methods = new HashSet<string>(StringComparer.Ordinal);
                    }
                    methods.Add(method.Identifier.ValueText);
                }
            }
        }
        return index;
    }

    private static bool IsUnskippedTestAttribute(AttributeSyntax attribute)
    {
        string name = attribute.Name switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
            _ => attribute.Name.ToString(),
        };
        if (name is not ("Fact" or "FactAttribute" or "Theory" or "TheoryAttribute" or "LicensedFact" or "LicensedFactAttribute"))
        {
            return false;
        }
        return attribute.ArgumentList?.Arguments.All(static argument =>
            !string.Equals(argument.NameEquals?.Name.Identifier.ValueText, "Skip", StringComparison.Ordinal)
            || argument.Expression.IsKind(SyntaxKind.NullLiteralExpression)) ?? true;
    }

    private static bool Exists(string check, IReadOnlyDictionary<string, HashSet<string>> index)
    {
        string[] parts = check.Split('.');
        return parts.Length switch
        {
            1 => index.TryGetValue(parts[0], out HashSet<string>? methods) && methods.Count > 0,
            2 => index.TryGetValue(parts[0], out HashSet<string>? methods) && methods.Contains(parts[1]),
            _ => false,
        };
    }

    [GeneratedRegex(@"^## Boundaries\r?\n(?<body>.*?)(?=^## |\z)", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex BoundariesSection();

    [GeneratedRegex(@"^- .*?(?=^- |^\s*$|\z)", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex BoundaryItem();

    [GeneratedRegex(@"^- \*\*(?<title>[^*]+)\*\*")]
    private static partial Regex BoundaryTitle();

    [GeneratedRegex(@"Checked by:(?<names>(?:\s*`[^`]+`,?)+)")]
    private static partial Regex CheckedBy();

    [GeneratedRegex(@"`(?<name>[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)?)`")]
    private static partial Regex CheckName();
}
