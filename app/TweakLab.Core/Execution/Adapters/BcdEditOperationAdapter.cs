using System;
using System.Text.RegularExpressions;
using TweakLab.SafetyEngine;

namespace TweakLab.Core.Execution.Adapters;

public sealed class BcdEditOperationAdapter : IOperationAdapter
{
    private readonly ICommandRunner _runner;

    public BcdEditOperationAdapter(ICommandRunner runner)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    }

    public bool CanHandle(string opType) => string.Equals(opType, "bcdedit", StringComparison.OrdinalIgnoreCase);

    public CapturedValue ReadState(OperationSpec op)
    {
        string name = (op.ValueName ?? string.Empty).Trim();
        CommandResult res = _runner.Run("bcdedit.exe", "/enum {current}");
        if (res.ExitCode != 0) throw new InvalidOperationException($"bcdedit /enum failed: {res.StdErr}");

        var lineRegex = new Regex(@"^\s*" + Regex.Escape(name) + @"\s+(.+?)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        Match m = lineRegex.Match(res.StdOut);
        if (!m.Success)
        {
            bool targetAbsent = (op.TargetValue ?? string.Empty).Contains("Absent", StringComparison.OrdinalIgnoreCase);
            return new CapturedValue
            {
                ExistedBefore = false,
                Value = null,
                ValueType = "BcdValue",
                VerifiedTargetState = targetAbsent
            };
        }

        string currentVal = m.Groups[1].Value.Trim();
        return new CapturedValue
        {
            ExistedBefore = true,
            Value = currentVal,
            ValueType = "BcdValue",
            VerifiedTargetState = string.Equals(currentVal, ExtractFirstWord(op.TargetValue), StringComparison.OrdinalIgnoreCase)
        };
    }

    public void ApplyOperation(OperationSpec op)
    {
        if (SecurityBoundaryGuard.IsOperationBlocked(op, out string reason))
            throw new InvalidOperationException(reason);

        string name = (op.ValueName ?? string.Empty).Trim();
        string target = ExtractFirstWord(op.TargetValue);

        CommandResult res = target.Equals("<Absent>", StringComparison.OrdinalIgnoreCase)
            ? _runner.Run("bcdedit.exe", $"/deletevalue {{current}} {name}")
            : _runner.Run("bcdedit.exe", $"/set {{current}} {name} {target}");

        if (res.ExitCode != 0)
            throw new InvalidOperationException($"bcdedit apply failed for {name}: {res.StdErr} {res.StdOut}");
    }

    public bool VerifyOperation(OperationSpec op) => ReadState(op).VerifiedTargetState;

    public void RestoreSnapshot(OperationSnapshot opSnap)
    {
        string name = (opSnap.ValueName ?? string.Empty).Trim();
        if (!opSnap.ExistedBefore || string.IsNullOrWhiteSpace(opSnap.OriginalValue))
        {
            _runner.Run("bcdedit.exe", $"/deletevalue {{current}} {name}");
            return;
        }

        CommandResult res = _runner.Run("bcdedit.exe", $"/set {{current}} {name} {opSnap.OriginalValue}");
        if (res.ExitCode != 0)
            throw new InvalidOperationException($"bcdedit restore failed for {name}: {res.StdErr}");
    }

    private static string ExtractFirstWord(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        int sp = raw.Trim().IndexOf(' ');
        return sp > 0 ? raw.Trim().Substring(0, sp) : raw.Trim();
    }
}
