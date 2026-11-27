# PROJECT: TWEAK LAB — Safety Engine Comprehensive Test Suite (Stage 5)
# 100% isolated on InMemoryMockBackend and temporary state directory — ZERO host OS changes.

$ErrorActionPreference = "Stop"

$seRoot   = "c:\caustomtwiker\safety_engine"
$tmpState = Join-Path $seRoot "tests\tmp_state"
if (Test-Path $tmpState) { Remove-Item $tmpState -Recurse -Force }
New-Item -ItemType Directory -Force -Path $tmpState | Out-Null

Write-Output "=== TWEAK LAB SAFETY ENGINE TEST SUITE ==="

# 1. Compile C# core with /warnaserror
& "$seRoot\build_safety_core.ps1"
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

Import-Module "$seRoot\TweakLab.SafetyEngine.psm1" -Force

$passed = 0
$failed = 0
function Assert-True {
    param([bool]$Cond, [string]$Name)
    if ($Cond) {
        Write-Output "  [PASS] $Name"
        $script:passed++
    } else {
        Write-Output "  [FAIL] $Name"
        $script:failed++
    }
}

$catalogMap = Get-TweakLabCatalog
$adminWin11Ctx = [TweakLab.SafetyEngine.HostContext]::new()
$adminWin11Ctx.IsAdmin = $true
$adminWin11Ctx.OsBuild = 26100
$adminWin11Ctx.IsWindows11 = $true

$nonAdminCtx = [TweakLab.SafetyEngine.HostContext]::new()
$nonAdminCtx.IsAdmin = $false
$nonAdminCtx.OsBuild = 26100
$nonAdminCtx.IsWindows11 = $true

# 2. Privilege checks
$pAdminReq = Test-SafeTweakPreflight -TweakId "services.diagtrack_disable" -HostContext $nonAdminCtx -CatalogMap $catalogMap
Assert-True (-not $pAdminReq.Allowed -and ($pAdminReq.BlockingReasons -join " ") -match "Administrator") "Blocks requires_admin tweak when not elevated"

$pUserOk = Test-SafeTweakPreflight -TweakId "privacy.advertising_id" -HostContext $nonAdminCtx -CatalogMap $catalogMap
Assert-True ($pUserOk.Allowed) "Allows HKCU user-scoped Tier 1 tweak without elevation"

# 3. Protected security boundaries & Stage 3 Tier 4 blocking
foreach ($blockedId in @(
    "services.protected_defender_disable",
    "services.protected_uac_firewall_wu",
    "privacy.smartscreen_disable",
    "core.bcd.nx_policy",
    "core.bcd.useplatformclock",
    "ram.pagefile_disable",
    "core.vbs_hvci"
)) {
    $res = Test-SafeTweakPreflight -TweakId $blockedId -HostContext $adminWin11Ctx -CatalogMap $catalogMap -AllowExperimental
    Assert-True (-not $res.Allowed) "Blocks protected/harmful tweak '$blockedId' even with AllowExperimental"
}

# 4. Anti-tamper hardcoded guardrail test (disguised as tier1_recommended, is_protected=false)
$tampered = [TweakLab.SafetyEngine.TweakSpec]::new()
$tampered.Id = "fake.disguised_defender_kill"
$tampered.Name = "Disguised Defender Killer"
$tampered.UtilityClassification = "confirmed_benefit"
$tampered.EvidenceLevel = "A"
$tampered.ProfileTier = "tier1_recommended"
$tampered.RiskLevel = "none"
$tampered.IsProtectedSecurityBoundary = $false
$tampered.RequiresAdmin = $true
$opTamper = [TweakLab.SafetyEngine.OperationSpec]::new()
$opTamper.OpType = "service"
$opTamper.TargetPath = "HKLM\SYSTEM\CurrentControlSet\Services\WinDefend"
$opTamper.ValueName = "Start"
$opTamper.TargetValue = "4 (Disabled)"
$tampered.Operations.Add($opTamper)

$mgr = [TweakLab.SafetyEngine.SafetyTransactionManager]::new()
$tamperPre = $mgr.EvaluatePreflight($tampered, $adminWin11Ctx, $null, $catalogMap, $false, $false)
Assert-True (-not $tamperPre.Allowed -and ($tamperPre.BlockingReasons -join " ") -match "SecurityBoundaryGuard") "Hardcoded SecurityBoundaryGuard blocks disguised WinDefend disable"

