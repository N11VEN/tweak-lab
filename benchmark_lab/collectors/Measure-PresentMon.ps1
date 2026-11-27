# PROJECT: TWEAK LAB — Intel PresentMon Collector & CSV Metrics Analyzer
# Supports live capture (when PresentMon*.exe is installed) and offline CSV analysis (-CsvPath).
# Computes Avg FPS, 1% Low, 0.1% Low, Frametime percentiles, Stutters (>2x median), and Independent Flip %.

param(
    [string]$CsvPath = "",
    [string]$ProcessName = "",
    [int]$DurationSeconds = 60,
    [int]$WarmupSeconds = 5,
    [string]$OutCsvPath = "",
    [string]$PresentMonPath = ""
)

$ErrorActionPreference = "Stop"

function Get-Percentile {
    param([double[]]$SortedValues, [double]$Percentile)
    if (-not $SortedValues -or $SortedValues.Count -eq 0) { return $null }
    if ($SortedValues.Count -eq 1) { return [math]::Round($SortedValues[0], 4) }
    $pos = ($Percentile / 100.0) * ($SortedValues.Count - 1)
    $lo  = [int][math]::Floor($pos)
    $hi  = [int][math]::Ceiling($pos)
    if ($lo -eq $hi) { return [math]::Round($SortedValues[$lo], 4) }
    $frac = $pos - $lo
    return [math]::Round($SortedValues[$lo] + $frac * ($SortedValues[$hi] - $SortedValues[$lo]), 4)
}

