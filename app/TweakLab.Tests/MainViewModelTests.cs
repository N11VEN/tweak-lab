using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using TweakLab.App.ViewModels;
using TweakLab.Core.Models;
using TweakLab.SafetyEngine;
using Xunit;

namespace TweakLab.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private readonly string _tempDir;

    public MainViewModelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "TweakLab_VmTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void ExposesAllTenScreensFiltersCategoriesAndExecutesSimulationRoundtrip()
    {
        AppSettings settings = AppSettings.CreateForWorkspace(
            @"c:\caustomtwiker",
            Path.Combine(_tempDir, "state"),
            Path.Combine(_tempDir, "vmtest.sqlite"));

        var mock = new InMemoryMockBackend();
        mock.SeedState("registry", @"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", "1", "DWord");

        var vm = new MainViewModel(settings, mock, null, null);

        Assert.Equal(10, vm.Sections.Count);
        Assert.Equal(134, vm.CatalogItems.Count);
        Assert.Equal(50, vm.Dashboard.Tier1Count);
        Assert.Equal(13, vm.TweakDatabase.Projects.Count);

        // Gaming + GPU + Input Latency = 13 + 8 + 9 = 30
        Assert.Equal(30, vm.GamingOptimization.TotalCount);
        // Network = 13
        Assert.Equal(13, vm.NetworkOptimization.TotalCount);

        TweakItemViewModel advId = vm.TweakDatabase.Explorer.FilteredTweaks
            .First(x => x.Id == "privacy.advertising_id");

        ExecutionResult apply = vm.ApplyTweak(advId);
        Assert.Equal("success", apply.Status);
        Assert.Equal("0", mock.GetRawValue("registry", @"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled"));
        Assert.Single(vm.BackupRestore.Snapshots);

        SnapshotSummaryRecord snap = vm.BackupRestore.Snapshots[0];
        ExecutionResult rb = vm.RollbackFromSnapshot(snap);
        Assert.Equal("success", rb.Status);
        Assert.Equal("1", mock.GetRawValue("registry", @"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled"));
        Assert.True(File.Exists(snap.SnapshotFilePath));
        Assert.Equal(2, vm.ChangeHistory.FilteredEntries.Count);
    }

    [Fact]
    public void ToggleExecutionModeSwitchesBetweenSafeSimulationAndLiveModeWithConfirmation()
    {
        AppSettings settings = AppSettings.CreateForWorkspace(
            @"c:\caustomtwiker",
            Path.Combine(_tempDir, "state_mode"),
            Path.Combine(_tempDir, "vmmode.sqlite"));

        bool confirmResult = false;
        var vm = new MainViewModel(
            settings,
            new InMemoryMockBackend(),
            null,
            null,
            () => confirmResult,
            () => { });

        Assert.False(vm.IsLiveMode);
        Assert.Equal("Панель управления", vm.Sections[0].Title);
        Assert.Equal("Настройки", vm.Sections[9].Title);
        Assert.Contains("СИМУЛЯЦИЯ", vm.ModeBadgeText, StringComparison.OrdinalIgnoreCase);

        // User declines confirmation -> stays in Safe Mode
        vm.ToggleExecutionModeCommand.Execute(null);
        Assert.False(vm.IsLiveMode);
        Assert.False(vm.Dashboard.IsLiveMode);

        // User accepts confirmation -> switches to Live Mode
        confirmResult = true;
        vm.ToggleExecutionModeCommand.Execute(null);
        Assert.True(vm.IsLiveMode);
        Assert.True(vm.Dashboard.IsLiveMode);
        Assert.True(vm.Settings.IsLiveMode);
        Assert.Contains("БОЕВОЙ", vm.ModeBadgeText, StringComparison.OrdinalIgnoreCase);

        // Toggle back -> returns immediately to Safe Simulation Mode
        vm.ToggleExecutionModeCommand.Execute(null);
        Assert.False(vm.IsLiveMode);
        Assert.False(vm.Dashboard.IsLiveMode);
    }
}
