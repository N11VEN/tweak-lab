# PROJECT: TWEAK LAB — Windows Boot Performance Collector
# Reads Microsoft-Windows-Diagnostics-Performance/Operational (Event ID 100) + LastBootUpTime.

param(
    [int]$MaxEvents = 5
)

$ErrorActionPreference = "Stop"

$lastBootIso = $null
try {
    $os = Get-CimInstance Win32_OperatingSystem -ErrorAction Stop
    $lastBootIso = $os.LastBootUpTime.ToString("o")
} catch {
    $lastBootIso = "cim_restricted"
}

try {
    $events = @(Get-WinEvent -LogName "Microsoft-Windows-Diagnostics-Performance/Operational" `
        -FilterXPath "*[System[(EventID=100)]]" -MaxEvents $MaxEvents -ErrorAction Stop)

    $bootSamples = @()
    foreach ($ev in $events) {
        $xml = [xml]$ev.ToXml()
        $dataMap = @{}
        foreach ($d in $xml.Event.EventData.Data) {
            if ($d.Name) { $dataMap[$d.Name] = $d.'#text' }
        }
        $bootSamples += [ordered]@{
            time_created       = $ev.TimeCreated.ToString("o")
            boot_time_ms       = if ($dataMap["BootTime"]) { [int]$dataMap["BootTime"] } else { $null }
            main_path_boot_ms  = if ($dataMap["MainPathBootTime"]) { [int]$dataMap["MainPathBootTime"] } else { $null }
            post_boot_time_ms  = if ($dataMap["BootPostBootTime"]) { [int]$dataMap["BootPostBootTime"] } else { $null }
            is_degraded        = $dataMap["IsDegraded"]
        }
    }

    [ordered]@{
        status       = "ok"
        last_boot    = $lastBootIso
        sample_count = $bootSamples.Count
        events       = $bootSamples
    } | ConvertTo-Json -Depth 5
    exit 0
} catch [System.UnauthorizedAccessException] {
    [ordered]@{
        status    = "elevation_required"
        last_boot = $lastBootIso
        message   = "Reading Diagnostics-Performance/Operational EventLog requires Administrator or Event Log Readers privileges."
    } | ConvertTo-Json -Depth 4
    exit 0
} catch {
    [ordered]@{
        status    = "unavailable_or_error"
        last_boot = $lastBootIso
        message   = $_.Exception.Message
    } | ConvertTo-Json -Depth 4
    exit 0
}
