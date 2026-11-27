# PROJECT: TWEAK LAB — Deterministic SQLite Seed Generator
param(
    [string]$CatalogPath = "c:\caustomtwiker\database\tweaks_catalog.json",
    [string]$AuditPath   = "c:\caustomtwiker\database\audit_stage3.json",
    [string]$SummaryPath = "c:\caustomtwiker\research\raw_inventory\projects_summary.json",
    [string]$OutSqlPath  = "c:\caustomtwiker\database\seed.sql"
)

$ErrorActionPreference = "Stop"

function SqlStr {
    param([AllowNull()][object]$Val)
    if ($null -eq $Val) { return "NULL" }
    $s = [string]$Val
    $s = $s.Replace("'", "''")
    return "'$s'"
}

function SqlBool {
    param([bool]$Val)
    if ($Val) { return "1" } else { return "0" }
}

$catalog = Get-Content -Path $CatalogPath -Raw -Encoding UTF8 | ConvertFrom-Json
$summaryMap = @{}
if (Test-Path $SummaryPath) {
    $sumArr = Get-Content -Path $SummaryPath -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($item in $sumArr) { $summaryMap[$item.id] = $item }
}

$sb = [System.Text.StringBuilder]::new()
[void]$sb.AppendLine("-- PROJECT: TWEAK LAB — Generated Seed Data")
[void]$sb.AppendLine("-- Generated from tweaks_catalog.json and projects_summary.json")
[void]$sb.AppendLine("PRAGMA foreign_keys = ON;")
[void]$sb.AppendLine("BEGIN TRANSACTION;")
[void]$sb.AppendLine("")

# 1. Projects
foreach ($p in $catalog.projects) {
    $cnt = if ($p.extracted_tweak_count) { [int]$p.extracted_tweak_count } else { 0 }
    $osVal = if ($p.open_source) { 1 } else { 0 }
    [void]$sb.AppendLine(
        "INSERT OR REPLACE INTO projects (id, name, repo_url, license, open_source, stack, rollback_support, win11_status, extracted_tweak_count, notes) VALUES (" +
        (SqlStr $p.id) + ", " + (SqlStr $p.name) + ", " + (SqlStr $p.repo_url) + ", " + (SqlStr $p.license) + ", " +
        $osVal + ", " + (SqlStr $p.stack) + ", " + (SqlStr $p.rollback_support) + ", " + (SqlStr $p.win11_status) + ", " +
        $cnt + ", " + (SqlStr $p.notes) + ");"
    )
}
[void]$sb.AppendLine("")

