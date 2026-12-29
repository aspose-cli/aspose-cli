<#
.SYNOPSIS
Builds the repository once and runs the catalog test projects at one of four scopes.

.DESCRIPTION
Tests marked [Category(Installer)] or [Category(Slow)] are left out of the fast feedback loop:

- Fast (default) runs every unmarked test.
- Changed runs the unmarked tests of only the test projects a change reaches, plus
  tests/Aspose.Cli.Tests (the architecture and contract tests). Every test project runs the
  composed launcher through the TestKit, so a change under src/ or to the TestKit reaches every
  test project, a change inside a test project reaches that project, a repository file that a
  test project lists as a RepositoryInput item (such as README.md) reaches that project, other
  documentation and repository metadata (*.md, .github/, LICENSE*, .gitignore, .gitattributes,
  as scripts/documentation-paths.json lists them) reach nothing, and any other change (build
  inputs, .editorconfig, whose analyzer severities are build input, eng/, scripts/, install.ps1)
  reaches every project. Pull-request CI uses it; master pushes run Fast.
- Affected adds the Slow tests of the projects a change reaches: a change under src/
  or to the TestKit adds them to every test project, a change inside a test project to that
  project, and a change to a RepositoryInput to the test projects that list it. Installer inputs
  add the installer tests, other documentation adds nothing, and any other change (build inputs,
  eng/, scripts/) runs everything.
- Full runs every test with a required license, including the reproductions of known SDK
  defects. Run it before a release and after an SDK update.

Changed and Affected read the change against the merge base of -Base and HEAD, including
uncommitted and untracked files.

A test project whose every test carries one category declares it as its TestProjectCategory
property (tests/Aspose.Cli.Installer.Tests holds only Installer tests); a run starts that project
only when its scope runs that category.

-Plan lists the test projects the scope starts, with their filters, and stops before building.

-TestProject narrows the run and build to the named test projects (such as Aspose.Cli.Tests)
among the ones the scope starts, plus the launcher and any category-only projects of the scope;
a named project that the scope leaves out is skipped as usual. The category-only projects of the
scope are still checked, so a run split by -TestProject makes every check of the whole run. CI
plans the scope once and runs each project in its own job without rebuilding unrelated test
projects.

