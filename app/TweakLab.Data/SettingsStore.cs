using System.IO;
using System.Text;
using System.Text.Json;
using TweakLab.Core.Models;

namespace TweakLab.Data;

public sealed class SettingsStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    public string SettingsFilePath { get; }

    public SettingsStore(string settingsFilePath)
    {
        SettingsFilePath = settingsFilePath;
    }

    public AppSettings Load(string workspaceRoot = null)
    {
        string resolvedRoot = string.IsNullOrWhiteSpace(workspaceRoot)
            ? AppSettings.ResolveDefaultWorkspaceRoot()
            : workspaceRoot;
        var defaults = AppSettings.CreateForWorkspace(resolvedRoot);
        if (!File.Exists(SettingsFilePath))
        {
            return defaults;
        }

        try
        {
            string raw = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
            AppSettings loaded = JsonSerializer.Deserialize<AppSettings>(raw);
            if (loaded == null) return defaults;

            // If portable folder moved to another drive/path, rebase catalog/state paths onto active root.
            if (string.IsNullOrWhiteSpace(loaded.CatalogPath) || !File.Exists(loaded.CatalogPath))
            {
                defaults.AllowExperimentalTweaks = loaded.AllowExperimentalTweaks;
                defaults.IsIsolatedVm = loaded.IsIsolatedVm;
                if (!string.IsNullOrWhiteSpace(loaded.PresentMonPath)) defaults.PresentMonPath = loaded.PresentMonPath;
                if (!string.IsNullOrWhiteSpace(loaded.WprPath)) defaults.WprPath = loaded.WprPath;
                if (!string.IsNullOrWhiteSpace(loaded.UpdateManifestUrl)) defaults.UpdateManifestUrl = loaded.UpdateManifestUrl;
                return defaults;
            }

            // Maximum safety invariant: always boot into Safe Simulation Mode until explicitly armed in session.
            loaded.LiveApplyEnabled = false;
            return loaded;
        }
        catch
        {
            return defaults;
        }
    }

    public void Save(AppSettings settings)
    {
        string dir = Path.GetDirectoryName(SettingsFilePath);
        if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        // Persist safe non-destructive defaults (LiveApplyEnabled intentionally stored false).
        var copy = new AppSettings
        {
            LiveApplyEnabled = false,
            AllowExperimentalTweaks = settings.AllowExperimentalTweaks,
            IsIsolatedVm = settings.IsIsolatedVm,
            WorkspaceRoot = settings.WorkspaceRoot,
            CatalogPath = settings.CatalogPath,
            AuditPath = settings.AuditPath,
            SchemaPath = settings.SchemaPath,
            SqliteDbPath = settings.SqliteDbPath,
            SnapshotsDir = settings.SnapshotsDir,
            JournalPath = settings.JournalPath,
            BenchmarkLabDir = settings.BenchmarkLabDir,
            HostAuditFallbackPath = settings.HostAuditFallbackPath,
            PresentMonPath = settings.PresentMonPath,
            WprPath = settings.WprPath,
            UpdateManifestUrl = settings.UpdateManifestUrl
        };

        File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(copy, PrettyJson), Utf8NoBom);
    }
}