# 2. Tweaks + Operations + Sources + Relations + References
foreach ($t in $catalog.tweaks) {
    $prot = if ($null -ne $t.is_protected_security_boundary) { [bool]$t.is_protected_security_boundary } else { $false }
    $reb  = if ($null -ne $t.requires_reboot) { [bool]$t.requires_reboot } else { $false }
    $adm  = if ($null -ne $t.requires_admin) { [bool]$t.requires_admin } else { $true }

    $tier = if ($t.profile_tier) { $t.profile_tier } else { "tier3_experimental" }
    [void]$sb.AppendLine(
        "INSERT OR REPLACE INTO tweaks (id, name, category, description, technical_rationale, mechanism_summary, default_state, target_state, verification_method, rollback_method, windows_compatibility, risk_level, risks_detail, utility_classification, evidence_level, profile_tier, recommended_profile_eligible, is_protected_security_boundary, requires_reboot, requires_admin) VALUES (" +
        (SqlStr $t.id) + ", " + (SqlStr $t.name) + ", " + (SqlStr $t.category) + ", " + (SqlStr $t.description) + ", " +
        (SqlStr $t.technical_rationale) + ", " + (SqlStr $t.mechanism_summary) + ", " + (SqlStr $t.default_state) + ", " +
        (SqlStr $t.target_state) + ", " + (SqlStr $t.verification_method) + ", " + (SqlStr $t.rollback_method) + ", " +
        (SqlStr $t.windows_compatibility) + ", " + (SqlStr $t.risk_level) + ", " + (SqlStr $t.risks_detail) + ", " +
        (SqlStr $t.utility_classification) + ", " + (SqlStr $t.evidence_level) + ", " + (SqlStr $tier) + ", " +
        (SqlBool ([bool]$t.recommended_profile_eligible)) + ", " + (SqlBool $prot) + ", " + (SqlBool $reb) + ", " + (SqlBool $adm) + ");"
    )

    $order = 1
    foreach ($op in $t.operations) {
        [void]$sb.AppendLine(
            "INSERT INTO tweak_operations (tweak_id, op_order, op_type, target_path, value_name, value_type, default_value, target_value, rollback_action) VALUES (" +
            (SqlStr $t.id) + ", $order, " + (SqlStr $op.op_type) + ", " + (SqlStr $op.target_path) + ", " +
            (SqlStr $op.value_name) + ", " + (SqlStr $op.value_type) + ", " + (SqlStr $op.default_value) + ", " +
            (SqlStr $op.target_value) + ", " + (SqlStr $op.rollback_action) + ");"
        )
        $order++
    }

    foreach ($src in $t.sources) {
        [void]$sb.AppendLine(
            "INSERT OR IGNORE INTO tweak_sources (tweak_id, project_id, source_file_ref, project_tweak_id) VALUES (" +
            (SqlStr $t.id) + ", " + (SqlStr $src.project_id) + ", " + (SqlStr $src.source_file_ref) + ", " + (SqlStr $src.project_tweak_id) + ");"
        )
    }

    foreach ($ref in @($t.references)) {
        [void]$sb.AppendLine(
            "INSERT INTO tweak_references (tweak_id, title, url, source_type) VALUES (" +
            (SqlStr $t.id) + ", " + (SqlStr $ref.title) + ", " + (SqlStr $ref.url) + ", " + (SqlStr $ref.source_type) + ");"
        )
    }
}

[void]$sb.AppendLine("")
# 3. Relations (after all tweaks inserted)
foreach ($t in $catalog.tweaks) {
    foreach ($dep in @($t.dependencies)) {
        [void]$sb.AppendLine(
            "INSERT OR IGNORE INTO tweak_relations (tweak_id, related_tweak_id, relation_type, notes) VALUES (" +
            (SqlStr $t.id) + ", " + (SqlStr $dep) + ", 'depends_on', NULL);"
        )
    }
    foreach ($conf in @($t.conflicts)) {
        [void]$sb.AppendLine(
            "INSERT OR IGNORE INTO tweak_relations (tweak_id, related_tweak_id, relation_type, notes) VALUES (" +
            (SqlStr $t.id) + ", " + (SqlStr $conf) + ", 'conflicts_with', NULL);"
        )
    }
}

[void]$sb.AppendLine("")
# 4. Stage 3 Independent Audit Runs
$auditInserted = 0
if (Test-Path $AuditPath) {
    $auditObj = Get-Content -Path $AuditPath -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($rec in @($auditObj.records)) {
        [void]$sb.AppendLine(
            "INSERT INTO audit_runs (tweak_id, auditor, audit_date, verdict, evidence_level, notes) VALUES (" +
            (SqlStr $rec.tweak_id) + ", " + (SqlStr $rec.auditor) + ", " + (SqlStr $rec.audit_date) + ", " +
            (SqlStr $rec.verdict) + ", " + (SqlStr $rec.evidence_level) + ", " + (SqlStr $rec.notes) + ");"
        )
        $auditInserted++
    }
}

[void]$sb.AppendLine("")
[void]$sb.AppendLine("COMMIT;")

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($OutSqlPath, $sb.ToString(), $utf8NoBom)
Write-Output "Generated $OutSqlPath with $(@($catalog.tweaks).Count) tweaks, $(@($catalog.projects).Count) projects, and $auditInserted audit_runs."
