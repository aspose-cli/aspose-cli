using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Aspose.Cli.Architecture.Tests;

/// <summary>
/// A semantic model of every file under <c>src</c>: each project compiles on its own against
/// the assemblies this test runs with, so a target-typed creation binds to the type it makes.
/// Types of engines this test does not load stay unbound, which leaves the CLI's own types,
/// such as the warning-code descriptor, bound.
/// </summary>
internal static class SourceSemantics
{
    public static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    public static readonly Lazy<SemanticModel[]> Models = new(Load);

    /// <summary>The usings the SDK's <c>ImplicitUsings</c> adds to every project.</summary>
    private const string ImplicitUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;

    public static CSharpCompilation Compile(string name, IEnumerable<SyntaxTree> trees, IEnumerable<MetadataReference> references) =>
        CSharpCompilation.Create(name,
            [.. trees, CSharpSyntaxTree.ParseText(ImplicitUsings, ParseOptions, path: "ImplicitUsings.cs")],
            [.. PlatformReferences(), .. references],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    public static string At(SemanticModel model, SyntaxNode node, string what) =>
        $"{Path.GetRelativePath(OwnershipSourceFiles.SourceRoot, model.SyntaxTree.FilePath)}:"
        + $"{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: {what}";

    private static SemanticModel[] Load()
    {
        var models = new List<SemanticModel>();
        foreach (IGrouping<string, OwnedSourceFile> project in OwnershipSourceFiles.All.GroupBy(ProjectOf, StringComparer.OrdinalIgnoreCase))
        {
            SyntaxTree[] trees =
            [
                .. project.Select(static file => CSharpSyntaxTree.ParseText(File.ReadAllText(file.Path), ParseOptions, path: file.Path)),
            ];
            CSharpCompilation compilation = Compile(project.Key, trees, ApplicationReferences(except: project.Key));
            models.AddRange(trees.Select(tree => compilation.GetSemanticModel(tree)));
        }
        return [.. models];
    }

    private static string ProjectOf(OwnedSourceFile file) =>
        Path.GetRelativePath(OwnershipSourceFiles.SourceRoot, file.Path).Split(Path.DirectorySeparatorChar)[0];

    private static IEnumerable<MetadataReference> PlatformReferences() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(static path => !path.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase))
            .Select(static path => MetadataReference.CreateFromFile(path));

    /// <summary>The CLI and package assemblies next to this test, other than the project's own.</summary>
    private static IEnumerable<MetadataReference> ApplicationReferences(string except) =>
        Directory.GetFiles(AppContext.BaseDirectory, "*.dll")
            .Where(path => !string.Equals(Path.GetFileNameWithoutExtension(path), except, StringComparison.OrdinalIgnoreCase)
                && IsManaged(path))
            .Select(static path => MetadataReference.CreateFromFile(path));

    private static bool IsManaged(string path)
    {
        try
        {
            AssemblyName.GetAssemblyName(path);
            return true;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }
}
