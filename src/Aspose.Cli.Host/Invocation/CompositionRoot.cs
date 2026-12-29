using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Paths;
using Aspose.Cli.Sdk.IO.Publication;
using Aspose.Cli.Sdk.Licensing;

namespace Aspose.Cli.Host.Invocation;

/// <summary>
/// Hand-wired object graph of the CLI. The graph is small and a one-shot
/// process gains nothing from a DI container, so wiring stays explicit and
/// readable.
/// </summary>
internal static class CompositionRoot
{
    public static CommandContext Create(
        ProductCatalog catalog,
        GlobalValues globals,
        ResourceBudgetLedger resourceBudgets,
        UserLicenseChanges? licenseChanges = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(globals);
        ArgumentNullException.ThrowIfNull(resourceBudgets);

        string workDir = globals.WorkDir;
        return new CommandContext
        {
            ReadEnvironment = new EnvironmentSecrets(Environment.GetEnvironmentVariable, resourceBudgets).Read,
            Globals = globals,
            ResourceBudgets = resourceBudgets,
            Paths = new PathResolver(workDir),
            ProductActivation = CreateActivation(
                catalog,
                globals,
                workDir,
                resourceBudgets,
                licenseChanges),
            Catalog = catalog,
        };
    }

    private static ProductActivationContext CreateActivation(
        ProductCatalog catalog,
        GlobalValues globals,
        string workDirectory,
        ResourceBudgetLedger resourceBudgets,
        UserLicenseChanges? licenseChanges)
    {
        var writer = new SafeFileWriter(resourceBudgets);
        return new ProductActivationContext
        {
            WorkDirectory = workDirectory,
            LicensePath = globals.LicensePath,
            EvaluationRequested = globals.EvaluationRequested,
            UserLicenseChanges = licenseChanges,
            ConfigDirectory = new Lazy<string>(Aspose.Cli.Sdk.Configuration.ConfigurationPaths.UserDirectory),
            EnvironmentVariable = Environment.GetEnvironmentVariable,
            SafeFileWriter = writer,
            Inputs = new(resourceBudgets, [.. catalog.Products.SelectMany(static product => product.Formats)]),
        };
    }

    internal static ResourceBudgetLedger CreateBudgets(
        ProductCatalog catalog,
        GlobalValues globals,
        CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var limits = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            [ResourceBudgetKinds.InputBytes] = globals.MaxInputBytes,
        };
        foreach (ResourceBudget budget
            in catalog.Products.SelectMany(static product => product.Manifest.ResourceBudgets))
        {
            if (budget.Default <= 0 || budget.Default > budget.Maximum)
            {
                throw new InvalidOperationException(
                    $"Resource budget '{budget.Kind}' has an invalid default/maximum.");
            }
            // Command-local options keep their published default. The shared
            // ledger enforces the advertised hard ceiling so a valid explicit
            // option can raise that local default without bypassing safety.
            long activeLimit = budget.Option is null
                && budget.EnvironmentVariable is null
                ? budget.Default
                : budget.Maximum;
            if (!limits.TryAdd(budget.Kind, activeLimit))
            {
                throw new InvalidOperationException(
                    $"Resource budget '{budget.Kind}' is declared more than once.");
            }
        }
        return new ResourceBudgetLedger(limits, cancellation);
    }
}
