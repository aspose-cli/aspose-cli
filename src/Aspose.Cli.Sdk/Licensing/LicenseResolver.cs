using Aspose.Cli.Sdk.Errors;

namespace Aspose.Cli.Sdk.Licensing;

/// <summary>
/// Finds the license to use. Product-aware resolution prefers an explicit
/// <c>--license</c>, product-specific sources, common sources, project files,
/// then user files.
/// </summary>
/// <remarks>
/// An explicitly configured source that points to a missing file is an error,
/// not a silent fall-through: quietly degrading to evaluation mode would
/// surprise the user with watermarked output.
/// </remarks>
public static class LicenseResolver
{
    public const string EnvBase64Name = "ASPOSE_LICENSE_B64";
    public const string EnvPathName = "ASPOSE_LICENSE_PATH";

    private const string ProjectRelativePath = ".aspose/license.lic";
    private const string UserFileName = "license.lic";
    private const string ProductLicenseDirectoryName = "licenses";

    /// <summary>Runs the resolution chain for one product.</summary>
    /// <param name="flagPath">Value of the <c>--license</c> option, if given.</param>
    /// <param name="productId">Stable product identifier, such as <c>cells</c> or <c>words</c>.</param>
    /// <param name="getEnvironmentVariable">Environment lookup (injected for testability).</param>
    /// <param name="workingDirectory">Base directory for project-level files.</param>
    /// <param name="userConfigDirectory">Directory of user-level files.</param>
    /// <param name="changes">Pending user-level license changes that override the files on disk, if any.</param>
    /// <exception cref="CliException">
    /// <c>LICENSE_FILE_NOT_FOUND</c> when an explicit source names a missing file or a directory.
    /// </exception>
    public static LicenseResolution Resolve(
        string? flagPath,
        string productId,
        Func<string, string?> getEnvironmentVariable,
        string workingDirectory,
        string userConfigDirectory,
        UserLicenseChanges? changes = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(userConfigDirectory);
        return Resolve(
            flagPath,
            productId,
            getEnvironmentVariable,
            workingDirectory,
            () => userConfigDirectory,
            changes);
    }

    /// <summary>
    /// Runs the resolution chain for one product, resolving the user configuration directory only
    /// when no higher-precedence source supplies a license.
    /// </summary>
    /// <param name="flagPath">Value of the <c>--license</c> option, if given.</param>
    /// <param name="productId">Stable product identifier, such as <c>cells</c> or <c>words</c>.</param>
    /// <param name="getEnvironmentVariable">Environment lookup (injected for testability).</param>
    /// <param name="workingDirectory">Base directory for project-level files.</param>
    /// <param name="userConfigDirectory">Deferred lookup for the directory of user-level files.</param>
    /// <param name="changes">Pending user-level license changes that override the files on disk, if any.</param>
    /// <exception cref="CliException">
    /// <c>LICENSE_FILE_NOT_FOUND</c> when an explicit source names a missing file or a directory.
    /// </exception>
    public static LicenseResolution Resolve(
        string? flagPath,
        string productId,
        Func<string, string?> getEnvironmentVariable,
        string workingDirectory,
        Func<string> userConfigDirectory,
        UserLicenseChanges? changes = null)
    {
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);
        ArgumentException.ThrowIfNullOrEmpty(workingDirectory);
        ArgumentNullException.ThrowIfNull(userConfigDirectory);
        string product = NormalizeProductId(productId);

        if (flagPath is not null)
        {
            // The Host refuses an empty --license value; it never means "use the other sources".
            ArgumentException.ThrowIfNullOrWhiteSpace(flagPath);
            return new LicenseResolution(
                LicenseSourceKind.Flag,
                ConfiguredFile(Path.GetFullPath(flagPath, workingDirectory), GlobalOptionNames.License));
        }

        string base64Name = ProductEnvBase64Name(product);
        if (!string.IsNullOrWhiteSpace(getEnvironmentVariable(base64Name)))
        {
            return ProductResolution(LicenseSourceKind.ProductEnvBase64, product);
        }

        string pathName = ProductEnvPathName(product);
        LicenseResolution? productEnvironment = ResolveEnvPath(
            getEnvironmentVariable,
            pathName,
            LicenseSourceKind.ProductEnvPath,
            workingDirectory,
            product);
        if (productEnvironment is not null)
        {
            return productEnvironment;
        }

