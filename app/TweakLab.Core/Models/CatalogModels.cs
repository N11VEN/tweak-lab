using System;
using System.Collections.Generic;
using TweakLab.SafetyEngine;

namespace TweakLab.Core.Models;

public sealed class TweakSourceRef
{
    public string ProjectId { get; set; } = string.Empty;
    public string SourceFileRef { get; set; } = string.Empty;
    public string ProjectTweakId { get; set; } = string.Empty;
}

public sealed class TweakDocRef
{
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string SourceType { get; set; } = string.Empty;
}

public sealed class TweakCatalogItem
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string TechnicalRationale { get; set; } = string.Empty;
    public string MechanismSummary { get; set; } = string.Empty;
    public string DefaultState { get; set; } = string.Empty;
    public string TargetState { get; set; } = string.Empty;
    public string VerificationMethod { get; set; } = string.Empty;
    public string RollbackMethod { get; set; } = string.Empty;
    public string WindowsCompatibility { get; set; } = "Windows 11";
    public string RiskLevel { get; set; } = "none";
    public string RisksDetail { get; set; } = string.Empty;
    public string UtilityClassification { get; set; } = "neutral";
    public string EvidenceLevel { get; set; } = "B";
    public string ProfileTier { get; set; } = "tier3_experimental";
    public bool RecommendedProfileEligible { get; set; }
    public bool IsProtectedSecurityBoundary { get; set; }
    public bool RequiresReboot { get; set; }
    public bool RequiresAdmin { get; set; } = true;
    public List<string> Dependencies { get; set; } = new();
    public List<string> Conflicts { get; set; } = new();
    public List<OperationSpec> Operations { get; set; } = new();
    public List<TweakSourceRef> Sources { get; set; } = new();
    public List<TweakDocRef> References { get; set; } = new();

    public TweakSpec ToSafetySpec()
    {
        var spec = new TweakSpec
        {
            Id = Id,
            Name = Name,
            Category = Category,
            UtilityClassification = UtilityClassification,
            EvidenceLevel = EvidenceLevel,
            ProfileTier = ProfileTier,
            RiskLevel = RiskLevel,
            WindowsCompatibility = WindowsCompatibility,
            RecommendedProfileEligible = RecommendedProfileEligible,
            IsProtectedSecurityBoundary = IsProtectedSecurityBoundary,
            RequiresReboot = RequiresReboot,
            RequiresAdmin = RequiresAdmin
        };

        foreach (string dep in Dependencies)
        {
            if (!string.IsNullOrWhiteSpace(dep))
                spec.Dependencies.Add(dep);
        }

        foreach (string conf in Conflicts)
        {
            if (!string.IsNullOrWhiteSpace(conf))
                spec.Conflicts.Add(conf);
        }

        int order = 1;
        foreach (OperationSpec op in Operations)
        {
            spec.Operations.Add(new OperationSpec
            {
                OpOrder = op.OpOrder > 0 ? op.OpOrder : order,
                OpType = op.OpType,
                TargetPath = op.TargetPath,
                ValueName = op.ValueName,
                ValueType = op.ValueType,
                DefaultValue = op.DefaultValue,
                TargetValue = op.TargetValue,
                RollbackAction = op.RollbackAction
            });
            order++;
        }

        return spec;
    }
}

public sealed class ProjectRecord
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string RepoUrl { get; set; } = string.Empty;
    public string License { get; set; } = string.Empty;
    public bool OpenSource { get; set; }
    public string Stack { get; set; } = string.Empty;
    public string RollbackSupport { get; set; } = string.Empty;
    public string Win11Status { get; set; } = string.Empty;
    public int ExtractedTweakCount { get; set; }
    public string Notes { get; set; } = string.Empty;
}

public sealed class AuditRunRecord
{
    public long Id { get; set; }
    public string TweakId { get; set; } = string.Empty;
    public string Auditor { get; set; } = string.Empty;
    public string AuditDate { get; set; } = string.Empty;
    public string Verdict { get; set; } = string.Empty;
    public string EvidenceLevel { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
}

public sealed class SnapshotSummaryRecord
{
    public string SessionGuid { get; set; } = string.Empty;
    public string TweakId { get; set; } = string.Empty;
    public string TweakName { get; set; } = string.Empty;
    public string CapturedAtUtc { get; set; } = string.Empty;
    public bool IsSimulation { get; set; }
    public int OperationCount { get; set; }
    public string SnapshotFilePath { get; set; } = string.Empty;
    public TweakSnapshot Payload { get; set; }
}

public sealed class ChangeHistoryRecord
{
    public long Id { get; set; }
    public string SessionGuid { get; set; } = string.Empty;
    public string TweakId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public string ExecutedAtUtc { get; set; } = string.Empty;
}

public sealed class BenchmarkSessionRecord
{
    public string SessionId { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;
    public string Mode { get; set; } = string.Empty;
    public string TweakId { get; set; } = string.Empty;
    public string TweakName { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string ProfileTier { get; set; } = string.Empty;
    public string EvidenceLevel { get; set; } = string.Empty;
    public int RunsPerPhase { get; set; }
    public string PresentMonStatus { get; set; } = string.Empty;
    public string WprStatus { get; set; } = string.Empty;
    public string InputLatencyStatus { get; set; } = string.Empty;
    public string ManifestPath { get; set; } = string.Empty;
    public string RawJson { get; set; } = string.Empty;
}

public sealed class ProfileExportModel
{
    public string ProfileName { get; set; } = string.Empty;
    public string ExportedAtUtc { get; set; } = string.Empty;
    public List<string> TweakIds { get; set; } = new();
}
