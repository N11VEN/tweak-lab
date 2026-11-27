# PROJECT: TWEAK LAB — PowerShell Safety Engine Orchestrator (Stage 5)
# Provides Safe Preflight, Pre-Flight Snapshots, Append-Only Change Journal, Exact LIFO Rollback,
# Dependency/Conflict Checks, Windows Compatibility, and Protected Boundaries Enforcement.

$ErrorActionPreference = "Stop"

$script:SafetyDllPath = Join-Path $PSScriptRoot "bin\TweakLab.SafetyCore.dll"
if (-not (Test-Path $script:SafetyDllPath)) {
    & (Join-Path $PSScriptRoot "build_safety_core.ps1") | Out-Null
}
Add-Type -Path $script:SafetyDllPath

$script:DefaultCatalogPath = "c:\caustomtwiker\database\tweaks_catalog.json"
$script:DefaultStateDir    = Join-Path $PSScriptRoot "state"

function ConvertTo-TweakSpec {
    param([Parameter(Mandatory = $true)][psobject]$JsonTweak)

    $spec = [TweakLab.SafetyEngine.TweakSpec]::new()
    $spec.Id                          = [string]$JsonTweak.id
    $spec.Name                        = [string]$JsonTweak.name
    $spec.Category                    = [string]$JsonTweak.category
    $spec.UtilityClassification       = [string]$JsonTweak.utility_classification
    $spec.EvidenceLevel               = [string]$JsonTweak.evidence_level
    $spec.ProfileTier                 = if ($JsonTweak.profile_tier) { [string]$JsonTweak.profile_tier } else { "tier3_experimental" }
    $spec.RiskLevel                   = [string]$JsonTweak.risk_level
    $spec.WindowsCompatibility        = [string]$JsonTweak.windows_compatibility
    $spec.RecommendedProfileEligible  = [bool]$JsonTweak.recommended_profile_eligible
    $spec.IsProtectedSecurityBoundary = [bool]$JsonTweak.is_protected_security_boundary
    $spec.RequiresReboot              = [bool]$JsonTweak.requires_reboot
    $spec.RequiresAdmin               = if ($null -ne $JsonTweak.requires_admin) { [bool]$JsonTweak.requires_admin } else { $true }

    foreach ($d in @($JsonTweak.dependencies)) {
        if ($d) { $spec.Dependencies.Add([string]$d) }
    }
    foreach ($c in @($JsonTweak.conflicts)) {
        if ($c) { $spec.Conflicts.Add([string]$c) }
    }

    $order = 1
    foreach ($op in @($JsonTweak.operations)) {
        $os = [TweakLab.SafetyEngine.OperationSpec]::new()
        $os.OpOrder        = $order
        $os.OpType         = [string]$op.op_type
        $os.TargetPath     = [string]$op.target_path
        $os.ValueName      = if ($null -ne $op.value_name) { [string]$op.value_name } else { "" }
        $os.ValueType      = if ($null -ne $op.value_type) { [string]$op.value_type } else { "String" }
        $os.DefaultValue   = if ($null -ne $op.default_value) { [string]$op.default_value } else { "" }
        $os.TargetValue    = if ($null -ne $op.target_value) { [string]$op.target_value } else { "" }
        $os.RollbackAction = if ($null -ne $op.rollback_action) { [string]$op.rollback_action } else { "" }
        $spec.Operations.Add($os)
        $order++
    }
    return $spec
}