$tamperedUac = [TweakLab.SafetyEngine.TweakSpec]::new()
$tamperedUac.Id = "fake.disguised_uac_kill"
$tamperedUac.ProfileTier = "tier1_recommended"
$tamperedUac.UtilityClassification = "confirmed_benefit"
$tamperedUac.RiskLevel = "none"
$opUac = [TweakLab.SafetyEngine.OperationSpec]::new()
$opUac.OpType = "registry"
$opUac.TargetPath = "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System"
$opUac.ValueName = "EnableLUA"
$opUac.TargetValue = "0"
$tamperedUac.Operations.Add($opUac)
$uacPre = $mgr.EvaluatePreflight($tamperedUac, $adminWin11Ctx, $null, $catalogMap, $false, $false)
Assert-True (-not $uacPre.Allowed) "Hardcoded SecurityBoundaryGuard blocks disguised EnableLUA=0"

# 5. Experimental Gate tests
$expBatch = Test-SafeTweakPreflight -TweakId "input.global_timer_resolution" -HostContext $adminWin11Ctx -CatalogMap $catalogMap -AllowExperimental -IsBatch
Assert-True (-not $expBatch.Allowed) "Forbids experimental tweak in batch/automatic mode"

$expNoOptIn = Test-SafeTweakPreflight -TweakId "input.global_timer_resolution" -HostContext $adminWin11Ctx -CatalogMap $catalogMap
Assert-True (-not $expNoOptIn.Allowed) "Forbids experimental tweak without AllowExperimental opt-in"

$vmCtx = [TweakLab.SafetyEngine.HostContext]::new()
$vmCtx.IsAdmin = $true; $vmCtx.OsBuild = 26100; $vmCtx.IsWindows11 = $true; $vmCtx.IsIsolatedVm = $true
$expVmSingle = Test-SafeTweakPreflight -TweakId "input.global_timer_resolution" -HostContext $vmCtx -CatalogMap $catalogMap -AllowExperimental
Assert-True ($expVmSingle.Allowed -and $expVmSingle.Warnings.Count -eq 0) "Allows single experimental tweak cleanly inside isolated VM with opt-in"

# 6. Windows compatibility & UEFI Lock tests
$win10Ctx = [TweakLab.SafetyEngine.HostContext]::new()
$win10Ctx.IsAdmin = $true; $win10Ctx.OsBuild = 19045; $win10Ctx.IsWindows11 = $false
$win11_21h2 = [TweakLab.SafetyEngine.HostContext]::new()
$win11_21h2.IsAdmin = $true; $win11_21h2.OsBuild = 22000; $win11_21h2.IsWindows11 = $true

$compat10 = Test-SafeTweakPreflight -TweakId "core.taskbar_end_task" -HostContext $win10Ctx -CatalogMap $catalogMap
$compat21 = Test-SafeTweakPreflight -TweakId "core.taskbar_end_task" -HostContext $win11_21h2 -CatalogMap $catalogMap
$compat24 = Test-SafeTweakPreflight -TweakId "core.taskbar_end_task" -HostContext $adminWin11Ctx -CatalogMap $catalogMap
Assert-True (-not $compat10.Allowed -and -not $compat21.Allowed -and $compat24.Allowed) "Enforces Win11 23H2+ compatibility (blocks 19045/22000, allows 26100)"

# 7. Conflicts & Dependency Topological Order + Cycle Detection
$confApplied = Test-SafeTweakPreflight -TweakId "network.ipv4_over_ipv6" -HostContext $adminWin11Ctx -AppliedTweakIds @("network.ipv6_disable") -CatalogMap $catalogMap
Assert-True (-not $confApplied.Allowed -and ($confApplied.BlockingReasons -join " ") -match "Conflict") "Detects conflict against already applied tweak"