function Find-PresentMonExe {
    param([string]$ExplicitPath)
    if ($ExplicitPath -and (Test-Path $ExplicitPath)) { return $ExplicitPath }
    foreach ($name in @("PresentMon.exe", "PresentMon64.exe", "PresentMon-2.3.0-x64.exe")) {
        $cmd = Get-Command $name -ErrorAction SilentlyContinue
        if ($cmd) { return $cmd.Source }
    }
    $candidates = @(
        "C:\Program Files\Intel\PresentMon\PresentMon.exe",
        "c:\caustomtwiker\tools\PresentMon\PresentMon.exe"
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    return $null
}

function Parse-PresentMonCsv {
    param([string]$Path, [int]$SkipWarmupSec = 0)
    if (-not (Test-Path $Path)) {
        throw "CSV file not found: $Path"
    }
    $rows = Import-Csv -Path $Path
    if (-not $rows -or $rows.Count -eq 0) {
        return [ordered]@{ status = "empty_capture"; sample_count = 0 }
    }

    $inv = [System.Globalization.CultureInfo]::InvariantCulture
    $frametimes = [System.Collections.Generic.List[double]]::new()
    $displayLatencies = [System.Collections.Generic.List[double]]::new()
    $indFlipCount = 0
    $hasPresentMode = $rows[0].PSObject.Properties.Name -contains "PresentMode"
    $hasTimeInSec   = $rows[0].PSObject.Properties.Name -contains "TimeInSeconds"
    $hasDisplayLat  = $rows[0].PSObject.Properties.Name -contains "MsUntilDisplayed"
    $ftCol = if ($rows[0].PSObject.Properties.Name -contains "MsBetweenPresents") { "MsBetweenPresents" }
             elseif ($rows[0].PSObject.Properties.Name -contains "FrameTime") { "FrameTime" }
             else { throw "Unsupported PresentMon CSV: missing MsBetweenPresents column" }

    foreach ($r in $rows) {
        if ($SkipWarmupSec -gt 0 -and $hasTimeInSec) {
            $t = 0.0
            if ([double]::TryParse([string]$r.TimeInSeconds, [System.Globalization.NumberStyles]::Float, $inv, [ref]$t)) {
                if ($t -lt $SkipWarmupSec) { continue }
            }
        }
        $ft = 0.0
        if ([double]::TryParse([string]$r.$ftCol, [System.Globalization.NumberStyles]::Float, $inv, [ref]$ft) -and $ft -gt 0.0) {
            $frametimes.Add($ft)
            if ($hasPresentMode -and ([string]$r.PresentMode -match 'Independent Flip')) {
                $indFlipCount++
            }
            if ($hasDisplayLat) {
                $dl = 0.0
                if ([double]::TryParse([string]$r.MsUntilDisplayed, [System.Globalization.NumberStyles]::Float, $inv, [ref]$dl) -and $dl -ge 0.0) {
                    $displayLatencies.Add($dl)
                }
            }
        }
    }

    $n = $frametimes.Count
    if ($n -eq 0) {
        return [ordered]@{ status = "no_valid_frames"; sample_count = 0 }
    }

    $sorted = $frametimes.ToArray()
    [Array]::Sort($sorted)

    $sumFt = 0.0
    foreach ($v in $sorted) { $sumFt += $v }
    $meanFt   = $sumFt / $n
    $avgFps   = 1000.0 / $meanFt
    $medianFt = Get-Percentile -SortedValues $sorted -Percentile 50.0
    $p95Ft    = Get-Percentile -SortedValues $sorted -Percentile 95.0
    $p99Ft    = Get-Percentile -SortedValues $sorted -Percentile 99.0
    $p999Ft   = Get-Percentile -SortedValues $sorted -Percentile 99.9

    # True frametime-weighted 1% Low and 0.1% Low (worst 1% / 0.1% of frames by duration)
    $onePctCount    = [math]::Max(1, [int][math]::Ceiling($n * 0.01))
    $pointOneCount  = [math]::Max(1, [int][math]::Ceiling($n * 0.001))
    $sumTop1 = 0.0
    for ($i = $n - $onePctCount; $i -lt $n; $i++) { $sumTop1 += $sorted[$i] }
    $onePctLowFps = 1000.0 / ($sumTop1 / $onePctCount)

    $sumTop01 = 0.0
    for ($i = $n - $pointOneCount; $i -lt $n; $i++) { $sumTop01 += $sorted[$i] }
    $pointOneLowFps = 1000.0 / ($sumTop01 / $pointOneCount)

    $stutterThresh = $medianFt * 2.0
    $stutterCount  = 0
    foreach ($v in $sorted) { if ($v -gt $stutterThresh) { $stutterCount++ } }

    $meanDispLat = $null
    if ($displayLatencies.Count -gt 0) {
        $sDl = 0.0; foreach ($d in $displayLatencies) { $sDl += $d }
        $meanDispLat = [math]::Round($sDl / $displayLatencies.Count, 4)
    }

    return [ordered]@{
        status                         = "ok"
        sample_count                   = $n
        avg_fps                        = [math]::Round($avgFps, 3)
        one_percent_low_fps            = [math]::Round($onePctLowFps, 3)
        point_one_percent_low_fps      = [math]::Round($pointOneLowFps, 3)
        mean_frametime_ms              = [math]::Round($meanFt, 4)
        median_frametime_ms            = $medianFt
        p95_frametime_ms               = $p95Ft
        p99_frametime_ms               = $p99Ft
        p999_frametime_ms              = $p999Ft
        stutter_count_gt_2x_median     = $stutterCount
        mean_display_latency_ms        = $meanDispLat
        hardware_independent_flip_pct  = if ($hasPresentMode) { [math]::Round(($indFlipCount * 100.0) / $n, 2) } else { $null }
    }
}

if ($CsvPath) {
    $metrics = Parse-PresentMonCsv -Path $CsvPath -SkipWarmupSec $WarmupSeconds
    $metrics["source_csv"] = $CsvPath
    $metrics | ConvertTo-Json -Depth 4
    exit 0
}

$exe = Find-PresentMonExe -ExplicitPath $PresentMonPath
if (-not $exe) {
    $res = [ordered]@{
        status = "tool_not_installed"
        tool   = "Intel PresentMon"
        message = "PresentMon executable not found. Install Intel PresentMon and pass -PresentMonPath or add to PATH."
        install_hint = "https://github.com/GameTechDev/PresentMon/releases"
    }
    $res | ConvertTo-Json -Depth 4
    exit 0
}

if (-not $OutCsvPath) {
    $OutCsvPath = Join-Path "c:\caustomtwiker\benchmark_lab\runs" ("presentmon_{0}.csv" -f (Get-Date -Format "yyyyMMdd_HHmmss"))
}
$outDir = Split-Path $OutCsvPath -Parent
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }

$pmArgs = @("--stop_existing_session", "--timed", "$DurationSeconds", "--output_file", "`"$OutCsvPath`"", "--terminate_after_timed", "--no_console_stats")
if ($ProcessName) {
    $pmArgs += @("--process_name", "`"$ProcessName`"")
}

$proc = Start-Process -FilePath $exe -ArgumentList ($pmArgs -join " ") -PassThru -Wait -NoNewWindow
if ($proc.ExitCode -ne 0 -or -not (Test-Path $OutCsvPath)) {
    [ordered]@{
        status    = "capture_failed"
        exit_code = $proc.ExitCode
        exe       = $exe
    } | ConvertTo-Json -Depth 4
    exit 1
}

$parsed = Parse-PresentMonCsv -Path $OutCsvPath -SkipWarmupSec $WarmupSeconds
$parsed["source_csv"] = $OutCsvPath
$parsed["collector_exe"] = $exe
$parsed | ConvertTo-Json -Depth 4
exit 0
