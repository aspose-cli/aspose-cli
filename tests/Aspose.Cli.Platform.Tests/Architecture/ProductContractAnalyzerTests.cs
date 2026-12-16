using System.Collections.Immutable;
using Aspose.Cli.Sdk.Analyzers;
using Aspose.Cli.Sdk.Extensibility;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;
using Xunit;

namespace Aspose.Cli.Architecture.Tests;

/// <summary>Positive and negative compilation tests for every isolation rule.</summary>
public sealed class ProductContractAnalyzerTests
{
    [Fact]
    public async Task Apcli006_ReportsAsposeTypeInPublicApi()
    {
        MetadataReference fakeSdk = CompileReference(
            "Aspose.Fake",
            "namespace Aspose.Fake; public sealed class Document { }");
        string source = ProductSource(
            """
            public sealed class PublicApi
            {
                public Aspose.Fake.Document Open() => new();
            }
            """);

        ImmutableArray<Diagnostic> diagnostics =
            await Analyze(source, fakeSdk);

        Assert.Single(diagnostics, static item => item.Id == "APCLI006");
    }

    [Fact]
    public async Task Apcli006_ReportsAsposeTypesInTypeAndMethodConstraints()
    {
        MetadataReference fakeSdk = CompileReference(
            "Aspose.Fake",
            "namespace Aspose.Fake; public class Document { }");
        string source = ProductSource(
            """
            public interface IMarker<T> { }

            public sealed class PublicApi<T>
                where T : Aspose.Fake.Document
            {
                public void Open<TValue>()
                    where TValue : IMarker<Aspose.Fake.Document>
                {
                }
            }
            """);

        ImmutableArray<Diagnostic> diagnostics =
            await Analyze(source, fakeSdk);

        Assert.Equal(
            2,
            diagnostics.Count(static item => item.Id == "APCLI006"));
    }

