# PROJECT: TWEAK LAB — Windows Performance Recorder (WPR / ETW) & WPA Exporter Orchestrator
# Supports -Action Status | Start | Stop | Cancel using TweakLab_LatencyAndSystem.wprp.

param(
    [ValidateSet("Status", "Start", "Stop", "Cancel")]
    [string]$Action = "Status",
    [string]$ProfilePath = "c:\caustomtwiker\benchmark_lab\profiles\TweakLab_LatencyAndSystem.wprp",
    [string]$OutEtlPath = ""
)

$ErrorActionPreference = "Stop"

$wprCmd = Get-Command wpr.exe -ErrorAction SilentlyContinue
$wpaCmd = Get-Command wpaexporter.exe -ErrorAction SilentlyContinue

if ($Action -eq "Status") {
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
        [Security.Principal.WindowsBuiltInRole]::Administrator
    )
    $profileValid = Test-Path $ProfilePath
    [ordered]@{
        status              = "ok"
        wpr_installed       = ($null -ne $wprCmd)
        wpr_path            = if ($wprCmd) { $wprCmd.Source } else { $null }
        wpaexporter_installed = ($null -ne $wpaCmd)
        wpaexporter_path    = if ($wpaCmd) { $wpaCmd.Source } else { $null }
        profile_exists      = $profileValid
        profile_path        = $ProfilePath
        is_admin            = $isAdmin
        can_record_etw      = ($null -ne $wprCmd -and $profileValid -and $isAdmin)
    } | ConvertTo-Json -Depth 4
    exit 0
}

if (-not $wprCmd) {
    [ordered]@{ status = "tool_not_installed"; tool = "wpr.exe" } | ConvertTo-Json -Depth 3
    exit 1
}

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator
)
if (-not $isAdmin) {
    [ordered]@{ status = "elevation_required"; message = "WPR ETW recording requires Administrator privileges." } | ConvertTo-Json -Depth 3
    exit 0
}

switch ($Action) {
    "Start" {
        if (-not (Test-Path $ProfilePath)) { throw "WPRP profile missing: $ProfilePath" }
        & $wprCmd.Source -start "`"$ProfilePath!TweakLab_LatencyAndSystem.Verbose.Memory`"" -instancename TweakLabTrace
        if ($LASTEXITCODE -ne 0) { throw "wpr -start failed with exit code $LASTEXITCODE" }
        [ordered]@{ status = "recording_started"; instance = "TweakLabTrace"; profile = $ProfilePath } | ConvertTo-Json -Depth 3
    }
    "Stop" {
        if (-not $OutEtlPath) {
            $OutEtlPath = Join-Path "c:\caustomtwiker\benchmark_lab\runs" ("etw_{0}.etl" -f (Get-Date -Format "yyyyMMdd_HHmmss"))
        }
        $dir = Split-Path $OutEtlPath -Parent
        if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        & $wprCmd.Source -stop "`"$OutEtlPath`"" -instancename TweakLabTrace
        if ($LASTEXITCODE -ne 0) { throw "wpr -stop failed with exit code $LASTEXITCODE" }
        [ordered]@{ status = "recording_saved"; etl_path = $OutEtlPath; wpaexporter_available = ($null -ne $wpaCmd) } | ConvertTo-Json -Depth 3
    }
    "Cancel" {
        & $wprCmd.Source -cancel -instancename TweakLabTrace
        [ordered]@{ status = "cancelled"; exit_code = $LASTEXITCODE } | ConvertTo-Json -Depth 3
    }
}
exit 0