function Get-TweakLabCatalog {
    param([string]$CatalogPath = $script:DefaultCatalogPath)

    $raw = Get-Content -Path $CatalogPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $map = [System.Collections.Generic.Dictionary[string, TweakLab.SafetyEngine.TweakSpec]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($t in @($raw.tweaks)) {
        $spec = ConvertTo-TweakSpec -JsonTweak $t
        $map[$spec.Id] = $spec
    }
    return $map
}

function Get-SafetyHostContext {
    param(
        [switch]$ForceIsolatedVm,
        [switch]$ForceAdmin
    )

    $ctx = [TweakLab.SafetyEngine.HostContext]::new()
    if ($ForceAdmin) {
        $ctx.IsAdmin = $true
    } else {
        $id = [Security.Principal.WindowsIdentity]::GetCurrent()
        $p  = [Security.Principal.WindowsPrincipal]::new($id)
        $ctx.IsAdmin = $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    }

    $ver = [Environment]::OSVersion.Version
    $ctx.OsBuild     = [int]$ver.Build
    $ctx.IsWindows11 = ($ctx.OsBuild -ge 22000)
    $ctx.IsIsolatedVm = [bool]$ForceIsolatedVm

    # Read-only HVCI UEFI lock check
    try {
        $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64)
        try {
            $k = $base.OpenSubKey("SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", $false)
            if ($null -ne $k) {
                try {
                    $locked = $k.GetValue("Locked", $null)
                    if ($null -ne $locked -and [int]$locked -eq 1) {
                        $ctx.HvciUefiLocked = $true
                    }
                } finally { $k.Dispose() }
            }
        } finally { $base.Dispose() }
    } catch {}

    return $ctx
}

function Write-SafetyJournalEntry {
    param(
        [Parameter(Mandatory = $true)][TweakLab.SafetyEngine.JournalEntry]$Entry,
        [string]$StateDir = $script:DefaultStateDir
    )
    if (-not (Test-Path $StateDir)) { New-Item -ItemType Directory -Force -Path $StateDir | Out-Null }
    $journalPath = Join-Path $StateDir "change_history.jsonl"
    $line = ([ordered]@{
        session_guid    = $Entry.SessionGuid
        tweak_id        = $Entry.TweakId
        action          = $Entry.Action
        status          = $Entry.Status
        details         = $Entry.Details
        is_simulation   = [bool]$Entry.IsSimulation
        executed_at_utc = $Entry.ExecutedAtUtc
    } | ConvertTo-Json -Compress)

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::AppendAllText($journalPath, ($line + [Environment]::NewLine), $utf8NoBom)
    return $journalPath
}

function Save-SafetySnapshot {
    param(
        [Parameter(Mandatory = $true)][TweakLab.SafetyEngine.TweakSnapshot]$Snapshot,
        [string]$StateDir = $script:DefaultStateDir
    )
    $snapDir = Join-Path $StateDir "snapshots"
    if (-not (Test-Path $snapDir)) { New-Item -ItemType Directory -Force -Path $snapDir | Out-Null }

    $safeId = $Snapshot.TweakId -replace '[^A-Za-z0-9_.-]', '_'
    $snapFile = Join-Path $snapDir ("{0}_{1}.json" -f $Snapshot.SessionGuid, $safeId)
    if (Test-Path $snapFile) {
        throw "Refusing to overwrite existing immutable snapshot: $snapFile"
    }

    $opsArr = @()
    foreach ($op in $Snapshot.Operations) {
        $opsArr += [ordered]@{
            op_order        = $op.OpOrder
            op_type         = $op.OpType
            target_path     = $op.TargetPath
            value_name      = $op.ValueName
            existed_before  = [bool]$op.ExistedBefore
            original_value  = $op.OriginalValue
            original_type   = $op.OriginalType
            applied_value   = $op.AppliedValue
            rollback_action = $op.RollbackAction
        }
    }

    $payload = [ordered]@{
        session_guid    = $Snapshot.SessionGuid
        tweak_id        = $Snapshot.TweakId
        tweak_name      = $Snapshot.TweakName
        captured_at_utc = $Snapshot.CapturedAtUtc
        is_simulation   = [bool]$Snapshot.IsSimulation
        operations      = $opsArr
    }

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($snapFile, ($payload | ConvertTo-Json -Depth 6), $utf8NoBom)
    return $snapFile
}

