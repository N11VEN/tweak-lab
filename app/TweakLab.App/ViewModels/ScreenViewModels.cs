using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using TweakLab.App.Infrastructure;
using TweakLab.Core.Models;
using TweakLab.Core.Services;

namespace TweakLab.App.ViewModels;

public sealed class NavigationSection : ObservableObject
{
    public string Key { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string IconGlyph { get; init; } = string.Empty;
    public object Content { get; init; }
}

public sealed class DashboardViewModel : ObservableObject
{
    private SecurityHealthModel _securityHealth = new();
    private int _totalTweaks;
    private int _tier1Count;
    private int _tier2Count;
    private int _tier3Count;
    private int _tier4Count;
    private int _appliedCount;
    private int _snapshotCount;
    private int _pendingRebootCount;
    private bool _isLiveMode;
    private bool _isAdmin;
    private string _statusMessage = "Safety Engine активен в безопасном режиме симуляции.";

    public DashboardViewModel(
        Action refreshAction,
        Action<string> navigateAction,
        Action toggleModeAction,
        Action restartAsAdminAction)
    {
        RefreshCommand = new RelayCommand(refreshAction);
        NavigateCommand = new RelayCommand(p =>
        {
            if (p is string key) navigateAction?.Invoke(key);
        });
        ToggleModeCommand = new RelayCommand(toggleModeAction);
        RestartAsAdminCommand = new RelayCommand(restartAsAdminAction);
    }

    public SecurityHealthModel SecurityHealth
    {
        get => _securityHealth;
        set
        {
            if (SetProperty(ref _securityHealth, value))
            {
                OnPropertyChanged(nameof(SecurityItems));
                OnPropertyChanged(nameof(OverallSecurityText));
            }
        }
    }

    public List<SecurityHealthItem> SecurityItems => _securityHealth?.Items ?? new List<SecurityHealthItem>();

    public string OverallSecurityText => _securityHealth?.AllCoreProtectionsHealthy == true
        ? "Все критические контуры защиты активны"
        : "Требуется проверка защитных механизмов";

    public bool IsLiveMode
    {
        get => _isLiveMode;
        set
        {
            if (SetProperty(ref _isLiveMode, value))
            {
                OnPropertyChanged(nameof(ModeTitleText));
                OnPropertyChanged(nameof(ModeDescriptionText));
                OnPropertyChanged(nameof(ToggleModeButtonText));
            }
        }
    }

    public bool IsAdmin
    {
        get => _isAdmin;
        set
        {
            if (SetProperty(ref _isAdmin, value))
            {
                OnPropertyChanged(nameof(ShowRestartAsAdmin));
                OnPropertyChanged(nameof(ModeDescriptionText));
            }
        }
    }

    public bool ShowRestartAsAdmin => !_isAdmin;

    public string ModeTitleText => _isLiveMode
        ? "Режим: БОЕВОЙ (реальные изменения в Windows)"
        : "Режим: БЕЗОПАСНАЯ СИМУЛЯЦИЯ (ОС не изменяется)";

    public string ModeDescriptionText => _isLiveMode
        ? (_isAdmin
            ? "Все не заблокированные твики применяются к текущей системе с сохранением снимка и возможностью отката."
            : "Боевой режим включён, но для твиков уровня HKLM/Службы/PowerCfg требуются права администратора.")
        : "Проверка на виртуальной модели в памяти (InMemoryMockBackend). Реестр, службы и планировщик Windows не затрагиваются.";

    public string ToggleModeButtonText => _isLiveMode
        ? "Переключить в безопасный режим"
        : "Включить боевой режим (применение к ОС)";

