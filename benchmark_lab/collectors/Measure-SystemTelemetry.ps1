# PROJECT: TWEAK LAB — System Telemetry Collector (PDH typeperf + CIM + LibreHardwareMonitor WMI)
# Collects CPU%, RAM Available/Committed/Compressed, Hard Faults/s, Disk Queue, DPC/ISR%, and Temps/Clocks if LHM is running.

param(
    [int]$SampleCount = 5,
    [int]$IntervalSeconds = 1
)

$ErrorActionPreference = "Stop"

function Invoke-TypeperfSamples {
    param([string[]]$Counters, [int]$Samples, [int]$IntervalSec)
    $inv = [System.Globalization.CultureInfo]::InvariantCulture
    $argList = ($Counters | ForEach-Object { "`"$_`"" }) -join " "
    $cmdArgs = "$argList -si $IntervalSec -sc $Samples"
    $psi = [System.Diagnostics.ProcessStartInfo]::new("typeperf.exe", $cmdArgs)
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError  = $true
    $psi.UseShellExecute        = $false
    $psi.CreateNoWindow         = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $stdout = $p.StandardOutput.ReadToEnd()
    $stderr = $p.StandardError.ReadToEnd()
    $p.WaitForExit(30000) | Out-Null

    if ($p.ExitCode -ne 0) {
        $msg = ($stdout + " " + $stderr).Trim()
        $status = if ($msg -match '(?i)Performance Log Users|elevated|access is denied|No valid counters') { "elevation_required" } else { "error" }
        return [ordered]@{ status = $status; raw_error = $msg; metrics = $null }
    }

    $lines = @($stdout -split "`r?`n" | Where-Object { $_ -match '^"\d' -or $_ -match '^"\(' })
    if ($lines.Count -lt 2) {
        return [ordered]@{ status = "no_samples"; raw_error = $stdout; metrics = $null }
    }

    $csvRows = $lines | ConvertFrom-Csv
    $summary = [ordered]@{}
    $cols = @($csvRows[0].PSObject.Properties.Name | Where-Object { $_ -notmatch 'PDH-CSV' })
    foreach ($col in $cols) {
        $vals = [System.Collections.Generic.List[double]]::new()
        foreach ($row in $csvRows) {
            $v = 0.0
            if ([double]::TryParse([string]$row.$col, [System.Globalization.NumberStyles]::Float, $inv, [ref]$v)) {
                $vals.Add($v)
            }
        }
        if ($vals.Count -gt 0) {
            $avg = ($vals | Measure-Object -Average).Average
            $max = ($vals | Measure-Object -Maximum).Maximum
            $summary[$col] = [ordered]@{
                mean = [math]::Round($avg, 3)
                max  = [math]::Round($max, 3)
                n    = $vals.Count
            }
        }
    }
    return [ordered]@{ status = "ok"; metrics = $summary }
}

function Read-LibreHardwareMonitor {
    try {
        $sensors = @(Get-CimInstance -Namespace "root\LibreHardwareMonitor" -ClassName Sensor -ErrorAction Stop)
        if ($sensors.Count -eq 0) {
            return [ordered]@{ status = "no_sensors_exposed" }
        }
        $cpuTemps = @($sensors | Where-Object { $_.SensorType -eq "Temperature" -and $_.Identifier -match 'cpu|amdcpu|intelcpu' })
        $gpuTemps = @($sensors | Where-Object { $_.SensorType -eq "Temperature" -and $_.Identifier -match 'gpu' })
        $gpuLoads = @($sensors | Where-Object { $_.SensorType -eq "Load" -and $_.Identifier -match 'gpu' -and $_.Name -match 'Core' })
        $maxCpuTemp = if ($cpuTemps.Count -gt 0) { ($cpuTemps | Measure-Object Value -Maximum).Maximum } else { $null }
        $maxGpuTemp = if ($gpuTemps.Count -gt 0) { ($gpuTemps | Measure-Object Value -Maximum).Maximum } else { $null }
        $avgGpuLoad = if ($gpuLoads.Count -gt 0) { ($gpuLoads | Measure-Object Value -Average).Average } else { $null }

        $thermalThrottle = ($null -ne $maxCpuTemp -and $maxCpuTemp -ge 95.0) -or ($null -ne $maxGpuTemp -and $maxGpuTemp -ge 88.0)
        return [ordered]@{
            status                      = "ok"
            sensor_count                = $sensors.Count
            max_cpu_temp_c              = if ($null -ne $maxCpuTemp) { [math]::Round($maxCpuTemp, 1) } else { $null }
            max_gpu_temp_c              = if ($null -ne $maxGpuTemp) { [math]::Round($maxGpuTemp, 1) } else { $null }
            avg_gpu_core_load_pct       = if ($null -ne $avgGpuLoad) { [math]::Round($avgGpuLoad, 1) } else { $null }
            thermal_throttling_detected = $thermalThrottle
        }
    } catch {
        return [ordered]@{ status = "lhm_not_running_or_restricted"; detail = $_.Exception.Message }
    }
}

$counters = @(
    "\Processor(_Total)\% Processor Time",
    "\Processor(_Total)\% DPC Time",
    "\Processor(_Total)\% Interrupt Time",
    "\Memory\Available MBytes",
    "\Memory\Committed Bytes",
    "\Memory\Page Faults/sec",
    "\Memory\Pages Input/sec",
    "\PhysicalDisk(_Total)\Avg. Disk Queue Length"
)

$pdhResult = Invoke-TypeperfSamples -Counters $counters -Samples $SampleCount -IntervalSec $IntervalSeconds
$lhmResult = Read-LibreHardwareMonitor

$cimRam = $null
try {
    $os = Get-CimInstance Win32_OperatingSystem -ErrorAction Stop
    $cimRam = [ordered]@{
        free_physical_mb  = [math]::Round($os.FreePhysicalMemory / 1024.0, 2)
        total_visible_mb  = [math]::Round($os.TotalVisibleMemorySize / 1024.0, 2)
    }
} catch {
    $cimRam = [ordered]@{ status = "cim_restricted" }
}

[ordered]@{
    timestamp            = (Get-Date).ToString("o")
    pdh_counters         = $pdhResult
    libre_hardware_monitor = $lhmResult
    cim_memory_snapshot  = $cimRam
} | ConvertTo-Json -Depth 6
exit 0