function Test-SafeTweakPreflight {
    param(
        [Parameter(Mandatory = $true)][string]$TweakId,
        [TweakLab.SafetyEngine.HostContext]$HostContext = (Get-SafetyHostContext),
        [string[]]$AppliedTweakIds = @(),
        [System.Collections.Generic.Dictionary[string, TweakLab.SafetyEngine.TweakSpec]]$CatalogMap = $null,
        [switch]$AllowExperimental,
        [switch]$IsBatch
    )

    if (-not $CatalogMap) { $CatalogMap = Get-TweakLabCatalog }
    if (-not $CatalogMap.ContainsKey($TweakId)) {
        $r = [TweakLab.SafetyEngine.PreflightResult]::new()
        $r.TweakId = $TweakId
        $r.Block("Unknown tweak_id '$TweakId'.")
        return $r
    }

    $appliedSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($a in @($AppliedTweakIds)) { if ($a) { [void]$appliedSet.Add($a) } }

    $mgr = [TweakLab.SafetyEngine.SafetyTransactionManager]::new()
    return $mgr.EvaluatePreflight($CatalogMap[$TweakId], $HostContext, $appliedSet, $CatalogMap, [bool]$AllowExperimental, [bool]$IsBatch)
}

function Invoke-SafeTweakApply {
    param(
        [Parameter(Mandatory = $true)][string]$TweakId,
        [TweakLab.SafetyEngine.ISystemStateBackend]$Backend = $null,
        [TweakLab.SafetyEngine.HostContext]$HostContext = (Get-SafetyHostContext),
        [string[]]$AppliedTweakIds = @(),
        [System.Collections.Generic.Dictionary[string, TweakLab.SafetyEngine.TweakSpec]]$CatalogMap = $null,
        [string]$StateDir = $script:DefaultStateDir,
        [switch]$AllowExperimental,
        [switch]$IsBatch,
        [switch]$SimulationMode = $true,
        [switch]$LiveApply
    )

    if ($LiveApply) {
        if (-not $Backend) {
            throw "LiveApply requires an explicit validated Live OS Backend (implemented in Stage 6 application runtime)."
        }
        $isSim = $false
    } else {
        $isSim = $true
        if (-not $Backend) { $Backend = [TweakLab.SafetyEngine.InMemoryMockBackend]::new() }
    }

    if (-not $CatalogMap) { $CatalogMap = Get-TweakLabCatalog }
    if (-not $CatalogMap.ContainsKey($TweakId)) {
        throw "Unknown tweak_id '$TweakId'."
    }

    $appliedSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($a in @($AppliedTweakIds)) { if ($a) { [void]$appliedSet.Add($a) } }

    $mgr = [TweakLab.SafetyEngine.SafetyTransactionManager]::new()
    $res = $mgr.ApplyTweak($CatalogMap[$TweakId], $HostContext, $Backend, $appliedSet, $CatalogMap, [bool]$AllowExperimental, [bool]$IsBatch, $isSim)

    $snapPath = $null
    if ($null -ne $res.Snapshot -and $res.Snapshot.Operations.Count -gt 0) {
        $snapPath = Save-SafetySnapshot -Snapshot $res.Snapshot -StateDir $StateDir
    }
    $journalPath = $null
    if ($null -ne $res.Journal) {
        $journalPath = Write-SafetyJournalEntry -Entry $res.Journal -StateDir $StateDir
    }

    return [pscustomobject]@{
        SessionGuid    = $res.SessionGuid
        TweakId        = $res.TweakId
        Status         = $res.Status
        Message        = $res.Message
        RequiresReboot = $res.RequiresReboot
        SnapshotPath   = $snapPath
        JournalPath    = $journalPath
        Preflight      = $res.Preflight
        Execution      = $res
    }
}

