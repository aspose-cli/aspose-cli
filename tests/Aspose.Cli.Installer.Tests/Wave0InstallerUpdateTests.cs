using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Installer.Tests;

/// <summary>
/// Regression tests for installed-copy self-update behavior and non-development package
/// provenance enforcement.
/// </summary>
[Category(TestCategory.Installer)]
[Collection("Customer installer user state")]
public sealed class Wave0InstallerUpdateTests : IDisposable, IClassFixture<CustomerInstallerPackageFixture>
{
    private readonly string _root = Directory.CreateTempSubdirectory("aspose-installer-wave0-").FullName;
    private readonly CustomerInstallerPackageFixture _package;

    public Wave0InstallerUpdateTests(CustomerInstallerPackageFixture package) =>
        _package = package;

    public void Dispose() => DeleteDirectoryWithRetry(_root);

    [Fact]
    public void InstalledScript_UpdateWithPackageRoot_UpdatesCustomDirectoryInPlaceWithoutInstallDirectory()
    {
        Requires.Windows();

        string install = Path.Combine(_root, "custom-install");
        PrepareInstalledCopyWithScript(install);
        string updatedPackage = CreatePackageWithExtraFile("new-release-pkg", "wave0-updated.txt", "v2");

        // Guard any pre-existing default installation on developer machines so an unfixed
        // install.ps1 that falls back to %LOCALAPPDATA%\Aspose\CLI cannot mutate user state.
        using IDisposable defaultInstallGuard = GuardDefaultInstallLock();

        string installedScript = Path.Combine(install, "install.ps1");
        PowerShellResult result = RunPowerShell(
            [
                "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                "-File", installedScript,
                "-Update",
                "-PackageRoot", updatedPackage,
                "-DevelopmentPackage",
            ],
            install);

        Assert.True(result.ExitCode == 0, result.StdErr + result.StdOut);
        Assert.True(
            File.Exists(Path.Combine(install, "wave0-updated.txt")),
            "Expected <installedDir>\\install.ps1 -Update -PackageRoot <pkg> to update <installedDir> in place.");
        Assert.Equal("v2", File.ReadAllText(Path.Combine(install, "wave0-updated.txt"), Encoding.UTF8));
    }