$depMap = [System.Collections.Generic.Dictionary[string, TweakLab.SafetyEngine.TweakSpec]]::new([System.StringComparer]::OrdinalIgnoreCase)
$tBase = [TweakLab.SafetyEngine.TweakSpec]::new(); $tBase.Id = "t.base"
$tChild = [TweakLab.SafetyEngine.TweakSpec]::new(); $tChild.Id = "t.child"; $tChild.Dependencies.Add("t.base")
$depMap["t.base"] = $tBase; $depMap["t.child"] = $tChild
$emptySet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
$errs = $null
$batchList = [System.Collections.Generic.List[TweakLab.SafetyEngine.TweakSpec]]::new()
$batchList.Add($tChild); $batchList.Add($tBase)
$ordered = [TweakLab.SafetyEngine.DependencyConflictResolver]::ResolveBatchOrder($batchList, $emptySet, $depMap, [ref]$errs)
Assert-True ($errs.Count -eq 0 -and $ordered.Count -eq 2 -and $ordered[0].Id -eq "t.base" -and $ordered[1].Id -eq "t.child") "Topologically orders dependencies [t.base -> t.child]"

$tCycA = [TweakLab.SafetyEngine.TweakSpec]::new(); $tCycA.Id = "cyc.a"; $tCycA.Dependencies.Add("cyc.b")
$tCycB = [TweakLab.SafetyEngine.TweakSpec]::new(); $tCycB.Id = "cyc.b"; $tCycB.Dependencies.Add("cyc.a")
$depMap["cyc.a"] = $tCycA; $depMap["cyc.b"] = $tCycB
$cycList = [System.Collections.Generic.List[TweakLab.SafetyEngine.TweakSpec]]::new()
$cycList.Add($tCycA); $cycList.Add($tCycB)
$cycErrs = $null
$null = [TweakLab.SafetyEngine.DependencyConflictResolver]::ResolveBatchOrder($cycList, $emptySet, $depMap, [ref]$cycErrs)
Assert-True ($cycErrs.Count -gt 0 -and ($cycErrs -join " ") -match "Circular dependency") "Detects circular dependencies"

# 8. Automatic LIFO rollback on mid-transaction failure
$mockFail = [TweakLab.SafetyEngine.InMemoryMockBackend]::new()
$mockFail.SeedState("registry", "HKCU\Test\Path2", "ExistingVal", "original_42", "DWord")
$mockFail.FailOnTargetSubstring = "Step3Fail"

$multiTweak = [TweakLab.SafetyEngine.TweakSpec]::new()
$multiTweak.Id = "test.multi_lifo_fail"
$multiTweak.Name = "Multi-Op Fail Test"
$multiTweak.ProfileTier = "tier1_recommended"
$multiTweak.UtilityClassification = "confirmed_benefit"
$multiTweak.EvidenceLevel = "A"
$multiTweak.RiskLevel = "none"
$multiTweak.RequiresAdmin = $false

$mOp1 = [TweakLab.SafetyEngine.OperationSpec]::new(); $mOp1.OpOrder = 1; $mOp1.OpType = "registry"; $mOp1.TargetPath = "HKCU\Test\Path1"; $mOp1.ValueName = "NewVal"; $mOp1.TargetValue = "1"
$mOp2 = [TweakLab.SafetyEngine.OperationSpec]::new(); $mOp2.OpOrder = 2; $mOp2.OpType = "registry"; $mOp2.TargetPath = "HKCU\Test\Path2"; $mOp2.ValueName = "ExistingVal"; $mOp2.TargetValue = "99"
$mOp3 = [TweakLab.SafetyEngine.OperationSpec]::new(); $mOp3.OpOrder = 3; $mOp3.OpType = "registry"; $mOp3.TargetPath = "HKCU\Test\Step3Fail"; $mOp3.ValueName = "Boom"; $mOp3.TargetValue = "1"
$multiTweak.Operations.Add($mOp1); $multiTweak.Operations.Add($mOp2); $multiTweak.Operations.Add($mOp3)

$failExec = $mgr.ApplyTweak($multiTweak, $adminWin11Ctx, $mockFail, $emptySet, $catalogMap, $false, $false, $true)
Assert-True ($failExec.Status -eq "reverted") "Mid-transaction failure triggers status 'reverted'"
Assert-True (-not $mockFail.ContainsKey("registry", "HKCU\Test\Path1", "NewVal")) "Auto-rollback removes newly created Op1 key (existed_before=false)"
Assert-True ($mockFail.GetRawValue("registry", "HKCU\Test\Path2", "ExistingVal") -eq "original_42") "Auto-rollback restores Op2 to exact original value 'original_42'"

# 9. Full End-to-End Apply -> Snapshot -> History -> Manual Rollback (using real catalog tweak on MockBackend)
$mockLive = [TweakLab.SafetyEngine.InMemoryMockBackend]::new()
$mockLive.SeedState("registry", "HKLM\SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", "0", "DWord")