        if (!string.IsNullOrWhiteSpace(getEnvironmentVariable(EnvBase64Name)))
        {
            return new LicenseResolution(LicenseSourceKind.EnvBase64, null);
        }

        LicenseResolution? fromEnvPath = ResolveEnvPath(
            getEnvironmentVariable,
            EnvPathName,
            LicenseSourceKind.EnvPath,
            workingDirectory);
        if (fromEnvPath is not null)
        {
            return fromEnvPath;
        }

        string productProjectPath = ProductProjectLicensePath(workingDirectory, product);
        if (File.Exists(productProjectPath))
        {
            return ProductResolution(
                LicenseSourceKind.ProductProjectFile,
                product,
                productProjectPath);
        }

        string projectPath = Path.GetFullPath(ProjectRelativePath, workingDirectory);
        if (File.Exists(projectPath))
        {
            return new LicenseResolution(LicenseSourceKind.ProjectFile, projectPath);
        }

        string resolvedUserConfigDirectory = userConfigDirectory();
        ArgumentException.ThrowIfNullOrEmpty(resolvedUserConfigDirectory, nameof(userConfigDirectory));
        string productUserPath = UserLicensePath(resolvedUserConfigDirectory, product);
        if (changes?.Products.TryGetValue(product, out string? snapshot) == true)
        {
            if (snapshot is not null)
            {
                return ProductResolution(LicenseSourceKind.ProductUserFile, product, productUserPath)
                    with { ContentPath = snapshot };
            }
        }
        else if (File.Exists(productUserPath))
        {
            return ProductResolution(
                LicenseSourceKind.ProductUserFile,
                product,
                productUserPath);
        }

        string userPath = SharedUserLicensePath(resolvedUserConfigDirectory);
        if (changes?.RemoveShared != true && File.Exists(userPath))
        {
            return new LicenseResolution(LicenseSourceKind.UserFile, userPath);
        }

        return LicenseResolution.None;
    }

    /// <summary>Full path of the shared user license in the selected configuration directory.</summary>
    public static string SharedUserLicensePath(string userConfigDirectory) =>
        Path.Combine(userConfigDirectory, UserFileName);

    /// <summary>Full path of one product's installed user license in a selected configuration directory.</summary>
    public static string UserLicensePath(string userConfigDirectory, string productId) =>
        Path.Combine(
            Path.GetFullPath(userConfigDirectory),
            ProductLicenseDirectoryName,
            NormalizeProductId(productId) + ".lic");

    /// <summary>Environment variable containing base64 license content for one product.</summary>
    public static string ProductEnvBase64Name(string productId) =>
        $"ASPOSE_{NormalizeProductId(productId).ToUpperInvariant()}_LICENSE_B64";

    /// <summary>Environment variable containing a license path for one product.</summary>
    public static string ProductEnvPathName(string productId) =>
        $"ASPOSE_{NormalizeProductId(productId).ToUpperInvariant()}_LICENSE_PATH";

    private static LicenseResolution? ResolveEnvPath(
        Func<string, string?> getEnvironmentVariable,
        string variableName,
        LicenseSourceKind kind,
        string workingDirectory,
        string? productId = null)
    {
        string? value = getEnvironmentVariable(variableName);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string full = ConfiguredFile(Path.GetFullPath(value, workingDirectory), "env:" + variableName);
        return productId is null
            ? new LicenseResolution(kind, full)
            : ProductResolution(kind, productId, full);
    }

    /// <summary>The configured license file, or the error that says why the source is broken.</summary>
    private static string ConfiguredFile(string full, string source) =>
        File.Exists(full) ? full
        : Directory.Exists(full) ? throw CliErrors.LicensePathIsDirectory(full, source)
        : throw CliErrors.LicenseFileNotFound(full, source);

    private static string ProductProjectLicensePath(string workingDirectory, string productId) =>
        Path.GetFullPath(
            Path.Combine(".aspose", ProductLicenseDirectoryName, productId + ".lic"),
            workingDirectory);

    private static LicenseResolution ProductResolution(
        LicenseSourceKind kind,
        string productId,
        string? path = null) =>
        new(kind, path) { ProductId = productId };

    private static string NormalizeProductId(string productId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productId);
        string normalized = productId.Trim().ToLowerInvariant();
        if (normalized.Any(static character =>
            !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_'))
        {
            throw new ArgumentException(
                "Product identifiers may contain only ASCII letters, digits, '-' and '_'.",
                nameof(productId));
        }

        return normalized;
    }
}
