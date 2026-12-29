using System.Security.Cryptography;
using System.Text;
using Aspose.Cli.Host.Invocation;
using Aspose.Cli.Sdk.Configuration;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Licensing;

namespace Aspose.Cli.Host.Licensing;

/// <summary>
/// Owns license status, installation and removal for the <c>license</c> commands and the
/// startup notice.
/// </summary>
internal static class LicenseManager
{
    /// <summary>Reports validation failures per product without hiding healthy products.</summary>
    internal static LicenseStatusResult Inspect(CommandContext context, string? productId = null)
    {
        ProductDefinition[] products = Select(context.Catalog, productId);
        Dictionary<string, ILicenseGate> gates = products.ToDictionary(
            product => product.Manifest.Id, product => context.Activate(product).LicenseGate, StringComparer.Ordinal);
        ProductLicenseStatus[] statuses = products.Select(product => Inspect(context, product, gates[product.Manifest.Id])).ToArray();
        string? identity = null;
        if (statuses.All(static status => status.Mode != LicenseModes.Invalid))
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (ProductDefinition product in products)
            {
                hash.AppendData(Encoding.UTF8.GetBytes(product.Manifest.Id + "\0" + gates[product.Manifest.Id].Identity + "\0"));
            }
            identity = Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        string configDirectory = context.ProductActivation.ConfigDirectory.Value;
        return new LicenseStatusResult
        {
            Products = Array.AsReadOnly(statuses),
            Identity = identity,
            SharedUserLicenseInstalled = context.ProductActivation.UserLicenseChanges?.IsSharedInstalled(configDirectory)
                ?? File.Exists(LicenseResolver.SharedUserLicensePath(configDirectory)),
        };
    }

    internal static LicenseStatusResult Install(CommandContext context, string sourcePath, string? productId)
    {
        LicenseStatusResult? result = null;
        LicenseInstaller.InstallMany(context.ResourceBudgets, sourcePath, snapshot =>
        {
            CommandContext validation = CompositionRoot.Create(
                context.Catalog, context.Globals with { LicensePath = snapshot }, resourceBudgets: context.ResourceBudgets);
            (string[] compatible, string[] destinations) = SelectInstallation(context, Inspect(validation, productId));
            result = Inspect(WithChanges(context, new UserLicenseChanges(
                compatible.Select(id => KeyValuePair.Create<string, string?>(id, snapshot)))));
            return destinations;
        });
        return result!;
    }

    private static (string[] Products, string[] Destinations) SelectInstallation(CommandContext context, LicenseStatusResult validation)
    {
        string[] compatible = validation.Products.Where(static product => product.Mode == LicenseModes.Licensed)
            .Select(static product => product.Product).ToArray();
        if (compatible.Length == 0)
        {
            throw CliErrors.LicenseInvalid("file", validation.Products.FirstOrDefault()?.Problem
                ?? "the file is not valid for the selected products");
        }
        ConfigurationPaths.EnsureUserDirectory();
        string configDirectory = context.ProductActivation.ConfigDirectory.Value;
        return (compatible, compatible.Select(id =>
            LicenseResolver.UserLicensePath(configDirectory, id)).ToArray());
    }

    /// <summary>
    /// Removes the saved user license of <paramref name="productId"/>, or of every product and the
    /// shared one when it is null, and reports the status the removal leaves. A missing file is
    /// no change.
    /// </summary>
    internal static LicenseStatusResult RemoveAndReport(CommandContext context, string? productId)
    {
        ProductDefinition[] products = Select(context.Catalog, productId);
        bool shared = productId is null;
        var changes = new UserLicenseChanges(products.Select(product =>
            KeyValuePair.Create<string, string?>(product.Manifest.Id, null)), shared);
        LicenseStatusResult result = Inspect(WithChanges(context, changes));
        string directory = context.ProductActivation.ConfigDirectory.Value;
        IEnumerable<string> paths = products.Select(product => LicenseResolver.UserLicensePath(directory, product.Manifest.Id));
        LicenseInstaller.RemoveMany(context.ResourceBudgets, shared ? paths.Prepend(LicenseResolver.SharedUserLicensePath(directory)) : paths);
        return result;
    }

    private static CommandContext WithChanges(CommandContext context, UserLicenseChanges changes) =>
        CompositionRoot.Create(context.Catalog, context.Globals, resourceBudgets: context.ResourceBudgets,
            licenseChanges: changes);

    private static ProductLicenseStatus Inspect(CommandContext context, ProductDefinition product, ILicenseGate gate)
    {
        CliException? error = null;
        string mode;
        try { mode = gate.EnsureApplied().ToContractName(); }
        catch (CliException exception) { error = exception; mode = LicenseModes.Invalid; }
        string configDirectory = context.ProductActivation.ConfigDirectory.Value;
        return new ProductLicenseStatus
        {
            Product = product.Manifest.Id,
            Name = product.Manifest.DisplayName,
            Mode = mode,
            Source = gate.Resolution.SourceLabel,
            Path = gate.Resolution.Path,
            // The source and path are fields of their own, so the problem is the reason alone;
            // an installation that refuses the file states it once.
            Problem = error?.Explanation ?? error?.Message,
            Os = error is null ? null : SystemRefusals.Stated(error),
            UserLicenseInstalled = context.ProductActivation.UserLicenseChanges?.IsProductInstalled(configDirectory, product.Manifest.Id)
                ?? File.Exists(LicenseResolver.UserLicensePath(configDirectory, product.Manifest.Id)),
        };
    }

    private static ProductDefinition[] Select(ProductCatalog catalog, string? productId) =>
        productId is null
            ? catalog.Products.ToArray()
            : [catalog.TryGet(productId, out ProductDefinition? product)
                ? product!
                : throw CliErrors.OptionInvalid("--product", $"unknown product '{productId}'")];
}
