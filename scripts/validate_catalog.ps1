# PROJECT: TWEAK LAB — Catalog Validator (Read-Only)
param(
    [string]$CatalogPath = "c:\caustomtwiker\database\tweaks_catalog.json",
    [string]$AuditPath   = "c:\caustomtwiker\database\audit_stage3.json"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $CatalogPath)) {
    Write-Error "Catalog not found: $CatalogPath"
    exit 1
}

$raw = Get-Content -Path $CatalogPath -Raw -Encoding UTF8
$catalog = $raw | ConvertFrom-Json

$allowedCategories = @(
    "Windows Core", "Gaming", "CPU", "GPU", "RAM", "Storage",
    "Network", "Input Latency", "Services", "Startup", "Debloat", "Privacy", "Maintenance"
)
$allowedClassifications = @(
    "confirmed_benefit", "conditional_benefit", "unproven_hypothesis",
    "neutral", "useless", "potentially_harmful"
)
$allowedEvidence = @("A", "B", "C", "D", "E")
$allowedRisk = @("none", "low", "medium", "high", "critical")
$allowedTiers = @("tier1_recommended", "tier2_conditional", "tier3_experimental", "tier4_blocked")
$allowedOpTypes = @(
    "registry", "service", "scheduled_task", "policy", "powercfg",
    "bcdedit", "netsh", "powershell_cmdlet", "appx", "feature", "wmi"
)

$requiredFields = @(
    "id", "name", "category", "description", "sources", "technical_rationale",
    "mechanism_summary", "operations", "default_state", "target_state",
    "verification_method", "rollback_method", "windows_compatibility",
    "dependencies", "conflicts", "risk_level", "risks_detail",
    "utility_classification", "evidence_level", "profile_tier", "recommended_profile_eligible"
)

$errors = [System.Collections.Generic.List[string]]::new()
$idSet = [System.Collections.Generic.HashSet[string]]::new()
$tweaks = @($catalog.tweaks)

foreach ($t in $tweaks) {
    if (-not $t.id) {
        $errors.Add("Tweak missing id")
        continue
    }
    if (-not $idSet.Add($t.id)) {
        $errors.Add("Duplicate tweak id: $($t.id)")
    }
    foreach ($f in $requiredFields) {
        if (-not ($t.PSObject.Properties.Name -contains $f)) {
            $errors.Add("$($t.id): missing field '$f'")
        } elseif ($null -eq $t.$f) {
            $errors.Add("$($t.id): null field '$f'")
        } elseif ($t.$f -is [string] -and [string]::IsNullOrWhiteSpace($t.$f)) {
            $errors.Add("$($t.id): empty string field '$f'")
        }
    }
    if ($allowedCategories -notcontains $t.category) {
        $errors.Add("$($t.id): invalid category '$($t.category)'")
    }
    if ($allowedClassifications -notcontains $t.utility_classification) {
        $errors.Add("$($t.id): invalid utility_classification '$($t.utility_classification)'")
    }
    if ($allowedEvidence -notcontains $t.evidence_level) {
        $errors.Add("$($t.id): invalid evidence_level '$($t.evidence_level)'")
    }
    if ($allowedRisk -notcontains $t.risk_level) {
        $errors.Add("$($t.id): invalid risk_level '$($t.risk_level)'")
    }
    if ($allowedTiers -notcontains $t.profile_tier) {
        $errors.Add("$($t.id): invalid profile_tier '$($t.profile_tier)'")
    }
    if (@($t.sources).Count -eq 0) {
        $errors.Add("$($t.id): sources array is empty")
    }
    if (@($t.operations).Count -eq 0) {
        $errors.Add("$($t.id): operations array is empty")
    } else {
        foreach ($op in $t.operations) {
            if ($allowedOpTypes -notcontains $op.op_type) {
                $errors.Add("$($t.id): invalid op_type '$($op.op_type)'")
            }
            if ([string]::IsNullOrWhiteSpace($op.target_path)) {
                $errors.Add("$($t.id): operation missing target_path")
            }
            if ([string]::IsNullOrWhiteSpace($op.rollback_action)) {
                $errors.Add("$($t.id): operation missing rollback_action")
            }
        }
    }

    # Security & Stage 3 Audit Invariant
    if ($t.recommended_profile_eligible -eq $true) {
        if ($t.profile_tier -ne "tier1_recommended") {
            $errors.Add("$($t.id): tier invariant violated — only tier1_recommended can be recommended_profile_eligible")
        }
        if ($t.utility_classification -notin @("confirmed_benefit", "neutral")) {
            $errors.Add("$($t.id): unsafe recommendation — classification '$($t.utility_classification)' cannot be recommended_profile_eligible")
        }
        if ($t.evidence_level -notin @("A", "B")) {
            $errors.Add("$($t.id): evidence invariant violated — evidence '$($t.evidence_level)' cannot be recommended_profile_eligible")
        }
        if ($t.is_protected_security_boundary -eq $true) {
            $errors.Add("$($t.id): security invariant violated — protected security boundary cannot be recommended")
        }
        if ($t.risk_level -ne "none") {
            $errors.Add("$($t.id): risk invariant violated — risk '$($t.risk_level)' cannot be in tier1 recommended profile")
        }
    }
}

