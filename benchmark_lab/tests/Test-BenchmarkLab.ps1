# PROJECT: TWEAK LAB — Benchmark Lab Unit & Integration Test Suite
# Note: Synthetic CSV/JSON fixtures created in temp/fixtures are explicitly marked SYNTHETIC_UNIT_TEST_FIXTURE
# and are used strictly to verify math, parsers, XML schema, and statistical noise thresholds.

$ErrorActionPreference = "Stop"

$labRoot = "c:\caustomtwiker\benchmark_lab"
$fixDir  = Join-Path $labRoot "tests\fixtures"
if (-not (Test-Path $fixDir)) { New-Item -ItemType Directory -Force -Path $fixDir | Out-Null }

$passed = 0
$failed = 0

function Assert-True {
    param([bool]$Condition, [string]$Name)
    if ($Condition) {
        Write-Output "  [PASS] $Name"
        $script:passed++
    } else {
        Write-Output "  [FAIL] $Name"
        $script:failed++
    }
}

Write-Output "=== TWEAK LAB BENCHMARK LAB TEST SUITE ==="

# 1. Validate WPRP XML structure
$wprpPath = Join-Path $labRoot "profiles\TweakLab_LatencyAndSystem.wprp"
[xml]$wprpXml = Get-Content -Path $wprpPath -Raw -Encoding UTF8
Assert-True ($wprpXml.WindowsPerformanceRecorder.Profiles.Profile.Count -ge 2) "WPRP XML parses cleanly and defines Memory/File profiles"

# 2. Test PresentMon CSV parser using SYNTHETIC_UNIT_TEST_FIXTURE
$synCsv = Join-Path $fixDir "SYNTHETIC_UNIT_TEST_FIXTURE_presentmon.csv"
$csvLines = @(
    "Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,TimeInSeconds,MsBetweenPresents,MsBetweenDisplayChange,MsUntilDisplayed"
)
# Warmup frames (TimeInSeconds < 2) should be skipped
$csvLines += "test.exe,100,0x1,DXGI,0,0,1,Composed: Flip,0.500,50.0,50.0,30.0"
$csvLines += "test.exe,100,0x1,DXGI,0,0,1,Composed: Flip,1.500,50.0,50.0,30.0"
# 98 frames at 10.0 ms (100 FPS) + 2 stutter frames at 25.0 ms (40 FPS) -> 100 valid frames after warmup
for ($i = 0; $i -lt 98; $i++) {
    $t = [string]::Format([System.Globalization.CultureInfo]::InvariantCulture, "{0:F3}", (2.0 + ($i * 0.01)))
    $csvLines += "test.exe,100,0x1,DXGI,0,0,1,Hardware: Independent Flip,$t,10.000,10.000,6.000"
}
$csvLines += "test.exe,100,0x1,DXGI,0,0,1,Hardware: Independent Flip,3.500,25.000,25.000,12.000"
$csvLines += "test.exe,100,0x1,DXGI,0,0,1,Hardware: Independent Flip,3.525,25.000,25.000,12.000"
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($synCsv, ($csvLines -join "`r`n"), $utf8NoBom)

$pmRes = (& "$labRoot\collectors\Measure-PresentMon.ps1" -CsvPath $synCsv -WarmupSeconds 2) | ConvertFrom-Json
Assert-True ($pmRes.status -eq "ok") "PresentMon CSV parser succeeds on synthetic fixture"
Assert-True ($pmRes.sample_count -eq 100) "PresentMon CSV parser skips warmup and counts 100 frames (got $($pmRes.sample_count))"
Assert-True ($pmRes.stutter_count_gt_2x_median -eq 2) "PresentMon detects exactly 2 stutter frames > 2x median (got $($pmRes.stutter_count_gt_2x_median))"
Assert-True ($pmRes.one_percent_low_fps -eq 40.0) "PresentMon 1% Low FPS equals 40.0 on 25ms tail (got $($pmRes.one_percent_low_fps))"
Assert-True ($pmRes.hardware_independent_flip_pct -eq 100.0) "PresentMon Independent Flip % is 100%"

# 3. Test Statistical Comparator A->B->A across all 4 verdict branches
$synStats = Join-Path $fixDir "SYNTHETIC_UNIT_TEST_FIXTURE_compare.json"
$statsPayload = [ordered]@{
    tweak_id = "gaming.windowed_optimizations"
    fixture_tag = "SYNTHETIC_UNIT_TEST_FIXTURE"
    metrics = @(
        [ordered]@{
            name = "within_noise_fps"
            direction = "higher_is_better"
            baseline_a1     = @(100.0, 101.0, 99.5, 100.5)
            post_apply_b    = @(101.2, 100.8, 101.0, 100.9)
            post_rollback_a2 = @(100.1, 99.8, 100.4, 100.0)
        },
        [ordered]@{
            name = "confirmed_gain_fps"
            direction = "higher_is_better"
            baseline_a1     = @(100.0, 100.4, 99.8, 100.2)
            post_apply_b    = @(108.0, 108.5, 107.9, 108.3)
            post_rollback_a2 = @(100.2, 100.0, 99.9, 100.1)
        },
        [ordered]@{
            name = "confirmed_regression_frametime"
            direction = "lower_is_better"
            baseline_a1     = @(10.0, 10.1, 9.9, 10.0)
            post_apply_b    = @(11.5, 11.4, 11.6, 11.5)
            post_rollback_a2 = @(10.0, 10.0, 10.1, 9.9)
        },
        [ordered]@{
            name = "env_drift_fps"
            direction = "higher_is_better"
            baseline_a1     = @(100.0, 100.1, 99.9)
            post_apply_b    = @(106.0, 106.2, 105.8)
            post_rollback_a2 = @(105.5, 105.8, 105.2)
        }
    )
}
[System.IO.File]::WriteAllText($synStats, ($statsPayload | ConvertTo-Json -Depth 5), $utf8NoBom)

