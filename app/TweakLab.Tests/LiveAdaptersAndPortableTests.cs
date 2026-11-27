using System;
using System.Collections.Generic;
using System.IO;
using TweakLab.Core.Execution;
using TweakLab.Core.Models;
using TweakLab.Data;
using TweakLab.SafetyEngine;
using Xunit;

namespace TweakLab.Tests;

public sealed class LiveAdaptersAndPortableTests : IDisposable
{
    private readonly string _tempDir;

    public LiveAdaptersAndPortableTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "TweakLab_PortableTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private sealed class MockCommandRunner : ICommandRunner
    {
        private readonly Func<string, string, CommandResult> _handler;
        public List<string> Invocations { get; } = new();

        public MockCommandRunner(Func<string, string, CommandResult> handler)
        {
            _handler = handler;
        }

        public CommandResult Run(string fileName, string arguments, int timeoutMs = 60000)
        {
            Invocations.Add($"{fileName} {arguments}");
            return _handler(fileName, arguments);
        }
    }

    [Fact]
    public void PowerCfgAdapterReadsAppliesVerifiesAndRestoresCleanly()
    {
        string currentAcHex = "0x00000032"; // 50
        var runner = new MockCommandRunner((exe, args) =>
        {
            if (args.StartsWith("/query", StringComparison.OrdinalIgnoreCase))
            {
                return new CommandResult(0, $"Текущий индекс настройки питания от сети: {currentAcHex}\r\nТекущий индекс от батареи: 0x0000000a", string.Empty);
            }
            if (args.StartsWith("/setacvalueindex", StringComparison.OrdinalIgnoreCase))
            {
                string[] parts = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                int dec = int.Parse(parts[^1]);
                currentAcHex = $"0x{dec:x8}";
                return new CommandResult(0, string.Empty, string.Empty);
            }
            return new CommandResult(0, string.Empty, string.Empty);
        });

        var backend = new WindowsLiveExecutionBackend(liveApplyEnabled: true, runner);
        var op = new OperationSpec
        {
            OpOrder = 1,
            OpType = "powercfg",
            TargetPath = @"SCHEME_CURRENT\SUB_PROCESSOR\CPMINCORES",
            ValueName = "ACSettingIndex",
            TargetValue = "100"
        };

        CapturedValue before = backend.ReadState(op);
        Assert.True(before.ExistedBefore);
        Assert.Equal("50", before.Value);

        backend.ApplyOperation(op);
        Assert.True(backend.VerifyOperation(op));
        Assert.Contains(runner.Invocations, s => s.Contains("/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR CPMINCORES 100"));

        backend.RestoreSnapshot(new OperationSnapshot
        {
            OpType = "powercfg",
            TargetPath = op.TargetPath,
            ValueName = op.ValueName,
            ExistedBefore = before.ExistedBefore,
            OriginalValue = before.Value
        });
        Assert.Equal("50", backend.ReadState(op).Value);
    }

    [Fact]
    public void ScheduledTaskAndNetshAdaptersWorkViaMockRunnerAndSafeModeBlocks()
    {
        string taskState = "Disabled";
        string autoTuning = "disabled";

        var runner = new MockCommandRunner((exe, args) =>
        {
            if (exe.Contains("schtasks", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Contains("/Query", StringComparison.OrdinalIgnoreCase))
                    return new CommandResult(0, $"Status: {taskState}", string.Empty);
                if (args.Contains("/DISABLE", StringComparison.OrdinalIgnoreCase))
                    taskState = "Disabled";
                else if (args.Contains("/ENABLE", StringComparison.OrdinalIgnoreCase))
                    taskState = "Ready";
                return new CommandResult(0, string.Empty, string.Empty);
            }

            if (exe.Contains("netsh", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Contains("show global", StringComparison.OrdinalIgnoreCase))
                    return new CommandResult(0, $"Receive Window Auto-Tuning Level : {autoTuning}", string.Empty);
                if (args.Contains("autotuninglevel=normal", StringComparison.OrdinalIgnoreCase))
                    autoTuning = "normal";
                else if (args.Contains("autotuninglevel=disabled", StringComparison.OrdinalIgnoreCase))
                    autoTuning = "disabled";
                return new CommandResult(0, string.Empty, string.Empty);
            }

            return new CommandResult(0, string.Empty, string.Empty);
        });

        // Simulation lock blocks even valid adapters
        var blockedBackend = new WindowsLiveExecutionBackend(liveApplyEnabled: false, runner);
        var taskOp = new OperationSpec
        {
            OpType = "scheduled_task",
            TargetPath = @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
            ValueName = "State",
            TargetValue = "Disabled"
        };
        Assert.Throws<InvalidOperationException>(() => blockedBackend.ApplyOperation(taskOp));

        // Live enabled with mock runner succeeds & rolls back
        taskState = "Ready";
        var liveBackend = new WindowsLiveExecutionBackend(liveApplyEnabled: true, runner);
        CapturedValue taskBefore = liveBackend.ReadState(taskOp);
        Assert.Equal("Enabled", taskBefore.Value);

        liveBackend.ApplyOperation(taskOp);
        Assert.True(liveBackend.VerifyOperation(taskOp));

        liveBackend.RestoreSnapshot(new OperationSnapshot
        {
            OpType = taskOp.OpType,
            TargetPath = taskOp.TargetPath,
            ExistedBefore = taskBefore.ExistedBefore,
            OriginalValue = taskBefore.Value
        });
        Assert.Equal("Enabled", liveBackend.ReadState(taskOp).Value);

        var netshOp = new OperationSpec
        {
            OpType = "netsh",
            TargetPath = @"netsh\int\tcp\global",
            ValueName = "autotuninglevel",
            TargetValue = "normal"
        };
        CapturedValue netBefore = liveBackend.ReadState(netshOp);
        Assert.Equal("disabled", netBefore.Value);
        liveBackend.ApplyOperation(netshOp);
        Assert.True(liveBackend.VerifyOperation(netshOp));
        liveBackend.RestoreSnapshot(new OperationSnapshot
        {
            OpType = netshOp.OpType,
            TargetPath = netshOp.TargetPath,
            ExistedBefore = true,
            OriginalValue = netBefore.Value
        });
        Assert.Equal("disabled", liveBackend.ReadState(netshOp).Value);
    }

