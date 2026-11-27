# PROJECT: TWEAK LAB — Stage 3 Independent Audit Classifier & Migration
# Enforces strict 4-tier classification and generates audit_stage3.json without modifying host OS.

param(
    [string]$CatalogPath = "c:\caustomtwiker\database\tweaks_catalog.json",
    [string]$AuditOutPath = "c:\caustomtwiker\database\audit_stage3.json"
)

$ErrorActionPreference = "Stop"

$raw = Get-Content -Path $CatalogPath -Raw -Encoding UTF8
$catalog = $raw | ConvertFrom-Json

# Explicit Stage 3 audit overrides for controversial/hardware-dependent/experimental items
$tier3ExperimentalIds = [System.Collections.Generic.HashSet[string]]::new([string[]]@(
    "core.bcd.disabledynamictick",
    "gaming.mmcss.system_responsiveness",
    "gaming.mmcss.tasks_games",
    "gaming.mmcss.nolazymode_alwayson_myth",
    "cpu.core_parking_min_cores",
    "cpu.win32_priority_separation",
    "cpu.procthrottlemin_100_myth",
    "gpu.hags",
    "gpu.mpo_disable",
    "gpu.mpo_min_fps_fix",
    "ram.memory_compression",
    "ram.disable_paging_executive",
    "storage.sysmain_disable",
    "network.nagle_algorithm",
    "network.ecncapability_rsc",
    "input.msi_mode_pci",
    "input.global_timer_resolution",
    "input.csrss_priority_myth",
    "debloat.search_webview2_off"
))

$benchmarkCandidates = [System.Collections.Generic.HashSet[string]]::new([string[]]@(
    "core.bcd.useplatformclock",
    "core.bcd.disabledynamictick",
    "core.vbs_hvci",
    "gaming.game_mode",
    "gaming.gamedvr_disable",
    "gaming.mmcss.system_responsiveness",
    "gaming.mmcss.tasks_games",
    "gaming.windowed_optimizations",
    "gaming.fso_disable",
    "cpu.core_parking_min_cores",
    "cpu.win32_priority_separation",
    "cpu.power_plan_ultimate",
    "cpu.power_throttling_off",
    "cpu.epp_ac_performance",
    "cpu.pcie_aspm_off",
    "cpu.boost_mode_aggressive_ac",
    "cpu.procthrottlemin_100_myth",
    "gpu.hags",
    "gpu.mpo_disable",
    "gpu.mpo_min_fps_fix",
    "ram.memory_compression",
    "ram.disable_paging_executive",
    "storage.sysmain_disable",
    "storage.ntfs_last_access",
    "storage.ntfs_8dot3",
    "network.nagle_algorithm",
    "network.throttling_index",
    "network.ecncapability_rsc",
    "network.delivery_optimization_local",
    "network.nic_eee_power_saving",
    "input.msi_mode_pci",
    "input.global_timer_resolution",
    "input.usb_selective_suspend_off",
    "services.wsearch_disable",
    "startup.startup_delay_zero",
    "startup.fast_startup_hiberboot"
))

# Hardware-specific or context-specific items that are confirmed/neutral but must stay Tier 2 (non-universal)
$tier2HardwareOrContextIds = [System.Collections.Generic.HashSet[string]]::new([string[]]@(
    "core.wpbt_disable",
    "storage.drive_write_caching_check",
    "gaming.nvidia_telemetry_disable",
    "gaming.auto_hdr_control",
    "debloat.uwp_preinstalled_curated",
    "services.dmwappushservice_disable",
    "startup.modern_standby_s0_network",
    "maintenance.periodic_reg_backup"
))

$auditRecords = [System.Collections.Generic.List[object]]::new()
$auditDate = "2026-11-27"

