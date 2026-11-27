using TweakLab.SafetyEngine;

namespace TweakLab.Core.Execution;

public interface IOperationAdapter
{
    bool CanHandle(string opType);
    CapturedValue ReadState(OperationSpec op);
    void ApplyOperation(OperationSpec op);
    bool VerifyOperation(OperationSpec op);
    void RestoreSnapshot(OperationSnapshot opSnap);
}