    [Fact]
    public void BcdEditAndAppxAndPowerShellGuardrailsWorkCleanly()
    {
        string bcdText = "identifier              {current}";
        var runner = new MockCommandRunner((exe, args) =>
        {
            if (exe.Contains("bcdedit", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Contains("/enum", StringComparison.OrdinalIgnoreCase))
                    return new CommandResult(0, bcdText, string.Empty);
                if (args.Contains("/set {current} disabledynamictick yes", StringComparison.OrdinalIgnoreCase))
                    bcdText += "\r\ndisabledynamictick     Yes";
                if (args.Contains("/deletevalue {current} disabledynamictick", StringComparison.OrdinalIgnoreCase))
                    bcdText = "identifier              {current}";
                return new CommandResult(0, string.Empty, string.Empty);
            }

            if (exe.Contains("dism", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Contains("/Get-ReservedStorageState", StringComparison.OrdinalIgnoreCase))
                    return new CommandResult(0, "Reserved storage is Enabled.", string.Empty);
                return new CommandResult(0, string.Empty, string.Empty);
            }

            return new CommandResult(0, "Microsoft.BingNews\r\nMicrosoft.WindowsStore", string.Empty);
        });

        var live = new WindowsLiveExecutionBackend(liveApplyEnabled: true, runner);

        // Hazardous BCD setting still blocked by SecurityBoundaryGuard inside live backend
        var hazardBcd = new OperationSpec { OpType = "bcdedit", TargetPath = "BCD:{current}", ValueName = "useplatformclock", TargetValue = "true" };
        Assert.Throws<InvalidOperationException>(() => live.ApplyOperation(hazardBcd));

        // Safe/experimental dynamic tick applies and deletes cleanly when ExistedBefore=false
        var dynTick = new OperationSpec { OpType = "bcdedit", TargetPath = "BCD:{current}", ValueName = "disabledynamictick", TargetValue = "yes" };
        CapturedValue bcdBefore = live.ReadState(dynTick);
        Assert.False(bcdBefore.ExistedBefore);
        live.ApplyOperation(dynTick);
        Assert.True(live.VerifyOperation(dynTick));
        live.RestoreSnapshot(new OperationSnapshot { OpType = "bcdedit", TargetPath = "BCD:{current}", ValueName = "disabledynamictick", ExistedBefore = false });
        Assert.False(live.ReadState(dynTick).ExistedBefore);

        // Appx allowlist refuses Microsoft Store removal
        var forbiddenAppx = new OperationSpec { OpType = "appx", TargetPath = @"Appx\CuratedBloatList", ValueName = "Microsoft.WindowsStore", TargetValue = "Removed" };
        Assert.Throws<InvalidOperationException>(() => live.ApplyOperation(forbiddenAppx));

        // DISM Reserved Storage reads cleanly
        var dismOp = new OperationSpec { OpType = "powershell_cmdlet", TargetPath = @"DISM\ReservedStorageState", ValueName = "State", TargetValue = "Disabled" };
        Assert.Equal("Enabled", live.ReadState(dismOp).Value);
    }

    [Fact]
    public void PortablePathDiscoveryAndSettingsRebasingWorkOnRelocatedFolders()
    {
        string portableFakeRoot = Path.Combine(_tempDir, "USBDrive", "TweakLab");
        Directory.CreateDirectory(Path.Combine(portableFakeRoot, "database"));
        File.WriteAllText(Path.Combine(portableFakeRoot, "database", "tweaks_catalog.json"), "{}");

        string nestedBin = Path.Combine(portableFakeRoot, "sub", "bin");
        Directory.CreateDirectory(nestedBin);

        string resolved = AppSettings.ResolveDefaultWorkspaceRoot(nestedBin);
        Assert.Equal(portableFakeRoot, resolved);

        // Simulate stale settings.json from a different PC drive letter
        string settingsPath = Path.Combine(portableFakeRoot, "settings.json");
        File.WriteAllText(settingsPath, "{\"LiveApplyEnabled\":true,\"AllowExperimentalTweaks\":true,\"IsIsolatedVm\":true,\"CatalogPath\":\"Z:\\\\OldPc\\\\database\\\\tweaks_catalog.json\"}");

        var store = new SettingsStore(settingsPath);
        AppSettings loaded = store.Load(portableFakeRoot);
        Assert.False(loaded.LiveApplyEnabled);
        Assert.True(loaded.AllowExperimentalTweaks);
        Assert.True(loaded.IsIsolatedVm);
        Assert.Equal(Path.Combine(portableFakeRoot, "database", "tweaks_catalog.json"), loaded.CatalogPath);
    }
}