Test projects run one at a time, each with its log beside its TRX result, so the machine stays
usable during a run; -TestThreads and -BuildParallelism raise or lower the defaults. Prerequisites
are checked first: PowerShell 7.4 (tests start pwsh.exe from PATH), and only when the scope needs
them Windows PowerShell 5.1 (the customer installer's runtime) and the license.

Skipped tests are listed after the run, with licensed cases called out, and so is every test
without a category that ran longer than the slow-test limit, $slowTestSeconds below, the one
place that limit is stated.

-CiLike runs the tests the way the CI runner does, to reproduce locally a failure that only CI
sees. The test processes it starts, and the processes they start, get:

- no license: ASPOSE_CLI_TEST_LICENSE_PATH, the only license source of a test run, is removed,
  so the commercial SDKs run in evaluation mode and the licensed cases are skipped;
- the en-US culture of the runner: a startup hook, compiled into the run's results directory,
  sets the current culture and UI culture of every .NET process before its code runs. The
  Windows user locale itself is unchanged, so native code that reads it, and Windows PowerShell
  5.1, still see the machine's locale;
- DOTNET_TieredCompilation=0, so methods are compiled fully optimized from the start, with the
  inlining that hides stack frames on a busy runner.

The caller's environment is left unchanged, and -CiLike combines with Fast, Changed and Affected.
Full requires a license, which CI never has, so it rejects -CiLike.
#>
[CmdletBinding()]
param(
    [ValidateSet('Fast', 'Changed', 'Affected', 'Full')]
    [string] $Scope = 'Fast',

    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    # Changed and Affected: the git ref whose merge base with HEAD the change is measured from.
    [string] $Base = 'master',

    [switch] $NoBuild,

    # Lists the test projects the scope starts, with their filters, without building or running them.
    [switch] $Plan,

    # Runs only these test projects, by name, of the ones the scope starts.
    [string[]] $TestProject,

    # Runs the tests without a license, under en-US and without tiered compilation, as on CI.
    [switch] $CiLike,

    # The MSBuild node count of the build.
    [ValidateRange(1, 256)]
    [int] $BuildParallelism = [Math]::Min(6, [Environment]::ProcessorCount),

    # The xUnit threads of each test project.
    [ValidateRange(1, 256)]
    [int] $TestThreads = [Math]::Min(6, [int][Math]::Ceiling([Environment]::ProcessorCount * 1.5)),

    # A test that stays silent this long is reported with its name and a mini dump.
    [string] $HangTimeout = '15m'
)

$ErrorActionPreference = 'Stop'
if ($CiLike -and $Scope -eq 'Full') {
    throw 'The Full scope requires a license, which CI never has, so it cannot run with -CiLike. Run -CiLike with Fast, Changed or Affected.'
}
$repoRoot = Split-Path -Parent $PSScriptRoot
$generator = Join-Path $PSScriptRoot 'generate-product-catalog.ps1'
$layoutResolver = Join-Path $PSScriptRoot 'resolve-project-layout.ps1'
$layout = & $layoutResolver  -RepositoryRoot $repoRoot
$solution = $layout.SolutionPath
$executableName = if ($env:OS -eq 'Windows_NT') {
    [string]$layout.Names.ExecutableName
}
else {
    [string]$layout.Identity.commandName
}
$builtExecutable = Join-Path $layout.SourceRoot (
    "Aspose.Cli/bin/$Configuration/net10.0/$executableName")
$env:ASPOSE_CLI_TEST_EXECUTABLE = $builtExecutable

$categories = @('Installer', 'Slow')
# The slow-test limit: an uncategorized test that runs longer is reported to be marked Slow.
$slowTestSeconds = 10
# The customer installer tests and their inputs.
$installerInputs = @('install.ps1', 'scripts/install-local.ps1', 'tests/Aspose.Cli.Installer.Tests/')

$testKit = Join-Path $layout.TestRoot 'Aspose.Cli.TestKit/Aspose.Cli.TestKit.csproj'
$testProjects = @(
    Get-ChildItem -LiteralPath $layout.TestRoot -Recurse -Filter '*.csproj' -File |
        Where-Object { $_.FullName -ne (Resolve-Path -LiteralPath $testKit).Path } |
        ForEach-Object FullName
) | Sort-Object
if ($testProjects.Count -eq 0) {
    throw "No test projects were found."
}

function ConvertTo-RepositoryPath {
    param([Parameter(Mandatory)][string] $Path)
    return [IO.Path]::GetRelativePath($repoRoot, $Path).Replace('\', '/')
}

# The directories whose changes reach each test project: every test project references the TestKit,
# whose CliRunner runs the launcher, and the launcher composes every source project, so src/ and
# the TestKit reach every test project; a test project's own directory reaches only that project.
function Get-TestProjectScopes {
    $shared = @(
        (ConvertTo-RepositoryPath $layout.SourceRoot) + '/'
        (ConvertTo-RepositoryPath (Split-Path -Parent $testKit)) + '/'
    )
    $scopes = @{}
    foreach ($project in $testProjects) {
        $scopes[$project] = @($shared) + @((ConvertTo-RepositoryPath (Split-Path -Parent $project)) + '/')
    }
    return $scopes
}

function Test-PathPrefix {
    param([string] $Path, [string[]] $Prefixes)
    foreach ($prefix in $Prefixes) {
        if ($Path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

function Get-ChangedPaths {
    $mergeBase = & git -C $repoRoot merge-base $Base HEAD
    if ($LASTEXITCODE -ne 0) { throw "The merge base with '$Base' could not be found; pass -Base with an existing branch." }
    $tracked = & git -C $repoRoot diff --name-only --no-renames $mergeBase
    if ($LASTEXITCODE -ne 0) { throw "The change since '$Base' could not be listed." }
    $untracked = & git -C $repoRoot ls-files --others --exclude-standard
    if ($LASTEXITCODE -ne 0) { throw 'Untracked files could not be listed.' }
    return @(@($tracked) + @($untracked) | Where-Object { $_ } | Sort-Object -Unique)
}

# The given paths that are documentation and repository metadata outside the projects, which reach
# only the test projects that list them as a RepositoryInput (scripts/documentation-paths.json).
function Get-DocumentationPaths {
    param([string[]] $Paths)
    $documentation = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($path in @(& (Join-Path $PSScriptRoot 'documentation-paths.ps1') -Path $Paths)) { [void]$documentation.Add($path) }
    return , $documentation
}

# The repository files outside the projects that each test project reads, from its RepositoryInput items.
function Get-TestProjectInputs {
    $inputs = @{}
    foreach ($project in $testProjects) {
        $inputs[$project] = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        [xml] $xml = [IO.File]::ReadAllText($project)
        foreach ($item in @($xml.SelectNodes('//RepositoryInput'))) {
            $path = [IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $project) ([string]$item.Include)))
            if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
                throw "$(ConvertTo-RepositoryPath $project) lists a RepositoryInput that does not exist: $(ConvertTo-RepositoryPath $path)"
            }
            [void]$inputs[$project].Add((ConvertTo-RepositoryPath $path))
        }
    }
    return $inputs
}

# The test projects this run starts, and the categories each runs besides its unmarked tests.
$selected = $testProjects
$included = @{}
foreach ($project in $testProjects) {
    $included[$project] = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
}
switch ($Scope) {
    'Full' {
        foreach ($project in $testProjects) { $included[$project].UnionWith([string[]]$categories) }
    }
    'Changed' {
        $architectureTests = [IO.Path]::GetFullPath((Join-Path $layout.TestRoot 'Aspose.Cli.Tests/Aspose.Cli.Tests.csproj'))
        if (-not ($testProjects -contains $architectureTests)) { throw "The architecture test project is missing: $architectureTests" }
        $scopes = Get-TestProjectScopes
        $inputs = Get-TestProjectInputs
        $projectDirectories = @($scopes.Values | ForEach-Object { $_ } | Sort-Object -Unique)
        $changed = Get-ChangedPaths
        $documentation = Get-DocumentationPaths $changed
        $reached = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        [void]$reached.Add($architectureTests)
        foreach ($path in $changed) {
            foreach ($project in $testProjects) {
                if ((Test-PathPrefix $path $scopes[$project]) -or $inputs[$project].Contains($path)) { [void]$reached.Add($project) }
            }
            if (-not (Test-PathPrefix $path $projectDirectories) -and -not $documentation.Contains($path)) {
                $reached.UnionWith([string[]]$testProjects)
            }
        }
        $selected = @($testProjects | Where-Object { $reached.Contains($_) })
        Write-Host "CHANGED $($changed.Count) changed path(s) since the merge base with $Base; running $($selected.Count) of $($testProjects.Count) test project(s)."
        foreach ($project in $testProjects | Where-Object { -not $reached.Contains($_) }) {
            Write-Host "SKIP $([IO.Path]::GetFileNameWithoutExtension($project)) (not reached by the change)"
        }
    }
    'Affected' {
        $scopes = Get-TestProjectScopes
        $inputs = Get-TestProjectInputs
        $projectDirectories = @($scopes.Values | ForEach-Object { $_ } | Sort-Object -Unique)
        $changed = Get-ChangedPaths
        $documentation = Get-DocumentationPaths $changed
        foreach ($path in $changed) {
            $installerInput = Test-PathPrefix $path $installerInputs
            if ($installerInput) {
                foreach ($project in $testProjects) { [void]$included[$project].Add('Installer') }
            }
            foreach ($project in $testProjects) {
                if ((Test-PathPrefix $path $scopes[$project]) -or $inputs[$project].Contains($path)) { $included[$project].UnionWith([string[]]@('Slow')) }
            }
            if (-not (Test-PathPrefix $path $projectDirectories) -and -not $installerInput -and -not $documentation.Contains($path)) {
                foreach ($project in $testProjects) { $included[$project].UnionWith([string[]]$categories) }
            }
        }
        Write-Host "AFFECTED $($changed.Count) changed path(s) since the merge base with $Base."
    }
}

# The category each test project declares that all its tests carry, or null (TestProjectCategory).
function Get-TestProjectCategory {
    param([Parameter(Mandatory)][string] $Project)
    [xml] $xml = [IO.File]::ReadAllText($Project)
    $category = @($xml.SelectNodes('//TestProjectCategory') | ForEach-Object { $_.InnerText.Trim() })
    if ($category.Count -eq 0) { return $null }
    if ($category.Count -ne 1 -or $category[0] -notin $categories) {
        throw "$(ConvertTo-RepositoryPath $Project) declares TestProjectCategory '$($category -join ', ')'; name one of: $($categories -join ', ')."
    }
    return $category[0]
}

# A project whose every test carries a category this scope leaves out would run no test. After
# the build, such a project is checked to hold no test without its category, which this scope
# would otherwise never run.
$categoryOnly = @{}
foreach ($project in @($selected)) {
    $category = Get-TestProjectCategory $project
    if ($null -ne $category -and -not $included[$project].Contains($category)) {
        $selected = @($selected | Where-Object { $_ -ne $project })
        $categoryOnly[$project] = $category
        Write-Host "SKIP $([IO.Path]::GetFileNameWithoutExtension($project)) (its tests are all $category tests, which the $Scope scope leaves out)"
    }
}

# -TestProject narrows only the projects that run: every run still checks the category-only
# projects of its scope, so the CI jobs that a run is split into each make the checks it makes.
if ($PSBoundParameters.ContainsKey('TestProject')) {
    $projectNames = @($testProjects | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) })
    $unknown = @($TestProject | Where-Object { $_ -notin $projectNames })
    if ($unknown.Count -ne 0) {
        throw "-TestProject names no test project: $($unknown -join ', '). Name one of: $($projectNames -join ', ')."
    }
    foreach ($candidate in @($selected)) {
        $name = [IO.Path]::GetFileNameWithoutExtension($candidate)
        if ($name -notin $TestProject) {
            $selected = @($selected | Where-Object { $_ -ne $candidate })
            Write-Host "SKIP $name (not named by -TestProject)"
        }
    }
}

