using System;
using System.Collections.Generic;
using TweakLab.Core.Execution.Adapters;
using TweakLab.SafetyEngine;

namespace TweakLab.Core.Execution;

/// <summary>
/// Unified Live Windows backend dispatching across all Stage 2/5/6 operation types
/// with Safe-Simulation locking and mandatory SecurityBoundaryGuard checks.
/// </summary>
public sealed class WindowsLiveExecutionBackend : ISystemStateBackend
{
    private readonly bool _liveApplyEnabled;
    private readonly IReadOnlyList<IOperationAdapter> _adapters;

    public WindowsLiveExecutionBackend(bool liveApplyEnabled, ICommandRunner commandRunner = null)
    {
        _liveApplyEnabled = liveApplyEnabled;
        ICommandRunner runner = commandRunner ?? new ProcessCommandRunner();
        _adapters = new IOperationAdapter[]
        {
            new RegistryOperationAdapter(),
            new PowerCfgOperationAdapter(runner),
            new ScheduledTaskOperationAdapter(runner),
            new NetshOperationAdapter(runner),
            new BcdEditOperationAdapter(runner),
            new PowerShellCmdletOperationAdapter(runner),
            new AppxOperationAdapter(runner),
            new WmiAuditOperationAdapter(runner)
        };
    }

    public CapturedValue ReadState(OperationSpec op)
    {
        return ResolveAdapter(op.OpType).ReadState(op);
    }

    public void ApplyOperation(OperationSpec op)
    {
        if (!_liveApplyEnabled)
        {
            throw new InvalidOperationException("Live OS mutation refused: application is in Safe Simulation Mode.");
        }

        if (SecurityBoundaryGuard.IsOperationBlocked(op, out string reason))
        {
            throw new InvalidOperationException(reason);
        }

        ResolveAdapter(op.OpType).ApplyOperation(op);
    }

    public bool VerifyOperation(OperationSpec op)
    {
        if (!_liveApplyEnabled) return false;
        return ResolveAdapter(op.OpType).VerifyOperation(op);
    }

    public void RestoreSnapshot(OperationSnapshot opSnap)
    {
        if (!_liveApplyEnabled)
        {
            throw new InvalidOperationException("Live OS rollback refused: application is in Safe Simulation Mode.");
        }

        var checkOp = new OperationSpec
        {
            OpType = opSnap.OpType,
            TargetPath = opSnap.TargetPath,
            ValueName = opSnap.ValueName,
            TargetValue = opSnap.OriginalValue ?? string.Empty
        };
        if (SecurityBoundaryGuard.IsOperationBlocked(checkOp, out string reason))
        {
            throw new InvalidOperationException(reason);
        }

        ResolveAdapter(opSnap.OpType).RestoreSnapshot(opSnap);
    }

    private IOperationAdapter ResolveAdapter(string opType)
    {
        foreach (IOperationAdapter adapter in _adapters)
        {
            if (adapter.CanHandle(opType))
                return adapter;
        }
        throw new NotSupportedException($"No Live execution adapter registered for operation type '{opType}'.");
    }
}
