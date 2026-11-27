using System;
using System.Collections.Generic;
using System.IO;

namespace TweakLab.Core.Models;

public sealed class AppSettings
{
    public bool LiveApplyEnabled { get; set; }
    public bool AllowExperimentalTweaks { get; set; }
    public bool IsIsolatedVm { get; set; }
    public string WorkspaceRoot { get; set; } = string.Empty;
    public string CatalogPath { get; set; } = string.Empty;
    public string AuditPath { get; set; } = string.Empty;
    public string SchemaPath { get; set; } = string.Empty;
    public string SqliteDbPath { get; set; } = string.Empty;
    public string SnapshotsDir { get; set; } = string.Empty;
    public string JournalPath { get; set; } = string.Empty;
    public string BenchmarkLabDir { get; set; } = string.Empty;
    public string HostAuditFallbackPath { get; set; } = string.Empty;
    public string PresentMonPath { get; set; } = "presentmon.exe";
    public string WprPath { get; set; } = "wpr.exe";
    public string UpdateManifestUrl { get; set; } = "https://github.com/N11VEN/tweak-lab/releases/latest/download/update-manifest.json";

    public static string ResolveDefaultWorkspaceRoot(string probeStartDir = null)
    {
        string current = string.IsNullOrWhiteSpace(probeStartDir)
            ? AppContext.BaseDirectory
            : probeStartDir;

        try
        {
            DirectoryInfo dir = new DirectoryInfo(Path.GetFullPath(current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
            for (int depth = 0; depth < 7 && dir != null; depth++)
            {
                if (File.Exists(Path.Combine(dir.FullName, "database", "tweaks_catalog.json")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }
        catch
        {
            // Fall back to AppContext.BaseDirectory on malformed path.
        }

        return AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static string GetSettingsFilePath(string workspaceRoot = null)
    {
        string root = string.IsNullOrWhiteSpace(workspaceRoot) ? ResolveDefaultWorkspaceRoot() : workspaceRoot;
        string devAppDir = Path.Combine(root, "app");
        return Directory.Exists(devAppDir)
            ? Path.Combine(devAppDir, "settings.json")
            : Path.Combine(root, "settings.json");
    }

    public static AppSettings CreateForWorkspace(string workspaceRoot = null, string stateDirOverride = null, string sqlitePathOverride = null)
    {
        string root = string.IsNullOrWhiteSpace(workspaceRoot) ? ResolveDefaultWorkspaceRoot() : workspaceRoot;
        string defaultStateRoot = Directory.Exists(Path.Combine(root, "safety_engine"))
            ? Path.Combine(root, "safety_engine", "state")
            : Path.Combine(root, "state");
        string stateDir = string.IsNullOrWhiteSpace(stateDirOverride) ? defaultStateRoot : stateDirOverride;

        return new AppSettings
        {
            LiveApplyEnabled = false,
            AllowExperimentalTweaks = false,
            IsIsolatedVm = false,
            WorkspaceRoot = root,
            CatalogPath = Path.Combine(root, "database", "tweaks_catalog.json"),
            AuditPath = Path.Combine(root, "database", "audit_stage3.json"),
            SchemaPath = Path.Combine(root, "database", "schema.sql"),
            SqliteDbPath = string.IsNullOrWhiteSpace(sqlitePathOverride)
                ? Path.Combine(root, "database", "tweaklab.sqlite")
                : sqlitePathOverride,
            SnapshotsDir = Path.Combine(stateDir, "snapshots"),
            JournalPath = Path.Combine(stateDir, "change_history.jsonl"),
            BenchmarkLabDir = Path.Combine(root, "benchmark_lab"),
            HostAuditFallbackPath = Path.Combine(root, "research", "raw_inventory", "host_audit_readonly.json")
        };
    }
}

public sealed class DriveInfoModel
{
    public string Name { get; set; } = string.Empty;
    public string Format { get; set; } = string.Empty;
    public string DriveType { get; set; } = string.Empty;
    public double TotalGb { get; set; }
    public double FreeGb { get; set; }
}

public sealed class NicInfoModel
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public long SpeedMbps { get; set; }
}

public sealed class KeyValueProbeItem
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
}

public sealed class HardwareOverviewModel
{
    public string OsCaption { get; set; } = string.Empty;
    public string OsDisplayVersion { get; set; } = string.Empty;
    public int OsBuild { get; set; }
    public bool IsWindows11 { get; set; }
    public bool IsAdmin { get; set; }
    public bool HasBattery { get; set; }
    public string CpuName { get; set; } = "Неизвестный процессор";
    public int LogicalProcessors { get; set; }
    public double TotalRamGb { get; set; }
    public double AvailableRamGb { get; set; }
    public string GpuHint { get; set; } = "Определяется через реестр/DirectX";
    public List<DriveInfoModel> StorageDrives { get; set; } = new();
    public List<NicInfoModel> NetworkAdapters { get; set; } = new();
    public List<KeyValueProbeItem> SystemFlags { get; set; } = new();
}

public sealed class SecurityHealthItem
{
    public string Component { get; set; } = string.Empty;
    public string StatusText { get; set; } = string.Empty;
    public bool IsHealthy { get; set; }
    public string Detail { get; set; } = string.Empty;
}

public sealed class SecurityHealthModel
{
    public List<SecurityHealthItem> Items { get; set; } = new();
    public bool AllCoreProtectionsHealthy { get; set; }
}

public sealed class TweakCurrentState
{
    public string Status { get; set; } = "Unknown";
    public string DisplayValue { get; set; } = "Not probed";
    public string ProbedAtUtc { get; set; } = DateTime.UtcNow.ToString("o");
}
