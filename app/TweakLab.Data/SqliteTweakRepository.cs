using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TweakLab.Core.Models;
using TweakLab.SafetyEngine;

namespace TweakLab.Data;

public sealed class SqliteTweakRepository
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    public string DatabasePath { get; private set; } = string.Empty;

    public void InitializeAndSeedIfNeeded(
        string dbPath,
        string schemaSqlPath,
        string catalogJsonPath,
        string auditJsonPath,
        bool forceReload = false)
    {
        if (string.IsNullOrWhiteSpace(dbPath)) throw new ArgumentNullException(nameof(dbPath));
        DatabasePath = dbPath;

        string dbDir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrWhiteSpace(dbDir) && !Directory.Exists(dbDir))
        {
            Directory.CreateDirectory(dbDir);
        }

        string schemaSql = File.ReadAllText(schemaSqlPath, Encoding.UTF8);

        using var conn = OpenConnection();
        using (var schemaCmd = conn.CreateCommand())
        {
            schemaCmd.CommandText = schemaSql + "\nCREATE TABLE IF NOT EXISTS app_meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);";
            schemaCmd.ExecuteNonQuery();
        }

        string catalogRaw = File.ReadAllText(catalogJsonPath, Encoding.UTF8);
        string currentCatalogHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(catalogRaw))).ToLowerInvariant();
        string storedCatalogHash = ExecuteScalarString(conn, "SELECT value FROM app_meta WHERE key = 'catalog_sha256';");

        long existingTweaks = ExecuteScalarInt64(conn, "SELECT COUNT(*) FROM tweaks;");
        if (existingTweaks > 0 && !forceReload && string.Equals(storedCatalogHash, currentCatalogHash, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        if (existingTweaks > 0 && !string.Equals(storedCatalogHash, currentCatalogHash, StringComparison.OrdinalIgnoreCase))
        {
            forceReload = true;
        }

        using JsonDocument catalogDoc = JsonDocument.Parse(catalogRaw);

        JsonDocument auditDoc = null;
        if (!string.IsNullOrWhiteSpace(auditJsonPath) && File.Exists(auditJsonPath))
        {
            auditDoc = JsonDocument.Parse(File.ReadAllText(auditJsonPath, Encoding.UTF8));
        }

        using (auditDoc)
        {
            if (forceReload)
            {
                using var fkOff = conn.CreateCommand();
                fkOff.CommandText = "PRAGMA foreign_keys = OFF;";
                fkOff.ExecuteNonQuery();
            }

            using SqliteTransaction tx = conn.BeginTransaction();
            try
            {
                if (forceReload)
                {
                    using var clr = conn.CreateCommand();
                    clr.Transaction = tx;
                    clr.CommandText = @"
                        DELETE FROM audit_runs;
                        DELETE FROM tweak_references;
                        DELETE FROM tweak_relations;
                        DELETE FROM tweak_sources;
                        DELETE FROM tweak_operations;
                        DELETE FROM tweaks;
                        DELETE FROM projects;";
                    clr.ExecuteNonQuery();
                }

                // 1. Seed projects
                if (catalogDoc.RootElement.TryGetProperty("projects", out JsonElement projectsEl))
                {
                    foreach (JsonElement p in projectsEl.EnumerateArray())
                    {
                        using var cmd = conn.CreateCommand();
                        cmd.Transaction = tx;
                        cmd.CommandText = @"
                            INSERT INTO projects (id, name, repo_url, license, open_source, stack, rollback_support, win11_status, extracted_tweak_count, notes)
                            VALUES ($id, $name, $repo, $lic, $os, $stack, $rb, $w11, $cnt, $notes);";
                        cmd.Parameters.AddWithValue("$id", GetStr(p, "id"));
                        cmd.Parameters.AddWithValue("$name", GetStr(p, "name"));
                        cmd.Parameters.AddWithValue("$repo", GetStr(p, "repo_url"));
                        cmd.Parameters.AddWithValue("$lic", GetStr(p, "license"));
                        cmd.Parameters.AddWithValue("$os", GetBoolInt(p, "open_source"));
                        cmd.Parameters.AddWithValue("$stack", GetStr(p, "stack"));
                        cmd.Parameters.AddWithValue("$rb", GetStr(p, "rollback_support"));
                        cmd.Parameters.AddWithValue("$w11", GetStr(p, "win11_status"));
                        cmd.Parameters.AddWithValue("$cnt", p.TryGetProperty("extracted_tweak_count", out var cEl) ? cEl.GetInt32() : 0);
                        cmd.Parameters.AddWithValue("$notes", GetStr(p, "notes"));
                        cmd.ExecuteNonQuery();
                    }
                }

                // 2. Seed tweaks + child operations/sources/references
                var knownTweakIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var pendingRelations = new List<(string TweakId, string RelId, string RelType)>();

                if (catalogDoc.RootElement.TryGetProperty("tweaks", out JsonElement tweaksEl))
                {
                    foreach (JsonElement t in tweaksEl.EnumerateArray())
                    {
                        string tid = GetStr(t, "id");
                        knownTweakIds.Add(tid);

                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO tweaks (
                                    id, name, category, description, technical_rationale, mechanism_summary,
                                    default_state, target_state, verification_method, rollback_method,
                                    windows_compatibility, risk_level, risks_detail, utility_classification,
                                    evidence_level, profile_tier, recommended_profile_eligible,
                                    is_protected_security_boundary, requires_reboot, requires_admin
                                ) VALUES (
                                    $id, $name, $cat, $desc, $rat, $mech,
                                    $def, $tgt, $ver, $rb,
                                    $win, $risk, $rdet, $util,
                                    $ev, $tier, $rec,
                                    $prot, $reb, $adm
                                );";
                            cmd.Parameters.AddWithValue("$id", tid);
                            cmd.Parameters.AddWithValue("$name", GetStr(t, "name"));
                            cmd.Parameters.AddWithValue("$cat", GetStr(t, "category"));
                            cmd.Parameters.AddWithValue("$desc", GetStr(t, "description"));
                            cmd.Parameters.AddWithValue("$rat", GetStr(t, "technical_rationale"));
                            cmd.Parameters.AddWithValue("$mech", GetStr(t, "mechanism_summary"));
                            cmd.Parameters.AddWithValue("$def", GetStr(t, "default_state"));
                            cmd.Parameters.AddWithValue("$tgt", GetStr(t, "target_state"));
                            cmd.Parameters.AddWithValue("$ver", GetStr(t, "verification_method"));
                            cmd.Parameters.AddWithValue("$rb", GetStr(t, "rollback_method"));
                            cmd.Parameters.AddWithValue("$win", GetStr(t, "windows_compatibility", "Windows 11"));
                            cmd.Parameters.AddWithValue("$risk", GetStr(t, "risk_level", "medium"));
                            cmd.Parameters.AddWithValue("$rdet", GetStr(t, "risks_detail"));
                            cmd.Parameters.AddWithValue("$util", GetStr(t, "utility_classification", "unproven_hypothesis"));
                            cmd.Parameters.AddWithValue("$ev", GetStr(t, "evidence_level", "C"));
                            cmd.Parameters.AddWithValue("$tier", GetStr(t, "profile_tier", "tier3_experimental"));
                            cmd.Parameters.AddWithValue("$rec", GetBoolInt(t, "recommended_profile_eligible"));
                            cmd.Parameters.AddWithValue("$prot", GetBoolInt(t, "is_protected_security_boundary"));
                            cmd.Parameters.AddWithValue("$reb", GetBoolInt(t, "requires_reboot"));
                            cmd.Parameters.AddWithValue("$adm", t.TryGetProperty("requires_admin", out var admEl) && admEl.ValueKind != JsonValueKind.Null ? (admEl.GetBoolean() ? 1 : 0) : 1);
                            cmd.ExecuteNonQuery();
                        }

                        if (t.TryGetProperty("operations", out var opsEl))
                        {
                            int opOrder = 1;
                            foreach (JsonElement op in opsEl.EnumerateArray())
                            {
                                using var opCmd = conn.CreateCommand();
                                opCmd.Transaction = tx;
                                opCmd.CommandText = @"
                                    INSERT INTO tweak_operations (tweak_id, op_order, op_type, target_path, value_name, value_type, default_value, target_value, rollback_action)
                                    VALUES ($tid, $ord, $type, $path, $vname, $vtype, $def, $tgt, $rb);";
                                opCmd.Parameters.AddWithValue("$tid", tid);
                                opCmd.Parameters.AddWithValue("$ord", opOrder++);
                                opCmd.Parameters.AddWithValue("$type", GetStr(op, "op_type", "registry"));
                                opCmd.Parameters.AddWithValue("$path", GetStr(op, "target_path"));
                                opCmd.Parameters.AddWithValue("$vname", GetStr(op, "value_name"));
                                opCmd.Parameters.AddWithValue("$vtype", GetStr(op, "value_type", "String"));
                                opCmd.Parameters.AddWithValue("$def", GetStr(op, "default_value"));
                                opCmd.Parameters.AddWithValue("$tgt", GetStr(op, "target_value"));
                                opCmd.Parameters.AddWithValue("$rb", GetStr(op, "rollback_action", "Revert to captured snapshot"));
                                opCmd.ExecuteNonQuery();
                            }
                        }

                        if (t.TryGetProperty("sources", out var srcEl))
                        {
                            foreach (JsonElement s in srcEl.EnumerateArray())
                            {
                                using var srcCmd = conn.CreateCommand();
                                srcCmd.Transaction = tx;
                                srcCmd.CommandText = @"
                                    INSERT OR IGNORE INTO tweak_sources (tweak_id, project_id, source_file_ref, project_tweak_id)
                                    VALUES ($tid, $pid, $sref, $ptid);";
                                srcCmd.Parameters.AddWithValue("$tid", tid);
                                srcCmd.Parameters.AddWithValue("$pid", GetStr(s, "project_id"));
                                srcCmd.Parameters.AddWithValue("$sref", GetStr(s, "source_file_ref"));
                                srcCmd.Parameters.AddWithValue("$ptid", GetStr(s, "project_tweak_id"));
                                srcCmd.ExecuteNonQuery();
                            }
                        }

                        if (t.TryGetProperty("references", out var refEl))
                        {
                            foreach (JsonElement r in refEl.EnumerateArray())
                            {
                                using var refCmd = conn.CreateCommand();
                                refCmd.Transaction = tx;
                                refCmd.CommandText = @"
                                    INSERT INTO tweak_references (tweak_id, title, url, source_type)
                                    VALUES ($tid, $title, $url, $stype);";
                                refCmd.Parameters.AddWithValue("$tid", tid);
                                refCmd.Parameters.AddWithValue("$title", GetStr(r, "title"));
                                refCmd.Parameters.AddWithValue("$url", GetStr(r, "url"));
                                refCmd.Parameters.AddWithValue("$stype", GetStr(r, "source_type", "microsoft_docs"));
                                refCmd.ExecuteNonQuery();
                            }
                        }

                        if (t.TryGetProperty("dependencies", out var depsEl))
                        {
                            foreach (JsonElement d in depsEl.EnumerateArray())
                            {
                                string depId = d.GetString();
                                if (!string.IsNullOrWhiteSpace(depId))
                                    pendingRelations.Add((tid, depId, "depends_on"));
                            }
                        }

                        if (t.TryGetProperty("conflicts", out var confEl))
                        {
                            foreach (JsonElement c in confEl.EnumerateArray())
                            {
                                string confId = c.GetString();
                                if (!string.IsNullOrWhiteSpace(confId))
                                    pendingRelations.Add((tid, confId, "conflicts_with"));
                            }
                        }
                    }
                }

                // 3. Seed relations once all tweak IDs exist
                foreach (var rel in pendingRelations)
                {
                    if (!knownTweakIds.Contains(rel.RelId) || string.Equals(rel.TweakId, rel.RelId, StringComparison.OrdinalIgnoreCase))
                        continue;

                    using var relCmd = conn.CreateCommand();
                    relCmd.Transaction = tx;
                    relCmd.CommandText = @"
                        INSERT OR IGNORE INTO tweak_relations (tweak_id, related_tweak_id, relation_type, notes)
                        VALUES ($tid, $rid, $rtype, '');";
                    relCmd.Parameters.AddWithValue("$tid", rel.TweakId);
                    relCmd.Parameters.AddWithValue("$rid", rel.RelId);
                    relCmd.Parameters.AddWithValue("$rtype", rel.RelType);
                    relCmd.ExecuteNonQuery();
                }

                // 4. Seed audit_runs from audit_stage3.json
                if (auditDoc != null && auditDoc.RootElement.TryGetProperty("records", out JsonElement recsEl))
                {
                    foreach (JsonElement a in recsEl.EnumerateArray())
                    {
                        string tid = GetStr(a, "tweak_id");
                        if (!knownTweakIds.Contains(tid)) continue;

                        using var aCmd = conn.CreateCommand();
                        aCmd.Transaction = tx;
                        aCmd.CommandText = @"
                            INSERT INTO audit_runs (tweak_id, auditor, audit_date, verdict, evidence_level, notes)
                            VALUES ($tid, $aud, $dt, $ver, $ev, $notes);";
                        aCmd.Parameters.AddWithValue("$tid", tid);
                        aCmd.Parameters.AddWithValue("$aud", GetStr(a, "auditor", "TweakLab-Audit"));
                        aCmd.Parameters.AddWithValue("$dt", GetStr(a, "audit_date", DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
                        aCmd.Parameters.AddWithValue("$ver", GetStr(a, "verdict"));
                        aCmd.Parameters.AddWithValue("$ev", GetStr(a, "evidence_level", "C"));
                        aCmd.Parameters.AddWithValue("$notes", GetStr(a, "notes"));
                        aCmd.ExecuteNonQuery();
                    }
                }

                using (var metaCmd = conn.CreateCommand())
                {
                    metaCmd.Transaction = tx;
                    metaCmd.CommandText = "INSERT OR REPLACE INTO app_meta (key, value) VALUES ('catalog_sha256', $h);";
                    metaCmd.Parameters.AddWithValue("$h", currentCatalogHash);
                    metaCmd.ExecuteNonQuery();
                }

                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }
            finally
            {
                if (forceReload)
                {
                    using var fkOn = conn.CreateCommand();
                    fkOn.CommandText = "PRAGMA foreign_keys = ON;";
                    fkOn.ExecuteNonQuery();
                }
            }
        }
    }

    public List<TweakCatalogItem> GetAllTweaks()
    {
        using var conn = OpenConnection();
        var byId = new Dictionary<string, TweakCatalogItem>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<TweakCatalogItem>();

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
                SELECT id, name, category, description, technical_rationale, mechanism_summary,
                       default_state, target_state, verification_method, rollback_method,
                       windows_compatibility, risk_level, risks_detail, utility_classification,
                       evidence_level, profile_tier, recommended_profile_eligible,
                       is_protected_security_boundary, requires_reboot, requires_admin
                FROM tweaks
                ORDER BY category, name;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var item = new TweakCatalogItem
                {
                    Id = r.GetString(0),
                    Name = r.GetString(1),
                    Category = r.GetString(2),
                    Description = r.GetString(3),
                    TechnicalRationale = r.GetString(4),
                    MechanismSummary = r.GetString(5),
                    DefaultState = r.GetString(6),
                    TargetState = r.GetString(7),
                    VerificationMethod = r.GetString(8),
                    RollbackMethod = r.GetString(9),
                    WindowsCompatibility = r.GetString(10),
                    RiskLevel = r.GetString(11),
                    RisksDetail = r.GetString(12),
                    UtilityClassification = r.GetString(13),
                    EvidenceLevel = r.GetString(14),
                    ProfileTier = r.GetString(15),
                    RecommendedProfileEligible = r.GetInt32(16) == 1,
                    IsProtectedSecurityBoundary = r.GetInt32(17) == 1,
                    RequiresReboot = r.GetInt32(18) == 1,
                    RequiresAdmin = r.GetInt32(19) == 1
                };
                byId[item.Id] = item;
                ordered.Add(item);
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
                SELECT tweak_id, op_order, op_type, target_path, value_name, value_type, default_value, target_value, rollback_action
                FROM tweak_operations
                ORDER BY tweak_id, op_order;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (!byId.TryGetValue(r.GetString(0), out var item)) continue;
                item.Operations.Add(new OperationSpec
                {
                    OpOrder = r.GetInt32(1),
                    OpType = r.GetString(2),
                    TargetPath = r.GetString(3),
                    ValueName = r.IsDBNull(4) ? string.Empty : r.GetString(4),
                    ValueType = r.IsDBNull(5) ? string.Empty : r.GetString(5),
                    DefaultValue = r.IsDBNull(6) ? string.Empty : r.GetString(6),
                    TargetValue = r.IsDBNull(7) ? string.Empty : r.GetString(7),
                    RollbackAction = r.GetString(8)
                });
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT tweak_id, project_id, source_file_ref, project_tweak_id FROM tweak_sources;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (!byId.TryGetValue(r.GetString(0), out var item)) continue;
                item.Sources.Add(new TweakSourceRef
                {
                    ProjectId = r.GetString(1),
                    SourceFileRef = r.GetString(2),
                    ProjectTweakId = r.IsDBNull(3) ? string.Empty : r.GetString(3)
                });
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT tweak_id, related_tweak_id, relation_type FROM tweak_relations;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (!byId.TryGetValue(r.GetString(0), out var item)) continue;
                string relId = r.GetString(1);
                string relType = r.GetString(2);
                if (string.Equals(relType, "depends_on", StringComparison.OrdinalIgnoreCase))
                    item.Dependencies.Add(relId);
                else if (string.Equals(relType, "conflicts_with", StringComparison.OrdinalIgnoreCase))
                    item.Conflicts.Add(relId);
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT tweak_id, title, url, source_type FROM tweak_references;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (!byId.TryGetValue(r.GetString(0), out var item)) continue;
                item.References.Add(new TweakDocRef
                {
                    Title = r.GetString(1),
                    Url = r.GetString(2),
                    SourceType = r.GetString(3)
                });
            }
        }

        return ordered;
    }

    public List<ProjectRecord> GetAllProjects()
    {
        var list = new List<ProjectRecord>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, repo_url, license, open_source, stack, rollback_support, win11_status, extracted_tweak_count, notes FROM projects ORDER BY id;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ProjectRecord
            {
                Id = r.GetString(0),
                Name = r.GetString(1),
                RepoUrl = r.GetString(2),
                License = r.GetString(3),
                OpenSource = r.GetInt32(4) == 1,
                Stack = r.GetString(5),
                RollbackSupport = r.GetString(6),
                Win11Status = r.GetString(7),
                ExtractedTweakCount = r.GetInt32(8),
                Notes = r.GetString(9)
            });
        }
        return list;
    }

    public List<AuditRunRecord> GetAuditRuns()
    {
        var list = new List<AuditRunRecord>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, tweak_id, auditor, audit_date, verdict, evidence_level, notes FROM audit_runs ORDER BY id;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new AuditRunRecord
            {
                Id = r.GetInt64(0),
                TweakId = r.GetString(1),
                Auditor = r.GetString(2),
                AuditDate = r.GetString(3),
                Verdict = r.GetString(4),
                EvidenceLevel = r.GetString(5),
                Notes = r.GetString(6)
            });
        }
        return list;
    }

    public string SaveSnapshot(TweakSnapshot snapshot, string snapshotsDir)
    {
        if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
        if (!Directory.Exists(snapshotsDir)) Directory.CreateDirectory(snapshotsDir);

        string safeId = MakeSafeFilename(snapshot.TweakId);
        string snapFile = Path.Combine(snapshotsDir, $"{snapshot.SessionGuid}_{safeId}.json");
        if (File.Exists(snapFile))
        {
            throw new InvalidOperationException($"Refusing to overwrite immutable snapshot: {snapFile}");
        }

        string jsonPayload = JsonSerializer.Serialize(snapshot, PrettyJson);
        File.WriteAllText(snapFile, jsonPayload, Utf8NoBom);

        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        foreach (OperationSnapshot op in snapshot.Operations)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"
                INSERT INTO snapshots (session_guid, tweak_id, operation_id, captured_state_json, existed_before, captured_at)
                VALUES ($sg, $tid, NULL, $json, $existed, $at);";
            cmd.Parameters.AddWithValue("$sg", snapshot.SessionGuid);
            cmd.Parameters.AddWithValue("$tid", snapshot.TweakId);
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(op));
            cmd.Parameters.AddWithValue("$existed", op.ExistedBefore ? 1 : 0);
            cmd.Parameters.AddWithValue("$at", snapshot.CapturedAtUtc);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();

        return snapFile;
    }

    public List<SnapshotSummaryRecord> GetSnapshots(string snapshotsDir)
    {
        var list = new List<SnapshotSummaryRecord>();
        if (string.IsNullOrWhiteSpace(snapshotsDir) || !Directory.Exists(snapshotsDir)) return list;

        foreach (string file in Directory.GetFiles(snapshotsDir, "*.json"))
        {
            try
            {
                string raw = File.ReadAllText(file, Encoding.UTF8);
                TweakSnapshot snap = JsonSerializer.Deserialize<TweakSnapshot>(raw);
                if (snap == null) continue;

                list.Add(new SnapshotSummaryRecord
                {
                    SessionGuid = snap.SessionGuid,
                    TweakId = snap.TweakId,
                    TweakName = snap.TweakName,
                    CapturedAtUtc = snap.CapturedAtUtc,
                    IsSimulation = snap.IsSimulation,
                    OperationCount = snap.Operations?.Count ?? 0,
                    SnapshotFilePath = file,
                    Payload = snap
                });
            }
            catch
            {
                // Skip unreadable snapshot files gracefully.
            }
        }

        list.Sort((a, b) => string.Compare(b.CapturedAtUtc, a.CapturedAtUtc, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    public void AppendChangeHistory(JournalEntry entry, string journalJsonlPath)
    {
        if (entry == null) throw new ArgumentNullException(nameof(entry));

        string dir = Path.GetDirectoryName(journalJsonlPath);
        if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string normalizedAction = NormalizeAction(entry.Action);
        string normalizedStatus = NormalizeStatus(entry.Status);

        var lineObj = new
        {
            session_guid = entry.SessionGuid,
            tweak_id = entry.TweakId,
            action = entry.Action,
            status = entry.Status,
            details = entry.Details,
            is_simulation = entry.IsSimulation,
            executed_at_utc = entry.ExecutedAtUtc
        };
        File.AppendAllText(journalJsonlPath, JsonSerializer.Serialize(lineObj) + Environment.NewLine, Utf8NoBom);

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO change_history (session_guid, tweak_id, action, status, details, executed_at)
            VALUES ($sg, $tid, $act, $st, $det, $dt);";
        cmd.Parameters.AddWithValue("$sg", entry.SessionGuid);
        cmd.Parameters.AddWithValue("$tid", entry.TweakId);
        cmd.Parameters.AddWithValue("$act", normalizedAction);
        cmd.Parameters.AddWithValue("$st", normalizedStatus);
        cmd.Parameters.AddWithValue("$det", (entry.IsSimulation ? "[SIMULATION] " : "[LIVE] ") + (entry.Details ?? string.Empty));
        cmd.Parameters.AddWithValue("$dt", entry.ExecutedAtUtc);
        cmd.ExecuteNonQuery();
    }

    public List<ChangeHistoryRecord> GetChangeHistory()
    {
        var list = new List<ChangeHistoryRecord>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, session_guid, tweak_id, action, status, details, executed_at FROM change_history ORDER BY id DESC;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ChangeHistoryRecord
            {
                Id = r.GetInt64(0),
                SessionGuid = r.GetString(1),
                TweakId = r.GetString(2),
                Action = r.GetString(3),
                Status = r.GetString(4),
                Details = r.IsDBNull(5) ? string.Empty : r.GetString(5),
                ExecutedAtUtc = r.GetString(6)
            });
        }
        return list;
    }

    public void ExportProfile(string filePath, string profileName, IEnumerable<string> tweakIds)
    {
        var model = new ProfileExportModel
        {
            ProfileName = string.IsNullOrWhiteSpace(profileName) ? "TweakLab-Profile" : profileName,
            ExportedAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            TweakIds = new List<string>(tweakIds ?? Array.Empty<string>())
        };
        File.WriteAllText(filePath, JsonSerializer.Serialize(model, PrettyJson), Utf8NoBom);
    }

    public (List<string> Accepted, List<string> Rejected) ImportProfile(string filePath, IDictionary<string, TweakSpec> catalogMap)
    {
        var accepted = new List<string>();
        var rejected = new List<string>();

        string raw = File.ReadAllText(filePath, Encoding.UTF8);
        ProfileExportModel model = JsonSerializer.Deserialize<ProfileExportModel>(raw)
            ?? throw new InvalidDataException("Invalid profile JSON.");

        foreach (string id in model.TweakIds ?? new List<string>())
        {
            if (string.IsNullOrWhiteSpace(id) || !catalogMap.TryGetValue(id, out TweakSpec spec))
            {
                rejected.Add($"{id} (not found in catalog)");
                continue;
            }
            if (SecurityBoundaryGuard.IsBlocked(spec, out string reason))
            {
                rejected.Add($"{id} ({reason})");
                continue;
            }
            if (string.Equals(spec.ProfileTier, "tier3_experimental", StringComparison.OrdinalIgnoreCase))
            {
                rejected.Add($"{id} (Tier 3 experimental cannot be batch-imported)");
                continue;
            }
            accepted.Add(spec.Id);
        }

        return (accepted, rejected);
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection($"Data Source={DatabasePath}");
        conn.Open();
        using var fkCmd = conn.CreateCommand();
        fkCmd.CommandText = "PRAGMA foreign_keys = ON;";
        fkCmd.ExecuteNonQuery();
        return conn;
    }

    private static long ExecuteScalarInt64(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        object result = cmd.ExecuteScalar();
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private static string ExecuteScalarString(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        object result = cmd.ExecuteScalar();
        return result == null || result == DBNull.Value ? string.Empty : result.ToString() ?? string.Empty;
    }

    private static string GetStr(JsonElement el, string prop, string fallback = "")
    {
        if (el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String)
            return v.GetString() ?? fallback;
        return fallback;
    }

    private static int GetBoolInt(JsonElement el, string prop)
    {
        if (el.TryGetProperty(prop, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False))
            return v.GetBoolean() ? 1 : 0;
        return 0;
    }

    private static string MakeSafeFilename(string input)
    {
        char[] chars = (input ?? "tweak").ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (!(char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '-'))
                chars[i] = '_';
        }
        return new string(chars);
    }

    private static string NormalizeAction(string action)
    {
        if (string.Equals(action, "rollback", StringComparison.OrdinalIgnoreCase)) return "rollback";
        if (string.Equals(action, "verify", StringComparison.OrdinalIgnoreCase)) return "verify";
        return "apply";
    }

    private static string NormalizeStatus(string status)
    {
        return (status ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "success" => "success",
            "blocked" => "blocked",
            "reverted" => "reverted",
            "rolled_back" => "reverted",
            _ => "failed"
        };
    }
}