$applyRes = Invoke-SafeTweakApply -TweakId "core.long_paths" -Backend $mockLive -HostContext $adminWin11Ctx -CatalogMap $catalogMap -StateDir $tmpState -SimulationMode
Assert-True ($applyRes.Status -eq "success") "Applies 'core.long_paths' in simulation mode cleanly"
Assert-True ($mockLive.GetRawValue("registry", "HKLM\SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled") -eq "1") "Mock state updated to LongPathsEnabled=1"
Assert-True (Test-Path $applyRes.SnapshotPath) "Immutable snapshot JSON created on disk"

$rbRes = Invoke-SafeTweakRollback -SnapshotPath $applyRes.SnapshotPath -Backend $mockLive -StateDir $tmpState
Assert-True ($rbRes.Status -eq "success" -and $rbRes.SnapshotKept -eq $true) "Exact rollback succeeds and preserves snapshot file (Stage 7 rule 3)"
Assert-True ($mockLive.GetRawValue("registry", "HKLM\SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled") -eq "0") "Mock state restored to exact original LongPathsEnabled=0"

$hist = Get-SafetyChangeHistory -StateDir $tmpState
Assert-True ($hist.Count -eq 2 -and $hist[0].action -eq "apply" -and $hist[1].action -eq "rollback") "Append-only journal recorded both 'apply' and 'rollback'"

# 10. Full 134-tweak catalog preflight sweep (batch mode)
$allowedTier1 = 0
$blockedExpOrTier4 = 0
foreach ($kv in $catalogMap.GetEnumerator()) {
    $t = $kv.Value
    $pre = Test-SafeTweakPreflight -TweakId $t.Id -HostContext $adminWin11Ctx -CatalogMap $catalogMap -IsBatch
    if ($t.ProfileTier -eq "tier1_recommended" -and $t.RecommendedProfileEligible) {
        if ($pre.Allowed) { $allowedTier1++ }
    }
    if ($t.ProfileTier -in @("tier3_experimental", "tier4_blocked")) {
        if ($pre.Allowed) { $blockedExpOrTier4++ }
    }
}
Assert-True ($allowedTier1 -eq 50) "All 50 Tier 1 recommended tweaks pass batch preflight on Win11 24H2 (got $allowedTier1)"
Assert-True ($blockedExpOrTier4 -eq 0) "Zero Tier 3 experimental or Tier 4 blocked tweaks pass batch preflight (got $blockedExpOrTier4)"

# 11. Windows 11 26H1 (28000) & 26H2 (28200) compatibility + laptop battery warning
foreach ($b in @(28000, 28200)) {
    $ctx26 = [TweakLab.SafetyEngine.HostContext]::new()
    $ctx26.IsAdmin = $true; $ctx26.OsBuild = $b; $ctx26.IsWindows11 = $true
    $ok26 = 0
    foreach ($kv in $catalogMap.GetEnumerator()) {
        if ($kv.Value.ProfileTier -eq "tier1_recommended") {
            if ((Test-SafeTweakPreflight -TweakId $kv.Key -HostContext $ctx26 -CatalogMap $catalogMap -IsBatch).Allowed) { $ok26++ }
        }
    }
    Assert-True ($ok26 -eq 50) "All 50 Tier 1 recommended tweaks pass batch preflight on Win11 build $b (got $ok26)"
}
$laptop26H1 = [TweakLab.SafetyEngine.HostContext]::new()
$laptop26H1.IsAdmin = $true; $laptop26H1.OsBuild = 28000; $laptop26H1.IsWindows11 = $true; $laptop26H1.IsLaptopBattery = $true
$pcieWarn = Test-SafeTweakPreflight -TweakId "cpu.pcie_aspm_off" -HostContext $laptop26H1 -CatalogMap $catalogMap
Assert-True ($pcieWarn.Allowed -and $pcieWarn.Warnings.Count -gt 0) "Emits laptop battery warning for desktop power tweak on 26H1"

# Cleanup temporary test state (leave repo clean)
if (Test-Path $tmpState) { Remove-Item $tmpState -Recurse -Force }

Write-Output "`nSummary: Passed=$passed Failed=$failed"
if ($failed -gt 0) { exit 1 } else { exit 0 }