foreach ($t in $catalog.tweaks) {
    $stage2Class = $t.utility_classification
    $wasRecommended = [bool]$t.recommended_profile_eligible
    $prot = [bool]$t.is_protected_security_boundary

    # Independent audit verdict refinement (keep Stage 2 rationale unless strictly stricter)
    $verdict = $stage2Class
    $evLevel = $t.evidence_level
    $tier = "tier2_conditional"
    $newRecommended = $false
    $note = ""

    if ($prot -or $verdict -in @("potentially_harmful", "useless")) {
        $tier = "tier4_blocked"
        $newRecommended = $false
        if ($prot -and $t.id -eq "maintenance.powershell_execution_audit") {
            # Audit-only guardrail (protects execution policy)
            $tier = "tier1_recommended"
            $newRecommended = $false
            $note = "Аудит-контроль безопасности: не модифицирует систему, удерживает ExecutionPolicy от ослабления."
        } elseif ($prot) {
            $note = "Защитная граница безопасности Windows 11 — запрещено в автопрофилях, блокируется Safety Engine."
        } elseif ($verdict -eq "potentially_harmful") {
            $note = "Потенциально вредное изменение — заблокировано от рекомендованного и автоматического применения."
        } else {
            $note = "Бесполезное/устаревшее изменение (уровень доказательности $evLevel) — исключено из профилей."
        }
    }
    elseif ($tier3ExperimentalIds.Contains($t.id) -or $verdict -eq "unproven_hypothesis") {
        $tier = "tier3_experimental"
        $newRecommended = $false
        $note = "Спорная или недоказанная оптимизация: перенесена в Tier 3, допуск только после воспроизводимого замера A->B->A в Benchmark Lab."
    }
    elseif ($verdict -eq "conditional_benefit" -or $t.risk_level -ne "none" -or $tier2HardwareOrContextIds.Contains($t.id)) {
        $tier = "tier2_conditional"
        $newRecommended = $false
        $note = "Условная/аппаратно-зависимая оптимизация (риск: $($t.risk_level)): исключена из универсального Tier 1, применяется осознанно."
    }
    elseif ($verdict -in @("confirmed_benefit", "neutral") -and $evLevel -in @("A", "B") -and $t.risk_level -eq "none") {
        $tier = "tier1_recommended"
        $newRecommended = $true
        $note = "Подтверждённая безопасная настройка (уровень $evLevel, риск none): допущена в рекомендованный профиль Tier 1."
    }
    else {
        $tier = "tier2_conditional"
        $newRecommended = $false
        $note = "Требует дополнительного подтверждения условий применения."
    }

    # Special explicit case: maintenance.powershell_execution_audit is a protective audit policy, keep tier4_blocked = false, recommended = false
    if ($t.id -eq "maintenance.powershell_execution_audit") {
        $tier = "tier2_conditional"
        $newRecommended = $false
    }

    if ($t.PSObject.Properties.Name -contains "profile_tier") {
        $t.profile_tier = $tier
    } else {
        $t | Add-Member -NotePropertyName "profile_tier" -NotePropertyValue $tier
    }

    $t.utility_classification = $verdict
    $t.evidence_level = $evLevel
    $t.recommended_profile_eligible = $newRecommended

    $reqBench = $benchmarkCandidates.Contains($t.id)
    $recChanged = ($wasRecommended -ne $newRecommended)

    $auditRecords.Add([ordered]@{
        tweak_id               = $t.id
        auditor                = "TweakLab-Independent-Audit-v1"
        audit_date             = $auditDate
        stage2_classification  = $stage2Class
        verdict                = $verdict
        evidence_level         = $evLevel
        profile_tier           = $tier
        requires_benchmark_lab = $reqBench
        recommended_before     = $wasRecommended
        recommended_after      = $newRecommended
        recommended_changed    = $recChanged
        notes                  = $note
    })
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$catalogJson = $catalog | ConvertTo-Json -Depth 10
[System.IO.File]::WriteAllText($CatalogPath, $catalogJson, $utf8NoBom)

$auditPayload = [ordered]@{
    schema_version = "1.0.0"
    auditor        = "TweakLab-Independent-Audit-v1"
    audit_date     = $auditDate
    total_audited  = $auditRecords.Count
    records        = $auditRecords
}
[System.IO.File]::WriteAllText($AuditOutPath, ($auditPayload | ConvertTo-Json -Depth 6), $utf8NoBom)

Write-Output "Stage 3 audit complete: $($auditRecords.Count) tweaks updated."
$auditRecords | Group-Object profile_tier | Sort-Object Name | ForEach-Object {
    Write-Output ("  {0,-20} : {1}" -f $_.Name, $_.Count)
}
$changedCount = ($auditRecords | Where-Object { $_.recommended_changed }).Count
Write-Output "Recommended eligibility tightened/changed on $changedCount tweaks."