function Invoke-SafeTweakRollback {
    param(
        [Parameter(Mandatory = $true)][string]$SnapshotPath,
        [Parameter(Mandatory = $true)][TweakLab.SafetyEngine.ISystemStateBackend]$Backend,
        [string]$StateDir = $script:DefaultStateDir
    )

    if (-not (Test-Path $SnapshotPath)) {
        throw "Snapshot file not found: $SnapshotPath"
    }

    $raw = Get-Content -Path $SnapshotPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $snap = [TweakLab.SafetyEngine.TweakSnapshot]::new()
    $snap.SessionGuid   = [string]$raw.session_guid
    $snap.TweakId       = [string]$raw.tweak_id
    $snap.TweakName     = [string]$raw.tweak_name
    $snap.CapturedAtUtc = [string]$raw.captured_at_utc
    $snap.IsSimulation  = [bool]$raw.is_simulation

    foreach ($op in @($raw.operations)) {
        $os = [TweakLab.SafetyEngine.OperationSnapshot]::new()
        $os.OpOrder        = [int]$op.op_order
        $os.OpType         = [string]$op.op_type
        $os.TargetPath     = [string]$op.target_path
        $os.ValueName      = [string]$op.value_name
        $os.ExistedBefore  = [bool]$op.existed_before
        $os.OriginalValue  = if ($null -ne $op.original_value) { [string]$op.original_value } else { $null }
        $os.OriginalType   = if ($null -ne $op.original_type) { [string]$op.original_type } else { $null }
        $os.AppliedValue   = if ($null -ne $op.applied_value) { [string]$op.applied_value } else { $null }
        $os.RollbackAction = [string]$op.rollback_action
        $snap.Operations.Add($os)
    }

    $mgr = [TweakLab.SafetyEngine.SafetyTransactionManager]::new()
    $res = $mgr.RollbackSnapshot($snap, $Backend)
    $journalPath = Write-SafetyJournalEntry -Entry $res.Journal -StateDir $StateDir

    # Rule 3 (Stage 7): NEVER delete snapshot file after rollback; keep backup immutable.
    return [pscustomobject]@{
        SessionGuid  = $res.SessionGuid
        TweakId      = $res.TweakId
        Status       = $res.Status
        Message      = $res.Message
        SnapshotKept = (Test-Path $SnapshotPath)
        JournalPath  = $journalPath
    }
}

function Get-SafetyChangeHistory {
    param([string]$StateDir = $script:DefaultStateDir)
    $journalPath = Join-Path $StateDir "change_history.jsonl"
    if (-not (Test-Path $journalPath)) { return @() }
    return @(Get-Content -Path $journalPath -Encoding UTF8 | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
}

function Get-SafetySnapshots {
    param([string]$StateDir = $script:DefaultStateDir)
    $snapDir = Join-Path $StateDir "snapshots"
    if (-not (Test-Path $snapDir)) { return @() }
    return @(Get-ChildItem -Path $snapDir -Filter "*.json" | Sort-Object LastWriteTime -Descending)
}

function New-SafeSystemRestorePoint {
    param(
        [string]$Description = "TweakLab_PreFlight",
        [switch]$SimulationMode = $true
    )
    if ($SimulationMode) {
        return [ordered]@{
            status        = "simulated_ok"
            is_simulation = $true
            description   = $Description
            created_at    = (Get-Date).ToString("o")
        }
    }
    Checkpoint-Computer -Description $Description -RestorePointType "MODIFY_SETTINGS" -ErrorAction Stop
    return [ordered]@{ status = "created"; is_simulation = $false; description = $Description }
}

Export-ModuleMember -Function @(
    "ConvertTo-TweakSpec",
    "Get-TweakLabCatalog",
    "Get-SafetyHostContext",
    "Test-SafeTweakPreflight",
    "Invoke-SafeTweakApply",
    "Invoke-SafeTweakRollback",
    "Get-SafetyChangeHistory",
    "Get-SafetySnapshots",
    "New-SafeSystemRestorePoint"
)