$cmpRes = (& "$labRoot\Compare-BenchmarkRuns.ps1" -InputJsonPath $synStats -NoiseFloorPct 2.0 -MinSamplesPerPhase 3) | ConvertFrom-Json
$byName = @{}
foreach ($c in $cmpRes.comparisons) { $byName[$c.metric] = $c }

Assert-True ($byName["within_noise_fps"].verdict -eq "INCONCLUSIVE_WITHIN_NOISE") "Comparator rejects ~0.9% noise as INCONCLUSIVE_WITHIN_NOISE"
Assert-True ($byName["confirmed_gain_fps"].verdict -eq "CONFIRMED_IMPROVEMENT") "Comparator confirms +8% gain with clean A2 rollback"
Assert-True ($byName["confirmed_regression_frametime"].verdict -eq "CONFIRMED_REGRESSION") "Comparator detects frametime regression (lower_is_better)"
Assert-True ($byName["env_drift_fps"].verdict -eq "INVALID_ENVIRONMENT_DRIFT") "Comparator flags A2 drift > 2% as INVALID_ENVIRONMENT_DRIFT"

# 4. Test Input Latency Contract (absent hardware + synthetic import)
$hwNone = (& "$labRoot\collectors\Measure-InputLatencyContract.ps1") | ConvertFrom-Json
Assert-True ($hwNone.status -eq "hardware_not_present" -and $hwNone.hardware_probe_present -eq $false) "Input latency contract reports hardware_not_present when absent"

$synHw = Join-Path $fixDir "SYNTHETIC_UNIT_TEST_FIXTURE_ldat.json"
$hwPayload = [ordered]@{ fixture_tag = "SYNTHETIC_UNIT_TEST_FIXTURE"; probe_type = "LDAT"; samples_ms = @(18.2, 19.0, 18.5, 19.4, 18.8) }
[System.IO.File]::WriteAllText($synHw, ($hwPayload | ConvertTo-Json -Depth 3), $utf8NoBom)
$hwOk = (& "$labRoot\collectors\Measure-InputLatencyContract.ps1" -ImportFilePath $synHw) | ConvertFrom-Json
Assert-True ($hwOk.status -eq "ok" -and $hwOk.sample_count -eq 5 -and $hwOk.probe_type -eq "LDAT") "Input latency contract parses LDAT JSON fixture"

# 5. Test Orchestrator DryRun (1 tweak allowed) and Safety Block (Tier 4 blocked)
$dryOk = (& "$labRoot\Invoke-BenchmarkCycle.ps1" -TweakId "input.global_timer_resolution" -Mode DryRun) | ConvertFrom-Json
Assert-True ($dryOk.rule_enforced -eq "ONE_TWEAK_PER_CYCLE_ABA" -and (Test-Path $dryOk.manifest_path)) "Orchestrator DryRun creates manifest for Tier 3 tweak"
if ($dryOk.manifest_path -and (Test-Path $dryOk.manifest_path)) { Remove-Item $dryOk.manifest_path -Force }

$blockedExit = 0
try {
    $null = & powershell -NoProfile -ExecutionPolicy Bypass -File "$labRoot\Invoke-BenchmarkCycle.ps1" -TweakId "services.protected_defender_disable" -Mode DryRun
    $blockedExit = $LASTEXITCODE
} catch { $blockedExit = 2 }
Assert-True ($blockedExit -eq 2) "Orchestrator refuses Tier 4 / protected security boundary tweak (exit code 2)"

# 6. Test Network Quality Probe (in sandbox ICMP/network may be blocked; both 'ok' and 'unreachable_or_blocked' with sent=5 are valid honest outcomes)
$netLoop = (& "$labRoot\collectors\Measure-NetworkQuality.ps1" -TargetHost "127.0.0.1" -Count 5 -IntervalMs 10) | ConvertFrom-Json
Assert-True ($netLoop.sent -eq 5 -and $netLoop.status -in @("ok", "unreachable_or_blocked")) "Network probe handles loopback cleanly without fabricating RTT (status=$($netLoop.status), sent=$($netLoop.sent))"

Write-Output "`nSummary: Passed=$passed Failed=$failed"
if ($failed -gt 0) { exit 1 } else { exit 0 }
