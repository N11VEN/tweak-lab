# PROJECT: TWEAK LAB — Read-Only Host Diagnostic Scanner (Stage 3)
# Strictly read-only: queries 64-bit Registry, SCM Services, CIM/WMI, and CLI query commands.
# Never modifies any system setting.

param(
    [string]$OutPath = "c:\caustomtwiker\research\raw_inventory\host_audit_readonly.json"
)

$ErrorActionPreference = "Stop"

function Test-IsAdmin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $p  = [Security.Principal.WindowsPrincipal]::new($id)
    return $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Read-Reg64 {
    param(
        [string]$Hive,
        [string]$SubKey,
        [string]$ValueName
    )
    try {
        $regHive = switch ($Hive.ToUpperInvariant()) {
            "HKLM" { [Microsoft.Win32.RegistryHive]::LocalMachine }
            "HKCU" { [Microsoft.Win32.RegistryHive]::CurrentUser }
            default { throw "Unsupported hive: $Hive" }
        }
        $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey($regHive, [Microsoft.Win32.RegistryView]::Registry64)
        try {
            $k = $base.OpenSubKey($SubKey, $false)
            if ($null -eq $k) {
                return [ordered]@{ status = "key_absent"; value = $null; kind = $null }
            }
            try {
                if (@($k.GetValueNames()) -notcontains $ValueName) {
                    return [ordered]@{ status = "value_absent"; value = $null; kind = $null }
                }
                $kind = $k.GetValueKind($ValueName).ToString()
                $val  = $k.GetValue($ValueName, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
                if ($val -is [byte[]]) { $val = ($val | ForEach-Object { $_.ToString("X2") }) -join " " }
                return [ordered]@{ status = "present"; value = $val; kind = $kind }
            } finally { $k.Dispose() }
        } finally { $base.Dispose() }
    } catch [System.Security.SecurityException] {
        return [ordered]@{ status = "elevation_required"; value = $null; kind = $null }
    } catch {
        return [ordered]@{ status = "error"; value = $_.Exception.Message; kind = $null }
    }
}

function Read-ServiceStatus {
    param([string]$ServiceName)
    $s = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    $reg = Read-Reg64 -Hive "HKLM" -SubKey "SYSTEM\CurrentControlSet\Services\$ServiceName" -ValueName "Start"
    if ($null -eq $s) {
        return [ordered]@{ status = "not_installed_or_restricted"; start_type = $null; state = $null; reg_start = $reg.value }
    }
    $startTypeStr = if ($null -ne $s.StartType) { $s.StartType.ToString() } else { "Unknown" }
    $stateStr     = if ($null -ne $s.Status) { $s.Status.ToString() } else { "Unknown" }
    return [ordered]@{
        status     = "present"
        state      = $stateStr
        start_type = $startTypeStr
        reg_start  = $reg.value
    }
}

function Invoke-ReadOnlyCli {
    param([string]$FileName, [string[]]$Args)
    try {
        $psi = [System.Diagnostics.ProcessStartInfo]::new()
        $psi.FileName = $FileName
        $psi.Arguments = ($Args -join " ")
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError  = $true
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow  = $true
        $proc = [System.Diagnostics.Process]::Start($psi)
        $outTask = $proc.StandardOutput.ReadToEndAsync()
        $errTask = $proc.StandardError.ReadToEndAsync()
        if (-not $proc.WaitForExit(5000)) {
            try { $proc.Kill() } catch {}
            return [ordered]@{ status = "timeout"; exit_code = -1; output = "Timed out after 5s" }
        }
        $out = $outTask.Result
        $err = $errTask.Result
        if ($proc.ExitCode -ne 0) {
            $msg = ($err + " " + $out).Trim()
            if ($msg -match '(?i)access is denied|requires elevation|отказано в доступе|требуются права') {
                return [ordered]@{ status = "elevation_required"; exit_code = $proc.ExitCode; output = $msg }
            }
            return [ordered]@{ status = "error"; exit_code = $proc.ExitCode; output = $msg }
        }
        return [ordered]@{ status = "ok"; exit_code = 0; output = $out.Trim() }
    } catch {
        return [ordered]@{ status = "error"; exit_code = -1; output = $_.Exception.Message }
    }
}

$isAdmin = Test-IsAdmin

function Safe-CimQuery {
    param([string]$ClassName, [string]$Namespace = "root\cimv2")
    try {
        return @(Get-CimInstance -Namespace $Namespace -ClassName $ClassName -OperationTimeoutSec 3 -ErrorAction Stop)
    } catch {
        return $null
    }
}

$os  = (Safe-CimQuery "Win32_OperatingSystem") | Select-Object -First 1
$cpu = (Safe-CimQuery "Win32_Processor") | Select-Object -First 1
$cs  = (Safe-CimQuery "Win32_ComputerSystem") | Select-Object -First 1

$osCaption = if ($os) { $os.Caption } else { [Environment]::OSVersion.VersionString }
$osVersion = if ($os) { $os.Version } else { [Environment]::OSVersion.Version.ToString() }
$osBuild   = if ($os) { $os.BuildNumber } else { [string][Environment]::OSVersion.Version.Build }
$cpuName   = if ($cpu) { $cpu.Name } else { [Environment]::GetEnvironmentVariable("PROCESSOR_IDENTIFIER") }
$cpuLp     = if ($cpu) { $cpu.NumberOfLogicalProcessors } else { [Environment]::ProcessorCount }
$ramGb     = if ($cs) { [math]::Round($cs.TotalPhysicalMemory / 1GB, 2) } else { $null }
$cimStatus = if ($os) { "ok" } else { "cim_restricted_in_sandbox_fallback_used" }

$vbsState = [ordered]@{ status = "unknown"; security_services_running = @(); virtualization_based_security_status = $null }
try {
    $dg = Get-CimInstance -Namespace "root\Microsoft\Windows\DeviceGuard" -ClassName Win32_DeviceGuard -OperationTimeoutSec 3 -ErrorAction Stop
    $vbsState = [ordered]@{
        status                               = "ok"
        virtualization_based_security_status = $dg.VirtualizationBasedSecurityStatus
        security_services_running            = @($dg.SecurityServicesRunning)
        security_services_configured         = @($dg.SecurityServicesConfigured)
    }
} catch {
    $vbsState = [ordered]@{ status = "elevation_or_wmi_unavailable"; error = $_.Exception.Message }
}

$registryChecks = [ordered]@{
    "core.vbs_hvci.DeviceGuard"          = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\DeviceGuard" "EnableVirtualizationBasedSecurity"
    "core.vbs_hvci.HVCI_Enabled"         = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity" "Enabled"
    "core.vbs_hvci.HVCI_Locked"          = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity" "Locked"
    "gpu.hags.HwSchMode"                 = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\GraphicsDrivers" "HwSchMode"
    "gpu.mpo.OverlayTestMode"            = Read-Reg64 "HKLM" "SOFTWARE\Microsoft\Windows\Dwm" "OverlayTestMode"
    "gaming.game_mode"                   = Read-Reg64 "HKCU" "Software\Microsoft\GameBar" "AutoGameModeEnabled"
    "gaming.gamedvr.GameDVR_Enabled"     = Read-Reg64 "HKCU" "System\GameConfigStore" "GameDVR_Enabled"
    "gaming.gamedvr.AppCaptureEnabled"   = Read-Reg64 "HKCU" "Software\Microsoft\Windows\CurrentVersion\GameDVR" "AppCaptureEnabled"
    "gaming.windowed_opt"                = Read-Reg64 "HKCU" "Software\Microsoft\DirectX\UserGpuPreferences" "DirectXUserGlobalSettings"
    "gaming.mmcss.SystemResponsiveness"  = Read-Reg64 "HKLM" "SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile" "SystemResponsiveness"
    "network.throttling_index"           = Read-Reg64 "HKLM" "SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile" "NetworkThrottlingIndex"
    "cpu.win32_priority_separation"      = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\PriorityControl" "Win32PrioritySeparation"
    "core.svchost_split_threshold"       = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control" "SvcHostSplitThresholdInKB"
    "ram.disable_paging_executive"       = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management" "DisablePagingExecutive"
    "ram.paging_files"                   = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management" "PagingFiles"
    "input.global_timer_resolution"      = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\Session Manager\kernel" "GlobalTimerResolutionRequests"
    "core.long_paths"                    = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\FileSystem" "LongPathsEnabled"
    "storage.ntfs_last_access"           = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\FileSystem" "NtfsDisableLastAccessUpdate"
    "storage.ntfs_8dot3"                 = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\FileSystem" "NtfsDisable8dot3NameCreation"
    "storage.trim_disable_delete_notify" = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\FileSystem" "DisableDeleteNotify"
    "startup.fast_startup_hiberboot"     = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\Session Manager\Power" "HiberbootEnabled"
    "privacy.allow_telemetry_policy"     = Read-Reg64 "HKLM" "SOFTWARE\Policies\Microsoft\Windows\DataCollection" "AllowTelemetry"
    "debloat.widgets_policy"             = Read-Reg64 "HKLM" "SOFTWARE\Policies\Microsoft\Dsh" "AllowNewsAndInterests"
    "core.uac_enable_lua"                = Read-Reg64 "HKLM" "SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System" "EnableLUA"
}

$serviceChecks = [ordered]@{
    "SysMain"        = Read-ServiceStatus "SysMain"
    "DiagTrack"      = Read-ServiceStatus "DiagTrack"
    "dmwappushservice" = Read-ServiceStatus "dmwappushservice"
    "WSearch"        = Read-ServiceStatus "WSearch"
    "MapsBroker"     = Read-ServiceStatus "MapsBroker"
    "RemoteRegistry" = Read-ServiceStatus "RemoteRegistry"
    "WinDefend"      = Read-ServiceStatus "WinDefend"
    "mpssvc"         = Read-ServiceStatus "mpssvc"
    "wuauserv"       = Read-ServiceStatus "wuauserv"
    "WerSvc"         = Read-ServiceStatus "WerSvc"
}

$cliChecks = [ordered]@{
    "powercfg_active_scheme" = Invoke-ReadOnlyCli "powercfg.exe" @("/getactivescheme")
    "netsh_tcp_global"       = Invoke-ReadOnlyCli "netsh.exe" @("int", "tcp", "show", "global")
    "fsutil_disablelastaccess" = Invoke-ReadOnlyCli "fsutil.exe" @("behavior", "query", "disablelastaccess")
    "fsutil_disable8dot3"    = Invoke-ReadOnlyCli "fsutil.exe" @("behavior", "query", "disable8dot3")
    "fsutil_trim"            = Invoke-ReadOnlyCli "fsutil.exe" @("behavior", "query", "DisableDeleteNotify")
    "fsutil_memoryusage"     = Invoke-ReadOnlyCli "fsutil.exe" @("behavior", "query", "memoryusage")
}

# Fallback to Registry if powercfg.exe failed in sandbox
if ($cliChecks.powercfg_active_scheme.status -ne "ok") {
    $psReg = Read-Reg64 "HKLM" "SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes" "ActivePowerScheme"
    if ($psReg.status -eq "present") {
        $cliChecks["powercfg_active_scheme"] = [ordered]@{ status = "ok_registry_fallback"; exit_code = 0; output = "ActivePowerScheme GUID: $($psReg.value)" }
    }
}

if ($isAdmin) {
    $cliChecks["bcdedit_current"] = Invoke-ReadOnlyCli "bcdedit.exe" @("/enum", "{current}")
} else {
    $cliChecks["bcdedit_current"] = [ordered]@{ status = "elevation_required"; exit_code = $null; output = "Skipped non-elevated bcdedit query" }
}

$mmaStatus = [ordered]@{ status = "unknown" }
if ($isAdmin) {
    try {
        $mma = Get-MMAgent -ErrorAction Stop
        $mmaStatus = [ordered]@{
            status                = "ok"
            memory_compression    = $mma.MemoryCompression
            application_prelaunch = $mma.ApplicationPrelaunch
            page_combining        = $mma.PageCombining
        }
    } catch {
        $mmaStatus = [ordered]@{ status = "elevation_required"; error = $_.Exception.Message }
    }
} else {
    $mmaStatus = [ordered]@{ status = "elevation_required"; error = "Requires Administrator privileges" }
}

$report = [ordered]@{
    audit_timestamp = (Get-Date).ToString("o")
    is_admin        = $isAdmin
    host_hardware   = [ordered]@{
        cim_status         = $cimStatus
        os_caption         = $osCaption
        os_version         = $osVersion
        os_build           = $osBuild
        cpu_name           = $cpuName
        logical_processors = $cpuLp
        total_ram_gb       = $ramGb
    }
    device_guard_vbs = $vbsState
    mmagent          = $mmaStatus
    registry_checks  = $registryChecks
    service_checks   = $serviceChecks
    cli_checks       = $cliChecks
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($OutPath, ($report | ConvertTo-Json -Depth 6), $utf8NoBom)

Write-Output "=== HOST READ-ONLY AUDIT ==="
Write-Output "OS: $osCaption (Build $osBuild) | Admin: $isAdmin | CIM: $cimStatus"
Write-Output "CPU: $cpuName ($cpuLp LP) | RAM GB: $ramGb"
Write-Output "Power Scheme: $($cliChecks.powercfg_active_scheme.output)"
Write-Output "BCDedit status: $($cliChecks.bcdedit_current.status)"
Write-Output "MMAgent status: $($mmaStatus.status)"
Write-Output "Saved -> $OutPath"
exit 0
