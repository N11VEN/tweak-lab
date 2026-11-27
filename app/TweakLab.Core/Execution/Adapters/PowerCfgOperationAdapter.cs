using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using TweakLab.Core.Probes;
using TweakLab.SafetyEngine;

namespace TweakLab.Core.Execution.Adapters;

public sealed class PowerCfgOperationAdapter : IOperationAdapter
{
    private const string UltimatePerfGuid = "e9a42b02-d5df-448d-aa00-03f14749eb61";
    private const string HighPerfGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private static readonly Regex HexValueRegex = new(@"0x([0-9a-fA-F]{1,8})", RegexOptions.Compiled);
    private static readonly Regex GuidRegex = new(@"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}", RegexOptions.Compiled);
    private static readonly Regex LeadingIntRegex = new(@"^\s*(\d+)", RegexOptions.Compiled);

    private readonly ICommandRunner _runner;

    public PowerCfgOperationAdapter(ICommandRunner runner)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    }

    public bool CanHandle(string opType) => string.Equals(opType, "powercfg", StringComparison.OrdinalIgnoreCase);

    public CapturedValue ReadState(OperationSpec op)
    {
        string path = op.TargetPath ?? string.Empty;
        if (path.Equals(@"POWERCFG\ACTIVE_SCHEME", StringComparison.OrdinalIgnoreCase))
        {
            CommandResult res = _runner.Run("powercfg.exe", "/getactivescheme");
            if (res.ExitCode != 0) throw new InvalidOperationException($"powercfg /getactivescheme failed: {res.StdErr}");
            Match m = GuidRegex.Match(res.StdOut);
            string guid = m.Success ? m.Value.ToLowerInvariant() : string.Empty;
            return new CapturedValue
            {
                ExistedBefore = !string.IsNullOrEmpty(guid),
                Value = guid,
                ValueType = "Guid",
                VerifiedTargetState = string.Equals(guid, UltimatePerfGuid, StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(guid, HighPerfGuid, StringComparison.OrdinalIgnoreCase)
            };
        }

        if (path.Equals(@"POWERCFG\HIBERNATE", StringComparison.OrdinalIgnoreCase))
        {
            object val = WindowsReadOnlyStateProbe.ReadRegistryValueSafe(
                RegistryHive.LocalMachine,
                @"SYSTEM\CurrentControlSet\Control\Power",
                "HibernateEnabled",
                out _);
            string current = val != null && Convert.ToInt32(val, CultureInfo.InvariantCulture) == 1 ? "1" : "0";
            string targetToken = (op.TargetValue ?? string.Empty).StartsWith("Off", StringComparison.OrdinalIgnoreCase) ? "0" : "1";
            return new CapturedValue
            {
                ExistedBefore = val != null,
                Value = current,
                ValueType = "DWord",
                VerifiedTargetState = string.Equals(current, targetToken, StringComparison.OrdinalIgnoreCase)
            };
        }

        var (subGroup, setting) = ParseSubgroupAndSetting(path);
        bool isDc = string.Equals(op.ValueName, "DCSettingIndex", StringComparison.OrdinalIgnoreCase);
        CommandResult q = _runner.Run("powercfg.exe", $"/query SCHEME_CURRENT {subGroup} {setting}");
        if (q.ExitCode != 0) throw new InvalidOperationException($"powercfg /query failed: {q.StdErr}");

        MatchCollection matches = HexValueRegex.Matches(q.StdOut);
        if (matches.Count == 0)
        {
            return new CapturedValue { ExistedBefore = false, Value = "0", ValueType = "DWord", VerifiedTargetState = false };
        }

        int idx = isDc && matches.Count >= 2 ? 1 : 0;
        int parsed = int.Parse(matches[idx].Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        string strVal = parsed.ToString(CultureInfo.InvariantCulture);

        return new CapturedValue
        {
            ExistedBefore = true,
            Value = strVal,
            ValueType = "DWord",
            VerifiedTargetState = TryParseLeadingInt(op.TargetValue, out int tv) && tv == parsed
        };
    }

    public void ApplyOperation(OperationSpec op)
    {
        string path = op.TargetPath ?? string.Empty;
        if (path.Equals(@"POWERCFG\ACTIVE_SCHEME", StringComparison.OrdinalIgnoreCase))
        {
            string targetGuid = ResolveOrCreatePerformanceScheme();
            CommandResult setRes = _runner.Run("powercfg.exe", $"/setactive {targetGuid}");
            if (setRes.ExitCode != 0) throw new InvalidOperationException($"powercfg /setactive failed: {setRes.StdErr}");
            return;
        }

        if (path.Equals(@"POWERCFG\HIBERNATE", StringComparison.OrdinalIgnoreCase))
        {
            bool turnOff = (op.TargetValue ?? string.Empty).StartsWith("Off", StringComparison.OrdinalIgnoreCase) ||
                           (op.TargetValue ?? string.Empty).StartsWith("0", StringComparison.OrdinalIgnoreCase);
            CommandResult res = _runner.Run("powercfg.exe", turnOff ? "/hibernate off" : "/hibernate on");
            if (res.ExitCode != 0) throw new InvalidOperationException($"powercfg /hibernate failed: {res.StdErr}");
            return;
        }

        var (subGroup, setting) = ParseSubgroupAndSetting(path);
        if (!TryParseLeadingInt(op.TargetValue, out int targetInt))
        {
            throw new InvalidOperationException($"Invalid powercfg integer target value '{op.TargetValue}'.");
        }

        bool isDc = string.Equals(op.ValueName, "DCSettingIndex", StringComparison.OrdinalIgnoreCase);
        string verb = isDc ? "/setdcvalueindex" : "/setacvalueindex";
        CommandResult setIdx = _runner.Run("powercfg.exe", $"{verb} SCHEME_CURRENT {subGroup} {setting} {targetInt}");
        if (setIdx.ExitCode != 0) throw new InvalidOperationException($"powercfg {verb} failed: {setIdx.StdErr}");

        CommandResult act = _runner.Run("powercfg.exe", "/setactive SCHEME_CURRENT");
        if (act.ExitCode != 0) throw new InvalidOperationException($"powercfg /setactive SCHEME_CURRENT failed: {act.StdErr}");
    }

    public bool VerifyOperation(OperationSpec op)
    {
        return ReadState(op).VerifiedTargetState;
    }

    public void RestoreSnapshot(OperationSnapshot opSnap)
    {
        string path = opSnap.TargetPath ?? string.Empty;
        if (path.Equals(@"POWERCFG\ACTIVE_SCHEME", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(opSnap.OriginalValue)) return;
            CommandResult res = _runner.Run("powercfg.exe", $"/setactive {opSnap.OriginalValue}");
            if (res.ExitCode != 0) throw new InvalidOperationException($"powercfg restore scheme failed: {res.StdErr}");
            return;
        }

        if (path.Equals(@"POWERCFG\HIBERNATE", StringComparison.OrdinalIgnoreCase))
        {
            string mode = string.Equals(opSnap.OriginalValue, "1", StringComparison.OrdinalIgnoreCase) ? "on" : "off";
            CommandResult res = _runner.Run("powercfg.exe", $"/hibernate {mode}");
            if (res.ExitCode != 0) throw new InvalidOperationException($"powercfg /hibernate {mode} failed: {res.StdErr}");
            return;
        }

        var (subGroup, setting) = ParseSubgroupAndSetting(path);
        if (!int.TryParse(opSnap.OriginalValue ?? "0", NumberStyles.Integer, CultureInfo.InvariantCulture, out int origInt))
            origInt = 0;

        bool isDc = string.Equals(opSnap.ValueName, "DCSettingIndex", StringComparison.OrdinalIgnoreCase);
        string verb = isDc ? "/setdcvalueindex" : "/setacvalueindex";
        CommandResult setIdx = _runner.Run("powercfg.exe", $"{verb} SCHEME_CURRENT {subGroup} {setting} {origInt}");
        if (setIdx.ExitCode != 0) throw new InvalidOperationException($"powercfg restore {verb} failed: {setIdx.StdErr}");

        CommandResult act = _runner.Run("powercfg.exe", "/setactive SCHEME_CURRENT");
        if (act.ExitCode != 0) throw new InvalidOperationException($"powercfg /setactive SCHEME_CURRENT failed: {act.StdErr}");
    }

    private string ResolveOrCreatePerformanceScheme()
    {
        CommandResult list = _runner.Run("powercfg.exe", "/list");
        if (list.ExitCode == 0)
        {
            if (list.StdOut.Contains(UltimatePerfGuid, StringComparison.OrdinalIgnoreCase))
                return UltimatePerfGuid;
            if (list.StdOut.Contains(HighPerfGuid, StringComparison.OrdinalIgnoreCase))
                return HighPerfGuid;
        }

        CommandResult dup = _runner.Run("powercfg.exe", $"/duplicatescheme {UltimatePerfGuid}");
        if (dup.ExitCode == 0)
        {
            Match m = GuidRegex.Match(dup.StdOut);
            if (m.Success) return m.Value.ToLowerInvariant();
        }

        return HighPerfGuid;
    }

    private static (string SubGroup, string Setting) ParseSubgroupAndSetting(string targetPath)
    {
        string[] parts = targetPath.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || !parts[0].Equals("SCHEME_CURRENT", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"Unsupported powercfg target path: '{targetPath}'.");
        }
        return (parts[1], parts[2]);
    }

    private static bool TryParseLeadingInt(string input, out int result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;
        Match m = LeadingIntRegex.Match(input);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
    }
}