    [Fact]
    public async Task Apcli006_AllowsFrameworkAndSelfReferentialConstraints()
    {
        string source = ProductSource(
            """
            public sealed class PublicApi<T>
                where T : System.IComparable<T>
            {
                public void Open<TValue>()
                    where TValue : System.Collections.Generic.IEnumerable<T>
                {
                }
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.DoesNotContain(
            diagnostics,
            static item => item.Id == "APCLI006");
    }

    [Fact]
    public async Task Apcli007_ReportsFileAccessFromDefine()
    {
        string source = ProductSource(
            """
            public sealed class ExtraModule : IProductModule
            {
                public ProductDefinition Define()
                {
                    _ = System.IO.File.Exists("input.txt");
                    throw new System.NotSupportedException();
                }
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.Single(diagnostics, static item => item.Id == "APCLI007");
    }

    [Fact]
    public async Task Apcli007_ReportsIndirectHelperAndIncludesCallPath()
    {
        string source = ProductSource(
            """
            public sealed class ExtraModule : IProductModule
            {
                public ProductDefinition Define() => Build();

                private static ProductDefinition Build()
                {
                    _ = System.IO.File.Exists("input.txt");
                    throw new System.NotSupportedException();
                }
            }
            """);

        Diagnostic diagnostic = Assert.Single(
            await Analyze(source),
            static item => item.Id == "APCLI007");

        Assert.Contains(
            "ExtraModule.Define() -> Demo.ExtraModule.Build()",
            diagnostic.GetMessage(),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        "private static string Value => System.IO.File.ReadAllText(\"input.txt\");",
        "_ = Value;")]
    [InlineData(
        "private static readonly string Value = System.IO.File.ReadAllText(\"input.txt\");",
        "_ = Value;")]
    [InlineData(
        "static ExtraModule() { _ = System.Environment.CurrentDirectory; }",
        "")]
    [InlineData(
        "public ExtraModule() { _ = System.Environment.CurrentDirectory; }",
        "")]
    public async Task Apcli007_ReportsInitializationAndPropertyBypasses(
        string member,
        string defineStatement)
    {
        string source = ProductSource(
            $$"""
            public sealed class ExtraModule : IProductModule
            {
                {{member}}

                public ProductDefinition Define()
                {
                    {{defineStatement}}
                    throw new System.NotSupportedException();
                }
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.Contains(
            diagnostics,
            static item => item.Id == "APCLI007");
    }

    [Theory]
    [InlineData("_ = System.DateTime.UtcNow;")]
    [InlineData("_ = System.Random.Shared.Next();")]
    [InlineData("_ = System.Diagnostics.Process.GetCurrentProcess();")]
    [InlineData("_ = System.Net.Dns.GetHostName();")]
    [InlineData("_ = new System.Threading.Thread(() => { });")]
    [InlineData("_ = System.Threading.Tasks.Task.Run(() => { });")]
    [InlineData("_ = System.Reflection.Assembly.Load(\"dynamic\");")]
    [InlineData("_ = System.Type.GetType(\"Demo.PublicApi\");")]
    public async Task Apcli007_ReportsEveryRuntimeStateFamily(
        string statement)
    {
        string source = ProductSource(
            $$"""
            public sealed class ExtraModule : IProductModule
            {
                public ProductDefinition Define()
                {
                    {{statement}}
                    throw new System.NotSupportedException();
                }
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.Contains(
            diagnostics,
            static item => item.Id == "APCLI007");
    }

    [Fact]
    public async Task Apcli007_ReportsIndirectAsposeInitialization()
    {
        MetadataReference fakeSdk = CompileReference(
            "Aspose.Fake",
            "namespace Aspose.Fake; public sealed class Document { }");
        string source = ProductSource(
            """
            public sealed class ExtraModule : IProductModule
            {
                public ProductDefinition Define() => Build();

                private static ProductDefinition Build()
                {
                    _ = new Aspose.Fake.Document();
                    throw new System.NotSupportedException();
                }
            }
            """);

        ImmutableArray<Diagnostic> diagnostics =
            await Analyze(source, fakeSdk);

        Assert.Contains(
            diagnostics,
            static item => item.Id == "APCLI007");
    }

    [Fact]
    public async Task Apcli007_AllowsDeterministicFormatProjection()
    {
        string source = ProductSource(
            """
            public sealed class ExtraModule : IProductModule
            {
                public ProductDefinition Define()
                {
                    _ = Aspose.Cli.Sdk.Formats.FormatDescriptorExtensions.IdsFor(
                        System.Array.Empty<Aspose.Cli.Sdk.Formats.FormatDescriptor>(), Aspose.Cli.Sdk.Formats.FormatUse.Input);
                    throw new System.NotSupportedException();
                }
            }
            """);
        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);
        Assert.DoesNotContain(diagnostics, static item => item.Id == "APCLI007");
    }

    [Fact]
    public async Task Apcli007_DoesNotTrustAnUnknownSdkHelper()
    {
        MetadataReference helper = CompileReference(
            "Aspose.Cli.Sdk.Fake",
            """
            namespace Aspose.Cli.Sdk.Extensibility;
            public static class RuntimeHelper
            {
                public static string Read() => "hidden runtime access";
            }
            """);
        string source = ProductSource(
            """
            public sealed class ExtraModule : IProductModule
            {
                public ProductDefinition Define()
                {
                    _ = Aspose.Cli.Sdk.Extensibility.RuntimeHelper.Read();
                    throw new System.NotSupportedException();
                }
            }
            """);

        ImmutableArray<Diagnostic> diagnostics =
            await Analyze(source, helper);

        Assert.Contains(
            diagnostics,
            static item => item.Id == "APCLI007");
    }

    [Fact]
    public async Task Apcli007_AllowsRuntimeLogicInsideDeferredFactory()
    {
        string source = ProductSource(
            """
            public interface ISession { }

            public sealed class DeferredModule : IProductModule
            {
                public ProductDefinition Define() =>
                    Product.Define<ISession>(new ProductManifest
                    {
                        Id = "deferred",
                        DisplayName = "Deferred",
                        Engine = new Aspose.Cli.Sdk.Extensibility.ProductEngine
                        {
                            Sdk = "Aspose.Test",
                            SdkVersion = "1.0.0",
                        },
                    })
                    .Activator(context =>
                    {
                        _ = System.IO.File.Exists("runtime.txt");
                        throw new System.NotSupportedException();
                    })
                    .Build();
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.DoesNotContain(
            diagnostics,
            static item => item.Id == "APCLI007");
    }

    [Fact]
    public async Task Apcli007_AllowsPureDeferredDefinition()
    {
        string source = ProductSource(
            """
            public sealed class PureDefinition
            {
                public static string Name => "demo";
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.DoesNotContain(
            diagnostics,
            static item => item.Id == "APCLI007");
    }

    /// <summary>
    /// A menu lists method groups, which the walker does not follow; the guard and the product help
    /// run only when a command runs or its help is shown, so they may do runtime work.
    /// </summary>
    [Fact]
    public async Task Apcli007_AllowsAMenuOfMethodGroupsWithADeferredGuardAndHelp()
    {
        string source = MenuSource(
            """
            .Describe("Menu.", static () =>
            {
                _ = System.IO.File.Exists("help.txt");
                return new CommandHelp(System.Array.Empty<string>(), System.Array.Empty<CommandHelpLink>());
            })
            .Guard(static (session, run) =>
            {
                _ = System.IO.File.Exists("guard.txt");
                return run();
            })
            .Command(RunCommand.Create, Handlers.Run)
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.DoesNotContain(diagnostics, static item => item.Id == "APCLI007");
    }

    /// <summary>Only the help of <c>Describe</c> is deferred; its description is read in Define().</summary>
    [Fact]
    public async Task Apcli007_ReportsRuntimeWorkInTheProductDescription()
    {
        string source = MenuSource(
            """
            .Describe(System.IO.File.ReadAllText("description.txt"))
            .Command(RunCommand.Create, Handlers.Run)
            """);

        Diagnostic diagnostic = Assert.Single(await Analyze(source), static item => item.Id == "APCLI007");

        Assert.Contains("File.ReadAllText", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Table(", "System.Func<Aspose.Cli.Sdk.Tables.DocumentTable>", "()")]
    [InlineData("Activator(", "ProductActivator<Session>", "(ctx)")]
    [InlineData("Guard(", "ProductGuard<Session>", "(s, run)")]
    [InlineData("Describe(\"Menu.\", ", "System.Func<CommandHelp>", "()")]
    public async Task Apcli007_ChecksHowTheDelegateIsObtainedButDefersItsBody(
        string call, string type, string parameters)
    {
        string Source(string value, string setup = "") => MenuSource(
            $".{call}{value})",
            $$"""
            private static {{type}} Choose()
            {
                _ = System.Environment.ProcessorCount;
                throw new System.NotSupportedException();
            }
            """, setup);

        foreach (string source in new[] { Source("f", "var f = Choose();"), Source("Choose()") })
        {
            Diagnostic error = Assert.Single(await Analyze(source), static d => d.Id == "APCLI007");
            Assert.Contains("MenuModule.Choose()", error.GetMessage(), StringComparison.Ordinal);
        }

        Assert.DoesNotContain(await Analyze(Source($"{parameters} => Choose(){parameters}")), static d => d.Id == "APCLI007");
    }

    [Theory]
    [InlineData("Provider().Create", true)]
    [InlineData("Current.Create", true)]
    [InlineData("System.Environment.ProcessorCount > 1 ? CreateStatic : CreateStatic", true)]
    [InlineData("CreateStatic", false)]
    [InlineData("true ? () => CreateStatic() : () => CreateStatic()", false)]
    public async Task Apcli007_ChecksTheReceiverAndConditionOfATableFactory(string factory, bool immediate)
    {
        string source = MenuSource($".Table({factory})",
            """
            private static MenuModule Provider()
            {
                _ = System.Environment.ProcessorCount;
                throw new System.NotSupportedException();
            }
            private static MenuModule Current => Provider();
            private Aspose.Cli.Sdk.Tables.DocumentTable Create() => CreateStatic();
            private static Aspose.Cli.Sdk.Tables.DocumentTable CreateStatic()
            {
                _ = System.Environment.TickCount;
                throw new System.NotSupportedException();
            }
            """);

        Diagnostic[] errors = [.. (await Analyze(source)).Where(static d => d.Id == "APCLI007")];
        if (immediate)
        {
            Assert.Contains("ProcessorCount", Assert.Single(errors).GetMessage(), StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(errors);
        }
    }

    // A product with one command definition and its handler, whose menu is <paramref name="menu"/>.
    private static string MenuSource(string menu, string members = "", string setup = "") =>
        $$"""
        using Aspose.Cli.Sdk.Extensibility;
        using Aspose.Cli.Sdk.Extensibility.Commanding;
        [assembly: ProductModule("menu", typeof(Demo.MenuModule))]
        namespace Demo;
        public sealed class Session { }

        public sealed record RunRequest(string Input);

        public sealed record RunResult() : Aspose.Cli.Sdk.Contracts.ResultEnvelope("run");

        public static class RunCommand
        {
            public static Aspose.Cli.Sdk.Extensibility.Commanding.CommandDefinition<RunRequest, RunResult> Create() => new(
                "run",
                "Runs.",
                new Aspose.Cli.Sdk.Extensibility.Commanding.CommandTraits(),
                System.Array.Empty<System.CommandLine.Symbol>(),
                static (_, _) =>
                {
                    _ = System.IO.File.Exists("bind.txt");
                    return new RunRequest("input");
                });
        }

        public static class Handlers
        {
            public static RunResult Run(Session session, RunRequest request)
            {
                _ = System.IO.File.Exists(request.Input);
                return new RunResult();
            }
        }

        public sealed class MenuModule : IProductModule
        {
            {{members}}
            public ProductDefinition Define()
            {
                {{setup}}
                return Product.Define<Session>(new ProductManifest
                    {
                        Id = "menu",
                        DisplayName = "Menu",
                        Engine = new Aspose.Cli.Sdk.Extensibility.ProductEngine
                        {
                            Sdk = "Aspose.Test",
                            SdkVersion = "1.0.0",
                        },
                    })
                    {{menu}}
                    .Build();
            }
        }
        """;

    [Fact]
    public async Task Apcli008_ReportsReservedGlobalAlias()
    {
        string source = ProductSource(
            """
            public sealed class Commands
            {
                public System.CommandLine.Option<string> Create() =>
                    new("--output-format");
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.Single(diagnostics, static item => item.Id == "APCLI008");
    }

    [Theory]
    [InlineData("--out-dir")]
    [InlineData("-o")]
    [InlineData("--password-env")]
    [InlineData("--font-dir")]
    public async Task Apcli008_ReportsAnOptionTheCommandTemplateOwns(string name)
    {
        string source = ProductSource(
            $$"""
            public sealed class Commands
            {
                public System.CommandLine.Option<string> Create() =>
                    new("--input", "{{name}}");
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Diagnostic diagnostic = Assert.Single(diagnostics, static item => item.Id == "APCLI008");
        Assert.Contains("command template", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void Apcli008_ReservesEveryNameTheRootCommandAlreadyAccepts()
    {
        var root = new System.CommandLine.RootCommand();
        new Aspose.Cli.Host.Invocation.GlobalOptions().AddTo(root);

        string[] accepted = root.Options
            .SelectMany(static option => option.Aliases.Prepend(option.Name))
            .ToArray();

        Assert.Equal(
            accepted.Order(StringComparer.Ordinal),
            Aspose.Cli.Sdk.GlobalOptionNames.Reserved.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Apcli008_ReportsDynamicAlias()
    {
        string source = ProductSource(
            """
            public sealed class Commands
            {
                public System.CommandLine.Option<string> Create(string alias) =>
                    new(alias);
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.Single(diagnostics, static item => item.Id == "APCLI008");
    }

    [Fact]
    public async Task Apcli008_AllowsStaticProductAlias()
    {
        string source = ProductSource(
            """
            public sealed class Commands
            {
                public System.CommandLine.Option<string> Create() =>
                    new("--input");
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.DoesNotContain(
            diagnostics,
            static item => item.Id == "APCLI008");
    }

    [Fact]
    public async Task Apcli009_ReportsCommandDependencyOnEngineImplementation()
    {
        string source = LayeredProductSource(
            """
            namespace Demo.Engine
            {
                internal sealed class Workbook { }
            }

            namespace Demo.Commands
            {
                internal sealed class EditCommand
                {
                    internal object Run() => new Demo.Engine.Workbook();
                }
            }
            """);

        Diagnostic diagnostic = Assert.Single(
            await Analyze(source),
            static item => item.Id == "APCLI009");

        Assert.Contains("Commands", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Engine", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apcli009_ReportsEngineDependencyOnCommands()
    {
        string source = LayeredProductSource(
            """
            namespace Demo.Commands
            {
                internal static class EditCommand
                {
                    internal static string Name() => "edit";
                }
            }

            namespace Demo.Engine
            {
                internal static class DemoEdit
                {
                    internal static string Run() => Demo.Commands.EditCommand.Name();
                }
            }
            """);

        Diagnostic diagnostic = Assert.Single(
            await Analyze(source),
            static item => item.Id == "APCLI009");

        Assert.Contains("'Engine'", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'Commands'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apcli009_AllowsCommandsToDependOnContracts()
    {
        string source = LayeredProductSource(
            """
            namespace Demo.Contracts
            {
                public sealed record EditRequest(string Value);
            }

            namespace Demo.Commands
            {
                internal sealed class EditCommand
                {
                    internal Demo.Contracts.EditRequest Run() => new("value");
                }
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.DoesNotContain(
            diagnostics,
            static item => item.Id == "APCLI009");
    }

    [Fact]
    public async Task Apcli009_ReportsMappingCallIntoEditing()
    {
        string source = LayeredProductSource(
            """
            namespace Demo.Engine.Editing
            {
                internal static class BorderOps
                {
                    internal static int ToBorderType(string side) => side.Length;
                }
            }

            namespace Demo.Engine.Mapping
            {
                internal static class StylePool
                {
                    internal static int Border(string side) => Demo.Engine.Editing.BorderOps.ToBorderType(side);
                }
            }
            """);

        Diagnostic diagnostic = Assert.Single(
            await Analyze(source),
            static item => item.Id == "APCLI009");

        Assert.Contains("'Engine.Mapping'", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'Engine.Editing'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apcli009_ReportsMappingSignatureWithAnEditingType()
    {
        string source = LayeredProductSource(
            """
            namespace Demo.Engine.Editing
            {
                internal sealed class Snapshot { }
            }

            namespace Demo.Engine.Mapping
            {
                internal static class Projection
                {
                    internal static Demo.Engine.Editing.Snapshot[]? Last;
                }
            }
            """);

        Diagnostic diagnostic = Assert.Single(
            await Analyze(source),
            static item => item.Id == "APCLI009");

        Assert.Contains("Snapshot", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apcli009_ReportsMappingCallIntoTheEngine()
    {
        string source = LayeredProductSource(
            """
            namespace Demo.Engine
            {
                internal static class DemoConvert
                {
                    internal static int Save(string path) => path.Length;
                }
            }

            namespace Demo.Engine.Mapping
            {
                internal static class DemoDocuments
                {
                    internal static int Save(string path) => Demo.Engine.DemoConvert.Save(path);
                }
            }
            """);

        Diagnostic diagnostic = Assert.Single(
            await Analyze(source),
            static item => item.Id == "APCLI009");

        Assert.Contains("'Engine.Mapping'", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("in layer 'Engine'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apcli009_AllowsEditingAndTheEngineToUseMapping()
    {
        string source = LayeredProductSource(
            """
            namespace Demo.Engine.Mapping
            {
                internal static class BorderNames
                {
                    internal static int ToBorderType(string side) => side.Length;
                }
            }

            namespace Demo.Engine.Editing
            {
                internal static class BorderOps
                {
                    internal static int Apply(string side) => Demo.Engine.Mapping.BorderNames.ToBorderType(side);
                }
            }

            namespace Demo.Engine
            {
                internal static class DemoEdit
                {
                    internal static int Run(string side) =>
                        Demo.Engine.Editing.BorderOps.Apply(side) + Demo.Engine.Mapping.BorderNames.ToBorderType(side);
                }
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.DoesNotContain(
            diagnostics,
            static item => item.Id == "APCLI009");
    }

    [Theory]
    [InlineData("Demo.Contracts")]
    [InlineData("Demo.Commands")]
    [InlineData("Demo.Engine")]
    [InlineData("Demo.Engine.Mapping")]
    [InlineData("Demo.Engine.Editing")]
    public async Task Apcli009_ReportsALayerThatReachesTheCompositionRoot(string layer)
    {
        string source = LayeredProductSource(
            $$"""
            namespace Demo
            {
                internal static class DemoReviewChecks
                {
                    internal static int Count() => 1;
                }
            }

            namespace {{layer}}
            {
                internal static class Caller
                {
                    internal static int Run() => Demo.DemoReviewChecks.Count();
                }
            }
            """);

        Diagnostic diagnostic = Assert.Single(
            await Analyze(source),
            static item => item.Id == "APCLI009");

        Assert.Contains("'Composition'", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("DemoReviewChecks", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apcli009_AllowsTheLayersTheirCompositionRootLeaves()
    {
        string source = LayeredProductSource(
            """
            namespace Demo
            {
                internal static class DemoDiagnostics
                {
                    internal const string Missing = "MISSING";
                }

                internal static class DemoBudgetDomains
                {
                    internal const string Pages = "demo.pages";
                }

                internal static class DemoFormatRecognition
                {
                    internal static string Rules => "rules";
                }

                internal static class DemoViewAdapter
                {
                    internal static string Render() =>
                        Demo.Engine.Mapping.Loader.Domain() + Demo.Commands.EditCommand.Name();
                }
            }

            namespace Demo.Contracts
            {
                internal static class DemoFormats
                {
                    internal static string Rules() => Demo.DemoFormatRecognition.Rules + Demo.DemoDiagnostics.Missing;
                }
            }

            namespace Demo.Commands
            {
                internal static class EditCommand
                {
                    internal static string Name() => nameof(Demo.DemoModule) + Demo.DemoDiagnostics.Missing;

                    internal static object Module() => new Demo.DemoModule();
                }
            }

            namespace Demo.Engine.Mapping
            {
                internal static class Loader
                {
                    internal static string Domain() => Demo.DemoBudgetDomains.Pages + Demo.DemoDiagnostics.Missing;
                }
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.DoesNotContain(
            diagnostics,
            static item => item.Id == "APCLI009");
    }

    [Fact]
    public async Task Apcli010_ReportsPublicImplementationType()
    {
        string source = LayeredProductSource(
            """
            namespace Demo.Engine
            {
                public sealed class PublicEngine { }
            }
            """);

        Diagnostic diagnostic = Assert.Single(
            await Analyze(source),
            static item => item.Id == "APCLI010");

        Assert.Contains("PublicEngine", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apcli010_AllowsPublicContracts()
    {
        string source = LayeredProductSource(
            """
            namespace Demo.Contracts
            {
                public sealed record EditRequest(string Value);
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.DoesNotContain(
            diagnostics,
            static item => item.Id == "APCLI010");
    }

    [Fact]
    public async Task Apcli011_ReportsAProductThatBuildsACommandThroughTheHostSeam()
    {
        string source = ProductSource(
            """
            public sealed class Commands
            {
                private Aspose.Cli.Sdk.Extensibility.Commanding.StandardOptions? _options;

                public System.CommandLine.Command Create() =>
                    new Aspose.Cli.Sdk.Extensibility.Commanding.StandardOptions(
                        new Aspose.Cli.Sdk.Extensibility.Commanding.CommandTraits())
                        .CreateCommand("run", "Runs.", []);

                public bool Built => _options is not null;
            }
            """);

        Diagnostic[] diagnostics = [.. (await Analyze(source)).Where(static item => item.Id == "APCLI011")];

        Assert.True(diagnostics.Length >= 2, string.Join(Environment.NewLine, diagnostics));
        Assert.All(diagnostics, static diagnostic =>
            Assert.Contains("StandardOptions", diagnostic.GetMessage(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Apcli011_AllowsTheCommandTraits()
    {
        string source = ProductSource(
            """
            public sealed class Commands
            {
                public Aspose.Cli.Sdk.Extensibility.Commanding.CommandTraits Traits() => new() { UsesFonts = true };
            }
            """);

        ImmutableArray<Diagnostic> diagnostics = await Analyze(source);

        Assert.DoesNotContain(diagnostics, static item => item.Id == "APCLI011");
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(
        string source,
        params MetadataReference[] additionalReferences)
    {
        IEnumerable<MetadataReference> references =
            RoslynTestSupport.PlatformReferences()
            .Append(MetadataReference.CreateFromFile(
                typeof(IProductModule).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(
                typeof(System.CommandLine.Option<>).Assembly.Location))
            .Concat(additionalReferences);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Demo.Product",
            [CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));
        ImmutableArray<Diagnostic> compilerErrors = compilation.GetDiagnostics()
            .Where(static item => item.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.True(
            compilerErrors.IsEmpty,
            string.Join(Environment.NewLine, compilerErrors));

        return await compilation
            .WithAnalyzers([new ProductContractAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();
    }

    private static string ProductSource(string body) =>
        $$"""
        using Aspose.Cli.Sdk.Extensibility;
        [assembly: ProductModule("demo", typeof(Demo.DemoModule))]
        namespace Demo;
        public sealed class DemoModule : IProductModule
        {
            public ProductDefinition Define() =>
                throw new System.NotSupportedException();
        }
        {{body}}
        """;

    private static string LayeredProductSource(string body) =>
        $$"""
        using Aspose.Cli.Sdk.Extensibility;
        [assembly: ProductModule("demo", typeof(Demo.DemoModule))]
        namespace Demo
        {
            public sealed class DemoModule : IProductModule
            {
                public ProductDefinition Define() =>
                    throw new System.NotSupportedException();
            }
        }
        {{body}}
        """;

    private static MetadataReference CompileReference(
        string assemblyName,
        string source)
    {
        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source)],
            RoslynTestSupport.PlatformReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        EmitResult result = compilation.Emit(stream);
        Assert.True(
            result.Success,
            string.Join(Environment.NewLine, result.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

}
