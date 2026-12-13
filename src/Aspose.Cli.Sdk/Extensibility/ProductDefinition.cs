namespace Aspose.Cli.Sdk.Extensibility;

using System.CommandLine;
using Aspose.Cli.Sdk.Diagnostics;
using Aspose.Cli.Sdk.Formats;
using Aspose.Cli.Sdk.Serialization;

/// <summary>
/// Immutable, type-erased product definition consumed by the product catalog.
/// Strong typing is retained while building the definition and at the bound
/// execution edge; the host does not resolve engines by string or service type.
/// </summary>
public sealed class ProductDefinition
{
    internal ProductDefinition(
        ProductManifest manifest,
        Type sessionType,
        IReadOnlyList<FormatDescriptor> formats,
        ProductJsonDefinition json,
        Func<Tables.DocumentTable>? table,
        IReadOnlyList<DiagnosticDescriptor> diagnostics,
        Func<ProductCommandRunner, Command> commandFactory,
        Func<
            ProductActivationContext,
            ProductBinding> bindingFactory)
    {
        Manifest = manifest;
        SessionType = sessionType;
        Formats = formats;
        Json = json ?? throw new ArgumentNullException(nameof(json));
        Table = table;
        Diagnostics = diagnostics;
        CommandFactory = commandFactory
            ?? throw new ArgumentNullException(nameof(commandFactory));
        BindingFactory = bindingFactory
            ?? throw new ArgumentNullException(nameof(bindingFactory));
    }

    /// <summary>Product identity and advertised public surface.</summary>
    public ProductManifest Manifest { get; }

    /// <summary>The engine session type this product binds.</summary>
    public Type SessionType { get; }

    /// <summary>Canonical product format declarations.</summary>
    public IReadOnlyList<FormatDescriptor> Formats { get; }

    /// <summary>Product-owned source-generated JSON metadata.</summary>
    public ProductJsonDefinition Json { get; }

    /// <summary>
    /// Loads the object table whose operation documents the product's commands apply and whose
    /// schema it publishes, or null for a product without one; the table loads the engine's types.
    /// </summary>
    public Func<Tables.DocumentTable>? Table { get; }

    /// <summary>Immutable error and warning descriptors owned by this product.</summary>
    public IReadOnlyList<DiagnosticDescriptor> Diagnostics { get; }

    /// <summary>Creates the product's command tree, whose commands run through <paramref name="runner"/>.</summary>
    /// <param name="runner">The host pipeline, which runs each command in a scope for this product.</param>
    public Command CreateCommand(ProductCommandRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        return CommandFactory(runner)
            ?? throw new InvalidOperationException(
                $"Product '{Manifest.Id}' returned no command contribution.");
    }

