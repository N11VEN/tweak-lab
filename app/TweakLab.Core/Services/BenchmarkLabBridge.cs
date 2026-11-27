using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TweakLab.Core.Models;

namespace TweakLab.Core.Services;

public sealed class BenchmarkLabBridge
{
    public List<BenchmarkSessionRecord> LoadSavedRuns(string benchmarkLabDir)
    {
        var result = new List<BenchmarkSessionRecord>();
        if (string.IsNullOrWhiteSpace(benchmarkLabDir)) return result;

        string runsDir = Path.Combine(benchmarkLabDir, "runs");
        if (!Directory.Exists(runsDir)) return result;

        foreach (string file in Directory.GetFiles(runsDir, "*.json"))
        {
            try
            {
                string raw = File.ReadAllText(file, Encoding.UTF8);
                using JsonDocument doc = JsonDocument.Parse(raw);
                JsonElement root = doc.RootElement;

                var rec = new BenchmarkSessionRecord
                {
                    SessionId = root.TryGetProperty("session_id", out var sid) ? (sid.GetString() ?? Path.GetFileNameWithoutExtension(file)) : Path.GetFileNameWithoutExtension(file),
                    CreatedAt = root.TryGetProperty("created_at", out var cat) ? (cat.GetString() ?? string.Empty) : string.Empty,
                    Mode = root.TryGetProperty("mode", out var md) ? (md.GetString() ?? string.Empty) : string.Empty,
                    RunsPerPhase = root.TryGetProperty("runs_per_phase", out var rpp) && rpp.TryGetInt32(out int rppInt) ? rppInt : 3,
                    ManifestPath = file,
                    RawJson = raw
                };

                if (root.TryGetProperty("tweak", out var twk))
                {
                    rec.TweakId = twk.TryGetProperty("id", out var tid) ? (tid.GetString() ?? string.Empty) : string.Empty;
                    rec.TweakName = twk.TryGetProperty("name", out var tn) ? (tn.GetString() ?? string.Empty) : string.Empty;
                    rec.Category = twk.TryGetProperty("category", out var tcat) ? (tcat.GetString() ?? string.Empty) : string.Empty;
                    rec.ProfileTier = twk.TryGetProperty("profile_tier", out var tpt) ? (tpt.GetString() ?? string.Empty) : string.Empty;
                    rec.EvidenceLevel = twk.TryGetProperty("evidence_level", out var tev) ? (tev.GetString() ?? string.Empty) : string.Empty;
                }

                if (root.TryGetProperty("tools_availability", out var tools))
                {
                    rec.PresentMonStatus = ExtractToolStatus(tools, "presentmon");
                    rec.WprStatus = ExtractToolStatus(tools, "wpr_etw");
                    rec.InputLatencyStatus = ExtractToolStatus(tools, "input_latency");
                }

                result.Add(rec);
            }
            catch
            {
                // Skip malformed run manifests gracefully.
            }
        }

        result.Sort((a, b) => string.Compare(b.CreatedAt, a.CreatedAt, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    public async Task<(int ExitCode, string Output)> RunCycleAsync(
        string benchmarkLabDir,
        TweakCatalogItem tweak,
        string mode,
        int runsPerPhase,
        Action<string> onLogLine,
        CancellationToken cancellationToken)
    {
        if (tweak == null) throw new ArgumentNullException(nameof(tweak));
        if (tweak.IsProtectedSecurityBoundary || string.Equals(tweak.ProfileTier, "tier4_blocked", StringComparison.OrdinalIgnoreCase))
        {
            string msg = $"BLOCKED: '{tweak.Id}' is a protected security boundary or Tier 4 item and cannot be benchmarked.";
            onLogLine?.Invoke(msg);
            return (2, msg);
        }

        string safeMode = string.Equals(mode, "BaselineOnly", StringComparison.OrdinalIgnoreCase) ? "BaselineOnly" : "DryRun";
        string scriptPath = Path.Combine(benchmarkLabDir, "Invoke-BenchmarkCycle.ps1");
        if (!File.Exists(scriptPath))
        {
            string msg = $"Benchmark orchestrator not found: {scriptPath}";
            onLogLine?.Invoke(msg);
            return (1, msg);
        }

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" -TweakId \"{tweak.Id}\" -Mode {safeMode} -RunsPerPhase {Math.Max(1, runsPerPhase)}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        var sb = new StringBuilder();
        using var proc = new Process { StartInfo = psi };
        proc.Start();

        var outTask = Task.Run(async () =>
        {
            while (!proc.StandardOutput.EndOfStream)
            {
                string line = await proc.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line != null)
                {
                    sb.AppendLine(line);
                    onLogLine?.Invoke(line);
                }
            }
        }, cancellationToken);

        var errTask = Task.Run(async () =>
        {
            while (!proc.StandardError.EndOfStream)
            {
                string line = await proc.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line != null)
                {
                    sb.AppendLine("[ERR] " + line);
                    onLogLine?.Invoke("[ERR] " + line);
                }
            }
        }, cancellationToken);

        await Task.WhenAll(outTask, errTask, proc.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);
        return (proc.ExitCode, sb.ToString());
    }

    private static string ExtractToolStatus(JsonElement tools, string prop)
    {
        if (!tools.TryGetProperty(prop, out var el)) return "unknown";
        if (el.TryGetProperty("status", out var st)) return st.GetString() ?? "unknown";
        if (el.TryGetProperty("contract_status", out var cs)) return cs.GetString() ?? "unknown";
        return "detected";
    }
}