    [Fact]
    public void InstalledScript_UpdateWithoutPackageRoot_DoesNotTreatInstalledDirectoryAsPackageRoot()
    {
        Requires.Windows();

        string install = Path.Combine(_root, "self-update-no-pkg");
        PrepareInstalledCopyWithScript(install);
        string installedScript = Path.Combine(install, "install.ps1");

        // Mock Invoke-WebRequest so reaching the release download path fails deterministically
        // without touching the network.
        string command =
            "function Invoke-WebRequest { throw 'MOCK_DOWNLOAD_REACHED' }; "
            + $"& {PowerShellLiteral(installedScript)} -Update";

        PowerShellResult result = RunPowerShell(
            ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", command],
            install);

        string combined = Flat(result);
        Assert.NotEqual(0, result.ExitCode);
        Assert.DoesNotContain("Release package must contain", combined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MOCK_DOWNLOAD_REACHED", combined, StringComparison.Ordinal);
    }

    [Fact]
    public void NonDevelopmentInstall_PackageMissingInstallScriptAndBuildManifest_FailsInsteadOfInstalling()
    {
        Requires.Windows();

        string minimalPackage = Path.Combine(_root, "minimal-package");
        Directory.CreateDirectory(minimalPackage);
        foreach (string source in Directory.GetFiles(_package.Path))
        {
            string name = Path.GetFileName(source);
            if (name.Equals("SHA256SUMS", StringComparison.OrdinalIgnoreCase)
                || name.Equals("install.ps1", StringComparison.OrdinalIgnoreCase)
                || name.Equals("ASPOSE-CLI-BUILD.json", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            File.Copy(source, Path.Combine(minimalPackage, name));
        }
        WriteSha256Sums(minimalPackage);

        Assert.False(File.Exists(Path.Combine(minimalPackage, "install.ps1")));
        Assert.False(File.Exists(Path.Combine(minimalPackage, "ASPOSE-CLI-BUILD.json")));
        Assert.True(File.Exists(Path.Combine(minimalPackage, "aspose-cli.exe")));
        Assert.True(File.Exists(Path.Combine(minimalPackage, "SHA256SUMS")));

        string install = Path.Combine(_root, "should-not-install");
        CustomerInstallerPowerShellTests.PowerShellResult result = CustomerInstallerPowerShellTests.RunInstaller(
            minimalPackage,
            install,
            developmentPackage: false);

        Assert.NotEqual(0, result.ExitCode);
        Assert.False(Directory.Exists(install), "A non-development install missing install.ps1 and ASPOSE-CLI-BUILD.json must not install.");
        Assert.False(string.IsNullOrWhiteSpace(result.StdErr + result.StdOut));
    }

    [Theory]
    [InlineData("artifactVersion", "9.9.9")]
    [InlineData("artifactVersion", "3.0.0")]
    [InlineData("sourceRevision", "0000000000000000000000000000000000000000")]
    public void InstallRelease_RefusesMismatchedReleaseManifestProvenance(string tamperedField, string tamperedValue)
    {
        Requires.Windows();

        string install = Path.Combine(_root, "manifest-check-install");
        const string actualVersion = "3.0.0";
        string actualRevision = new('a', 40);
        string actualArtifactVersion = $"{actualVersion}+{actualRevision}";
        string package = CreateReleasePackageWithBuildMetadata("manifest-pkg", actualRevision);

        string manifestVersion = tamperedField == "artifactVersion" ? tamperedValue : actualArtifactVersion;
        string manifestRevision = tamperedField == "sourceRevision" ? tamperedValue : actualRevision;
        string script = Path.Combine(RepositoryPaths.Root, "install.ps1");
        string command =
            $". {PowerShellLiteral(script)} -PackageRoot {PowerShellLiteral(package)} -InstallDirectory {PowerShellLiteral(install)} -SkipPath -SkipSkills -SkipLicensePrompt; "
            + "$script:ScriptParameters = @{ PackageRoot = $PackageRoot; InstallDirectory = $InstallDirectory; SkipPath = $true; SkipSkills = $true; SkipLicensePrompt = $true }; "
            + $"function Invoke-VersionIdentity {{ param($Executable) [pscustomobject]@{{ cliVersion = {PowerShellLiteral(actualVersion)}; artifactVersion = {PowerShellLiteral(actualArtifactVersion)}; sourceRevision = {PowerShellLiteral(actualRevision)}; buildDirty = $false; enginePins = @([pscustomobject]@{{ product = 'cells'; engine = 'Aspose.Cells'; version = '26.12.0' }}) }} }}; "
            + $"$manifest = [pscustomobject]@{{ artifactVersion = {PowerShellLiteral(manifestVersion)}; sourceRevision = {PowerShellLiteral(manifestRevision)} }}; "
            + "Install-Release -ReleaseManifest $manifest";

        PowerShellResult result = RunPowerShell(["-NoProfile", "-Command", command], install);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("does not match", Flat(result), StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(install, "aspose-cli.exe")));
    }

    [Fact]
    public void InstallRelease_AcceptsMatchingReleaseManifestWithBuildMetadataArtifactVersion()
    {
        Requires.Windows();

        string install = Path.Combine(_root, "manifest-match-install");
        const string actualVersion = "3.0.0";
        string actualRevision = new('a', 40);
        string actualArtifactVersion = $"{actualVersion}+{actualRevision}";
        string package = CreateReleasePackageWithBuildMetadata("manifest-match-pkg", actualRevision);

        string script = Path.Combine(RepositoryPaths.Root, "install.ps1");
        string command =
            $". {PowerShellLiteral(script)} -PackageRoot {PowerShellLiteral(package)} -InstallDirectory {PowerShellLiteral(install)} -SkipPath -SkipSkills -SkipLicensePrompt; "
            + "$script:ScriptParameters = @{ PackageRoot = $PackageRoot; InstallDirectory = $InstallDirectory; SkipPath = $true; SkipSkills = $true; SkipLicensePrompt = $true }; "
            + $"function Invoke-VersionIdentity {{ param($Executable) [pscustomobject]@{{ cliVersion = {PowerShellLiteral(actualVersion)}; artifactVersion = {PowerShellLiteral(actualArtifactVersion)}; sourceRevision = {PowerShellLiteral(actualRevision)}; buildDirty = $false; enginePins = @([pscustomobject]@{{ product = 'cells'; engine = 'Aspose.Cells'; version = '26.12.0' }}) }} }}; "
            + $"$manifest = [pscustomobject]@{{ artifactVersion = {PowerShellLiteral(actualArtifactVersion)}; sourceRevision = {PowerShellLiteral(actualRevision)} }}; "
            + "Install-Release -ReleaseManifest $manifest";

        PowerShellResult result = RunPowerShell(["-NoProfile", "-Command", command], install);

        Assert.True(result.ExitCode == 0, result.StdErr + result.StdOut);
        Assert.True(File.Exists(Path.Combine(install, "aspose-cli.exe")));
    }

    private string CreateReleasePackageWithBuildMetadata(string folderName, string sourceRevision)
    {
        string package = CreatePackageWithExtraFile(folderName, "install.ps1", "# stub");
        string dummyHash = Convert.ToBase64String(new byte[64]);
        var buildMetadata = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["productId"] = Aspose.Cli.Sdk.DistributionInfo.Id,
            ["runtimeIdentifier"] = "win-x64",
            ["sourceRevision"] = sourceRevision,
            ["buildDirty"] = false,
            ["enginePackages"] = new JsonArray
            {
                new JsonObject
                {
                    ["product"] = "cells",
                    ["packageId"] = "Aspose.Cells",
                    ["version"] = "26.12.0",
                    ["contentHash"] = dummyHash,
                },
            },
        };
        File.WriteAllText(
            Path.Combine(package, "ASPOSE-CLI-BUILD.json"),
            buildMetadata.ToJsonString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        WriteSha256Sums(package);
        return package;
    }

    /// <summary>
    /// Creates a valid managed installation at <paramref name="install"/> that includes
    /// <c>install.ps1</c> in its verified payload manifest (and no <c>SHA256SUMS</c>),
    /// matching what a customer release installation contains on disk.
    /// </summary>
    private void PrepareInstalledCopyWithScript(string install)
    {
        _package.CopyInstallation(install);
        string scriptDestination = Path.Combine(install, "install.ps1");
        File.Copy(Path.Combine(RepositoryPaths.Root, "install.ps1"), scriptDestination, overwrite: true);

        string payloadPath = Path.Combine(install, ".aspose-cli-payload.json");
        JsonObject payload = JsonNode.Parse(File.ReadAllText(payloadPath, Encoding.UTF8))!.AsObject();
        JsonArray files = payload["files"]!.AsArray();
        files.Add(new JsonObject
        {
            ["path"] = "install.ps1",
            ["size"] = new FileInfo(scriptDestination).Length,
            ["sha256"] = FileHashes.Sha256(scriptDestination),
        });
        File.WriteAllText(payloadPath, payload.ToJsonString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string markerPath = Path.Combine(install, ".aspose-cli-install.json");
        JsonObject marker = JsonNode.Parse(File.ReadAllText(markerPath, Encoding.UTF8))!.AsObject();
        marker["payloadManifestSha256"] = FileHashes.Sha256(payloadPath);
        File.WriteAllText(markerPath, marker.ToJsonString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        Assert.False(File.Exists(Path.Combine(install, "SHA256SUMS")));
    }

    private string CreatePackageWithExtraFile(string folderName, string fileName, string content)
    {
        string package = Path.Combine(_root, folderName);
        Directory.CreateDirectory(package);
        foreach (string source in Directory.GetFiles(_package.Path))
        {
            string name = Path.GetFileName(source);
            if (name.Equals("SHA256SUMS", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            File.Copy(source, Path.Combine(package, name));
        }
        File.WriteAllText(Path.Combine(package, fileName), content, Encoding.UTF8);
        WriteSha256Sums(package);
        return package;
    }

    private static void WriteSha256Sums(string package)
    {
        string[] files = Directory.GetFiles(package)
            .Where(static path => !Path.GetFileName(path).Equals("SHA256SUMS", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToArray();
        File.WriteAllText(
            Path.Combine(package, "SHA256SUMS"),
            string.Join(
                Environment.NewLine,
                files.Select(static path => $"{FileHashes.Sha256(path)}  {Path.GetFileName(path)}"))
                + Environment.NewLine,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private PowerShellResult RunPowerShell(IReadOnlyList<string> arguments, string installDirectory)
    {
        var start = new ProcessStartInfo("powershell.exe")
        {
            WorkingDirectory = _root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            ErrorDialog = false,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        start.Environment["DOTNET_EnableCrashReport"] = "0";
        start.Environment["ASPOSE_CLI_CONFIG_DIR"] = Path.Combine(
            Path.GetDirectoryName(installDirectory)!,
            ".config-" + Path.GetFileName(installDirectory));

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TestDeadline.Hang))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"Installer blocked for {TestDeadline.Hang}; an interactive dialog may have been shown.");
        }
        Task.WaitAll(output, error);
        return new(process.ExitCode, output.Result, error.Result);
    }

    private static IDisposable GuardDefaultInstallLock()
    {
        string defaultInstall = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Aspose",
            "CLI");
        if (!Directory.Exists(defaultInstall))
        {
            return new NoOpDisposable();
        }

        string parent = Path.GetDirectoryName(defaultInstall)!;
        string key = Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes(defaultInstall.ToUpperInvariant())))[..16];
        string lockPath = Path.Combine(parent, $".aspose-cli-install-{key}.lock");
        bool existed = File.Exists(lockPath);
        var stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        return new LockGuard(stream, lockPath, deleteOnDispose: !existed);
    }

    private static string PowerShellLiteral(string value) =>
        "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string Flat(PowerShellResult result) =>
        (result.StdErr + result.StdOut).Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal);

    private static void DeleteDirectoryWithRetry(string root)
    {
        for (int attempt = 0; attempt != 50; attempt++)
        {
            try
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
                return;
            }
            catch (IOException) when (attempt != 49)
            {
                Thread.Sleep(100);
            }
            catch (UnauthorizedAccessException) when (attempt != 49)
            {
                Thread.Sleep(100);
            }
        }
    }

    private sealed record PowerShellResult(int ExitCode, string StdOut, string StdErr);

    private sealed class NoOpDisposable : IDisposable
    {
        public void Dispose()
        {
        }
    }

    private sealed class LockGuard(FileStream stream, string lockPath, bool deleteOnDispose) : IDisposable
    {
        public void Dispose()
        {
            stream.Dispose();
            if (deleteOnDispose)
            {
                try { File.Delete(lockPath); }
                catch (IOException) { }
            }
        }
    }
}
