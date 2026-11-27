# PROJECT: TWEAK LAB — Hardware Input Latency Probe Contract (LDAT / OSLTT / NVIDIA Reflex Analyzer)
# Strictly avoids guessing input latency from software timers alone: returns hardware_not_present when no device/capture file is supplied.

param(
    [string]$ImportFilePath = "",
    [ValidateSet("Auto", "LDAT", "OSLTT", "ReflexAnalyzer", "HighSpeedCamera")]
    [string]$ProbeType = "Auto"
)

$ErrorActionPreference = "Stop"

if (-not $ImportFilePath) {
    [ordered]@{
        status                 = "hardware_not_present"
        hardware_probe_present = $false
        probe_type             = $ProbeType
        message                = "No hardware latency analyzer capture provided. Software PresentMon display latency does not replace end-to-end click-to-photon hardware measurement."
        supported_devices      = @("NVIDIA LDAT", "OSLTT", "NVIDIA Reflex Analyzer", "High-Speed Camera (>=1000fps)")
    } | ConvertTo-Json -Depth 4
    exit 0
}

if (-not (Test-Path $ImportFilePath)) {
    throw "Hardware latency capture file not found: $ImportFilePath"
}

$ext = [System.IO.Path]::GetExtension($ImportFilePath).ToLowerInvariant()
$inv = [System.Globalization.CultureInfo]::InvariantCulture
$samples = [System.Collections.Generic.List[double]]::new()

if ($ext -eq ".csv") {
    $rows = Import-Csv -Path $ImportFilePath
    if (-not $rows -or $rows.Count -eq 0) { throw "Empty hardware latency CSV" }
    $col = @("TotalLatencyMs", "ClickToPhotonMs", "LatencyMs", "MsEndToEnd") |
        Where-Object { $rows[0].PSObject.Properties.Name -contains $_ } | Select-Object -First 1
    if (-not $col) { throw "CSV missing known latency column (TotalLatencyMs / ClickToPhotonMs / LatencyMs)" }
    foreach ($r in $rows) {
        $v = 0.0
        if ([double]::TryParse([string]$r.$col, [System.Globalization.NumberStyles]::Float, $inv, [ref]$v) -and $v -gt 0) {
            $samples.Add($v)
        }
    }
} elseif ($ext -eq ".json") {
    $obj = Get-Content -Path $ImportFilePath -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($x in @($obj.samples_ms)) {
        $v = [double]$x
        if ($v -gt 0) { $samples.Add($v) }
    }
    if ($obj.probe_type -and $ProbeType -eq "Auto") { $ProbeType = $obj.probe_type }
} else {
    throw "Unsupported hardware latency format '$ext' (use .csv or .json)"
}

if ($samples.Count -eq 0) {
    throw "No valid positive latency samples found in $ImportFilePath"
}

$sorted = $samples.ToArray()
[Array]::Sort($sorted)
$n = $sorted.Count
$mean = ($sorted | Measure-Object -Average).Average
$sumSq = 0.0
foreach ($v in $sorted) { $sumSq += [math]::Pow(($v - $mean), 2) }
$std = if ($n -gt 1) { [math]::Sqrt($sumSq / ($n - 1)) } else { 0.0 }
$medIdx = [int][math]::Floor(0.5 * ($n - 1))
$p95Idx = [math]::Min($n - 1, [int][math]::Floor(0.95 * ($n - 1)))

[ordered]@{
    status                 = "ok"
    hardware_probe_present = $true
    probe_type             = $ProbeType
    source_file            = $ImportFilePath
    sample_count           = $n
    min_ms                 = [math]::Round($sorted[0], 3)
    median_ms              = [math]::Round($sorted[$medIdx], 3)
    mean_ms                = [math]::Round($mean, 3)
    p95_ms                 = [math]::Round($sorted[$p95Idx], 3)
    max_ms                 = [math]::Round($sorted[$n - 1], 3)
    stddev_ms              = [math]::Round($std, 3)
} | ConvertTo-Json -Depth 4
exit 0
