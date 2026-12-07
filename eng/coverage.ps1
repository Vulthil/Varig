# Single source of truth for the test commands run by ci.yml's "Test" step --
# keep this script and that step in sync; ci.yml invokes this script directly
# instead of duplicating the commands below.
#
# Every test project in the solution runs in one dotnet test invocation. When
# the Testcontainers suites arrive and slow the run down, split them into their
# own parallel invocation (as Vulthil.SharedKernel's eng/coverage.ps1 does).

param(
    [switch]$NoBuild,
    # Runs the tests without collecting coverage and without the report.
    [switch]$NoCoverage
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$repoRoot = Split-Path -Parent $PSScriptRoot

# Coverage files are GUID-named per test module, so reruns add files instead of
# overwriting them -- without this sweep, reportgenerator would merge stale
# reports from prior runs into this run's report. Deletes what the -reports
# glob at the bottom matches.
Get-ChildItem -Path $repoRoot -Recurse -Directory -Filter 'TestResults' -ErrorAction SilentlyContinue |
    Get-ChildItem -Filter '*.cobertura.xml' -File |
    Remove-Item -Force

$solutionFile = Get-ChildItem -Path $repoRoot -Filter '*.slnx' -File | Select-Object -First 1
if (-not $solutionFile) {
    throw "No .slnx solution file found at repository root ($repoRoot)."
}

# Microsoft.Testing.Platform fails a run that finds no test module, so the run
# is skipped until the solution has a test project.
$testProjects = @(dotnet sln $solutionFile.FullName list |
    Select-Object -Skip 2 |
    ForEach-Object { $_.Trim() } |
    Where-Object { $_ -match '\.Tests\.csproj$' })
if ($testProjects.Count -eq 0) {
    Write-Host "No test projects in $($solutionFile.Name) yet; skipping the test run."
    return
}

if (-not $NoBuild) {
    dotnet build $solutionFile.FullName -c Release
}

# No --coverage-output: since CodeCoverage 18.9 a relative filename resolves
# against the shared <repo root>/TestResults, so parallel test modules would
# race on one file (microsoft/testfx#7265). The default GUID filenames are
# unique per module.
$testArguments = @('test', '--solution', $solutionFile.FullName, '-c', 'Release', '--no-build')
if (-not $NoCoverage) {
    $testArguments += @('--coverage', '--coverage-output-format', 'cobertura')
}
dotnet @testArguments

if ($NoCoverage) {
    return
}

dotnet tool restore

# The report measures the shipped packages. The sample's tests still run and add
# coverage to the packages, but the sample's own code is left out.
dotnet reportgenerator -reports:"**/TestResults/*.cobertura.xml" -targetdir:"./CoverageReport" -reporttypes:"Html;Badges" -assemblyfilters:"-SubscriptionOnboarding*"

$reportPath = Join-Path $PWD "CoverageReport" "index.html"
Write-Host "Coverage report: $reportPath"