    public int TotalTweaks { get => _totalTweaks; set => SetProperty(ref _totalTweaks, value); }
    public int Tier1Count { get => _tier1Count; set => SetProperty(ref _tier1Count, value); }
    public int Tier2Count { get => _tier2Count; set => SetProperty(ref _tier2Count, value); }
    public int Tier3Count { get => _tier3Count; set => SetProperty(ref _tier3Count, value); }
    public int Tier4Count { get => _tier4Count; set => SetProperty(ref _tier4Count, value); }
    public int AppliedCount { get => _appliedCount; set => SetProperty(ref _appliedCount, value); }
    public int SnapshotCount { get => _snapshotCount; set => SetProperty(ref _snapshotCount, value); }
    public int PendingRebootCount { get => _pendingRebootCount; set => SetProperty(ref _pendingRebootCount, value); }
    public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand NavigateCommand { get; }
    public RelayCommand ToggleModeCommand { get; }
    public RelayCommand RestartAsAdminCommand { get; }
}

public sealed class HardwareOverviewViewModel : ObservableObject
{
    private HardwareOverviewModel _hardware = new();

    public HardwareOverviewViewModel(Action refreshAction)
    {
        RefreshCommand = new RelayCommand(refreshAction);
    }

    public HardwareOverviewModel Hardware
    {
        get => _hardware;
        set => SetProperty(ref _hardware, value);
    }

    public RelayCommand RefreshCommand { get; }
}

public sealed class TweakDatabaseViewModel : ObservableObject
{
    public TweakDatabaseViewModel(TweakExplorerViewModel explorer, IEnumerable<ProjectRecord> projects)
    {
        Explorer = explorer;
        Projects = new ObservableCollection<ProjectRecord>(projects);
    }

    public TweakExplorerViewModel Explorer { get; }
    public ObservableCollection<ProjectRecord> Projects { get; }
}

public sealed class BenchmarkLabViewModel : ObservableObject
{
    private readonly BenchmarkLabBridge _bridge;
    private readonly Func<AppSettings> _settingsAccessor;
    private TweakCatalogItem _selectedTweak;
    private string _selectedMode = "DryRun";
    private int _runsPerPhase = 3;
    private string _logOutput = "Готово к запуску. Правило Benchmark Lab: строго 1 твик за 1 изолированный цикл A→B→A.";
    private BenchmarkSessionRecord _selectedRun;

    public BenchmarkLabViewModel(
        BenchmarkLabBridge bridge,
        Func<AppSettings> settingsAccessor,
        IEnumerable<TweakCatalogItem> eligibleTweaks)
    {
        _bridge = bridge;
        _settingsAccessor = settingsAccessor;
        SelectableTweaks = new ObservableCollection<TweakCatalogItem>(
            eligibleTweaks.OrderBy(t => t.ProfileTier).ThenBy(t => t.Id));

        Modes = new List<string> { "DryRun", "BaselineOnly" };
        ModeChoices = new List<FilterChoice>
        {
            new("DryRun", "Пробный прогон (DryRun)"),
            new("BaselineOnly", "Замер базы (BaselineOnly)")
        };

        SavedRuns = new ObservableCollection<BenchmarkSessionRecord>();

        RefreshRunsCommand = new RelayCommand(RefreshRuns);
        RunCycleCommand = new AsyncRelayCommand(async () =>
        {
            if (SelectedTweak == null) return;
            AppSettings settings = _settingsAccessor();
            LogOutput = $"Запуск цикла ({SelectedMode}) для '{SelectedTweak.Id}' ({RunsPerPhase} прогон(ов) на фазу)...{Environment.NewLine}";
            var (_, output) = await _bridge.RunCycleAsync(
                settings.BenchmarkLabDir,
                SelectedTweak,
                SelectedMode,
                RunsPerPhase,
                line =>
                {
                    LogOutput += line + Environment.NewLine;
                },
                CancellationToken.None);

            if (string.IsNullOrWhiteSpace(LogOutput) && !string.IsNullOrWhiteSpace(output))
            {
                LogOutput = output;
            }
            RefreshRuns();
        }, () => SelectedTweak != null);

        SelectedTweak = SelectableTweaks.FirstOrDefault(t => t.ProfileTier != "tier4_blocked")
                        ?? SelectableTweaks.FirstOrDefault();
    }

    public ObservableCollection<TweakCatalogItem> SelectableTweaks { get; }
    public List<string> Modes { get; }
    public List<FilterChoice> ModeChoices { get; }
    public ObservableCollection<BenchmarkSessionRecord> SavedRuns { get; }

