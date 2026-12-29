using System.Collections.Immutable;
using System.CommandLine;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Aspose.Cli.Architecture.Tests;
using Aspose.Cli.Sdk.Analyzers;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Extensibility;
using Aspose.Cli.Sdk.Extensibility.Commanding;
using Aspose.Cli.Sdk.IO.Extraction;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.Licensing;
using Aspose.Cli.Sdk.Serialization;
using Aspose.Cli.Sdk.Tables;
using Aspose.Cli.Sdk.Tests;
using Aspose.Cli.TestKit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Aspose.Cli.Platform.Tests.Security;

/// <summary>
/// Security regression tests covering license body redaction, SVG CSS comment-splitting,
/// security boundary analyzer rules, integer overflow guards, and table batch path validation.
/// </summary>
public sealed class Wave0SecurityRegressionTests
{
    private const string ProductHeader =
        """
        using Aspose.Cli.Sdk.Extensibility;
        [assembly: ProductModule("demo", typeof(Demo.DemoModule))]
        namespace Demo;
        public sealed class DemoModule : IProductModule
        {
            public ProductDefinition Define() =>
                throw new System.NotSupportedException();
        }
        """;

    [Fact]
    public void LicenseGate_MalformedXmlLicense_DoesNotLeakLicenseBodyIntoError()
    {
        using var temp = new TempDirectory();
        const string canary = "SECRET_CANARY_991";
        string licensePath = temp.File("malformed.lic");
        File.WriteAllText(licensePath, $"<License><Data><{canary}>x</Wrong></Data></License>", Encoding.UTF8);

        LicenseResolution resolution = LicenseResolver.Resolve(
            licensePath,
            "cells",
            static _ => null,
            temp.Path,
            temp.File("config"));
        var gate = new LicenseGate(resolution, static _ => null, static stream => _ = XDocument.Load(stream));

        CliException error = Assert.Throws<CliException>(() => gate.EnsureApplied());

        Assert.Equal(ErrorCodes.LicenseInvalid, error.Code);
        Assert.DoesNotContain(canary, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(canary, error.Explanation ?? string.Empty, StringComparison.Ordinal);
        string envelopeJson = JsonSerializer.Serialize(error.ToEnvelope(), SdkJsonContext.Default.ErrorEnvelope);
        Assert.DoesNotContain(canary, envelopeJson, StringComparison.Ordinal);
    }

    [Fact]
    public void LicenseStatusCli_MalformedXmlLicense_DoesNotLeakLicenseBody()
    {
        using var temp = new TempDirectory();
        const string canary = "SECRET_CANARY_991";
        string licensePath = temp.File("malformed.lic");
        File.WriteAllText(licensePath, $"<License><Data><{canary}>x</Wrong></Data></License>", Encoding.UTF8);

        CliResult result = new CliProcess(CliRunner.ExecutablePath, CliEnvironment.Evaluation(temp.File("config")))
            .Run(temp.Path, args: ["license", "status", "--license", licensePath, "--output-format", "json"]);

        Assert.DoesNotContain(canary, result.StdOut, StringComparison.Ordinal);
        Assert.DoesNotContain(canary, result.StdErr, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        """<svg xmlns="http://www.w3.org/2000/svg"><style>rect { fill: url<!-- -->(file:///C:/Windows/win.ini); }</style></svg>""",
        "url(")]
    [InlineData(
        """<svg xmlns="http://www.w3.org/2000/svg"><style>@imp<!-- -->ort "file:///C:/Windows/win.ini";</style></svg>""",
        "@import")]
    public void SvgReferences_KeepInternal_StripsXmlCommentSplitCssExternalReferences(string svg, string forbiddenConstruct)
    {
        SvgReferences.Cleaned? cleaned = SvgReferences.KeepInternal(Encoding.UTF8.GetBytes(svg));

        Assert.NotNull(cleaned);
        Assert.NotEmpty(cleaned.Removed);
        string kept = Encoding.UTF8.GetString(cleaned.Content);
        Assert.DoesNotContain("win.ini", kept, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(forbiddenConstruct, kept, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Apcli016_ReportsDirectoryCreateTempSubdirectoryOutsideUserStorage()
    {
        ImmutableArray<Diagnostic> diagnostics = await Analyze(
            "namespace Demo; public static class Scratch { public static System.IO.DirectoryInfo Root() => System.IO.Directory.CreateTempSubdirectory(\"x\"); }");

        Assert.Contains(diagnostics, static item => item.Id == "APCLI016");
    }

    [Fact]
    public async Task Apcli015_ReportsSystemNetDnsInAProduct()
    {
        ImmutableArray<Diagnostic> diagnostics = await Analyze(
            ProductHeader + "\npublic static class Lookup { public static object Resolve() => System.Net.Dns.GetHostEntry(\"example.com\"); }");

        Assert.Contains(diagnostics, static item => item.Id == "APCLI015");
    }

    [Fact]
    public void ExtractionBudgetLedger_ReserveFile_RefusesLongMaxValueWithoutOverflowBypass()
    {
        var ledger = new ExtractionBudgetLedger(maxItems: 10, maxBytes: 1_000);
        ledger.ReserveFile(100);

        CliException error = Assert.Throws<CliException>(() => ledger.ReserveFile(long.MaxValue));

        Assert.Equal(ErrorCodes.ExtractBudgetExceeded, error.Code);
    }

    [Theory]
    [InlineData(long.MaxValue, 2L)]
    [InlineData(4_000_000_000L, 4_000_000_000L)]
    public void CliErrors_RenderTooLarge_NeverEmitsNegativeActualOnOverflow(long width, long height)
    {
        const long maxPixels = 100_000_000L;
        CliException error = CliErrors.RenderTooLarge(width, height, dpi: 144, maxPixels);

        Assert.Equal(ErrorCodes.RenderTooLarge, error.Code);
        var actualNode = error.Details?["actual"];
        Assert.NotNull(actualNode);
        using JsonDocument document = JsonDocument.Parse(actualNode.ToJsonString());
        Assert.Equal(JsonValueKind.Number, document.RootElement.ValueKind);
        double actual = document.RootElement.GetDouble();
        Assert.True(actual >= maxPixels, $"Expected details['actual'] >= {maxPixels} (non-negative, non-wrapped), got {actualNode.ToJsonString()}.");
    }

    [Theory]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData("\t")]
    public void TableEdit_FileArgument_RefusesDeviceAndControlCharPaths(string badPath)
    {
        using var temp = new TempDirectory();
        File.WriteAllText(temp.File("doc.test"), "sample");
        var runner = new TestCommandRunner(
            temp.Path,
            context => TestBindings.Create(TestProducts.Manifest.Id, static () => new object(), context: context),
            static _ => null);

        Command edit = TestProducts.Command<object>(
                runner,
                product => product.Command(
                    () => TableCommands.Edit<TableEditResult>(
                        CreateFileTable,
                        "Edits.",
                        new CommandTraits { Input = new InputDocument("Document.", "the document") }),
                    static (_, _) => throw new InvalidOperationException("Handler must not run when batch path validation fails.")))
            .Subcommands.Single();

        string ops = JsonSerializer.Serialize(new
        {
            ops = new object[]
            {
                new
                {
                    @do = "open",
                    args = new { file = badPath },
                },
            },
        });

        ParseResult parse = edit.Parse(["doc.test", "--ops", ops]);
        Assert.Empty(parse.Errors);
        parse.Invoke();

        CliException error = Assert.IsType<CliException>(runner.Error);
        Assert.True(
            error.Code == ErrorCodes.OptionInvalid || error.Code == ErrorCodes.OpsInvalid,
            $"Expected OPTION_INVALID or OPS_INVALID for '{badPath}', got {error.Code.Name}: {error.Message}");
    }

    private static DocumentTable CreateFileTable()
    {
        var root = new ObjectKind<DummyDocument>("doc", "The document.");
        var table = new DocumentTable<DummyDocument>(root);
        table.Action(new TableAction<DummyDocument>
        {
            Name = "open",
            Description = "Reads a file.",
            Arguments = [Aspose.Cli.Sdk.Tables.Argument.Of("file", ValueKinds.File, "The file path.")],
            Run = static (_, _, _) => new ActionResult(null),
        });
        return table;
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source)
    {
        ImmutableArray<DiagnosticAnalyzer> analyzers = [.. typeof(ProductContractAnalyzer).Assembly.GetTypes()
            .Where(static type => !type.IsAbstract && typeof(DiagnosticAnalyzer).IsAssignableFrom(type))
            .Select(static type => (DiagnosticAnalyzer)Activator.CreateInstance(type)!)];
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Demo.Assembly",
            [CSharpSyntaxTree.ParseText(source)],
            RoslynTestSupport.PlatformReferences()
                .Append(MetadataReference.CreateFromFile(typeof(IProductModule).Assembly.Location)),
            new CSharpCompilationOptions(
                Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable,
                specificDiagnosticOptions: new Dictionary<string, ReportDiagnostic>
                {
                    ["APCLI015"] = ReportDiagnostic.Error,
                    ["APCLI016"] = ReportDiagnostic.Error,
                }));
        ImmutableArray<Diagnostic> compilerErrors = [.. compilation.GetDiagnostics()
            .Where(static item => item.Severity == DiagnosticSeverity.Error)];
        Assert.True(compilerErrors.IsEmpty, string.Join(Environment.NewLine, compilerErrors));

        return await compilation.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
    }

    private sealed class DummyDocument;
}
