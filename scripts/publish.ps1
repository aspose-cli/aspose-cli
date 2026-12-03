<#
.SYNOPSIS
Publishes the Aspose CLI and scans its artifacts.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',

    [string] $RuntimeIdentifier,

    [string] $OutputRoot,

    [switch] $RequireClean
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'release-common.ps1')
. (Join-Path $PSScriptRoot 'release-notices.ps1')

$layoutResolver = Join-Path $PSScriptRoot 'resolve-project-layout.ps1'
$generator = Join-Path $PSScriptRoot 'generate-product-catalog.ps1'
$layout = & $layoutResolver -RepositoryRoot $repoRoot
$provenance = Get-RepositoryProvenance `
    -RepositoryRoot $repoRoot
if ($RequireClean -and $provenance.BuildDirty) {
    throw "Release packaging requires a clean project tree: $($provenance.DirtyDetails -join '; ')"
}
$productCatalog = Get-Content -LiteralPath $layout.CatalogPath -Raw | ConvertFrom-Json
$productCount = @($productCatalog.products).Count
$customerPublish = -not [string]::IsNullOrWhiteSpace($RuntimeIdentifier)
if ($customerPublish) {
    [xml] $launcherProject = Get-Content -LiteralPath $layout.LauncherProject -Raw
    $supportedRuntimeIdentifiers = @(
        $launcherProject.Project.PropertyGroup |
            ForEach-Object { [string] $_.RuntimeIdentifiers } |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            ForEach-Object { $_ -split ';' } |
            ForEach-Object { $_.Trim() } |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
    )
    if ($RuntimeIdentifier -notin $supportedRuntimeIdentifiers) {
        throw "Runtime '$RuntimeIdentifier' is not verified for every product. Supported customer runtimes: $($supportedRuntimeIdentifiers -join ', ')."
    }
}
$publishFlavor = if ([string]::IsNullOrWhiteSpace($RuntimeIdentifier)) {
    'portable'
}
else {
    $RuntimeIdentifier
}
$defaultOutput = Join-Path $repoRoot "artifacts/publish/$publishFlavor"
$publishRoot = [IO.Path]::GetFullPath(
    $(if ([string]::IsNullOrWhiteSpace($OutputRoot)) { $defaultOutput } else { $OutputRoot }))
$allowedRoot = [IO.Path]::GetFullPath(
    (Join-Path $repoRoot "artifacts/publish"))
[void](Get-ArtifactRelativePath -Root $allowedRoot -Path $publishRoot)

& $generator `
    -Check `
    -RepositoryRoot $repoRoot

$restoreArguments = @(
    'restore'
    $layout.LauncherProject
    '--locked-mode'
    '--nologo'
)
# dotnet takes its SDK from the global.json above the current directory, so it runs in the
# repository root wherever this script is run from.
Push-Location -LiteralPath $repoRoot
try { & dotnet @restoreArguments } finally { Pop-Location }
if ($LASTEXITCODE -ne 0) {
    throw "Locked restore failed with exit code $LASTEXITCODE. Run scripts/sync.ps1 after dependency changes."
}

# Existing output is deleted only after its sibling ownership marker proves this build owns it.
Initialize-OwnedArtifactDirectory $publishRoot $allowedRoot 'publish'
$launcherAssets = Join-Path (Split-Path -Parent $layout.LauncherProject) 'obj/project.assets.json'
$runtimePackLock = Join-Path $repoRoot 'eng/runtime-packs.lock.json'
Assert-RuntimePackLock -AssetsPath $launcherAssets -LockPath $runtimePackLock
# The notices follow the dependency manifest that ships. A single-file publish embeds it in the
# bundle, so name the file the bundler reads; otherwise it is published beside the executable.
$dependencyManifest = if ($customerPublish) { "$publishRoot.deps.json" } else { Join-Path $publishRoot $layout.Names.DependencyManifestName }

$publishArguments = @(
    'publish'
    $layout.LauncherProject
    '--configuration'
    $Configuration
    '--no-restore'
    '--nologo'
    '--output'
    $publishRoot
    '--self-contained'
    $(if ($customerPublish) { 'true' } else { 'false' })
    "-p:SourceRevision=$($provenance.SourceRevision)"
    "-p:BuildDirty=$($provenance.BuildDirty.ToString().ToLowerInvariant())"
    "-p:SourceRevisionId=$($provenance.SourceRevision)"
    "-p:RepositoryCommit=$($provenance.SourceRevision)"
)
if ($customerPublish) {
    $publishArguments += @(
        '--runtime'
        $RuntimeIdentifier
        "-p:AsposeCliPublishRuntimeIdentifier=$RuntimeIdentifier"
        "-p:PublishDepsFilePath=$dependencyManifest"
        # Managed code is bundled into the executable; native libraries ship beside it and load
        # from the installation directory, never extracted to a temporary directory first.
        '-p:PublishSingleFile=true'
        '-p:EnableCompressionInSingleFile=true'
        '-p:PublishTrimmed=false'
        '-p:DebugType=None'
        '-p:DebugSymbols=false'
    )
}
Push-Location -LiteralPath $repoRoot
try { & dotnet @publishArguments } finally { Pop-Location }
if ($LASTEXITCODE -ne 0) {
    throw "Publish failed with exit code $LASTEXITCODE."
}

if ($customerPublish) {
    # Project and package references can copy API documentation and debug
    # symbols even when the entry project disables them. They are not runtime
    # dependencies and would defeat the single-file customer contract.
    Get-ChildItem -LiteralPath $publishRoot -File |
        Where-Object { $_.Extension -in @('.pdb', '.xml') } |
        Remove-Item -Force
}

$buildManifest = [ordered]@{
    schemaVersion = 1
    productId = [string]$layout.Identity.id
    runtimeIdentifier = $publishFlavor
    sourceRevision = $provenance.SourceRevision
    buildDirty = [bool]$provenance.BuildDirty
    enginePackages = @($provenance.EnginePackages)
}
Write-StableJson (Join-Path $publishRoot $script:BuildManifestName) $buildManifest

[xml] $buildDefaults = Get-Content -LiteralPath (Join-Path $repoRoot 'Directory.Build.props') -Raw
if (-not (Test-Path -LiteralPath $dependencyManifest -PathType Leaf)) {
    throw "The published dependency manifest is missing: $dependencyManifest"
}
$noticeFiles = @(Write-ReleaseNotices -RepositoryRoot $repoRoot -OutputRoot $publishRoot `
    -DependenciesPath $dependencyManifest `
    -AssetsPath $launcherAssets `
    -PackagesLockPath (Join-Path (Split-Path -Parent $layout.LauncherProject) 'packages.lock.json') `
    -RuntimePacksLockPath $runtimePackLock)

$publishedFiles = @(Get-ChildItem -LiteralPath $publishRoot -File -Recurse)
$relativeFileNames = @(
    $publishedFiles |
        ForEach-Object {
            Get-ArtifactRelativePath -Root $publishRoot -Path $_.FullName
        }
)
$contamination = @(
    $publishedFiles |
        Where-Object {
            $_.Name.IndexOf('.foss', [StringComparison]::OrdinalIgnoreCase) -ge 0 -or
            $_.Name -ieq 'Aspose.Foundation.dll'
        } |
        ForEach-Object FullName
)
if ($contamination.Count -ne 0) {
    throw "Commercial publish contains FOSS artifacts: $($contamination -join ', ')."
}

if ($customerPublish) {
    $executableName = if ($RuntimeIdentifier.StartsWith('win-', [StringComparison]::Ordinal)) {
        [string]$layout.Names.ExecutableName
    }
    else {
        [string]$layout.Identity.commandName
    }
    # The native libraries the engines load, beside the executable: the Slides drawing library
    # (which needs the Visual C++ runtime) and SkiaSharp's.
    $nativeLibraries = @('aspose.slides.drawing.capi_vc14x64.dll', 'libSkiaSharp.dll')
    $requiredCustomerFiles = @($executableName, $script:BuildManifestName) + $nativeLibraries + $noticeFiles
    $missingCustomerFiles = @(
        $requiredCustomerFiles |
            Where-Object { $_ -cnotin $relativeFileNames }
    )
    if ($missingCustomerFiles.Count -ne 0) {
        throw "Customer publish is missing required files: $($missingCustomerFiles -join ', ')."
    }
    $unexpectedCustomerFiles = @(
        $relativeFileNames |
            Where-Object { $_ -cnotin $requiredCustomerFiles }
    )
    if ($unexpectedCustomerFiles.Count -ne 0) {
        throw "Customer publish contains unexpected loose files: $($unexpectedCustomerFiles -join ', ')."
    }

    $executable = Join-Path $publishRoot $executableName
    # Every invocation starts a process, so the launcher's own assemblies ship precompiled
    # (ReadyToRun); the document engines stay IL, which keeps them out of the package size.
    $bundled = @(Get-BundledAssemblyCode -Executable $executable)
    $selfExtracting = @($bundled | Where-Object Code -ceq 'Native' | ForEach-Object Name)
    if ($selfExtracting.Count -ne 0) {
        throw "Customer executable bundles native libraries that it would extract to a temporary directory: $($selfExtracting -join ', ')."
    }
    $ownAssembly = {
        param($name)
        $name -ceq [string]$layout.Identity.commandName -or
            $name -ceq 'System.CommandLine' -or
            $name.StartsWith('Aspose.Cli.', [StringComparison]::Ordinal)
    }
    $own = @($bundled | Where-Object { & $ownAssembly $_.Name })
    $engines = @($bundled | Where-Object { $_.Name.StartsWith('Aspose.', [StringComparison]::Ordinal) -and -not (& $ownAssembly $_.Name) })
    $notPrecompiled = @($own | Where-Object Code -cne 'R2R' | ForEach-Object Name)
    $precompiledEngines = @($engines | Where-Object Code -cne 'IL' | ForEach-Object Name)
    if ($own.Count -lt 3 -or $engines.Count -lt $productCount) {
        throw "Customer executable bundles $($own.Count) own and $($engines.Count) engine assemblies; expected the launcher, host and SDK and one engine per product."
    }
    if ($notPrecompiled.Count -ne 0) {
        throw "Customer executable bundles own assemblies without ReadyToRun code: $($notPrecompiled -join ', ')."
    }
    if ($precompiledEngines.Count -ne 0) {
        throw "Customer executable bundles document engines with ReadyToRun code: $($precompiledEngines -join ', ')."
    }

    & $executable --version | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Published executable failed --version with exit code $LASTEXITCODE."
    }
    $identityText = & $executable --version --output-format json
    if ($LASTEXITCODE -ne 0) {
        throw "Published executable failed --version --output-format json with exit code $LASTEXITCODE."
    }
    $identity = ($identityText -join [Environment]::NewLine) | ConvertFrom-Json
    $declaredVersion = $buildDefaults.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
    if ($identity.cliVersion -cne $declaredVersion) {
        throw "Published version '$($identity.cliVersion)' does not match declared version '$declaredVersion'."
    }
    if ($identity.sourceRevision -cne $provenance.SourceRevision -or
        [bool]$identity.buildDirty -ne [bool]$provenance.BuildDirty) {
        throw 'Published executable provenance does not match the captured repository provenance.'
    }
    $skillsText = & $executable skill list --output-format json
    if ($LASTEXITCODE -ne 0) {
        throw "Published executable failed skill discovery with exit code $LASTEXITCODE."
    }
    $skills = ($skillsText -join [Environment]::NewLine) | ConvertFrom-Json
    # One Skill per active product, plus the Host's platform Skill.
    $platformSkill = [string]$layout.Identity.id + '-platform'
    if (@($skills.skills).Count -ne $productCount + 1 -or $platformSkill -cnotin @($skills.skills.name)) {
        throw "Published executable reports $(@($skills.skills).Count) Skills, expected $($productCount + 1) including $platformSkill."
    }
}

$kind = if ($customerPublish) { "self-contained $RuntimeIdentifier customer" } else { 'framework-dependent portable' }
Write-Host "$([char]::ToUpperInvariant($kind[0]) + $kind.Substring(1)) publish at $($provenance.SourceRevision) passed artifact isolation checks: $publishRoot"
