using System;
using TweakLab.SafetyEngine;

namespace TweakLab.Core.Execution.Adapters;

public sealed class ScheduledTaskOperationAdapter : IOperationAdapter
{
    private readonly ICommandRunner _runner;

    public ScheduledTaskOperationAdapter(ICommandRunner runner)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    }

    public bool CanHandle(string opType) => string.Equals(opType, "scheduled_task", StringComparison.OrdinalIgnoreCase);

    public CapturedValue ReadState(OperationSpec op)
    {
        string taskName = (op.TargetPath ?? string.Empty).Trim();
        CommandResult res = _runner.Run("schtasks.exe", $"/Query /TN \"{taskName}\" /FO LIST");
        if (res.ExitCode != 0)
        {
            return new CapturedValue
            {
                ExistedBefore = false,
                Value = "NotFound",
                ValueType = "TaskState",
                VerifiedTargetState = string.Equals(op.TargetValue, "Disabled", StringComparison.OrdinalIgnoreCase)
            };
        }

        bool isDisabled = res.StdOut.Contains("Disabled", StringComparison.OrdinalIgnoreCase) ||
                          res.StdOut.Contains("Отключено", StringComparison.OrdinalIgnoreCase);
        string currentState = isDisabled ? "Disabled" : "Enabled";

        return new CapturedValue
        {
            ExistedBefore = true,
            Value = currentState,
            ValueType = "TaskState",
            VerifiedTargetState = string.Equals(currentState, op.TargetValue, StringComparison.OrdinalIgnoreCase)
        };
    }

    public void ApplyOperation(OperationSpec op)
    {
        string taskName = (op.TargetPath ?? string.Empty).Trim();
        bool disable = string.Equals(op.TargetValue, "Disabled", StringComparison.OrdinalIgnoreCase);
        string flag = disable ? "/DISABLE" : "/ENABLE";

        CommandResult res = _runner.Run("schtasks.exe", $"/Change /TN \"{taskName}\" {flag}");
        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"schtasks /Change failed for '{taskName}': {res.StdErr} {res.StdOut}");
        }
    }

    public bool VerifyOperation(OperationSpec op) => ReadState(op).VerifiedTargetState;

    public void RestoreSnapshot(OperationSnapshot opSnap)
    {
        if (!opSnap.ExistedBefore) return;
        string taskName = (opSnap.TargetPath ?? string.Empty).Trim();
        string flag = string.Equals(opSnap.OriginalValue, "Disabled", StringComparison.OrdinalIgnoreCase) ? "/DISABLE" : "/ENABLE";

        CommandResult res = _runner.Run("schtasks.exe", $"/Change /TN \"{taskName}\" {flag}");
        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"schtasks restore failed for '{taskName}': {res.StdErr} {res.StdOut}");
        }
    }
}
