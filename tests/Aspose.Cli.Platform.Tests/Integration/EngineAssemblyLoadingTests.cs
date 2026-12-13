using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aspose.Cli.Architecture.Tests;
using Aspose.Cli.TestKit;
using Aspose.Cli.TestKit.Scenarios;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Xunit;

namespace Aspose.Cli.Platform.Tests.Integration;

/// <summary>
/// Building the catalog and the command tree, printing help and describing capabilities are
/// pure: they never load a document engine, so a definition cannot touch an engine type and
/// help stays fast. Each CLI process runs with a startup hook that records every assembly the
/// process holds before its entry point and every one it loads afterwards; the controls show
/// that the hook sees each engine a real command loads.
/// </summary>
[Category(TestCategory.Slow)]
public sealed class EngineAssemblyLoadingTests : IDisposable
{
    private const string LogVariable = "ENGINE_LOAD_PROBE_LOG";

    /// <summary>
    /// An assembly of a product's document engine: the family its <c>engine</c> in
    /// <c>eng/products.json</c> belongs to, such as <c>Aspose.PDF</c> for <c>Aspose.PDF.Drawing</c>,
    /// or one below it, so a new product's engine is watched without changing this test.
    /// </summary>
    private static readonly Regex EngineAssembly = new(
        $@"^({string.Join('|', EngineFamilies().Select(Regex.Escape))})(\..+)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static IEnumerable<string> EngineFamilies() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "eng", "products.json")))!["products"]!
            .AsArray()
            .Select(static product => string.Join('.', product!["engine"]!.GetValue<string>().Split('.').Take(2)))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private const string HookSource = """
        using System;
        using System.IO;
        using System.Reflection;

        internal static class StartupHook
        {
            private static readonly object Gate = new();

            public static void Initialize()
            {
                string path = Environment.GetEnvironmentVariable("ENGINE_LOAD_PROBE_LOG");
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }
                AppDomain.CurrentDomain.AssemblyLoad += (_, loaded) => Record(path, loaded.LoadedAssembly);
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Record(path, assembly);
                }
            }

            private static void Record(string path, Assembly assembly)
            {
                lock (Gate)
                {
                    File.AppendAllText(path, assembly.GetName().Name + Environment.NewLine);
                }
            }
        }
        """;

    private readonly TempWorkspace _workspace = new();
    private readonly TempDirectory _probe = new();
    private readonly string _hook;
    private int _runs;

    public EngineAssemblyLoadingTests() => _hook = CompileHook(_probe.File("EngineLoadProbe.dll"));

    public void Dispose()
    {
        _workspace.Dispose();
        _probe.Dispose();
    }

    [Fact]
    public void CatalogCommandTreeHelpAndSchema_LoadNoEngine()
    {
        var offenders = new List<string>();
        (CliResult catalog, _) = Probe(offenders, "schema", "--output-format", "json");
        Assert.True(catalog.ExitCode == 0, catalog.StdErr);
        JsonNode document = JsonNode.Parse(catalog.StdOut)!;

        string[][] paths = [.. CliCatalog.Current.Commands.Select(static command => command.Tokens)];
        Assert.Contains(paths, static path => path.Length == 0);
        Assert.Contains(paths, static path => path.Length >= 2);
        foreach (string[] path in paths)
        {
            (CliResult help, _) = Probe(offenders, [.. path, "--help"]);
            Assert.True(help.ExitCode == 0, $"{string.Join(' ', path)} --help exited {help.ExitCode}: {help.StdErr}");
        }

        string[] products = document["products"]!.AsArray()
            .Select(static product => product!["id"]!.GetValue<string>())
            .ToArray();
        Assert.NotEmpty(products);
        string[] documents =
        [
            .. document["ids"]!.AsArray().Select(static id => id!.GetValue<string>())
                .Where(id => products.Any(product => id.EndsWith($"/{product}/formats", StringComparison.Ordinal))
                    || id.EndsWith("/common/diagnostics", StringComparison.Ordinal) || id.EndsWith("/common/budgets", StringComparison.Ordinal)),
        ];
        Assert.Equal(products.Length + 2, documents.Length);
        foreach (string id in documents)
        {
            (CliResult described, _) = Probe(offenders, "schema", id);
            Assert.True(described.ExitCode == 0, described.StdErr);
        }
        Probe(offenders, "--version", "--output-format", "json");

        Assert.True(
            offenders.Count == 0,
            "These commands loaded a document engine while only building the catalog, the command tree, "
            + "help or schema:"
            + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>A command that opens a document loads its engine and no other product's, and the hook reports it.</summary>
    [Theory]
    [InlineData("Aspose.PDF", new[] { "pdf", "create", "control.pdf" })]
    [InlineData("Aspose.Cells", new[] { "cells", "create", "control.xlsx" })]
    [InlineData("Aspose.Words", new[] { "words", "create", "control.docx" })]
    [InlineData("Aspose.Slides", new[] { "slides", "create", "control.pptx" })]
    public void Control_ACommandThatWritesADocumentLoadsItsEngine(string engine, string[] args)
    {
        File.WriteAllText(_workspace.File("control.txt"), "Control");
        var offenders = new List<string>();

        (CliResult result, string[] loaded) = Probe(offenders, [.. args, "--output-format", "json"]);

        Assert.True(result.ExitCode == 0, $"{string.Join(' ', args)} exited {result.ExitCode}: {result.StdErr}");
        Assert.Contains(engine, loaded, StringComparer.OrdinalIgnoreCase);
        Assert.All(loaded.Where(static name => EngineAssembly.IsMatch(name)), name => Assert.StartsWith(engine, name, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(offenders, offender => offender.Contains(engine, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Runs one command under the hook and records it in <paramref name="offenders"/> when it
    /// loaded an engine; returns its result and every assembly it held.
    /// </summary>
    private (CliResult Result, string[] Loaded) Probe(List<string> offenders, params string[] args)
    {
        string log = _probe.File($"run-{Interlocked.Increment(ref _runs)}.log");
        string? inherited = Environment.GetEnvironmentVariable("DOTNET_STARTUP_HOOKS");
        var variables = new Dictionary<string, string?>
        {
            ["DOTNET_STARTUP_HOOKS"] = string.IsNullOrEmpty(inherited) ? _hook : inherited + Path.PathSeparator + _hook,
            [LogVariable] = log,
        };

        CliResult result = _workspace.RunWithEnv(variables, args);

        Assert.True(File.Exists(log), $"The startup hook recorded nothing for: {string.Join(' ', args)}");
        string[] loaded = File.ReadAllLines(log)
            .Where(static line => line.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.Contains("Aspose.Cli.Host", loaded);
        string[] engines = loaded.Where(static name => EngineAssembly.IsMatch(name)).Order(StringComparer.Ordinal).ToArray();
        if (engines.Length > 0)
        {
            offenders.Add($"{string.Join(' ', args)}: {string.Join(", ", engines)}");
        }
        return (result, loaded);
    }

    private static string CompileHook(string path)
    {
        CSharpCompilation compilation = CSharpCompilation.Create(
            Path.GetFileNameWithoutExtension(path),
            [CSharpSyntaxTree.ParseText(HookSource)],
            RoslynTestSupport.PlatformReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Disable));
        EmitResult result = compilation.Emit(path);
        Assert.True(
            result.Success,
            string.Join(Environment.NewLine, result.Diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
        return path;
    }
}