function Get-ProjectFilter {
    param([Parameter(Mandatory)][string] $Project)
    $excluded = @($categories | Where-Object { -not $included[$Project].Contains($_) })
    if ($excluded.Count -eq 0) { return $null }
    return ($excluded | ForEach-Object { "Category!=$_" }) -join '&'
}

foreach ($project in $selected) {
    $filter = Get-ProjectFilter $project
    Write-Host "TEST $([IO.Path]::GetFileNameWithoutExtension($project)) $(if ($null -eq $filter) { '(all tests)' } else { "($filter)" })"
}
if ($Plan) {
    return
}
if ($selected.Count -eq 0 -and $categoryOnly.Count -eq 0) {
    Write-Host "PASS $Scope scope: no test project to run."
    return
}

$runsInstaller = @($selected | Where-Object { $included[$_].Contains('Installer') }).Count -ne 0
$requireLicense = $Scope -eq 'Full'

$missing = @()
if ($PSVersionTable.PSVersion -lt [version]'7.4') {
    $missing += "PowerShell 7.4 or later must run this script (current: $($PSVersionTable.PSVersion)). Install it from https://aka.ms/powershell and run: pwsh ./scripts/test.ps1"
}
$pwshName = if ($env:OS -eq 'Windows_NT') { 'pwsh.exe' } else { 'pwsh' }
if ($null -eq (Get-Command $pwshName -CommandType Application -ErrorAction SilentlyContinue)) {
    $missing += "Tests start $pwshName from PATH, but it was not found. Add the PowerShell 7 installation directory to PATH."
}
if ($runsInstaller -and $env:OS -eq 'Windows_NT') {
    $windowsPowerShell = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::System)) 'WindowsPowerShell\v1.0\powershell.exe'
    if (-not (Test-Path -LiteralPath $windowsPowerShell -PathType Leaf)) {
        $missing += "Installer tests need Windows PowerShell 5.1 at $windowsPowerShell."
    }
}
$licenseVariable = 'ASPOSE_CLI_TEST_LICENSE_PATH'
$licensePath = [Environment]::GetEnvironmentVariable($licenseVariable)
if ($requireLicense -and ([string]::IsNullOrWhiteSpace($licensePath) -or -not (Test-Path -LiteralPath $licensePath -PathType Leaf))) {
    $missing += 'The Full scope needs ASPOSE_CLI_TEST_LICENSE_PATH to name an existing commercial license file.'
}
if ($CiLike) {
    # The culture hook is compiled by this PowerShell against its own runtime, and every test
    # process loads it: a runtime newer than the tests' target framework would make them fail to load it.
    [xml] $buildProps = [IO.File]::ReadAllText((Join-Path $repoRoot 'Directory.Build.props'))
    $targetFramework = [string]@($buildProps.Project.PropertyGroup.TargetFramework | Where-Object { $_ })[0]
    if ($targetFramework -notmatch '^net(\d+)\.\d+$') { throw "Directory.Build.props declares no netN.M TargetFramework: '$targetFramework'." }
    $targetMajor = [int]$Matches[1]
    $hookRuntimeMajor = [Environment]::Version.Major
    if ($hookRuntimeMajor -gt $targetMajor) {
        $missing += "-CiLike compiles its culture hook against this PowerShell's .NET $([Environment]::Version), which the $targetFramework test processes cannot load. Run the script with a PowerShell on .NET $targetMajor or earlier."
    }
}
if ($missing.Count -ne 0) {
    throw "Test prerequisites are missing:$([Environment]::NewLine)- $($missing -join "$([Environment]::NewLine)- ")"
}

