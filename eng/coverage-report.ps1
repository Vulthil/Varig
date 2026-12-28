# Merges the Cobertura files of a test run into the HTML coverage report and
# the coverage badge. eng/coverage.ps1 calls it after a run of all test groups,
# and ci.yml calls it with the files of its test jobs.

param(
    # The Cobertura files to merge, as a ReportGenerator file pattern.
    [string]$Reports = '**/TestResults/*.cobertura.xml'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

dotnet tool restore

# The report measures the shipped packages. The sample's tests still run and add
# coverage to the packages, but the sample's own code is left out.
dotnet reportgenerator "-reports:$Reports" -targetdir:"./CoverageReport" -reporttypes:"Html;Badges" -assemblyfilters:"-SubscriptionOnboarding*"

$reportPath = Join-Path $PWD "CoverageReport" "index.html"
Write-Host "Coverage report: $reportPath"