    public TweakCatalogItem SelectedTweak
    {
        get => _selectedTweak;
        set
        {
            if (SetProperty(ref _selectedTweak, value))
            {
                RunCycleCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public string SelectedMode
    {
        get => _selectedMode;
        set
        {
            if (SetProperty(ref _selectedMode, value))
                OnPropertyChanged(nameof(SelectedModeChoice));
        }
    }

    public FilterChoice SelectedModeChoice
    {
        get => ModeChoices.FirstOrDefault(m => string.Equals(m.Value, _selectedMode, StringComparison.OrdinalIgnoreCase)) ?? ModeChoices[0];
        set { if (value != null) SelectedMode = value.Value; }
    }

    public int RunsPerPhase
    {
        get => _runsPerPhase;
        set => SetProperty(ref _runsPerPhase, value < 1 ? 1 : value);
    }

    public string LogOutput
    {
        get => _logOutput;
        set => SetProperty(ref _logOutput, value);
    }

    public BenchmarkSessionRecord SelectedRun
    {
        get => _selectedRun;
        set => SetProperty(ref _selectedRun, value);
    }

    public RelayCommand RefreshRunsCommand { get; }
    public AsyncRelayCommand RunCycleCommand { get; }

    public void RefreshRuns()
    {
        AppSettings settings = _settingsAccessor();
        SavedRuns.Clear();
        foreach (BenchmarkSessionRecord r in _bridge.LoadSavedRuns(settings.BenchmarkLabDir))
        {
            SavedRuns.Add(r);
        }
        SelectedRun ??= SavedRuns.FirstOrDefault();
    }
}

public sealed class BackupRestoreViewModel : ObservableObject
{
    private SnapshotSummaryRecord _selectedSnapshot;
    private string _statusMessage = "Все резервные снимки сохраняются на диске даже после отката (правило 3 Этапа 7).";

    public BackupRestoreViewModel(
        Action<SnapshotSummaryRecord> rollbackSnapshotAction,
        Action createRestorePointAction,
        Action refreshAction,
        Func<string> requestSavePath,
        Func<string> requestOpenPath,
        Action<string> exportProfileAction,
        Action<string> importProfileAction)
    {
        Snapshots = new ObservableCollection<SnapshotSummaryRecord>();
        CreateRestorePointCommand = new RelayCommand(createRestorePointAction);
        RefreshCommand = new RelayCommand(refreshAction);
        RollbackSelectedCommand = new RelayCommand(p =>
        {
            SnapshotSummaryRecord target = p as SnapshotSummaryRecord ?? SelectedSnapshot;
            if (target != null) rollbackSnapshotAction?.Invoke(target);
        }, p => (p as SnapshotSummaryRecord ?? SelectedSnapshot) != null);

        ExportProfileCommand = new RelayCommand(() =>
        {
            string path = requestSavePath?.Invoke();
            if (!string.IsNullOrWhiteSpace(path)) exportProfileAction?.Invoke(path);
        });

        ImportProfileCommand = new RelayCommand(() =>
        {
            string path = requestOpenPath?.Invoke();
            if (!string.IsNullOrWhiteSpace(path)) importProfileAction?.Invoke(path);
        });
    }

    public ObservableCollection<SnapshotSummaryRecord> Snapshots { get; }

    public SnapshotSummaryRecord SelectedSnapshot
    {
        get => _selectedSnapshot;
        set
        {
            if (SetProperty(ref _selectedSnapshot, value))
                RollbackSelectedCommand.RaiseCanExecuteChanged();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public RelayCommand CreateRestorePointCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand RollbackSelectedCommand { get; }
    public RelayCommand ExportProfileCommand { get; }
    public RelayCommand ImportProfileCommand { get; }

    public static string ExecuteRestorePointCreation(bool liveMode, string description)
    {
        if (!liveMode)
        {
            return $"[СИМУЛЯЦИЯ] Виртуальная точка восстановления '{description}' подготовлена (ОС не изменена).";
        }

        string safeDesc = (description ?? "TweakLab_PreFlight").Replace("\"", "'");
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"Checkpoint-Computer -Description '{safeDesc}' -RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi);
        if (proc == null) return "Не удалось запустить команду создания точки восстановления PowerShell.";
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        return proc.ExitCode == 0
            ? $"Точка восстановления Windows '{safeDesc}' успешно создана."
            : $"Ошибка создания точки восстановления (код {proc.ExitCode}): {stderr.Trim()}";
    }
}

public sealed class ChangeHistoryViewModel : ObservableObject
{
    private readonly List<ChangeHistoryRecord> _allEntries = new();
    private string _searchQuery = string.Empty;
    private string _selectedAction = "All";
    private ChangeHistoryRecord _selectedEntry;
    private string _statusMessage = "Хронологический append-only журнал в SQLite и change_history.jsonl.";

    public ChangeHistoryViewModel(Action<ChangeHistoryRecord> rollbackFromHistoryAction, Action refreshAction)
    {
        Actions = new List<string> { "All", "apply", "rollback", "verify" };
        ActionChoices = new List<FilterChoice>
        {
            new("All", "Все действия"),
            new("apply", "Применение"),
            new("rollback", "Откат"),
            new("verify", "Проверка")
        };

        FilteredEntries = new ObservableCollection<ChangeHistoryRecord>();
        RefreshCommand = new RelayCommand(refreshAction);
        RollbackEntryCommand = new RelayCommand(p =>
        {
            ChangeHistoryRecord target = p as ChangeHistoryRecord ?? SelectedEntry;
            if (target != null) rollbackFromHistoryAction?.Invoke(target);
        }, p => (p as ChangeHistoryRecord ?? SelectedEntry) != null);
    }

    public List<string> Actions { get; }
    public List<FilterChoice> ActionChoices { get; }
    public ObservableCollection<ChangeHistoryRecord> FilteredEntries { get; }

    public string SearchQuery
    {
        get => _searchQuery;
        set { if (SetProperty(ref _searchQuery, value)) ApplyFilter(); }
    }

    public string SelectedAction
    {
        get => _selectedAction;
        set
        {
            if (SetProperty(ref _selectedAction, value))
            {
                OnPropertyChanged(nameof(SelectedActionChoice));
                ApplyFilter();
            }
        }
    }

    public FilterChoice SelectedActionChoice
    {
        get => ActionChoices.FirstOrDefault(a => string.Equals(a.Value, _selectedAction, StringComparison.OrdinalIgnoreCase)) ?? ActionChoices[0];
        set { if (value != null) SelectedAction = value.Value; }
    }

    public ChangeHistoryRecord SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            if (SetProperty(ref _selectedEntry, value))
                RollbackEntryCommand.RaiseCanExecuteChanged();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand RollbackEntryCommand { get; }

    public void ReplaceAll(IEnumerable<ChangeHistoryRecord> items)
    {
        _allEntries.Clear();
        _allEntries.AddRange(items);
        ApplyFilter();
    }

    public void ApplyFilter()
    {
        string q = (_searchQuery ?? string.Empty).Trim();
        IEnumerable<ChangeHistoryRecord> query = _allEntries;

        if (!string.IsNullOrWhiteSpace(q))
        {
            query = query.Where(e =>
                e.TweakId.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                e.SessionGuid.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                e.Details.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.Equals(_selectedAction, "All", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(e => string.Equals(e.Action, _selectedAction, StringComparison.OrdinalIgnoreCase));
        }

        FilteredEntries.Clear();
        foreach (ChangeHistoryRecord item in query)
        {
            FilteredEntries.Add(item);
        }
    }
}

public sealed class SettingsViewModel : ObservableObject
{
    private readonly Action _saveSettingsAction;
    private readonly Action _reloadDbAction;
    private readonly Action _auditAllPreflightAction;
    private readonly Action _toggleModeAction;
    private readonly Action _restartAsAdminAction;
    private readonly Func<bool> _isAdminAccessor;
    private readonly OtaUpdateService _otaService;
    private readonly Action<bool, string> _onUpdateStatusChanged;
    private readonly Action _shutdownForUpdateAction;
    private readonly string _currentVersion;
    private readonly AppSettings _settings;
    private string _settingsStatus = "Активен безопасный режим симуляции (изменения к Windows не применяются).";
    private string _updateStatusText = "Проверка обновлений ещё не выполнялась.";
    private string _availableUpdateNotes = string.Empty;
    private UpdateManifest _availableManifest;
    private bool _isUpdateAvailable;

    public SettingsViewModel(
        AppSettings settings,
        Action toggleModeAction,
        Action restartAsAdminAction,
        Func<bool> isAdminAccessor,
        Action saveSettingsAction,
        Action reloadDbAction,
        Action auditAllPreflightAction,
        OtaUpdateService otaService = null,
        string currentVersion = "1.0.0",
        Action<bool, string> onUpdateStatusChanged = null,
        Action shutdownForUpdateAction = null)
    {
        _settings = settings;
        _toggleModeAction = toggleModeAction;
        _restartAsAdminAction = restartAsAdminAction;
        _isAdminAccessor = isAdminAccessor;
        _saveSettingsAction = saveSettingsAction;
        _reloadDbAction = reloadDbAction;
        _auditAllPreflightAction = auditAllPreflightAction;
        _otaService = otaService ?? new OtaUpdateService();
        _currentVersion = string.IsNullOrWhiteSpace(currentVersion) ? "1.0.0" : currentVersion;
        _onUpdateStatusChanged = onUpdateStatusChanged;
        _shutdownForUpdateAction = shutdownForUpdateAction;

        SaveSettingsCommand = new RelayCommand(() =>
        {
            _saveSettingsAction?.Invoke();
            SettingsStatus = $"Настройки сохранены в {DateTime.Now:HH:mm:ss}. При следующем запуске программа снова стартует в безопасной симуляции.";
        });

        ReloadDatabaseCommand = new RelayCommand(() =>
        {
            _reloadDbAction?.Invoke();
            SettingsStatus = "База SQLite пересинхронизирована из tweaks_catalog.json и audit_stage3.json.";
        });

        RunPreflightAuditCommand = new RelayCommand(() =>
        {
            _auditAllPreflightAction?.Invoke();
        });

        ToggleModeCommand = new RelayCommand(() => _toggleModeAction?.Invoke());
        RestartAsAdminCommand = new RelayCommand(() => _restartAsAdminAction?.Invoke());

        CheckUpdatesCommand = new AsyncRelayCommand(async () =>
        {
            UpdateStatusText = "Проверка обновлений...";
            UpdateCheckResult check = await _otaService.CheckForUpdatesAsync(_settings.UpdateManifestUrl, _currentVersion);
            UpdateStatusText = check.Message;
            _availableManifest = check.IsUpdateAvailable ? check.Manifest : null;
            AvailableUpdateNotes = check.Manifest?.ReleaseNotes ?? string.Empty;
            IsUpdateAvailable = check.IsSuccess && check.IsUpdateAvailable && _availableManifest != null;
            _onUpdateStatusChanged?.Invoke(IsUpdateAvailable, check.LatestVersion);
        });

        InstallUpdateCommand = new AsyncRelayCommand(async () =>
        {
            if (_availableManifest == null) return;
            try
            {
                UpdateStatusText = $"Скачивание и проверка SHA-256 для v{_availableManifest.Version}...";
                string dlDir = Path.Combine(Path.GetTempPath(), "TweakLab_Updates");
                string verifiedZip = await _otaService.DownloadAndVerifyZipAsync(_availableManifest, dlDir);
                UpdateStatusText = "Архив проверен. Запуск безопасного обновления и перезапуск...";
                OtaUpdateService.LaunchUpdaterProcess(verifiedZip, AppContext.BaseDirectory, Environment.ProcessId);
                _shutdownForUpdateAction?.Invoke();
            }
            catch (Exception ex)
            {
                UpdateStatusText = $"Ошибка обновления: {ex.Message}";
            }
        }, () => IsUpdateAvailable && _availableManifest != null);
    }

    public string CurrentVersionText => $"Текущая версия: v{_currentVersion}";

    public string UpdateManifestUrl
    {
        get => _settings.UpdateManifestUrl;
        set { if (_settings.UpdateManifestUrl != value) { _settings.UpdateManifestUrl = value; OnPropertyChanged(); } }
    }

    public string UpdateStatusText
    {
        get => _updateStatusText;
        set => SetProperty(ref _updateStatusText, value);
    }

    public string AvailableUpdateNotes
    {
        get => _availableUpdateNotes;
        set => SetProperty(ref _availableUpdateNotes, value);
    }

    public bool IsUpdateAvailable
    {
        get => _isUpdateAvailable;
        set
        {
            if (SetProperty(ref _isUpdateAvailable, value))
            {
                InstallUpdateCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public AsyncRelayCommand CheckUpdatesCommand { get; }
    public AsyncRelayCommand InstallUpdateCommand { get; }

    public bool IsLiveMode => _settings.LiveApplyEnabled;
    public bool IsAdmin => _isAdminAccessor?.Invoke() ?? false;
    public bool ShowRestartAsAdmin => !IsAdmin;

    public string ToggleModeButtonText => _settings.LiveApplyEnabled
        ? "Переключиться обратно в безопасный режим"
        : "Включить БОЕВОЙ РЕЖИМ (применение к Windows)";

    public bool AllowExperimentalTweaks
    {
        get => _settings.AllowExperimentalTweaks;
        set
        {
            if (_settings.AllowExperimentalTweaks != value)
            {
                _settings.AllowExperimentalTweaks = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsIsolatedVm
    {
        get => _settings.IsIsolatedVm;
        set
        {
            if (_settings.IsIsolatedVm != value)
            {
                _settings.IsIsolatedVm = value;
                OnPropertyChanged();
            }
        }
    }

    public string WorkspaceRoot
    {
        get => _settings.WorkspaceRoot;
        set { if (_settings.WorkspaceRoot != value) { _settings.WorkspaceRoot = value; OnPropertyChanged(); } }
    }

    public string SqliteDbPath
    {
        get => _settings.SqliteDbPath;
        set { if (_settings.SqliteDbPath != value) { _settings.SqliteDbPath = value; OnPropertyChanged(); } }
    }

    public string SnapshotsDir
    {
        get => _settings.SnapshotsDir;
        set { if (_settings.SnapshotsDir != value) { _settings.SnapshotsDir = value; OnPropertyChanged(); } }
    }

    public string PresentMonPath
    {
        get => _settings.PresentMonPath;
        set { if (_settings.PresentMonPath != value) { _settings.PresentMonPath = value; OnPropertyChanged(); } }
    }

    public string WprPath
    {
        get => _settings.WprPath;
        set { if (_settings.WprPath != value) { _settings.WprPath = value; OnPropertyChanged(); } }
    }

    public string SettingsStatus
    {
        get => _settingsStatus;
        set => SetProperty(ref _settingsStatus, value);
    }

    public RelayCommand SaveSettingsCommand { get; }
    public RelayCommand ReloadDatabaseCommand { get; }
    public RelayCommand RunPreflightAuditCommand { get; }
    public RelayCommand ToggleModeCommand { get; }
    public RelayCommand RestartAsAdminCommand { get; }

    public void NotifyModeOrPrivilegeChanged()
    {
        OnPropertyChanged(nameof(IsLiveMode));
        OnPropertyChanged(nameof(IsAdmin));
        OnPropertyChanged(nameof(ShowRestartAsAdmin));
        OnPropertyChanged(nameof(ToggleModeButtonText));
        SettingsStatus = _settings.LiveApplyEnabled
            ? (IsAdmin
                ? "ВНИМАНИЕ: включён БОЕВОЙ РЕЖИМ на текущую сессию. Твики применяются к ОС с обязательным снимком."
                : "ВНИМАНИЕ: БОЕВОЙ РЕЖИМ включён, но процесс не повышен! Нажмите «Запуск от имени админа» для системных ключей.")
            : "Активен безопасный режим симуляции (изменения к Windows не применяются).";
    }
}
