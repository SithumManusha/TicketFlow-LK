# coverage.ps1 - run ALL tests with code coverage and build a readable report.
#
#   ./coverage.ps1            -> unit + integration tests (needs Docker running)
#   ./coverage.ps1 -UnitOnly  -> unit tests only (no Docker needed)
#
# Output: coverage-report/index.html (open in a browser) and coverage-report/Summary.txt.
# Both folders below are git-ignored.
param([switch]$UnitOnly)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

Remove-Item -Recurse -Force TestResults, coverage-report -ErrorAction SilentlyContinue

# coverlet.collector (in each test project) measures which lines ran during the tests.
$projects = if ($UnitOnly) { @('tests/TicketFlow.UnitTests') } else { @('tests/TicketFlow.UnitTests', 'tests/TicketFlow.IntegrationTests') }
foreach ($project in $projects) {
    dotnet test $project --collect:"XPlat Code Coverage" --results-directory TestResults
    if ($LASTEXITCODE -ne 0) { throw "Tests failed in $project" }
}

# ReportGenerator (local tool, see .config/dotnet-tools.json) merges the results.
# Generated EF migrations and the demo seeder are excluded: they aren't logic worth testing.
dotnet tool run reportgenerator `
    "-reports:TestResults/**/coverage.cobertura.xml" `
    "-targetdir:coverage-report" `
    "-reporttypes:Html;TextSummary;MarkdownSummaryGithub" `
    "-classfilters:-TicketFlow.Infrastructure.Persistence.Migrations.*;-TicketFlow.Infrastructure.Persistence.Seed.*;-TicketFlow.RaceDemo*" `
    "-assemblyfilters:-TicketFlow.RaceDemo"

Get-Content coverage-report/Summary.txt | Select-Object -First 40