# Validate project references
$projectIdSet = [System.Collections.Generic.HashSet[string]]::new()
foreach ($p in @($catalog.projects)) {
    if ($p.id) { [void]$projectIdSet.Add($p.id) }
}
if ($projectIdSet.Count -lt 13) {
    $errors.Add("Expected at least 13 studied projects in catalog.projects, found $($projectIdSet.Count)")
}
foreach ($t in $tweaks) {
    foreach ($src in @($t.sources)) {
        if (-not $projectIdSet.Contains($src.project_id)) {
            $errors.Add("$($t.id): unknown project_id '$($src.project_id)' in sources")
        }
    }
}

# Validate relations & category coverage
foreach ($t in $tweaks) {
    foreach ($dep in @($t.dependencies)) {
        if (-not $idSet.Contains($dep)) {
            $errors.Add("$($t.id): unknown dependency '$dep'")
        }
    }
    foreach ($conf in @($t.conflicts)) {
        if (-not $idSet.Contains($conf)) {
            $errors.Add("$($t.id): unknown conflict '$conf'")
        }
    }
}

foreach ($cat in $allowedCategories) {
    $cnt = ($tweaks | Where-Object { $_.category -eq $cat }).Count
    if ($cnt -eq 0) {
        $errors.Add("Category '$cat' has 0 tweaks")
    }
}

# Validate Stage 3 audit file
if (-not (Test-Path $AuditPath)) {
    $errors.Add("Missing Stage 3 audit file: $AuditPath")
} else {
    $auditObj = Get-Content -Path $AuditPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $auditIds = [System.Collections.Generic.HashSet[string]]::new()
    foreach ($rec in @($auditObj.records)) {
        if (-not $idSet.Contains($rec.tweak_id)) {
            $errors.Add("audit_stage3.json references unknown tweak_id '$($rec.tweak_id)'")
        }
        [void]$auditIds.Add($rec.tweak_id)
    }
    if ($auditIds.Count -ne $idSet.Count) {
        $errors.Add("audit_stage3.json covers $($auditIds.Count) tweaks, expected $($idSet.Count)")
    }
}

Write-Output "=== TWEAK LAB CATALOG VALIDATION ==="
Write-Output "Total tweaks: $($tweaks.Count)"
Write-Output "Errors: $($errors.Count)"
if ($errors.Count -gt 0) {
    foreach ($e in $errors) { Write-Output "  [ERR] $e" }
    exit 1
}

Write-Output "`nBy Category:"
$tweaks | Group-Object category | Sort-Object Name | ForEach-Object {
    Write-Output ("  {0,-16} : {1}" -f $_.Name, $_.Count)
}

Write-Output "`nBy Utility Classification:"
$tweaks | Group-Object utility_classification | Sort-Object Name | ForEach-Object {
    Write-Output ("  {0,-22} : {1}" -f $_.Name, $_.Count)
}

Write-Output "`nBy Evidence Level:"
$tweaks | Group-Object evidence_level | Sort-Object Name | ForEach-Object {
    Write-Output ("  {0,-4} : {1}" -f $_.Name, $_.Count)
}

Write-Output "`nBy Stage 3 Profile Tier:"
$tweaks | Group-Object profile_tier | Sort-Object Name | ForEach-Object {
    Write-Output ("  {0,-20} : {1}" -f $_.Name, $_.Count)
}

$recCount = ($tweaks | Where-Object { $_.recommended_profile_eligible -eq $true }).Count
Write-Output "`nRecommended-eligible tweaks (Tier 1): $recCount / $($tweaks.Count)"
exit 0
