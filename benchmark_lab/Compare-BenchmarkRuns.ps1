# PROJECT: TWEAK LAB — Statistical A->B->A Benchmark Comparator
# Ensures measurement noise / environment drift is NEVER misreported as a tweak improvement.

param(
    [string]$InputJsonPath = "",
    [double]$NoiseFloorPct = 2.0,
    [int]$MinSamplesPerPhase = 3
)

$ErrorActionPreference = "Stop"

function Get-Stats {
    param([double[]]$Values)
    $n = $Values.Count
    if ($n -eq 0) { return $null }
    $sorted = @($Values | Sort-Object)
    $sum = 0.0; foreach ($v in $sorted) { $sum += $v }
    $mean = $sum / $n
    $med = if ($n % 2 -eq 1) {
        $sorted[[int](($n - 1) / 2)]
    } else {
        ($sorted[($n / 2) - 1] + $sorted[$n / 2]) / 2.0
    }
    $sumSq = 0.0
    foreach ($v in $sorted) { $sumSq += [math]::Pow(($v - $mean), 2) }
    $variance = if ($n -gt 1) { $sumSq / ($n - 1) } else { 0.0 }
    $stdDev = [math]::Sqrt($variance)
    $sem    = $stdDev / [math]::Sqrt($n)
    $cvPct  = if ($mean -ne 0) { ($stdDev / [math]::Abs($mean)) * 100.0 } else { 0.0 }
    $ci95   = if ($n -ge 3) { 1.96 * $sem } else { 4.303 * $sem }

    return [ordered]@{
        n         = $n
        mean      = [math]::Round($mean, 4)
        median    = [math]::Round($med, 4)
        stddev    = [math]::Round($stdDev, 4)
        sem       = [math]::Round($sem, 4)
        cv_pct    = [math]::Round($cvPct, 3)
        ci95_half = [math]::Round($ci95, 4)
        variance  = $variance
    }
}

function Compare-MetricSeries {
    param(
        [string]$MetricName,
        [ValidateSet("higher_is_better", "lower_is_better")]
        [string]$Direction,
        [double[]]$BaselineA1,
        [double[]]$PostApplyB,
        [double[]]$PostRollbackA2,
        [double]$NoiseFloor,
        [int]$MinSamples
    )

    if (-not $BaselineA1 -or -not $PostApplyB -or $BaselineA1.Count -lt $MinSamples -or $PostApplyB.Count -lt $MinSamples) {
        return [ordered]@{
            metric  = $MetricName
            verdict = "INSUFFICIENT_SAMPLES"
            reason  = "Each phase requires at least $MinSamples runs for statistical reproducibility."
        }
    }

    $sA1 = Get-Stats $BaselineA1
    $sB  = Get-Stats $PostApplyB
    $sA2 = if ($PostRollbackA2 -and $PostRollbackA2.Count -ge $MinSamples) { Get-Stats $PostRollbackA2 } else { $null }

    if ($sA1.median -eq 0) {
        return [ordered]@{ metric = $MetricName; verdict = "INSUFFICIENT_SAMPLES"; reason = "Baseline median is 0." }
    }

    # 1. Environment drift check (A2 vs A1 after rollback)
    $driftPct = $null
    if ($null -ne $sA2) {
        $driftPct = [math]::Round((($sA2.median - $sA1.median) / [math]::Abs($sA1.median)) * 100.0, 3)
        if ([math]::Abs($driftPct) -gt $NoiseFloor) {
            return [ordered]@{
                metric           = $MetricName
                direction        = $Direction
                baseline_a1      = $sA1
                post_apply_b     = $sB
                post_rollback_a2 = $sA2
                delta_pct        = [math]::Round((($sB.median - $sA1.median) / [math]::Abs($sA1.median)) * 100.0, 3)
                drift_pct        = $driftPct
                verdict          = "INVALID_ENVIRONMENT_DRIFT"
                reason           = "Post-rollback A2 drifted by $driftPct% from A1 (> +/-$NoiseFloor% threshold); result cannot be attributed to tweak."
            }
        }
    }

    $deltaAbs = [math]::Round($sB.median - $sA1.median, 4)
    $deltaPct = [math]::Round((($sB.median - $sA1.median) / [math]::Abs($sA1.median)) * 100.0, 3)

    # Combined SEM threshold in % + Welch t-stat
    $combinedSem = [math]::Sqrt(($sA1.variance / $sA1.n) + ($sB.variance / $sB.n))
    $combinedSemPct = ($combinedSem / [math]::Abs($sA1.mean)) * 100.0
    $effectiveNoisePct = [math]::Max($NoiseFloor, 2.0 * $combinedSemPct)
    $welchT = if ($combinedSem -gt 0) { ($sB.mean - $sA1.mean) / $combinedSem } else { 0.0 }

    $verdict = "INCONCLUSIVE_WITHIN_NOISE"
    $reason  = "Change ($deltaPct%) is within statistical noise threshold (+/-$([math]::Round($effectiveNoisePct, 3))%)."

    if ([math]::Abs($deltaPct) -gt $effectiveNoisePct -and [math]::Abs($welchT) -ge 2.0) {
        $isImprovement = if ($Direction -eq "higher_is_better") { $deltaAbs -gt 0 } else { $deltaAbs -lt 0 }
        if ($isImprovement) {
            $verdict = "CONFIRMED_IMPROVEMENT"
            $reason  = "Change ($deltaPct%) exceeds noise floor ($([math]::Round($effectiveNoisePct, 3))%) with |t|=$([math]::Round([math]::Abs($welchT), 2)) >= 2.0."
        } else {
            $verdict = "CONFIRMED_REGRESSION"
            $reason  = "Regression ($deltaPct%) exceeds noise floor ($([math]::Round($effectiveNoisePct, 3))%) with |t|=$([math]::Round([math]::Abs($welchT), 2)) >= 2.0."
        }
    }

    return [ordered]@{
        metric               = $MetricName
        direction            = $Direction
        baseline_a1          = $sA1
        post_apply_b         = $sB
        post_rollback_a2     = $sA2
        delta_abs            = $deltaAbs
        delta_pct            = $deltaPct
        drift_pct            = $driftPct
        effective_noise_pct  = [math]::Round($effectiveNoisePct, 3)
        welch_t              = [math]::Round($welchT, 3)
        verdict              = $verdict
        reason               = $reason
    }
}

if (-not $InputJsonPath) {
    Write-Error "Provide -InputJsonPath pointing to a benchmark comparison JSON payload."
    exit 1
}

$payload = Get-Content -Path $InputJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
$results = @()
foreach ($m in @($payload.metrics)) {
    $a1 = @($m.baseline_a1 | ForEach-Object { [double]$_ })
    $b  = @($m.post_apply_b | ForEach-Object { [double]$_ })
    $a2 = if ($m.post_rollback_a2) { @($m.post_rollback_a2 | ForEach-Object { [double]$_ }) } else { $null }
    $results += Compare-MetricSeries -MetricName $m.name -Direction $m.direction `
        -BaselineA1 $a1 -PostApplyB $b -PostRollbackA2 $a2 `
        -NoiseFloor $NoiseFloorPct -MinSamples $MinSamplesPerPhase
}

[ordered]@{
    tweak_id               = $payload.tweak_id
    noise_floor_pct        = $NoiseFloorPct
    min_samples_per_phase  = $MinSamplesPerPhase
    comparisons            = $results
} | ConvertTo-Json -Depth 6
exit 0