& $generator `
    -Check `
    -RepositoryRoot $repoRoot

$targetedBuild = $PSBoundParameters.ContainsKey('TestProject')
if (-not $NoBuild) {
    # Every test project runs the composed launcher through the TestKit, and category-only
    # projects are listed with --no-build; narrow -TestProject builds to only those targets
    # instead of compiling every other test project in the solution.
    $buildTargets = if ($targetedBuild) {
        @($layout.LauncherProject) + @($selected) + @($categoryOnly.Keys) |
            Select-Object -Unique
    }
    else {
        @($solution)
    }

    foreach ($target in $buildTargets) {
        & dotnet restore $target `
            --locked-mode `
            --nologo
        if ($LASTEXITCODE -ne 0) {
            throw "Locked restore failed for $(ConvertTo-RepositoryPath $target) with exit code $LASTEXITCODE. Run scripts/sync.ps1 after dependency changes."
        }
    }
    foreach ($target in $buildTargets) {
        & dotnet build $target `
            --configuration $Configuration `
            --no-restore `
            --nologo `
            "-m:$BuildParallelism"
        if ($LASTEXITCODE -ne 0) {
            throw "Build failed for $(ConvertTo-RepositoryPath $target) with exit code $LASTEXITCODE."
        }
    }
}

if (-not (Test-Path -LiteralPath $builtExecutable -PathType Leaf)) {
    throw "The CLI executable does not exist: $builtExecutable"
}

