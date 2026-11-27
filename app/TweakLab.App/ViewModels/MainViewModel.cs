using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using TweakLab.App.Infrastructure;
using TweakLab.Core.Execution;
using TweakLab.Core.Models;
using TweakLab.Core.Probes;
using TweakLab.Core.Services;
using TweakLab.Data;
using TweakLab.SafetyEngine;

namespace TweakLab.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private static readonly string[] SystemCategories =
    {
        "Windows Core", "CPU", "RAM", "Storage", "Services", "Startup", "Maintenance", "Debloat", "Privacy"
    };

    private static readonly string[] GamingCategories =
    {
        "Gaming", "GPU", "Input Latency"
    };

    private static readonly string[] NetworkCategories =
    {
        "Network"
    };

    private readonly AppSettings _settings;
    private readonly SettingsStore _settingsStore;
    private readonly SqliteTweakRepository _repository;
    private readonly WindowsReadOnlyStateProbe _probe;
    private readonly BenchmarkLabBridge _benchmarkBridge;
    private readonly SafetyTransactionManager _safetyManager;
    private readonly ISystemStateBackend _mockBackend;
    private readonly Func<bool> _confirmLiveMode;
    private readonly Action _restartAsAdminAction;
    private readonly HashSet<string> _appliedInSession = new(StringComparer.OrdinalIgnoreCase);

    private List<TweakCatalogItem> _catalogItems = new();
    private Dictionary<string, TweakSpec> _safetyCatalogMap = new(StringComparer.OrdinalIgnoreCase);
    private List<TweakItemViewModel> _allItemVms = new();
    private HostContext _hostContext = new();
    private string _osDisplayVersion = string.Empty;
    private NavigationSection _selectedSection;
    private bool _isUpdateAvailable;
    private string _updateBadgeText = string.Empty;
    private string _globalStatusText = "Запущено в безопасном режиме симуляции (система не затрагивается).";

    public MainViewModel()
        : this(null, null, null, null, null, null, null)
    {
    }

    public MainViewModel(
        AppSettings settingsOverride,
        ISystemStateBackend simulationBackendOverride,
        Func<string> saveProfilePathDialog,
        Func<string> openProfilePathDialog)
        : this(settingsOverride, simulationBackendOverride, saveProfilePathDialog, openProfilePathDialog, null, null, null)
    {
    }

    public MainViewModel(
        AppSettings settingsOverride,
        ISystemStateBackend simulationBackendOverride,
        Func<string> saveProfilePathDialog,
        Func<string> openProfilePathDialog,
        Func<bool> confirmLiveMode,
        Action restartAsAdminAction)
        : this(settingsOverride, simulationBackendOverride, saveProfilePathDialog, openProfilePathDialog, confirmLiveMode, restartAsAdminAction, null)
    {
    }

    public MainViewModel(
        AppSettings settingsOverride,
        ISystemStateBackend simulationBackendOverride,
        Func<string> saveProfilePathDialog,
        Func<string> openProfilePathDialog,
        Func<bool> confirmLiveMode,
        Action restartAsAdminAction,
        Action requestAppShutdownAction)
    {
        _probe = new WindowsReadOnlyStateProbe();
        _benchmarkBridge = new BenchmarkLabBridge();
        _safetyManager = new SafetyTransactionManager();
        _repository = new SqliteTweakRepository();
        _confirmLiveMode = confirmLiveMode;
        _restartAsAdminAction = restartAsAdminAction;

        string root = string.IsNullOrWhiteSpace(settingsOverride?.WorkspaceRoot)
            ? AppSettings.ResolveDefaultWorkspaceRoot()
            : settingsOverride.WorkspaceRoot;
        _settingsStore = new SettingsStore(AppSettings.GetSettingsFilePath(root));
        _settings = settingsOverride ?? _settingsStore.Load(root);

        if (simulationBackendOverride != null)
        {
            _mockBackend = simulationBackendOverride;
        }
        else
        {
            var defaultMock = new InMemoryMockBackend();
            defaultMock.SeedState("registry", @"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", "0", "DWord");
            defaultMock.SeedState("registry", @"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", "1", "DWord");
            _mockBackend = defaultMock;
        }

        _repository.InitializeAndSeedIfNeeded(
            _settings.SqliteDbPath,
            _settings.SchemaPath,
            _settings.CatalogPath,
            _settings.AuditPath);

        ToggleExecutionModeCommand = new RelayCommand(ToggleExecutionMode);
        RestartAsAdminCommand = new RelayCommand(() => _restartAsAdminAction?.Invoke(), () => _restartAsAdminAction != null);
        OpenUpdatesSectionCommand = new RelayCommand(() => NavigateToSection("settings"));

        Version asmVer = typeof(MainViewModel).Assembly.GetName().Version;
        string appVer = asmVer != null ? $"{asmVer.Major}.{asmVer.Minor}.{asmVer.Build}" : "1.0.0";

        Dashboard = new DashboardViewModel(
            RefreshDashboardAndProbes,
            NavigateToSection,
            ToggleExecutionMode,
            () => RestartAsAdminCommand.Execute(null));
        HardwareOverview = new HardwareOverviewViewModel(RefreshHardwareOnly);
        Settings = new SettingsViewModel(
            _settings,
            ToggleExecutionMode,
            () => RestartAsAdminCommand.Execute(null),
            () => _hostContext.IsAdmin,
            () => _settingsStore.Save(_settings),
            ReloadDatabaseFromJson,
            RunFullCatalogPreflightAudit,
            new OtaUpdateService(),
            appVer,
            (avail, latestVer) =>
            {
                IsUpdateAvailable = avail;
                UpdateBadgeText = avail ? $"Обновление v{latestVer}" : string.Empty;
            },
            requestAppShutdownAction);

        BackupRestore = new BackupRestoreViewModel(
            s => RollbackFromSnapshot(s),
            CreateRestorePoint,
            RefreshSnapshotsAndHistory,
            saveProfilePathDialog,
            openProfilePathDialog,
            ExportProfileToPath,
            p => ImportProfileFromPath(p));

        ChangeHistory = new ChangeHistoryViewModel(RollbackFromHistoryEntry, RefreshSnapshotsAndHistory);

        LoadCatalogIntoViewModels();

        BenchmarkLab = new BenchmarkLabViewModel(_benchmarkBridge, () => _settings, _catalogItems);
        BenchmarkLab.RefreshRuns();

        Sections = new ObservableCollection<NavigationSection>
        {
            new() { Key = "dashboard", Title = "Панель управления", IconGlyph = "ПАН", Content = Dashboard },
            new() { Key = "hardware", Title = "Оборудование", IconGlyph = "ПК", Content = HardwareOverview },
            new() { Key = "system", Title = "Оптимизация системы", IconGlyph = "СИС", Content = SystemOptimization },
            new() { Key = "gaming", Title = "Оптимизация игр", IconGlyph = "ИГР", Content = GamingOptimization },
            new() { Key = "network", Title = "Оптимизация сети", IconGlyph = "СЕТЬ", Content = NetworkOptimization },
            new() { Key = "benchmark", Title = "Лаборатория замеров", IconGlyph = "ТЕСТ", Content = BenchmarkLab },
            new() { Key = "database", Title = "База твиков", IconGlyph = "БАЗА", Content = TweakDatabase },
            new() { Key = "backup", Title = "Бэкап и откат", IconGlyph = "ОТК", Content = BackupRestore },
            new() { Key = "history", Title = "История изменений", IconGlyph = "ЛОГ", Content = ChangeHistory },
            new() { Key = "settings", Title = "Настройки", IconGlyph = "НАСТ", Content = Settings }
        };

        SelectedSection = Sections[0];
        RefreshDashboardAndProbes();
        RefreshHardwareOnly();
        RefreshSnapshotsAndHistory();
        OnPolicyOrModeChanged();
    }

    public AppSettings SettingsModel => _settings;
    public ObservableCollection<NavigationSection> Sections { get; }

    public DashboardViewModel Dashboard { get; }
    public HardwareOverviewViewModel HardwareOverview { get; }
    public TweakExplorerViewModel SystemOptimization { get; private set; }
    public TweakExplorerViewModel GamingOptimization { get; private set; }
    public TweakExplorerViewModel NetworkOptimization { get; private set; }
    public BenchmarkLabViewModel BenchmarkLab { get; }
    public TweakDatabaseViewModel TweakDatabase { get; private set; }
    public BackupRestoreViewModel BackupRestore { get; }
    public ChangeHistoryViewModel ChangeHistory { get; }
    public SettingsViewModel Settings { get; }

    public IReadOnlyList<TweakCatalogItem> CatalogItems => _catalogItems;

    public NavigationSection SelectedSection
    {
        get => _selectedSection;
        set => SetProperty(ref _selectedSection, value);
    }

    public RelayCommand ToggleExecutionModeCommand { get; }
    public RelayCommand RestartAsAdminCommand { get; }
    public RelayCommand OpenUpdatesSectionCommand { get; }

    public bool IsUpdateAvailable
    {
        get => _isUpdateAvailable;
        private set => SetProperty(ref _isUpdateAvailable, value);
    }

    public string UpdateBadgeText
    {
        get => _updateBadgeText;
        private set => SetProperty(ref _updateBadgeText, value);
    }

    public bool IsLiveMode => _settings.LiveApplyEnabled;
    public bool IsAdmin => _hostContext.IsAdmin;
    public bool ShowRestartAsAdmin => !_hostContext.IsAdmin && _restartAsAdminAction != null;

    public string ModeBadgeText => _settings.LiveApplyEnabled
        ? "БОЕВОЙ РЕЖИМ (ОС)"
        : "БЕЗОПАСНАЯ СИМУЛЯЦИЯ";

    public string ToggleModeButtonText => _settings.LiveApplyEnabled
        ? "Вернуть безопасный режим"
        : "Включить боевой режим";

    public string AdminBadgeText => _hostContext.IsAdmin
        ? "Права администратора: Да"
        : "Обычный пользователь (без админа)";

    public string OsBuildText => string.IsNullOrWhiteSpace(_osDisplayVersion)
        ? $"Win11 • сборка {_hostContext.OsBuild}"
        : $"Win11 {_osDisplayVersion} • сборка {_hostContext.OsBuild}";

    public string GlobalStatusText
    {
        get => _globalStatusText;
        set => SetProperty(ref _globalStatusText, value);
    }

    public void ToggleExecutionMode()
    {
        if (!_settings.LiveApplyEnabled)
        {
            if (_confirmLiveMode != null && !_confirmLiveMode())
            {
                GlobalStatusText = "Переход в боевой режим отменён пользователем — активна безопасная симуляция.";
                return;
            }
            _settings.LiveApplyEnabled = true;
        }
        else
        {
            _settings.LiveApplyEnabled = false;
        }

        OnPolicyOrModeChanged();
        ReEvaluateActivePreflight();
    }

    public void ArmLiveModeForElevatedSession()
    {
        _settings.LiveApplyEnabled = true;
        RefreshHostContext();
        OnPolicyOrModeChanged();
        ReEvaluateActivePreflight();
    }

    public void NavigateToSection(string key)
    {
        NavigationSection target = Sections.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
        if (target != null)
        {
            SelectedSection = target;
        }
    }

    public ExecutionResult ApplyTweak(TweakItemViewModel item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));

        RefreshHostContext();
        ISystemStateBackend backend = GetActiveBackend();
        bool isSimulation = !_settings.LiveApplyEnabled;

        ExecutionResult result = _safetyManager.ApplyTweak(
            item.SafetySpec,
            _hostContext,
            backend,
            _appliedInSession,
            _safetyCatalogMap,
            _settings.AllowExperimentalTweaks,
            isBatch: false,
            isSimulation: isSimulation);

        if (result.Snapshot != null && result.Snapshot.Operations.Count > 0)
        {
            _repository.SaveSnapshot(result.Snapshot, _settings.SnapshotsDir);
        }
        if (result.Journal != null)
        {
            _repository.AppendChangeHistory(result.Journal, _settings.JournalPath);
        }

        item.LastPreflight = result.Preflight;
        if (string.Equals(result.Status, "success", StringComparison.OrdinalIgnoreCase))
        {
            _appliedInSession.Add(item.Id);
            item.IsAppliedInSession = true;
            if (item.RequiresReboot)
                Dashboard.PendingRebootCount++;
        }

        if (isSimulation)
        {
            item.CurrentState = new TweakCurrentState
            {
                Status = string.Equals(result.Status, "success", StringComparison.OrdinalIgnoreCase) ? "MatchesTarget" : item.CurrentStatusText,
                DisplayValue = string.Equals(result.Status, "success", StringComparison.OrdinalIgnoreCase) ? $"[СИМУЛЯЦИЯ] {item.TargetState}" : item.CurrentValueText
            };
        }
        else
        {
            ProbeSingleTweak(item);
        }

        RefreshSnapshotsAndHistory();
        string modeTag = isSimulation ? "СИМУЛЯЦИЯ" : "БОЕВОЙ РЕЖИМ";
        UpdateExplorerFeedback($"{item.Id} [{modeTag} / {result.Status.ToUpperInvariant()}]: {result.Message}");
        Dashboard.AppliedCount = _appliedInSession.Count;
        return result;
    }

    public ExecutionResult RollbackLatestForTweak(TweakItemViewModel item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        SnapshotSummaryRecord latest = BackupRestore.Snapshots
            .FirstOrDefault(s => string.Equals(s.TweakId, item.Id, StringComparison.OrdinalIgnoreCase));

        if (latest == null)
        {
            UpdateExplorerFeedback($"Сохранённый снимок для '{item.Id}' не найден.");
            return null;
        }

        return RollbackFromSnapshot(latest);
    }

    public ExecutionResult RollbackFromSnapshot(SnapshotSummaryRecord snapRecord)
    {
        if (snapRecord?.Payload == null) return null;

        ISystemStateBackend backend = snapRecord.IsSimulation
            ? _mockBackend
            : new WindowsLiveExecutionBackend(_settings.LiveApplyEnabled);

        ExecutionResult rb = _safetyManager.RollbackSnapshot(snapRecord.Payload, backend);
        if (rb.Journal != null)
        {
            _repository.AppendChangeHistory(rb.Journal, _settings.JournalPath);
        }

        bool kept = File.Exists(snapRecord.SnapshotFilePath);
        if (string.Equals(rb.Status, "success", StringComparison.OrdinalIgnoreCase))
        {
            _appliedInSession.Remove(snapRecord.TweakId);
            TweakItemViewModel vm = _allItemVms.FirstOrDefault(x => string.Equals(x.Id, snapRecord.TweakId, StringComparison.OrdinalIgnoreCase));
            if (vm != null)
            {
                vm.IsAppliedInSession = false;
                if (snapRecord.IsSimulation)
                {
                    vm.CurrentState = new TweakCurrentState
                    {
                        Status = "DefaultOrNotApplied",
                        DisplayValue = "[СИМУЛЯЦИЯ] Откачено по снимку"
                    };
                }
                else
                {
                    ProbeSingleTweak(vm);
                }
            }
        }

        RefreshSnapshotsAndHistory();
        Dashboard.AppliedCount = _appliedInSession.Count;
        string msg = $"{rb.Message} Файл снимка сохранён={kept}.";
        BackupRestore.StatusMessage = msg;
        ChangeHistory.StatusMessage = msg;
        UpdateExplorerFeedback(msg);
        return rb;
    }

    public void ExportProfileToPath(string filePath)
    {
        IEnumerable<string> ids = _appliedInSession.Count > 0
            ? _appliedInSession
            : _catalogItems.Where(t => t.ProfileTier == "tier1_recommended" && t.RecommendedProfileEligible).Select(t => t.Id);

        List<string> exported = ids.ToList();
        _repository.ExportProfile(filePath, "TweakLab-Safe-Profile", exported);
        BackupRestore.StatusMessage = $"Экспортировано твиков ({exported.Count}) в '{filePath}'.";
    }

    public (List<string> Accepted, List<string> Rejected) ImportProfileFromPath(string filePath)
    {
        var res = _repository.ImportProfile(filePath, _safetyCatalogMap);
        BackupRestore.StatusMessage = $"Импорт профиля: допущено {res.Accepted.Count}, отклонено Safety Engine: {res.Rejected.Count}.";
        return res;
    }

    public (int Tier1Allowed, int Tier3Or4BlockedAllowed) EvaluateFullCatalogPreflight(HostContext contextOverride = null)
    {
        HostContext ctx = contextOverride ?? _hostContext;
        int tier1Allowed = 0;
        int tier3Or4Allowed = 0;

        foreach (TweakItemViewModel item in _allItemVms)
        {
            PreflightResult pre = _safetyManager.EvaluatePreflight(
                item.SafetySpec,
                ctx,
                _appliedInSession,
                _safetyCatalogMap,
                allowExperimental: false,
                isBatch: true);

            if (item.ProfileTier == "tier1_recommended" && item.RecommendedProfileEligible && pre.Allowed)
                tier1Allowed++;
            if ((item.ProfileTier == "tier3_experimental" || item.ProfileTier == "tier4_blocked") && pre.Allowed)
                tier3Or4Allowed++;
        }

        return (tier1Allowed, tier3Or4Allowed);
    }

    private void LoadCatalogIntoViewModels()
    {
        _catalogItems = _repository.GetAllTweaks();
        _safetyCatalogMap = new Dictionary<string, TweakSpec>(StringComparer.OrdinalIgnoreCase);
        _allItemVms = new List<TweakItemViewModel>(_catalogItems.Count);

        foreach (TweakCatalogItem item in _catalogItems)
        {
            _safetyCatalogMap[item.Id] = item.ToSafetySpec();
            _allItemVms.Add(new TweakItemViewModel(item));
        }

        List<ProjectRecord> projects = _repository.GetAllProjects();

        SystemOptimization = new TweakExplorerViewModel(
            "Оптимизация системы",
            "Проверенные оптимизации ядра Windows 11, CPU, памяти, накопителей, служб, автозагрузки, деблоата и приватности.",
            _allItemVms.Where(x => SystemCategories.Contains(x.Category, StringComparer.OrdinalIgnoreCase)),
            ProbeSingleTweak,
            EvaluatePreflightForItem,
            t => ApplyTweak(t),
            t => RollbackLatestForTweak(t));

        GamingOptimization = new TweakExplorerViewModel(
            "Оптимизация игр",
            "Параметры Gaming, GPU (HAGS/MPO/NVIDIA/AMD) и Input Latency, сверенные по замерам PresentMon и ETW.",
            _allItemVms.Where(x => GamingCategories.Contains(x.Category, StringComparer.OrdinalIgnoreCase)),
            ProbeSingleTweak,
            EvaluatePreflightForItem,
            t => ApplyTweak(t),
            t => RollbackLatestForTweak(t),
            "Примечание аудита: BCD useplatformclock=true, tscsyncpolicy и неподтверждённые правки MMCSS заблокированы или помечены до замера в Лаборатории.");

        NetworkOptimization = new TweakExplorerViewModel(
            "Оптимизация сети",
            "Настройки TCP/IP, DoH, RSC и оптимизации доставки Windows 11 с разбором мифов про Nagle и NetworkThrottlingIndex.",
            _allItemVms.Where(x => NetworkCategories.Contains(x.Category, StringComparer.OrdinalIgnoreCase)),
            ProbeSingleTweak,
            EvaluatePreflightForItem,
            t => ApplyTweak(t),
            t => RollbackLatestForTweak(t),
            "Примечание аудита: TcpAckFrequency (отключение алгоритма Нагла) не снижает пинг в UDP-играх и замедляет пакетные TCP-передачи.");

        var fullDbExplorer = new TweakExplorerViewModel(
            "База твиков (SQLite)",
            "Полный каталог из 134 изученных твиков по всем 13 категориям с техническим обоснованием и источниками.",
            _allItemVms,
            ProbeSingleTweak,
            EvaluatePreflightForItem,
            t => ApplyTweak(t),
            t => RollbackLatestForTweak(t));

        TweakDatabase = new TweakDatabaseViewModel(fullDbExplorer, projects);
    }

    private void ReloadDatabaseFromJson()
    {
        _repository.InitializeAndSeedIfNeeded(
            _settings.SqliteDbPath,
            _settings.SchemaPath,
            _settings.CatalogPath,
            _settings.AuditPath,
            forceReload: true);
        LoadCatalogIntoViewModels();
        RefreshDashboardAndProbes();
        RefreshSnapshotsAndHistory();
    }

    private void RefreshDashboardAndProbes()
    {
        RefreshHostContext();
        Dashboard.SecurityHealth = _probe.ProbeSecurityHealth();
        Dashboard.TotalTweaks = _allItemVms.Count;
        Dashboard.Tier1Count = _allItemVms.Count(x => x.ProfileTier == "tier1_recommended");
        Dashboard.Tier2Count = _allItemVms.Count(x => x.ProfileTier == "tier2_conditional");
        Dashboard.Tier3Count = _allItemVms.Count(x => x.ProfileTier == "tier3_experimental");
        Dashboard.Tier4Count = _allItemVms.Count(x => x.ProfileTier == "tier4_blocked");
        Dashboard.AppliedCount = _appliedInSession.Count;
        Dashboard.SnapshotCount = BackupRestore.Snapshots.Count;
        Dashboard.IsLiveMode = _settings.LiveApplyEnabled;
        Dashboard.IsAdmin = _hostContext.IsAdmin;
    }

    private void RefreshHardwareOnly()
    {
        HardwareOverview.Hardware = _probe.ProbeHardwareOverview(_settings.HostAuditFallbackPath);
    }

    private void RefreshSnapshotsAndHistory()
    {
        BackupRestore.Snapshots.Clear();
        foreach (SnapshotSummaryRecord s in _repository.GetSnapshots(_settings.SnapshotsDir))
        {
            BackupRestore.Snapshots.Add(s);
        }
        Dashboard.SnapshotCount = BackupRestore.Snapshots.Count;
        ChangeHistory.ReplaceAll(_repository.GetChangeHistory());
    }

    private void RollbackFromHistoryEntry(ChangeHistoryRecord rec)
    {
        SnapshotSummaryRecord snap = BackupRestore.Snapshots
            .FirstOrDefault(s => string.Equals(s.SessionGuid, rec.SessionGuid, StringComparison.OrdinalIgnoreCase));
        if (snap == null)
        {
            ChangeHistory.StatusMessage = $"Снимок для сессии {rec.SessionGuid} не найден.";
            return;
        }
        RollbackFromSnapshot(snap);
    }

    private void CreateRestorePoint()
    {
        BackupRestore.StatusMessage = BackupRestoreViewModel.ExecuteRestorePointCreation(_settings.LiveApplyEnabled, "TweakLab_ManualCheckpoint");
    }

    private void ProbeSingleTweak(TweakItemViewModel item)
    {
        item.CurrentState = _probe.ProbeTweakState(item.Model);
    }

    private void EvaluatePreflightForItem(TweakItemViewModel item)
    {
        RefreshHostContext();
        item.LastPreflight = _safetyManager.EvaluatePreflight(
            item.SafetySpec,
            _hostContext,
            _appliedInSession,
            _safetyCatalogMap,
            _settings.AllowExperimentalTweaks,
            isBatch: false);
    }

    private void ReEvaluateActivePreflight()
    {
        if (SystemOptimization?.SelectedTweak != null) EvaluatePreflightForItem(SystemOptimization.SelectedTweak);
        if (GamingOptimization?.SelectedTweak != null) EvaluatePreflightForItem(GamingOptimization.SelectedTweak);
        if (NetworkOptimization?.SelectedTweak != null) EvaluatePreflightForItem(NetworkOptimization.SelectedTweak);
        if (TweakDatabase?.Explorer?.SelectedTweak != null) EvaluatePreflightForItem(TweakDatabase.Explorer.SelectedTweak);
    }

    private void RunFullCatalogPreflightAudit()
    {
        var simWin11 = new HostContext { IsAdmin = true, OsBuild = 26100, IsWindows11 = true, IsIsolatedVm = _settings.IsIsolatedVm };
        var (t1, t34) = EvaluateFullCatalogPreflight(simWin11);
        Settings.SettingsStatus = $"Аудит каталога (контекст Win11 24H2): {t1}/50 Эшелона 1 допущено, {t34} Эшелона 3/4 допущено в batch-режиме.";
    }

    private void RefreshHostContext()
    {
        _hostContext = _probe.BuildHostContext(_settings);
        _osDisplayVersion = _probe.ReadOsDisplayVersion();
        OnPropertyChanged(nameof(IsAdmin));
        OnPropertyChanged(nameof(ShowRestartAsAdmin));
        OnPropertyChanged(nameof(AdminBadgeText));
        OnPropertyChanged(nameof(OsBuildText));
    }

    private void OnPolicyOrModeChanged()
    {
        OnPropertyChanged(nameof(ModeBadgeText));
        OnPropertyChanged(nameof(ToggleModeButtonText));
        OnPropertyChanged(nameof(IsLiveMode));
        OnPropertyChanged(nameof(IsAdmin));
        OnPropertyChanged(nameof(ShowRestartAsAdmin));

        Dashboard.IsLiveMode = _settings.LiveApplyEnabled;
        Dashboard.IsAdmin = _hostContext.IsAdmin;
        Settings.NotifyModeOrPrivilegeChanged();

        GlobalStatusText = _settings.LiveApplyEnabled
            ? (_hostContext.IsAdmin
                ? "БОЕВОЙ РЕЖИМ (Администратор): все разрешённые твики применяются к Windows с сохранением снимков."
                : "БОЕВОЙ РЕЖИМ (без прав админа): работают твики HKCU; для HKLM/служб нажмите «Запуск от имени админа».")
            : "БЕЗОПАСНАЯ СИМУЛЯЦИЯ: изменения отрабатываются только в памяти (ОС не затрагивается).";
    }

    private ISystemStateBackend GetActiveBackend()
        => _settings.LiveApplyEnabled ? new WindowsLiveExecutionBackend(true) : _mockBackend;

    private void UpdateExplorerFeedback(string message)
    {
        GlobalStatusText = message;
        if (SystemOptimization != null) SystemOptimization.ActionFeedback = message;
        if (GamingOptimization != null) GamingOptimization.ActionFeedback = message;
        if (NetworkOptimization != null) NetworkOptimization.ActionFeedback = message;
        if (TweakDatabase?.Explorer != null) TweakDatabase.Explorer.ActionFeedback = message;
    }
}
