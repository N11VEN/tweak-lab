using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TweakLab.Core.Execution;
using TweakLab.Core.Models;
using TweakLab.Core.Probes;
using TweakLab.SafetyEngine;
using Xunit;

namespace TweakLab.Tests;

public sealed class SafetyCoreDotNet8Tests
{
    [Fact]
    public void HardcodedGuardrailBlocksDisguisedSecurityTamperAndLiveBackendRefusesSimulation()
    {
        var mgr = new SafetyTransactionManager();
        var ctx = new HostContext { IsAdmin = true, OsBuild = 26100, IsWindows11 = true };

        var fakeDefenderKill = new TweakSpec
        {
            Id = "fake.defender_tamper",
            ProfileTier = "tier1_recommended",
            UtilityClassification = "confirmed_benefit",
            EvidenceLevel = "A",
            RiskLevel = "none",
            IsProtectedSecurityBoundary = false,
            RequiresAdmin = true
        };
        fakeDefenderKill.Operations.Add(new OperationSpec
        {
            OpOrder = 1,
            OpType = "service",
            TargetPath = @"HKLM\SYSTEM\CurrentControlSet\Services\WinDefend",
            ValueName = "Start",
            TargetValue = "4 (Disabled)"
        });

        PreflightResult pre = mgr.EvaluatePreflight(
            fakeDefenderKill,
            ctx,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, TweakSpec>(StringComparer.OrdinalIgnoreCase),
            allowExperimental: true,
            isBatch: false);

        Assert.False(pre.Allowed);
        Assert.Contains(pre.BlockingReasons, r => r.Contains("SecurityBoundaryGuard", StringComparison.OrdinalIgnoreCase));

        var liveDisabled = new WindowsLiveExecutionBackend(liveApplyEnabled: false);
        var dummyOp = new OperationSpec { OpType = "registry", TargetPath = @"HKCU\Software\TweakLabTest", ValueName = "Test", TargetValue = "1" };
        Assert.Throws<InvalidOperationException>(() => liveDisabled.ApplyOperation(dummyOp));
    }

    [Fact]
    public void AutomaticLifoRollbackRestoresPartialFailureAndProbeRunsCleanly()
    {
        var mock = new InMemoryMockBackend();
        mock.SeedState("registry", @"HKCU\Test\Path2", "Existing", "orig_value", "DWord");
        mock.FailOnTargetSubstring = "Step3Fail";

        var tweak = new TweakSpec
        {
            Id = "test.lifo",
            ProfileTier = "tier1_recommended",
            UtilityClassification = "confirmed_benefit",
            EvidenceLevel = "A",
            RiskLevel = "none",
            RequiresAdmin = false
        };
        tweak.Operations.Add(new OperationSpec { OpOrder = 1, OpType = "registry", TargetPath = @"HKCU\Test\Path1", ValueName = "NewKey", TargetValue = "1" });
        tweak.Operations.Add(new OperationSpec { OpOrder = 2, OpType = "registry", TargetPath = @"HKCU\Test\Path2", ValueName = "Existing", TargetValue = "99" });
        tweak.Operations.Add(new OperationSpec { OpOrder = 3, OpType = "registry", TargetPath = @"HKCU\Test\Step3Fail", ValueName = "Boom", TargetValue = "1" });

        var mgr = new SafetyTransactionManager();
        var ctx = new HostContext { IsAdmin = false, OsBuild = 26100, IsWindows11 = true };
        ExecutionResult res = mgr.ApplyTweak(
            tweak,
            ctx,
            mock,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, TweakSpec>(StringComparer.OrdinalIgnoreCase),
            allowExperimental: false,
            isBatch: false,
            isSimulation: true);

        Assert.Equal("reverted", res.Status);
        Assert.False(mock.ContainsKey("registry", @"HKCU\Test\Path1", "NewKey"));
        Assert.Equal("orig_value", mock.GetRawValue("registry", @"HKCU\Test\Path2", "Existing"));

        // Verify read-only host probes do not throw exceptions on host OS
        var probe = new WindowsReadOnlyStateProbe();
        HardwareOverviewModel hw = probe.ProbeHardwareOverview(@"c:\caustomtwiker\research\raw_inventory\host_audit_readonly.json");
        SecurityHealthModel sec = probe.ProbeSecurityHealth();
        string displayVer = probe.ReadOsDisplayVersion();
        Assert.NotNull(displayVer);
        Assert.True(hw.LogicalProcessors > 0);
        Assert.True(sec.Items.Count >= 5);
    }

    [Fact]
    public void Windows11_26H1_And_26H2_CompatibilityAndLaptopBatteryWarningWork()
    {
        string tempDbDir = Path.Combine(Path.GetTempPath(), "TweakLab_26HTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDbDir);
        try
        {
            var repo = new TweakLab.Data.SqliteTweakRepository();
            string dbPath = Path.Combine(tempDbDir, "compat.sqlite");
            repo.InitializeAndSeedIfNeeded(
                dbPath,
                @"c:\caustomtwiker\database\schema.sql",
                @"c:\caustomtwiker\database\tweaks_catalog.json",
                @"c:\caustomtwiker\database\audit_stage3.json");

            Dictionary<string, TweakSpec> map = repo.GetAllTweaks()
                .ToDictionary(t => t.Id, t => t.ToSafetySpec(), StringComparer.OrdinalIgnoreCase);

            var mgr = new SafetyTransactionManager();
            var empty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (int build in new[] { 28000, 28200 })
            {
                var ctx = new HostContext { IsAdmin = true, OsBuild = build, IsWindows11 = true, IsLaptopBattery = false };
                int tier1Allowed = 0;
                int blockedAllowed = 0;
                foreach (TweakSpec spec in map.Values)
                {
                    PreflightResult p = mgr.EvaluatePreflight(spec, ctx, empty, map, allowExperimental: false, isBatch: true);
                    if (spec.ProfileTier == "tier1_recommended" && spec.RecommendedProfileEligible && p.Allowed)
                        tier1Allowed++;
                    if ((spec.ProfileTier == "tier3_experimental" || spec.ProfileTier == "tier4_blocked") && p.Allowed)
                        blockedAllowed++;
                }
                Assert.Equal(50, tier1Allowed);
                Assert.Equal(0, blockedAllowed);
            }

            // Laptop battery warning on desktop-AC power tweak
            var laptopCtx = new HostContext { IsAdmin = true, OsBuild = 28000, IsWindows11 = true, IsLaptopBattery = true };
            PreflightResult pciePre = mgr.EvaluatePreflight(map["cpu.pcie_aspm_off"], laptopCtx, empty, map, allowExperimental: false, isBatch: false);
            Assert.True(pciePre.Allowed);
            Assert.Contains(pciePre.Warnings, w => w.Contains("ноутбука", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDbDir))
                Directory.Delete(tempDbDir, recursive: true);
        }
    }
}