    internal ProductBinding Activate(
        ProductActivationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ProductBinding binding = BindingFactory(context)
            ?? throw new InvalidOperationException(
                $"Product '{Manifest.Id}' returned no binding.");
        if (!string.Equals(
                binding.ProductId,
                Manifest.Id,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Product '{Manifest.Id}' activated an incompatible binding.");
        }

        return binding;
    }

    private Func<ProductCommandRunner, Command> CommandFactory { get; }

    private Func<
        ProductActivationContext,
        ProductBinding> BindingFactory
    { get; }
}

/// <summary>Starts a strongly typed, pure product definition.</summary>
public static class Product
{
    /// <summary>Creates a definition builder for one product and its engine session type.</summary>
    public static ProductDefinitionBuilder<TSession> Define<TSession>(ProductManifest manifest)
        where TSession : class =>
        new(manifest);
}

/// <summary>Builds an immutable definition without access to the product catalog.</summary>
/// <remarks>
/// A product lists its commands as a menu: each <c>Command</c> line pairs a command definition
/// with the static handler that serves it. The menu lines live in <c>Aspose.Cli.Sdk.Extensibility.Commanding.ProductMenu</c>; their
/// order is the order of help and the schema catalog.
/// </remarks>
/// <typeparam name="TSession">The product's engine session.</typeparam>
public sealed class ProductDefinitionBuilder<TSession>
    where TSession : class
{
    private readonly ProductManifest _manifest;
    private readonly List<FormatDescriptor> _formats = [];
    private ProductJsonDefinition? _json;
    private readonly List<DiagnosticDescriptor> _diagnostics = [];
    private readonly List<Func<MenuContext<TSession>, Command>> _menu = [];
    private Func<Tables.DocumentTable>? _table;
    private string? _description;
    private Func<CommandHelp>? _help;
    private ProductGuard<TSession>? _guard;
    private Func<
        ProductActivationContext,
        ProductBinding>? _bindingFactory;
    private bool _formatsDeclared;
    private bool _diagnosticsDeclared;
    private bool _built;

    internal ProductDefinitionBuilder(ProductManifest manifest)
    {
        _manifest = Snapshot(
            manifest ?? throw new ArgumentNullException(nameof(manifest)));
    }

    /// <summary>Registers canonical input, output, and routing format metadata.</summary>
    public ProductDefinitionBuilder<TSession> Formats(
        IEnumerable<FormatDescriptor> formats)
    {
        EnsureMutable();
        ArgumentNullException.ThrowIfNull(formats);
        _formats.AddRange(formats);
        _formatsDeclared = true;
        return this;
    }

    /// <summary>Registers the deferred typed product activator.</summary>
    public ProductDefinitionBuilder<TSession> Activator(
        ProductActivator<TSession> activator)
    {
        EnsureMutable();
        ArgumentNullException.ThrowIfNull(activator);
        _bindingFactory = context =>
        {
            ProductBinding<TSession> binding = activator(context)
                ?? throw new InvalidOperationException(
                    $"Product '{_manifest.Id}' returned no binding.");
            return binding;
        };
        return this;
    }

    /// <summary>Registers product-owned source-generated JSON metadata.</summary>
    public ProductDefinitionBuilder<TSession> Json(ProductJsonDefinition json)
    {
        EnsureMutable();
        _json = json ?? throw new ArgumentNullException(nameof(json));
        return this;
    }

    /// <summary>Describes the product command of a menu: its help and, optionally, its examples and links.</summary>
    /// <param name="description">The product command help.</param>
    /// <param name="help">Creates the examples and links; called each time the command tree is built.</param>
    public ProductDefinitionBuilder<TSession> Describe(string description, Func<CommandHelp>? help = null)
    {
        EnsureMutable();
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        _description = description;
        _help = help;
        return this;
    }

    /// <summary>
    /// Runs <paramref name="guard"/> around every handler call of the product's menu commands,
    /// inside their font scope.
    /// </summary>
    public ProductDefinitionBuilder<TSession> Guard(ProductGuard<TSession> guard)
    {
        EnsureMutable();
        _guard = guard ?? throw new ArgumentNullException(nameof(guard));
        return this;
    }

    /// <summary>Declares the product's object table: the one its table commands apply and its ops schema is written from.</summary>
    /// <param name="table">Loads the table, which names engine types; called only when a command runs or the schema is read.</param>
    public ProductDefinitionBuilder<TSession> Table(Func<Tables.DocumentTable> table)
    {
        EnsureMutable();
        _table = table ?? throw new ArgumentNullException(nameof(table));
        return this;
    }

    /// <summary>Adds one menu line, which creates its command each time the command tree is built, in help order.</summary>
    internal ProductDefinitionBuilder<TSession> AddMenuEntry(Func<MenuContext<TSession>, Command> entry)
    {
        EnsureMutable();
        _menu.Add(entry ?? throw new ArgumentNullException(nameof(entry)));
        return this;
    }

    /// <summary>
    /// Registers immutable diagnostic descriptors owned by this product; one declared without an
    /// owner takes the product id.
    /// </summary>
    public ProductDefinitionBuilder<TSession> Diagnostics(
        IEnumerable<DiagnosticDescriptor> diagnostics)
    {
        EnsureMutable();
        ArgumentNullException.ThrowIfNull(diagnostics);
        _diagnostics.AddRange(diagnostics.Select(descriptor =>
            descriptor is { Owner.Length: 0 } ? descriptor with { Owner = _manifest.Id } : descriptor));
        _diagnosticsDeclared = true;
        return this;
    }

    /// <summary>Freezes and returns the immutable product definition.</summary>
    public ProductDefinition Build()
    {
        EnsureMutable();
        if (!_formatsDeclared)
        {
            throw Missing(nameof(Formats));
        }
        if (_json is null)
        {
            throw Missing(nameof(Json));
        }
        if (!_diagnosticsDeclared)
        {
            throw Missing(nameof(Diagnostics));
        }
        if (_description is null)
        {
            throw Missing(nameof(Describe));
        }
        if (_menu.Count == 0)
        {
            throw Missing("Command");
        }
        _ = _bindingFactory ?? throw Missing(nameof(Activator));
        _built = true;
        IReadOnlyList<FormatDescriptor> formats = Array.AsReadOnly(
            _formats.Select(Snapshot).ToArray());
        return new ProductDefinition(
            _manifest,
            typeof(TSession),
            formats,
            _json,
            _table,
            Array.AsReadOnly(_diagnostics.ToArray()),
            CreateCommand,
            _bindingFactory);
    }

    private Command CreateCommand(ProductCommandRunner runner)
    {
        var context = new MenuContext<TSession>(runner, _guard);
        var product = new Command(_manifest.Id, _description);
        foreach (Func<MenuContext<TSession>, Command> entry in _menu)
        {
            product.Subcommands.Add(entry(context));
        }

        return _help?.Invoke() is { } help ? product.WithExamples(help.Examples, help.Links) : product;
    }

    private static ProductManifest Snapshot(ProductManifest manifest) =>
        manifest with
        {
            Engine = manifest.Engine with { },
            ResourceBudgets = Array.AsReadOnly(
                manifest.ResourceBudgets.Select(static budget =>
                    budget with { }).ToArray()),
        };

    private static FormatDescriptor Snapshot(FormatDescriptor format) =>
        format with
        {
            Extensions = ReadOnly(format.Extensions),
            Aliases = ReadOnly(format.Aliases),
        };

    private static IReadOnlyList<T> ReadOnly<T>(IEnumerable<T> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return Array.AsReadOnly(values.ToArray());
    }

    private void EnsureMutable()
    {
        if (_built)
        {
            throw new InvalidOperationException("The product definition has already been built.");
        }
    }

    private InvalidOperationException Missing(string member) =>
        new($"Product '{_manifest.Id}' must declare {member} before Build().");
}
