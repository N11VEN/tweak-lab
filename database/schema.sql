-- PROJECT: TWEAK LAB
-- SQLite 3 Schema for Unified Tweak Database, Audit Tracking, Benchmark Lab & Safety Engine
-- Encoding: UTF-8

PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS projects (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    repo_url TEXT NOT NULL,
    license TEXT NOT NULL,
    open_source INTEGER NOT NULL CHECK (open_source IN (0, 1)),
    stack TEXT NOT NULL,
    rollback_support TEXT NOT NULL,
    win11_status TEXT NOT NULL,
    extracted_tweak_count INTEGER NOT NULL DEFAULT 0,
    notes TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS tweaks (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    category TEXT NOT NULL CHECK (category IN (
        'Windows Core',
        'Gaming',
        'CPU',
        'GPU',
        'RAM',
        'Storage',
        'Network',
        'Input Latency',
        'Services',
        'Startup',
        'Debloat',
        'Privacy',
        'Maintenance'
    )),
    description TEXT NOT NULL,
    technical_rationale TEXT NOT NULL,
    mechanism_summary TEXT NOT NULL,
    default_state TEXT NOT NULL,
    target_state TEXT NOT NULL,
    verification_method TEXT NOT NULL,
    rollback_method TEXT NOT NULL,
    windows_compatibility TEXT NOT NULL,
    risk_level TEXT NOT NULL CHECK (risk_level IN ('none', 'low', 'medium', 'high', 'critical')),
    risks_detail TEXT NOT NULL,
    utility_classification TEXT NOT NULL CHECK (utility_classification IN (
        'confirmed_benefit',
        'conditional_benefit',
        'unproven_hypothesis',
        'neutral',
        'useless',
        'potentially_harmful'
    )),
    evidence_level TEXT NOT NULL CHECK (evidence_level IN ('A', 'B', 'C', 'D', 'E')),
    profile_tier TEXT NOT NULL DEFAULT 'tier3_experimental' CHECK (profile_tier IN (
        'tier1_recommended',
        'tier2_conditional',
        'tier3_experimental',
        'tier4_blocked'
    )),
    recommended_profile_eligible INTEGER NOT NULL CHECK (recommended_profile_eligible IN (0, 1)),
    is_protected_security_boundary INTEGER NOT NULL DEFAULT 0 CHECK (is_protected_security_boundary IN (0, 1)),
    requires_reboot INTEGER NOT NULL DEFAULT 0 CHECK (requires_reboot IN (0, 1)),
    requires_admin INTEGER NOT NULL DEFAULT 1 CHECK (requires_admin IN (0, 1)),
    created_at TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ', 'now')),
    updated_at TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ', 'now')),
    CHECK (
        recommended_profile_eligible = 0 OR (
            profile_tier = 'tier1_recommended'
            AND utility_classification IN ('confirmed_benefit', 'neutral')
            AND evidence_level IN ('A', 'B')
            AND is_protected_security_boundary = 0
            AND risk_level = 'none'
        )
    )
);

CREATE TABLE IF NOT EXISTS tweak_operations (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tweak_id TEXT NOT NULL REFERENCES tweaks(id) ON DELETE CASCADE,
    op_order INTEGER NOT NULL DEFAULT 1,
    op_type TEXT NOT NULL CHECK (op_type IN (
        'registry',
        'service',
        'scheduled_task',
        'policy',
        'powercfg',
        'bcdedit',
        'netsh',
        'powershell_cmdlet',
        'appx',
        'feature',
        'wmi'
    )),
    target_path TEXT NOT NULL,
    value_name TEXT,
    value_type TEXT,
    default_value TEXT,
    target_value TEXT,
    rollback_action TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS tweak_sources (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tweak_id TEXT NOT NULL REFERENCES tweaks(id) ON DELETE CASCADE,
    project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    source_file_ref TEXT NOT NULL,
    project_tweak_id TEXT,
    UNIQUE (tweak_id, project_id, source_file_ref)
);

CREATE TABLE IF NOT EXISTS tweak_relations (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tweak_id TEXT NOT NULL REFERENCES tweaks(id) ON DELETE CASCADE,
    related_tweak_id TEXT NOT NULL REFERENCES tweaks(id) ON DELETE CASCADE,
    relation_type TEXT NOT NULL CHECK (relation_type IN ('depends_on', 'conflicts_with', 'supersedes')),
    notes TEXT,
    CHECK (tweak_id <> related_tweak_id),
    UNIQUE (tweak_id, related_tweak_id, relation_type)
);

CREATE TABLE IF NOT EXISTS tweak_references (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tweak_id TEXT NOT NULL REFERENCES tweaks(id) ON DELETE CASCADE,
    title TEXT NOT NULL,
    url TEXT NOT NULL,
    source_type TEXT NOT NULL CHECK (source_type IN ('microsoft_docs', 'kernel_research', 'hardware_spec', 'community_benchmark'))
);

-- Stage 3: Independent Audit Tracking
CREATE TABLE IF NOT EXISTS audit_runs (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tweak_id TEXT NOT NULL REFERENCES tweaks(id) ON DELETE CASCADE,
    auditor TEXT NOT NULL,
    audit_date TEXT NOT NULL,
    verdict TEXT NOT NULL CHECK (verdict IN (
        'confirmed_benefit',
        'conditional_benefit',
        'unproven_hypothesis',
        'neutral',
        'useless',
        'potentially_harmful'
    )),
    evidence_level TEXT NOT NULL CHECK (evidence_level IN ('A', 'B', 'C', 'D', 'E')),
    notes TEXT NOT NULL
);

-- Stage 4: Benchmark Lab Sessions
CREATE TABLE IF NOT EXISTS benchmark_sessions (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tweak_id TEXT REFERENCES tweaks(id) ON DELETE SET NULL,
    phase TEXT NOT NULL CHECK (phase IN ('baseline', 'post_apply', 'post_rollback')),
    environment_info TEXT NOT NULL,
    tool_used TEXT NOT NULL,
    metrics_json TEXT NOT NULL,
    created_at TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ', 'now'))
);

-- Stage 5: Safety Engine Snapshots & Change History
CREATE TABLE IF NOT EXISTS snapshots (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    session_guid TEXT NOT NULL,
    tweak_id TEXT NOT NULL REFERENCES tweaks(id) ON DELETE RESTRICT,
    operation_id INTEGER REFERENCES tweak_operations(id) ON DELETE SET NULL,
    captured_state_json TEXT NOT NULL,
    existed_before INTEGER NOT NULL CHECK (existed_before IN (0, 1)),
    captured_at TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ', 'now'))
);

CREATE TABLE IF NOT EXISTS change_history (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    session_guid TEXT NOT NULL,
    tweak_id TEXT NOT NULL REFERENCES tweaks(id) ON DELETE RESTRICT,
    action TEXT NOT NULL CHECK (action IN ('apply', 'rollback', 'verify')),
    status TEXT NOT NULL CHECK (status IN ('success', 'failed', 'blocked', 'reverted')),
    details TEXT,
    executed_at TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ', 'now'))
);

CREATE INDEX IF NOT EXISTS idx_tweaks_category ON tweaks(category);
CREATE INDEX IF NOT EXISTS idx_tweaks_classification ON tweaks(utility_classification);
CREATE INDEX IF NOT EXISTS idx_tweak_operations_tweak ON tweak_operations(tweak_id);
CREATE INDEX IF NOT EXISTS idx_tweak_sources_tweak ON tweak_sources(tweak_id);
CREATE INDEX IF NOT EXISTS idx_tweak_sources_project ON tweak_sources(project_id);
CREATE INDEX IF NOT EXISTS idx_change_history_session ON change_history(session_guid);
