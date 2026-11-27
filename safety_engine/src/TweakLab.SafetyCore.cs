using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TweakLab.SafetyEngine
{
    public sealed class HostContext
    {
        public bool IsAdmin { get; set; }
        public int OsBuild { get; set; }
        public bool IsWindows11 { get; set; }
        public bool IsLaptopBattery { get; set; }
        public bool IsIsolatedVm { get; set; }
        public bool HvciUefiLocked { get; set; }

        public HostContext()
        {
            IsAdmin = false;
            OsBuild = 26100;
            IsWindows11 = true;
            IsLaptopBattery = false;
            IsIsolatedVm = false;
            HvciUefiLocked = false;
        }
    }

    public sealed class OperationSpec
    {
        public int OpOrder { get; set; }
        public string OpType { get; set; }
        public string TargetPath { get; set; }
        public string ValueName { get; set; }
        public string ValueType { get; set; }
        public string DefaultValue { get; set; }
        public string TargetValue { get; set; }
        public string RollbackAction { get; set; }

        public OperationSpec()
        {
            OpOrder = 1;
            OpType = string.Empty;
            TargetPath = string.Empty;
            ValueName = string.Empty;
            ValueType = string.Empty;
            DefaultValue = string.Empty;
            TargetValue = string.Empty;
            RollbackAction = string.Empty;
        }
    }

    public sealed class TweakSpec
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string UtilityClassification { get; set; }
        public string EvidenceLevel { get; set; }
        public string ProfileTier { get; set; }
        public string RiskLevel { get; set; }
        public string WindowsCompatibility { get; set; }
        public bool RecommendedProfileEligible { get; set; }
        public bool IsProtectedSecurityBoundary { get; set; }
        public bool RequiresReboot { get; set; }
        public bool RequiresAdmin { get; set; }
        public List<string> Dependencies { get; set; }
        public List<string> Conflicts { get; set; }
        public List<OperationSpec> Operations { get; set; }

        public TweakSpec()
        {
            Id = string.Empty;
            Name = string.Empty;
            Category = string.Empty;
            UtilityClassification = string.Empty;
            EvidenceLevel = string.Empty;
            ProfileTier = "tier3_experimental";
            RiskLevel = "medium";
            WindowsCompatibility = "Windows 11";
            Dependencies = new List<string>();
            Conflicts = new List<string>();
            Operations = new List<OperationSpec>();
        }
    }

    public sealed class CapturedValue
    {
        public bool ExistedBefore { get; set; }
        public string Value { get; set; }
        public string ValueType { get; set; }
        public bool VerifiedTargetState { get; set; }

        public CapturedValue()
        {
            ExistedBefore = false;
            Value = null;
            ValueType = string.Empty;
            VerifiedTargetState = false;
        }
    }

    public sealed class OperationSnapshot
    {
        public int OpOrder { get; set; }
        public string OpType { get; set; }
        public string TargetPath { get; set; }
        public string ValueName { get; set; }
        public bool ExistedBefore { get; set; }
        public string OriginalValue { get; set; }
        public string OriginalType { get; set; }
        public string AppliedValue { get; set; }
        public string RollbackAction { get; set; }
    }

    public sealed class TweakSnapshot
    {
        public string SessionGuid { get; set; }
        public string TweakId { get; set; }
        public string TweakName { get; set; }
        public string CapturedAtUtc { get; set; }
        public bool IsSimulation { get; set; }
        public List<OperationSnapshot> Operations { get; set; }

        public TweakSnapshot()
        {
            SessionGuid = string.Empty;
            TweakId = string.Empty;
            TweakName = string.Empty;
            CapturedAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            Operations = new List<OperationSnapshot>();
        }
    }

    public sealed class JournalEntry
    {
        public string SessionGuid { get; set; }
        public string TweakId { get; set; }
        public string Action { get; set; }
        public string Status { get; set; }
        public string Details { get; set; }
        public string ExecutedAtUtc { get; set; }
        public bool IsSimulation { get; set; }

        public JournalEntry()
        {
            ExecutedAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        }
    }

    public sealed class PreflightResult
    {
        public string TweakId { get; set; }
        public bool Allowed { get; set; }
        public List<string> BlockingReasons { get; set; }
        public List<string> Warnings { get; set; }

        public PreflightResult()
        {
            TweakId = string.Empty;
            Allowed = true;
            BlockingReasons = new List<string>();
            Warnings = new List<string>();
        }

        public void Block(string reason)
        {
            Allowed = false;
            if (!string.IsNullOrEmpty(reason))
            {
                BlockingReasons.Add(reason);
            }
        }
    }

    public sealed class ExecutionResult
    {
        public string SessionGuid { get; set; }
        public string TweakId { get; set; }
        public string Status { get; set; } // success | blocked | reverted | failed | rolled_back
        public string Message { get; set; }
        public bool RequiresReboot { get; set; }
        public TweakSnapshot Snapshot { get; set; }
        public JournalEntry Journal { get; set; }
        public PreflightResult Preflight { get; set; }
    }

    public interface ISystemStateBackend
    {
        CapturedValue ReadState(OperationSpec op);
        void ApplyOperation(OperationSpec op);
        bool VerifyOperation(OperationSpec op);
        void RestoreSnapshot(OperationSnapshot opSnap);
    }

    public sealed class InMemoryMockBackend : ISystemStateBackend
    {
        private sealed class Entry
        {
            public string Value;
            public string ValueType;
        }

        private readonly Dictionary<string, Entry> _store = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        public string FailOnTargetSubstring { get; set; }
        public bool ForceVerifyFail { get; set; }

        private static string MakeKey(string opType, string targetPath, string valueName)
        {
            return (opType ?? string.Empty).ToLowerInvariant() + "|" +
                   (targetPath ?? string.Empty) + "|" +
                   (valueName ?? string.Empty);
        }

        public void SeedState(string opType, string targetPath, string valueName, string value, string valueType)
        {
            string k = MakeKey(opType, targetPath, valueName);
            _store[k] = new Entry { Value = value, ValueType = valueType ?? "String" };
        }

        public bool ContainsKey(string opType, string targetPath, string valueName)
        {
            return _store.ContainsKey(MakeKey(opType, targetPath, valueName));
        }

        public string GetRawValue(string opType, string targetPath, string valueName)
        {
            Entry e;
            return _store.TryGetValue(MakeKey(opType, targetPath, valueName), out e) ? e.Value : null;
        }

        public CapturedValue ReadState(OperationSpec op)
        {
            string k = MakeKey(op.OpType, op.TargetPath, op.ValueName);
            Entry e;
            if (_store.TryGetValue(k, out e))
            {
                return new CapturedValue
                {
                    ExistedBefore = true,
                    Value = e.Value,
                    ValueType = e.ValueType,
                    VerifiedTargetState = string.Equals(e.Value, op.TargetValue, StringComparison.OrdinalIgnoreCase)
                };
            }
            return new CapturedValue
            {
                ExistedBefore = false,
                Value = null,
                ValueType = op.ValueType,
                VerifiedTargetState = false
            };
        }

        public void ApplyOperation(OperationSpec op)
        {
            if (!string.IsNullOrEmpty(FailOnTargetSubstring) &&
                ((op.TargetPath != null && op.TargetPath.IndexOf(FailOnTargetSubstring, StringComparison.OrdinalIgnoreCase) >= 0) ||
                 (op.ValueName != null && op.ValueName.IndexOf(FailOnTargetSubstring, StringComparison.OrdinalIgnoreCase) >= 0)))
            {
                throw new InvalidOperationException("Simulated backend write failure on " + op.TargetPath);
            }

            string k = MakeKey(op.OpType, op.TargetPath, op.ValueName);
            _store[k] = new Entry
            {
                Value = op.TargetValue,
                ValueType = string.IsNullOrEmpty(op.ValueType) ? "String" : op.ValueType
            };
        }

        public bool VerifyOperation(OperationSpec op)
        {
            if (ForceVerifyFail)
            {
                return false;
            }
            CapturedValue cv = ReadState(op);
            return cv.ExistedBefore && string.Equals(cv.Value, op.TargetValue, StringComparison.OrdinalIgnoreCase);
        }

        public void RestoreSnapshot(OperationSnapshot opSnap)
        {
            string k = MakeKey(opSnap.OpType, opSnap.TargetPath, opSnap.ValueName);
            if (!opSnap.ExistedBefore)
            {
                if (_store.ContainsKey(k))
                {
                    _store.Remove(k);
                }
            }
            else
            {
                _store[k] = new Entry
                {
                    Value = opSnap.OriginalValue,
                    ValueType = opSnap.OriginalType
                };
            }
        }
    }

    /// <summary>
    /// Immutable hardcoded guardrail protecting Windows Defender, UAC, Firewall, Windows Update,
    /// SmartScreen, DEP/NX, Pagefile, and critical kernel/BCD stability boundaries even if JSON is tampered.
    /// </summary>
    public static class SecurityBoundaryGuard
    {
        private static readonly HashSet<string> ProtectedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "WinDefend", "WdFilter", "WdBoot", "WdNisDrv", "WdNisSvc", "Sense",
            "wscsvc", "SecurityHealthService", "mpssvc", "BFE",
            "wuauserv", "UsoSvc", "WaaSMedicSvc", "TrustedInstaller"
        };

        private static readonly HashSet<string> AllowedAuditOnlyIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "maintenance.powershell_execution_audit"
        };

        public static bool IsBlocked(TweakSpec tweak, out string reason)
        {
            reason = null;
            if (tweak == null)
            {
                reason = "Null tweak specification.";
                return true;
            }

            if (AllowedAuditOnlyIds.Contains(tweak.Id))
            {
                return false;
            }

            if (tweak.IsProtectedSecurityBoundary)
            {
                reason = "Blocked by SecurityBoundaryGuard: tweak '" + tweak.Id + "' touches a protected OS security boundary.";
                return true;
            }

            if (string.Equals(tweak.ProfileTier, "tier4_blocked", StringComparison.OrdinalIgnoreCase))
            {
                reason = "Blocked by Stage 3 Audit policy: tweak '" + tweak.Id + "' is classified as tier4_blocked.";
                return true;
            }

            if (string.Equals(tweak.UtilityClassification, "potentially_harmful", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tweak.UtilityClassification, "useless", StringComparison.OrdinalIgnoreCase))
            {
                reason = "Blocked by audit classification '" + tweak.UtilityClassification + "'.";
                return true;
            }

            if (tweak.Operations != null)
            {
                for (int i = 0; i < tweak.Operations.Count; i++)
                {
                    OperationSpec op = tweak.Operations[i];
                    string opReason;
                    if (IsOperationBlocked(op, out opReason))
                    {
                        reason = opReason;
                        return true;
                    }
                }
            }

            return false;
        }

        public static bool IsOperationBlocked(OperationSpec op, out string reason)
        {
            reason = null;
            if (op == null)
            {
                return false;
            }

            string path = op.TargetPath ?? string.Empty;
            string name = op.ValueName ?? string.Empty;
            string val  = op.TargetValue ?? string.Empty;
            string type = op.OpType ?? string.Empty;

            // 1. Protected services
            if (string.Equals(type, "service", StringComparison.OrdinalIgnoreCase) ||
                path.IndexOf("\\Services\\", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                foreach (string svc in ProtectedServices)
                {
                    if (path.EndsWith("\\" + svc, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(path, svc, StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.StartsWith("4", StringComparison.OrdinalIgnoreCase) ||
                            val.IndexOf("Disabled", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            val.IndexOf("BLOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            reason = "Hardcoded SecurityBoundaryGuard: disabling protected service '" + svc + "' is forbidden.";
                            return true;
                        }
                    }
                }
            }

            // 2. Defender / SmartScreen / UAC / VBS / HVCI / SMB Signing tamper checks
            if ((string.Equals(name, "DisableAntiSpyware", StringComparison.OrdinalIgnoreCase) && val != "0") ||
                (string.Equals(name, "DisableRealtimeMonitoring", StringComparison.OrdinalIgnoreCase) && val != "0") ||
                (string.Equals(name, "DisableBehaviorMonitoring", StringComparison.OrdinalIgnoreCase) && val != "0") ||
                (string.Equals(name, "EnableSmartScreen", StringComparison.OrdinalIgnoreCase) && val == "0") ||
                (string.Equals(name, "EnableLUA", StringComparison.OrdinalIgnoreCase) && val == "0") ||
                (string.Equals(name, "RequireSecuritySignature", StringComparison.OrdinalIgnoreCase) && val == "0") ||
                (string.Equals(name, "EnableVirtualizationBasedSecurity", StringComparison.OrdinalIgnoreCase) && val == "0") ||
                (path.IndexOf("HypervisorEnforcedCodeIntegrity", StringComparison.OrdinalIgnoreCase) >= 0 &&
                 string.Equals(name, "Enabled", StringComparison.OrdinalIgnoreCase) && val == "0"))
            {
                reason = "Hardcoded SecurityBoundaryGuard: modifying security boundary '" + name + "' to '" + val + "' is forbidden.";
                return true;
            }

            // 3. Critical kernel / memory / BCD stability protections
            if ((string.Equals(name, "PagingFiles", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(val.Trim())) ||
                (string.Equals(name, "LargeSystemCache", StringComparison.OrdinalIgnoreCase) && val == "1") ||
                (string.Equals(name, "useplatformclock", StringComparison.OrdinalIgnoreCase) && val.IndexOf("true", StringComparison.OrdinalIgnoreCase) >= 0) ||
                (string.Equals(name, "nx", StringComparison.OrdinalIgnoreCase) && val.IndexOf("AlwaysOff", StringComparison.OrdinalIgnoreCase) >= 0) ||
                (path.IndexOf("IDLEDISABLE", StringComparison.OrdinalIgnoreCase) >= 0 && val.StartsWith("1", StringComparison.OrdinalIgnoreCase)))
            {
                reason = "Hardcoded SecurityBoundaryGuard: hazardous kernel/BCD parameter '" + name + "'='" + val + "' is blocked.";
                return true;
            }

            return false;
        }
    }

    public static class CompatibilityAndPrivilegeChecker
    {
        private static readonly HashSet<string> DesktopPowerTweaks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cpu.power_plan_ultimate",
            "cpu.pcie_aspm_off",
            "storage.hibernation_fast_startup",
            "input.usb_selective_suspend_off",
            "network.nic_eee_power_saving"
        };

        public static void Check(TweakSpec tweak, HostContext ctx, PreflightResult result)
        {
            if (tweak.RequiresAdmin && !ctx.IsAdmin)
            {
                result.Block("Administrator elevation is required for tweak '" + tweak.Id + "'.");
            }

            string compat = tweak.WindowsCompatibility ?? string.Empty;
            if (compat.IndexOf("Устарело после Windows 7", StringComparison.OrdinalIgnoreCase) >= 0 ||
                compat.IndexOf("Deprecated", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                result.Block("Tweak '" + tweak.Id + "' is deprecated and unsupported on Windows 11 (" + compat + ").");
                return;
            }

            bool requiresWin11Only = compat.IndexOf("Windows 11", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                     compat.IndexOf("Windows 10", StringComparison.OrdinalIgnoreCase) < 0;
            if (requiresWin11Only && (!ctx.IsWindows11 || ctx.OsBuild < 22000))
            {
                result.Block("Tweak '" + tweak.Id + "' requires Windows 11 (build >= 22000), current build: " + ctx.OsBuild + ".");
                return;
            }

            int minBuild = ExtractMinimumWin11Build(compat);
            if (minBuild > 0 && ctx.OsBuild < minBuild)
            {
                result.Block("Tweak '" + tweak.Id + "' requires Windows 11 build >= " + minBuild + " (" + compat + "), current build: " + ctx.OsBuild + ".");
            }

            if (tweak.Id == "core.vbs_hvci" && ctx.HvciUefiLocked)
            {
                result.Block("HVCI is UEFI-locked (Locked=1); registry modification cannot take effect.");
            }

            if (ctx.IsLaptopBattery && DesktopPowerTweaks.Contains(tweak.Id))
            {
                result.Warnings.Add("Предупреждение для ноутбука: этот твик рассчитан на стационарный ПК (от сети) и может снизить автономность или повлиять на сон Modern Standby (S0ix).");
            }
        }

        private static int ExtractMinimumWin11Build(string compat)
        {
            if (string.IsNullOrEmpty(compat) ||
                compat.IndexOf("Windows 10", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 0;
            }
            if (Regex.IsMatch(compat, @"\b21H2\b", RegexOptions.IgnoreCase))
            {
                return 22000;
            }
            if (Regex.IsMatch(compat, @"\b22H2\b", RegexOptions.IgnoreCase))
            {
                return 22621;
            }
            if (Regex.IsMatch(compat, @"\b23H2\b", RegexOptions.IgnoreCase))
            {
                return 22631;
            }
            if (Regex.IsMatch(compat, @"\b24H2\b", RegexOptions.IgnoreCase))
            {
                return 26100;
            }
            if (Regex.IsMatch(compat, @"\b25H2\b", RegexOptions.IgnoreCase))
            {
                return 26200;
            }
            if (Regex.IsMatch(compat, @"\b26H1\b", RegexOptions.IgnoreCase))
            {
                return 28000;
            }
            if (Regex.IsMatch(compat, @"\b26H2\b", RegexOptions.IgnoreCase))
            {
                return 28200;
            }
            return 0;
        }
    }

    public static class ExperimentalGate
    {
        public static void Check(TweakSpec tweak, HostContext ctx, bool allowExperimental, bool isBatch, PreflightResult result)
        {
            bool isExperimental = string.Equals(tweak.ProfileTier, "tier3_experimental", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(tweak.UtilityClassification, "unproven_hypothesis", StringComparison.OrdinalIgnoreCase);

            if (!isExperimental)
            {
                return;
            }

            if (isBatch)
            {
                result.Block("Experimental tweak '" + tweak.Id + "' cannot be applied in batch/automatic mode (1 tweak per isolated cycle rule).");
                return;
            }

            if (!allowExperimental)
            {
                result.Block("Experimental tweak '" + tweak.Id + "' requires explicit opt-in (AllowExperimental=true).");
                return;
            }

            if (!ctx.IsIsolatedVm)
            {
                result.Warnings.Add("Warning: running experimental tweak outside an isolated VM is discouraged (Stage 7 rule 2).");
            }
        }
    }

    public static class DependencyConflictResolver
    {
        public static void CheckSingle(
            TweakSpec tweak,
            ISet<string> appliedTweakIds,
            IDictionary<string, TweakSpec> catalogMap,
            PreflightResult result)
        {
            if (tweak.Conflicts != null)
            {
                for (int i = 0; i < tweak.Conflicts.Count; i++)
                {
                    string c = tweak.Conflicts[i];
                    if (appliedTweakIds.Contains(c))
                    {
                        result.Block("Conflict: '" + tweak.Id + "' conflicts with already applied tweak '" + c + "'.");
                    }
                }
            }

            foreach (string appliedId in appliedTweakIds)
            {
                TweakSpec appliedSpec;
                if (catalogMap.TryGetValue(appliedId, out appliedSpec) && appliedSpec.Conflicts != null)
                {
                    if (appliedSpec.Conflicts.Contains(tweak.Id))
                    {
                        result.Block("Symmetric conflict: already applied tweak '" + appliedId + "' conflicts with '" + tweak.Id + "'.");
                    }
                }
            }

            if (tweak.Dependencies != null)
            {
                for (int i = 0; i < tweak.Dependencies.Count; i++)
                {
                    string dep = tweak.Dependencies[i];
                    if (!catalogMap.ContainsKey(dep))
                    {
                        result.Block("Missing catalog definition for dependency '" + dep + "'.");
                    }
                    else if (!appliedTweakIds.Contains(dep))
                    {
                        result.Block("Unmet dependency: '" + tweak.Id + "' requires '" + dep + "' to be applied first.");
                    }
                }
            }
        }

        public static List<TweakSpec> ResolveBatchOrder(
            IList<TweakSpec> requested,
            ISet<string> alreadyAppliedIds,
            IDictionary<string, TweakSpec> catalogMap,
            out List<string> errors)
        {
            errors = new List<string>();
            Dictionary<string, TweakSpec> batchById = new Dictionary<string, TweakSpec>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < requested.Count; i++)
            {
                TweakSpec t = requested[i];
                if (!batchById.ContainsKey(t.Id))
                {
                    batchById[t.Id] = t;
                }
            }

            // Check pairwise conflicts inside batch and against alreadyAppliedIds
            for (int i = 0; i < requested.Count; i++)
            {
                TweakSpec a = requested[i];
                if (a.Conflicts != null)
                {
                    for (int j = 0; j < a.Conflicts.Count; j++)
                    {
                        string c = a.Conflicts[j];
                        if (batchById.ContainsKey(c))
                        {
                            errors.Add("Batch conflict between '" + a.Id + "' and '" + c + "'.");
                        }
                        if (alreadyAppliedIds.Contains(c))
                        {
                            errors.Add("Conflict between '" + a.Id + "' and already applied '" + c + "'.");
                        }
                    }
                }
            }

            // Topological sort with cycle detection
            List<TweakSpec> ordered = new List<TweakSpec>();
            Dictionary<string, int> state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // 0=unvisited, 1=visiting, 2=visited

            for (int i = 0; i < requested.Count; i++)
            {
                VisitDfs(requested[i].Id, batchById, alreadyAppliedIds, catalogMap, state, ordered, errors);
            }

            return ordered;
        }

        private static void VisitDfs(
            string tweakId,
            IDictionary<string, TweakSpec> batchById,
            ISet<string> alreadyAppliedIds,
            IDictionary<string, TweakSpec> catalogMap,
            IDictionary<string, int> state,
            IList<TweakSpec> ordered,
            IList<string> errors)
        {
            int st;
            if (state.TryGetValue(tweakId, out st))
            {
                if (st == 1)
                {
                    errors.Add("Circular dependency detected involving '" + tweakId + "'.");
                }
                return;
            }

            TweakSpec spec;
            if (!batchById.TryGetValue(tweakId, out spec))
            {
                if (!alreadyAppliedIds.Contains(tweakId))
                {
                    if (catalogMap.ContainsKey(tweakId))
                    {
                        errors.Add("Missing dependency '" + tweakId + "' in batch or applied set.");
                    }
                    else
                    {
                        errors.Add("Unknown dependency '" + tweakId + "'.");
                    }
                }
                return;
            }

            state[tweakId] = 1;
            if (spec.Dependencies != null)
            {
                for (int i = 0; i < spec.Dependencies.Count; i++)
                {
                    VisitDfs(spec.Dependencies[i], batchById, alreadyAppliedIds, catalogMap, state, ordered, errors);
                }
            }
            state[tweakId] = 2;
            ordered.Add(spec);
        }
    }

    public sealed class SafetyTransactionManager
    {
        public PreflightResult EvaluatePreflight(
            TweakSpec tweak,
            HostContext ctx,
            ISet<string> appliedTweakIds,
            IDictionary<string, TweakSpec> catalogMap,
            bool allowExperimental,
            bool isBatch)
        {
            PreflightResult res = new PreflightResult { TweakId = tweak != null ? tweak.Id : string.Empty };

            string guardReason;
            if (SecurityBoundaryGuard.IsBlocked(tweak, out guardReason))
            {
                res.Block(guardReason);
            }

            if (tweak == null)
            {
                return res;
            }

            CompatibilityAndPrivilegeChecker.Check(tweak, ctx, res);
            ExperimentalGate.Check(tweak, ctx, allowExperimental, isBatch, res);

            ISet<string> applied = appliedTweakIds ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IDictionary<string, TweakSpec> map = catalogMap ?? new Dictionary<string, TweakSpec>(StringComparer.OrdinalIgnoreCase);
            DependencyConflictResolver.CheckSingle(tweak, applied, map, res);

            if (tweak.Operations == null || tweak.Operations.Count == 0)
            {
                res.Block("Tweak '" + tweak.Id + "' has no atomic operations defined.");
            }

            return res;
        }

        public ExecutionResult ApplyTweak(
            TweakSpec tweak,
            HostContext ctx,
            ISystemStateBackend backend,
            ISet<string> appliedTweakIds,
            IDictionary<string, TweakSpec> catalogMap,
            bool allowExperimental,
            bool isBatch,
            bool isSimulation)
        {
            string sessionGuid = Guid.NewGuid().ToString("D");
            PreflightResult pre = EvaluatePreflight(tweak, ctx, appliedTweakIds, catalogMap, allowExperimental, isBatch);

            if (!pre.Allowed)
            {
                string joined = string.Join(" | ", pre.BlockingReasons.ToArray());
                return new ExecutionResult
                {
                    SessionGuid = sessionGuid,
                    TweakId = tweak != null ? tweak.Id : string.Empty,
                    Status = "blocked",
                    Message = joined,
                    RequiresReboot = false,
                    Preflight = pre,
                    Journal = new JournalEntry
                    {
                        SessionGuid = sessionGuid,
                        TweakId = tweak != null ? tweak.Id : string.Empty,
                        Action = "apply",
                        Status = "blocked",
                        Details = joined,
                        IsSimulation = isSimulation
                    }
                };
            }

            TweakSnapshot snapshot = new TweakSnapshot
            {
                SessionGuid = sessionGuid,
                TweakId = tweak.Id,
                TweakName = tweak.Name,
                IsSimulation = isSimulation
            };

            List<OperationSnapshot> appliedOps = new List<OperationSnapshot>();
            try
            {
                // Phase 1: Capture pre-flight snapshot of EVERY operation before any mutation
                for (int i = 0; i < tweak.Operations.Count; i++)
                {
                    OperationSpec op = tweak.Operations[i];
                    CapturedValue before = backend.ReadState(op);
                    snapshot.Operations.Add(new OperationSnapshot
                    {
                        OpOrder = op.OpOrder,
                        OpType = op.OpType,
                        TargetPath = op.TargetPath,
                        ValueName = op.ValueName,
                        ExistedBefore = before.ExistedBefore,
                        OriginalValue = before.Value,
                        OriginalType = before.ValueType,
                        AppliedValue = op.TargetValue,
                        RollbackAction = op.RollbackAction
                    });
                }

                // Phase 2: Atomic sequential apply + post-apply verification
                for (int i = 0; i < tweak.Operations.Count; i++)
                {
                    OperationSpec op = tweak.Operations[i];
                    backend.ApplyOperation(op);
                    appliedOps.Add(snapshot.Operations[i]);

                    if (!backend.VerifyOperation(op))
                    {
                        throw new InvalidOperationException("Post-apply verification failed for " + op.TargetPath + "\\" + op.ValueName);
                    }
                }

                return new ExecutionResult
                {
                    SessionGuid = sessionGuid,
                    TweakId = tweak.Id,
                    Status = "success",
                    Message = "Applied and verified " + tweak.Operations.Count + " operation(s).",
                    RequiresReboot = tweak.RequiresReboot,
                    Preflight = pre,
                    Snapshot = snapshot,
                    Journal = new JournalEntry
                    {
                        SessionGuid = sessionGuid,
                        TweakId = tweak.Id,
                        Action = "apply",
                        Status = "success",
                        Details = "Applied " + tweak.Operations.Count + " ops; snapshot captured.",
                        IsSimulation = isSimulation
                    }
                };
            }
            catch (Exception ex)
            {
                // Phase 3: Automatic LIFO rollback on any partial apply or verification failure
                List<string> rollbackErrors = new List<string>();
                for (int i = appliedOps.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        backend.RestoreSnapshot(appliedOps[i]);
                    }
                    catch (Exception rbEx)
                    {
                        rollbackErrors.Add(rbEx.Message);
                    }
                }

                string status = rollbackErrors.Count == 0 ? "reverted" : "failed";
                string msg = "Apply failed (" + ex.Message + "); " +
                             (rollbackErrors.Count == 0
                                 ? "automatic LIFO rollback restored " + appliedOps.Count + " op(s)."
                                 : "rollback encountered errors: " + string.Join("; ", rollbackErrors.ToArray()));

                return new ExecutionResult
                {
                    SessionGuid = sessionGuid,
                    TweakId = tweak.Id,
                    Status = status,
                    Message = msg,
                    RequiresReboot = false,
                    Preflight = pre,
                    Snapshot = snapshot,
                    Journal = new JournalEntry
                    {
                        SessionGuid = sessionGuid,
                        TweakId = tweak.Id,
                        Action = "apply",
                        Status = status,
                        Details = msg,
                        IsSimulation = isSimulation
                    }
                };
            }
        }

        public ExecutionResult RollbackSnapshot(TweakSnapshot snapshot, ISystemStateBackend backend)
        {
            if (snapshot == null || snapshot.Operations == null)
            {
                throw new ArgumentNullException("snapshot");
            }

            List<string> errors = new List<string>();
            int restored = 0;

            // Strict LIFO order
            for (int i = snapshot.Operations.Count - 1; i >= 0; i--)
            {
                try
                {
                    backend.RestoreSnapshot(snapshot.Operations[i]);
                    restored++;
                }
                catch (Exception ex)
                {
                    errors.Add(ex.Message);
                }
            }

            string status = errors.Count == 0 ? "success" : "failed";
            string msg = errors.Count == 0
                ? "Exact LIFO rollback restored " + restored + " operation(s) for session " + snapshot.SessionGuid + "."
                : "Rollback failed on " + errors.Count + " operation(s): " + string.Join("; ", errors.ToArray());

            return new ExecutionResult
            {
                SessionGuid = snapshot.SessionGuid,
                TweakId = snapshot.TweakId,
                Status = status,
                Message = msg,
                Snapshot = snapshot,
                Journal = new JournalEntry
                {
                    SessionGuid = snapshot.SessionGuid,
                    TweakId = snapshot.TweakId,
                    Action = "rollback",
                    Status = status,
                    Details = msg,
                    IsSimulation = snapshot.IsSimulation
                }
            };
        }
    }
}
