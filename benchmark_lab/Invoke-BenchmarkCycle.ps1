# PROJECT: TWEAK LAB — Benchmark Lab Cycle Orchestrator (1 Tweak per Cycle)
# Enforces Stage 4 rules: single tweak per cycle, catalog/tier validation, security guardrails,
# read-only baseline/dry-run support, and reproducible A->B->A session manifest output.

param(
    [Parameter(Mandatory = $true)]
    [string]$TweakId,
    [ValidateSet("DryRun", "BaselineOnly")]
    [string]$Mode = "DryRun",
    [int]$RunsPerPhase = 3,
    [string]$TargetHost = "127.0.0.1",
    [string]$CatalogPath = "",
    [string]$RunsDir = ""
)

$ErrorActionPreference = "Stop"

$scriptDir = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($scriptDir)) {
    $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
}
if ([string]::IsNullOrWhiteSpace($CatalogPath)) {
    $CatalogPath = Join-Path (Split-Path -Parent $scriptDir) "database\tweaks_catalog.json"
}
if ([string]::IsNullOrWhiteSpace($RunsDir)) {
    $RunsDir = Join-Path $scriptDir "runs"
}

if (-not (Test-Path $CatalogPath)) { throw "Catalog missing: $CatalogPath" }
$catalog = Get-Content -Path $CatalogPath -Raw -Encoding UTF8 | ConvertFrom-Json
$tweak = $catalog.tweaks | Where-Object { $_.id -eq $TweakId } | Select-Object -First 1

if (-not $tweak) {
    throw "Unknown TweakId '$TweakId' — Benchmark Lab requires a registered tweak from tweaks_catalog.json."
}

if ($tweak.is_protected_security_boundary -eq $true -or $tweak.profile_tier -eq "tier4_blocked") {
    [ordered]@{
        status     = "blocked_by_safety_policy"
        tweak_id   = $TweakId
        tier       = $tweak.profile_tier
        protected  = [bool]$tweak.is_protected_security_boundary
        reason     = "Tweak is a protected security boundary or Tier 4 blocked item; Benchmark Lab refuses execution."
    } | ConvertTo-Json -Depth 4
    exit 2
}

$root = $scriptDir
$presentMonStatus = & "$root\collectors\Measure-PresentMon.ps1" | ConvertFrom-Json
$wprStatus        = & "$root\collectors\Measure-WprEtw.ps1" -Action Status | ConvertFrom-Json
$inputStatus      = & "$root\collectors\Measure-InputLatencyContract.ps1" | ConvertFrom-Json

$baselineData = [ordered]@{}
if ($Mode -eq "BaselineOnly") {
    $net  = & "$root\collectors\Measure-NetworkQuality.ps1" -TargetHost $TargetHost -Count 10 -IntervalMs 50 | ConvertFrom-Json
    $sys  = & "$root\collectors\Measure-SystemTelemetry.ps1" -SampleCount 2 -IntervalSeconds 1 | ConvertFrom-Json
    $boot = & "$root\collectors\Measure-BootPerformance.ps1" -MaxEvents 2 | ConvertFrom-Json
    $baselineData = [ordered]@{
        network_probe   = $net
        system_telemetry = $sys
        boot_performance = $boot
    }
}

if (-not (Test-Path $RunsDir)) { New-Item -ItemType Directory -Force -Path $RunsDir | Out-Null }
$sessionId = "{0}_{1}" -f ($TweakId -replace '[^A-Za-z0-9_.-]', '_'), (Get-Date -Format "yyyyMMdd_HHmmss")
$outFile = Join-Path $RunsDir "$sessionId.json"

$manifest = [ordered]@{
    session_id          = $sessionId
    created_at          = (Get-Date).ToString("o")
    mode                = $Mode
    rule_enforced       = "ONE_TWEAK_PER_CYCLE_ABA"
    tweak               = [ordered]@{
        id             = $tweak.id
        name           = $tweak.name
        category       = $tweak.category
        profile_tier   = $tweak.profile_tier
        classification = $tweak.utility_classification
        evidence_level = $tweak.evidence_level
        requires_reboot = [bool]$tweak.requires_reboot
    }
    runs_per_phase      = $RunsPerPhase
    phases_planned      = @("A1_Baseline", "B_PostApply", "A2_PostRollback")
    tools_availability  = [ordered]@{
        presentmon     = $presentMonStatus
        wpr_etw        = $wprStatus
        input_latency  = $inputStatus
    }
    baseline_capture    = $baselineData
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($outFile, ($manifest | ConvertTo-Json -Depth 8), $utf8NoBom)

$manifest["manifest_path"] = $outFile
$manifest | ConvertTo-Json -Depth 6
exit 0
