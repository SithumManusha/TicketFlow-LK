# Runs the k6 load tests against the production-like Docker stack (docs/load-test.md).
#
#   powershell -ExecutionPolicy Bypass -File load-tests\run.ps1              # spike + browse (Redis on and off)
#   powershell -ExecutionPolicy Bypass -File load-tests\run.ps1 -Scenario spike
#
# Needs: Docker Desktop running, .env.prod filled in (copy .env.prod.example).
# Uses k6 from PATH if installed (winget install GrafanaLabs.k6), otherwise the official
# grafana/k6 Docker image.
#
# At the end the API is put back into its normal Production mode (no test users'
# endpoints). The 500 test users stay in the prod database: they are harmless, but you
# can delete them (emails ending in @loadtest.local) if you like.

param(
    [ValidateSet('all', 'spike', 'browse')]
    [string]$Scenario = 'all'
)

# Native tools (docker, k6) write progress to stderr; in Windows PowerShell 5.1 that must
# not count as a failure, so errors are checked by hand instead of with 'Stop'.
$ErrorActionPreference = 'Continue'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$results = Join-Path $PSScriptRoot 'results'
New-Item -ItemType Directory -Force $results | Out-Null

# A fresh random password for the test users on every run (never stored in git).
$bytes = New-Object byte[] 18
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$env:LOADTEST_PASSWORD = 'Lt-' + [Convert]::ToBase64String($bytes).Replace('+', 'x').Replace('/', 'y')

$compose = @('compose', '-f', 'docker-compose.prod.yml', '-f', 'docker-compose.loadtest.yml', '--env-file', '.env.prod')
$useDockerK6 = -not (Get-Command k6 -ErrorAction SilentlyContinue)

function Start-Stack([string]$caching) {
    $env:CACHING_ENABLED = $caching
    Write-Host "== Starting the prod stack in LoadTest mode (caching=$caching)"
    & docker @compose up -d --build --wait api 2>&1 | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'docker compose up failed (is Docker running and .env.prod filled in?)' }
    for ($i = 0; $i -lt 90; $i++) {
        try {
            if ((Invoke-WebRequest 'http://localhost:8082/health/ready' -UseBasicParsing -TimeoutSec 3).StatusCode -eq 200) { break }
        } catch { }
        Start-Sleep 2
    }
    # The 500 users are created at startup: wait until the helper endpoint answers.
    for ($i = 0; $i -lt 90; $i++) {
        try {
            Invoke-WebRequest 'http://localhost:8082/api/loadtest/ticket-types/00000000-0000-0000-0000-000000000000' `
                -Headers @{ 'X-LoadTest-Key' = $env:LOADTEST_PASSWORD } -UseBasicParsing -TimeoutSec 3 | Out-Null
        } catch {
            if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 404) { Write-Host 'API ready'; return }
        }
        Start-Sleep 2
    }
    throw 'The API did not become ready in LoadTest mode.'
}

function Invoke-K6([string]$script, [string]$name, [string[]]$vars) {
    $summary = "$name.json"
    Write-Host "== k6 $script ($name)"
    if ($useDockerK6) {
        # Inside the compose network the API is http://api:8080.
        $dargs = @('run', '--rm', '--network', 'ticketflow-prod_default',
            '-v', "${PSScriptRoot}:/scripts", '-e', 'BASE_URL=http://api:8080', '-e', "LOADTEST_PASSWORD=$env:LOADTEST_PASSWORD")
        foreach ($v in $vars) { $dargs += @('-e', $v) }
        $dargs += @('grafana/k6:latest', 'run', '--summary-export', "/scripts/results/$summary", "/scripts/$script")
        & docker @dargs 2>&1 | ForEach-Object { "$_" } | Out-File -Encoding utf8 (Join-Path $results "$name.txt")
    } else {
        $kargs = @('run', '-e', 'BASE_URL=http://localhost:8082', '-e', "LOADTEST_PASSWORD=$env:LOADTEST_PASSWORD")
        foreach ($v in $vars) { $kargs += @('-e', $v) }
        $kargs += @('--summary-export', (Join-Path $results $summary), (Join-Path $PSScriptRoot $script))
        & k6 @kargs 2>&1 | ForEach-Object { "$_" } | Out-File -Encoding utf8 (Join-Path $results "$name.txt")
    }
    Write-Host "k6 exit code: $LASTEXITCODE (0 = all thresholds passed)"
}

try {
    if ($Scenario -in 'all', 'spike') {
        Start-Stack 'true'
        Invoke-K6 'spike.js' 'spike' @()
    }
    if ($Scenario -in 'all', 'browse') {
        Start-Stack 'true'
        Invoke-K6 'browse.js' 'browse-redis-on' @('LABEL=redis-on')
        Invoke-K6 'browse.js' 'browse-max-redis-on' @('LABEL=redis-on', 'THINK=0', 'DURATION=30s')
        Start-Stack 'false'
        Invoke-K6 'browse.js' 'browse-redis-off' @('LABEL=redis-off')
        Invoke-K6 'browse.js' 'browse-max-redis-off' @('LABEL=redis-off', 'THINK=0', 'DURATION=30s')
    }
} finally {
    # Back to the normal production configuration (no LoadTest endpoints).
    Write-Host '== Restoring the API to Production mode'
    Remove-Item Env:CACHING_ENABLED -ErrorAction SilentlyContinue
    & docker compose -f docker-compose.prod.yml --env-file .env.prod up -d api 2>&1 | Out-Host
    Remove-Item Env:LOADTEST_PASSWORD -ErrorAction SilentlyContinue
}