foreach ($project in $categoryOnly.Keys) {
    $category = $categoryOnly[$project]
    $listing = & dotnet test $project --configuration $Configuration --no-build --no-restore --nologo `
        --list-tests --filter "Category!=$category" 2>&1
    if ($LASTEXITCODE -ne 0) { throw "The tests of $(ConvertTo-RepositoryPath $project) could not be listed:$([Environment]::NewLine)$($listing -join [Environment]::NewLine)" }
    $uncategorized = @($listing | Where-Object { $_ -match '^ {4}\S' } | ForEach-Object { $_.Trim() })
    if ($uncategorized.Count -ne 0) {
        throw "$(ConvertTo-RepositoryPath $project) declares TestProjectCategory $category, but these tests do not carry [Category(TestCategory.$category)], so the $Scope scope would never run them:$([Environment]::NewLine)- $($uncategorized -join "$([Environment]::NewLine)- ")"
    }
}
if ($selected.Count -eq 0) {
    Write-Host "PASS $Scope scope: no test project to run besides the category-only checks."
    return
}

# Starts dotnet with its output copied to a log file.
function Start-Dotnet {
    param(
        [Parameter(Mandatory)][string[]] $Arguments,
        [Parameter(Mandatory)][string] $LogFile,
        [hashtable] $Environment = @{}
    )
    $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    # A null value removes the variable from the started process only.
    foreach ($name in $Environment.Keys) {
        if ($null -eq $Environment[$name]) { [void]$start.Environment.Remove($name) }
        else { $start.Environment[$name] = $Environment[$name] }
    }
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    [IO.Directory]::CreateDirectory((Split-Path -Parent $LogFile)) | Out-Null
    $process = [Diagnostics.Process]::Start($start)
    $output = [IO.File]::Create($LogFile)
    $errors = [IO.File]::Create($LogFile + '.err')
    return [pscustomobject]@{
        Process = $process
        LogFile = $LogFile
        Files = @($output, $errors)
        Copies = @($process.StandardOutput.BaseStream.CopyToAsync($output), $process.StandardError.BaseStream.CopyToAsync($errors))
    }
}

function Complete-Dotnet {
    param([Parameter(Mandatory)] $Run)
    $Run.Process.WaitForExit()
    [Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]$Run.Copies)
    foreach ($file in $Run.Files) { $file.Dispose() }
    $errorText = [IO.File]::ReadAllText($Run.LogFile + '.err')
    Remove-Item -LiteralPath ($Run.LogFile + '.err')
    if ($errorText.Length -ne 0) { [IO.File]::AppendAllText($Run.LogFile, $errorText) }
    return $Run.Process.ExitCode
}

function Read-Trx {
    param([Parameter(Mandatory)][string] $ResultsFile)
    [xml] $trx = [IO.File]::ReadAllText($ResultsFile)
    $namespace = [Xml.XmlNamespaceManager]::new($trx.NameTable)
    $namespace.AddNamespace('t', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
    foreach ($result in @($trx.SelectNodes('//t:UnitTestResult', $namespace))) {
        $reason = $result.SelectSingleNode('t:Output/t:ErrorInfo/t:Message', $namespace)
        if ($null -eq $reason) { $reason = $result.SelectSingleNode('t:Output/t:StdOut', $namespace) }
        [pscustomobject]@{
            Name = [string]$result.testName
            Outcome = [string]$result.outcome
            Seconds = $(if ($result.duration) { [TimeSpan]::Parse($result.duration).TotalSeconds } else { 0 })
            Reason = $(if ($null -eq $reason) { '' } else { $reason.InnerText.Trim() })
        }
    }
}

$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '-' + [Guid]::NewGuid().ToString('N')
$resultsRoot = Join-Path $repoRoot "artifacts/TestResults/$runId"
$markedFilter = ($categories | ForEach-Object { "Category=$_" }) -join '|'
$testEnvironment = @{}
$ciArguments = @()
if ($CiLike) {
    # The startup hook gives every .NET process of the run the runner's culture, which the test
    # hosts compute with (the CLI pins en-US itself at startup); the Windows user locale has no
    # per-process override, and no runtime variable sets the culture.
    $cultureHook = Join-Path $resultsRoot 'ci-like/CiLikeCulture.dll'
    [IO.Directory]::CreateDirectory((Split-Path -Parent $cultureHook)) | Out-Null
    Add-Type -OutputAssembly $cultureHook -OutputType Library -TypeDefinition @'
using System.Globalization;

internal static class StartupHook
{
    public static void Initialize()
    {
        CultureInfo culture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
'@
    # The license is removed from the whole test process tree; the culture hook and the
    # compilation mode reach only the test hosts and the processes they start, so dotnet
    # test itself keeps its usual speed.
    $testEnvironment[$licenseVariable] = $null
    $ciArguments = @('--environment', 'DOTNET_TieredCompilation=0', '--environment', "DOTNET_STARTUP_HOOKS=$cultureHook")
    Write-Host 'CI-LIKE tests run as on the CI runner: no license, en-US culture, DOTNET_TieredCompilation=0.'
}
function Start-TestProject {
    param([Parameter(Mandatory)][string] $Project)
    $projectName = [IO.Path]::GetFileNameWithoutExtension($Project)
    $resultsDirectory = Join-Path $resultsRoot $projectName
    $filter = Get-ProjectFilter $Project
    $arguments = @(
        'test', $Project,
        '--configuration', $Configuration,
        '--no-build', '--no-restore', '--nologo',
        # A test host that crashes leaves a Sequence_*.xml under the results directory, which lists
        # the tests it ran and marks those it did not finish Completed="False".
        '--blame-hang-timeout', $HangTimeout,
        '--blame-hang-dump-type', 'mini',
        '--logger', 'trx;LogFileName=results.trx',
        '--results-directory', $resultsDirectory) + $ciArguments
    if ($null -ne $filter) { $arguments += @('--filter', $filter) }
    $arguments += @('--', "xUnit.MaxParallelThreads=$TestThreads")
    $test = Start-Dotnet $arguments (Join-Path $resultsDirectory 'test.log') ($testEnvironment + @{ ASPOSE_CLI_TEST_ARTIFACTS = $resultsDirectory })
    # A project that runs marked tests lists them, so the slow-test report can leave them out.
    $listing = if ($included[$Project].Count -eq 0) { $null } else {
        Start-Dotnet @('test', $Project, '--configuration', $Configuration, '--no-build', '--no-restore', '--nologo',
            '--list-tests', '--filter', $markedFilter) (Join-Path $resultsDirectory 'marked.log') $testEnvironment
    }
    [pscustomobject]@{
        Name = $projectName
        Project = $Project
        ResultsFile = Join-Path $resultsDirectory 'results.trx'
        Test = $test
        Listing = $listing
    }
}

$failures = @()
$skipped = @()
$unmarkedSlow = @()
foreach ($project in $selected) {
    $run = Start-TestProject $project
    $exitCode = Complete-Dotnet $run.Test
    $marked = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    if ($null -ne $run.Listing) {
        if ((Complete-Dotnet $run.Listing) -ne 0) { throw "Marked tests of $($run.Name) could not be listed; see $($run.Listing.LogFile)." }
        foreach ($line in [IO.File]::ReadAllLines($run.Listing.LogFile)) {
            if ($line -match '^ {4}(\S.*)$') { [void]$marked.Add($Matches[1].Trim()) }
        }
    }
    $results = @()
    if (Test-Path -LiteralPath $run.ResultsFile -PathType Leaf) { $results = @(Read-Trx $run.ResultsFile) }
    $passed = @($results | Where-Object Outcome -eq 'Passed').Count
    $failed = @($results | Where-Object Outcome -eq 'Failed').Count
    $notExecuted = @($results | Where-Object Outcome -eq 'NotExecuted')
    $elapsed = ($run.Test.Process.ExitTime - $run.Test.Process.StartTime).TotalSeconds
    $state = if ($exitCode -eq 0 -and $results.Count -ne 0) { 'PASS' } else { 'FAIL' }
    Write-Host ('{0} {1}: {2} passed, {3} failed, {4} skipped ({5:n0} s)' -f $state, $run.Name, $passed, $failed, $notExecuted.Count, $elapsed)
    if ($state -eq 'FAIL') {
        Get-Content -LiteralPath $run.Test.LogFile | Write-Host
        if ($results.Count -eq 0) { Write-Warning "Test project did not produce its TRX result: $($run.ResultsFile)" }
        $failures += $run.Project
    }
    $skipped += @($notExecuted | ForEach-Object { $_ | Add-Member -NotePropertyName Project -NotePropertyValue $run.Name -PassThru })
    $unmarkedSlow += @($results | Where-Object { $_.Outcome -eq 'Passed' -and $_.Seconds -gt $slowTestSeconds -and -not $marked.Contains($_.Name) } |
        ForEach-Object { $_ | Add-Member -NotePropertyName Project -NotePropertyValue $run.Name -PassThru })
}

$licensedSkips = @($skipped | Where-Object { $_.Reason -match 'ASPOSE_CLI_TEST_LICENSE_PATH' })
if ($skipped.Count -ne 0) {
    Write-Host "SKIPPED $($skipped.Count) test(s), $($licensedSkips.Count) of them licensed (LicensedFact):"
    foreach ($test in $skipped | Sort-Object Project, Name) {
        Write-Host "  [$($test.Project)] $($test.Name): $($test.Reason)"
    }
    if ($licensedSkips.Count -ne 0 -and $CiLike) {
        Write-Host 'Licensed cases were not exercised, as on CI (-CiLike removes the license).'
    }
    elseif ($licensedSkips.Count -ne 0) {
        Write-Host 'Licensed cases were not exercised: set ASPOSE_CLI_TEST_LICENSE_PATH (see CONTRIBUTING.md) to run them.'
    }
}
if ($requireLicense -and $licensedSkips.Count -ne 0) {
    $failures += 'licensed cases were skipped although the Full scope requires a license'
}
if ($unmarkedSlow.Count -ne 0) {
    Write-Warning "$($unmarkedSlow.Count) test(s) without a category ran longer than $slowTestSeconds s; speed them up or mark them [Category(TestCategory.Slow)]:"
    foreach ($test in $unmarkedSlow | Sort-Object Seconds -Descending) {
        Write-Host ('  [{0}] {1}: {2:n1} s' -f $test.Project, $test.Name, $test.Seconds)
    }
}

if ($failures.Count -ne 0) {
    throw "$Scope test run failed:$([Environment]::NewLine)$($failures -join [Environment]::NewLine)"
}

$buildKind = if ($targetedBuild) { 'targeted' } else { 'solution' }
Write-Host "PASS $Scope scope$(if ($CiLike) { ', CI-like' }): $($selected.Count) test projects after one $buildKind build."
Write-Host "Test results: $resultsRoot"
