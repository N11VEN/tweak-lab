using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using TweakLab.App.ViewModels;
using TweakLab.Core.Models;
using TweakLab.SafetyEngine;

namespace TweakLab.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => string.Equals(a, "--self-check", StringComparison.OrdinalIgnoreCase)))
        {
            int code = RunHeadlessSelfCheck(e.Args);
            Shutdown(code);
            return;
        }

        bool startLiveMode = e.Args.Any(a => string.Equals(a, "--live-mode", StringComparison.OrdinalIgnoreCase));

        var vm = new MainViewModel(
            null,
            null,
            () =>
            {
                var dlg = new SaveFileDialog
                {
                    Filter = "Профиль TWEAK LAB (*.json)|*.json",
                    FileName = "tweaklab-profile.json"
                };
                return dlg.ShowDialog() == true ? dlg.FileName : null;
            },
            () =>
            {
                var dlg = new OpenFileDialog
                {
                    Filter = "Профиль TWEAK LAB (*.json)|*.json"
                };
                return dlg.ShowDialog() == true ? dlg.FileName : null;
            },
            () =>
            {
                MessageBoxResult answer = MessageBox.Show(
                    "Вы уверены, что хотите переключиться из безопасного режима симуляции в БОЕВОЙ РЕЖИМ?\n\n" +
                    "В боевом режиме применяемые твики будут реально изменять реестр, службы, параметры питания и задачи Windows 11.\n" +
                    "Перед каждой операцией автоматически создаётся снимок состояния для точного отката.\n\n" +
                    "Защитник Windows, UAC, Брандмауэр, SmartScreen и Центр обновлений остаются заблокированными.",
                    "TWEAK LAB — Подтверждение боевого режима",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                return answer == MessageBoxResult.Yes;
            },
            RelaunchElevatedWithLiveMode,
            () => Shutdown(0));

        if (startLiveMode)
        {
            vm.ArmLiveModeForElevatedSession();
        }

        var window = new MainWindow { DataContext = vm };
        MainWindow = window;
        window.Show();
    }

    private void RelaunchElevatedWithLiveMode()
    {
        string exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            MessageBox.Show("Не удалось определить путь к исполняемому файлу для перезапуска.", "TWEAK LAB", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "--live-mode",
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            Shutdown(0);
        }
        catch (Win32Exception)
        {
            // Пользователь отменил запрос UAC — остаёмся в текущем окне без ошибки.
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Ошибка перезапуска от имени администратора: {ex.Message}", "TWEAK LAB", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static int RunHeadlessSelfCheck(string[] args)
    {
        string outPath = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--out", StringComparison.OrdinalIgnoreCase))
            {
                outPath = args[i + 1];
                break;
            }
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "TweakLab_SelfCheck_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            string workspaceRoot = AppSettings.ResolveDefaultWorkspaceRoot();
            AppSettings settings = AppSettings.CreateForWorkspace(
                workspaceRoot,
                Path.Combine(tempDir, "state"),
                Path.Combine(tempDir, "tweaklab_selfcheck.sqlite"));

            var mock = new InMemoryMockBackend();
            mock.SeedState("registry", @"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", "1", "DWord");

            var vm = new MainViewModel(settings, mock, null, null);
            TweakItemViewModel advId = vm.TweakDatabase.Explorer.FilteredTweaks
                .FirstOrDefault(t => string.Equals(t.Id, "privacy.advertising_id", StringComparison.OrdinalIgnoreCase));

            if (advId == null)
                throw new InvalidOperationException("privacy.advertising_id missing from seeded database.");

            ExecutionResult applyRes = vm.ApplyTweak(advId);
            if (!string.Equals(applyRes.Status, "success", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Expected simulation apply success, got {applyRes.Status}: {applyRes.Message}");

            ExecutionResult rbRes = vm.RollbackLatestForTweak(advId);
            if (rbRes == null || !string.Equals(rbRes.Status, "success", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Expected rollback success, got {rbRes?.Status}: {rbRes?.Message}");

            bool roundtripOk = vm.Sections.Count == 10 &&
                               vm.CatalogItems.Count == 134 &&
                               vm.Dashboard.Tier1Count == 50 &&
                               vm.TweakDatabase.Projects.Count == 13 &&
                               vm.BackupRestore.Snapshots.Count >= 1;

            var summary = new
            {
                status = roundtripOk ? "ok" : "mismatch",
                screens = vm.Sections.Count,
                tweaks = vm.CatalogItems.Count,
                tier1_count = vm.Dashboard.Tier1Count,
                projects = vm.TweakDatabase.Projects.Count,
                snapshots_kept = vm.BackupRestore.Snapshots.Count,
                simulation_roundtrip = roundtripOk ? "passed" : "failed"
            };

            if (!string.IsNullOrWhiteSpace(outPath))
            {
                string outDir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrWhiteSpace(outDir) && !Directory.Exists(outDir))
                    Directory.CreateDirectory(outDir);
                File.WriteAllText(outPath, JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            }

            return roundtripOk ? 0 : 1;
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrWhiteSpace(outPath))
            {
                var err = new { status = "error", error = ex.ToString() };
                File.WriteAllText(outPath, JsonSerializer.Serialize(err, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            }
            return 1;
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore transient file lock on shutdown.
            }
        }
    }
}
