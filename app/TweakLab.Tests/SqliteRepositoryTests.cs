using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using TweakLab.Core.Models;
using TweakLab.Data;
using TweakLab.SafetyEngine;
using Xunit;

namespace TweakLab.Tests;

public sealed class SqliteRepositoryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private readonly string _snapDir;
    private readonly string _journalPath;

    public SqliteRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "TweakLab_RepoTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "test.sqlite");
        _snapDir = Path.Combine(_tempDir, "snapshots");
        _journalPath = Path.Combine(_tempDir, "change_history.jsonl");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void SeedsCatalogAndAuditAndEnforcesSchemaConstraints()
    {
        var repo = new SqliteTweakRepository();
        repo.InitializeAndSeedIfNeeded(
            _dbPath,
            @"c:\caustomtwiker\database\schema.sql",
            @"c:\caustomtwiker\database\tweaks_catalog.json",
            @"c:\caustomtwiker\database\audit_stage3.json");

        List<TweakCatalogItem> tweaks = repo.GetAllTweaks();
        List<ProjectRecord> projects = repo.GetAllProjects();
        List<AuditRunRecord> audits = repo.GetAuditRuns();

        Assert.Equal(13, projects.Count);
        Assert.Equal(134, tweaks.Count);
        Assert.Equal(134, audits.Count);
        Assert.Equal(50, tweaks.Count(t => t.ProfileTier == "tier1_recommended"));
        Assert.Equal(13, tweaks.Select(t => t.Category).Distinct().Count());

        // Verify SQLite CHECK constraint blocks recommended_profile_eligible=1 on tier4_blocked
        using var conn = new SqliteConnection($"Data Source={_dbPath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO tweaks (
                id, name, category, description, technical_rationale, mechanism_summary,
                default_state, target_state, verification_method, rollback_method,
                windows_compatibility, risk_level, risks_detail, utility_classification,
                evidence_level, profile_tier, recommended_profile_eligible,
                is_protected_security_boundary, requires_reboot, requires_admin
            ) VALUES (
                'bad.tier4', 'Bad', 'Windows Core', 'd', 't', 'm',
                'a', 'b', 'v', 'r',
                'Windows 11', 'high', 'rd', 'potentially_harmful',
                'A', 'tier4_blocked', 1,
                1, 0, 1
            );";
        Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
    }

    [Fact]
    public void SavesImmutableSnapshotWritesHistoryAndFiltersProfileImport()
    {
        var repo = new SqliteTweakRepository();
        repo.InitializeAndSeedIfNeeded(
            _dbPath,
            @"c:\caustomtwiker\database\schema.sql",
            @"c:\caustomtwiker\database\tweaks_catalog.json",
            @"c:\caustomtwiker\database\audit_stage3.json");

        string sessionGuid = Guid.NewGuid().ToString("D");
        var snap = new TweakSnapshot
        {
            SessionGuid = sessionGuid,
            TweakId = "core.long_paths",
            TweakName = "Long Paths",
            IsSimulation = true
        };
        snap.Operations.Add(new OperationSnapshot
        {
            OpOrder = 1,
            OpType = "registry",
            TargetPath = @"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem",
            ValueName = "LongPathsEnabled",
            ExistedBefore = true,
            OriginalValue = "0",
            OriginalType = "DWord",
            AppliedValue = "1",
            RollbackAction = "Restore 0"
        });

        string snapPath = repo.SaveSnapshot(snap, _snapDir);
        Assert.True(File.Exists(snapPath));
        Assert.Throws<InvalidOperationException>(() => repo.SaveSnapshot(snap, _snapDir));

        repo.AppendChangeHistory(new JournalEntry
        {
            SessionGuid = sessionGuid,
            TweakId = "core.long_paths",
            Action = "apply",
            Status = "success",
            Details = "Test entry",
            IsSimulation = true
        }, _journalPath);

        List<ChangeHistoryRecord> history = repo.GetChangeHistory();
        Assert.Single(history);
        Assert.Equal("apply", history[0].Action);
        Assert.True(File.Exists(_journalPath));

        string profilePath = Path.Combine(_tempDir, "profile.json");
        repo.ExportProfile(profilePath, "MixedProfile", new[]
        {
            "core.long_paths",
            "services.protected_defender_disable",
            "input.global_timer_resolution"
        });

        Dictionary<string, TweakSpec> map = repo.GetAllTweaks()
            .ToDictionary(t => t.Id, t => t.ToSafetySpec(), StringComparer.OrdinalIgnoreCase);

        var (accepted, rejected) = repo.ImportProfile(profilePath, map);
        Assert.Single(accepted);
        Assert.Equal("core.long_paths", accepted[0]);
        Assert.Equal(2, rejected.Count);
    }
}
