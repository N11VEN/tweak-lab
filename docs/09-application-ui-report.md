# ЭТАП 6. Отчёт о разработке приложения (.NET 8 WPF + SQLite + Safety Engine + Portable Edition)

## 1. Технологический стек и архитектура решения
Приложение **TWEAK LAB** реализовано на **C# / .NET 8 (`net8.0-windows`) WPF** с тёмной темой Fluent Dark, встроенной базой **SQLite 3** (`Microsoft.Data.Sqlite`), полным набором Live-адаптеров под защитой [TweakLab.SafetyCore.cs](file:///c:/caustomtwiker/safety_engine/src/TweakLab.SafetyCore.cs) и автономной портативной сборкой (`win-x64 --self-contained true`).

| Проект / Скрипт | Файл | Назначение |
| :--- | :--- | :--- |
| `TweakLab.Core` | [TweakLab.Core.csproj](file:///c:/caustomtwiker/app/TweakLab.Core/TweakLab.Core.csproj) | Доменные модели (`TweakCatalogItem`, `AppSettings`, `HardwareOverviewModel`, `SecurityHealthModel`), автопоиск корня `AppSettings.ResolveDefaultWorkspaceRoot`, ядро `TweakLab.SafetyCore.cs`, read-only зонд `WindowsReadOnlyStateProbe`, единый [WindowsLiveExecutionBackend.cs](file:///c:/caustomtwiker/app/TweakLab.Core/Execution/WindowsLiveExecutionBackend.cs), 8 Live-адаптеров и [BenchmarkLabBridge.cs](file:///c:/caustomtwiker/app/TweakLab.Core/Services/BenchmarkLabBridge.cs). |
| `TweakLab.Data` | [TweakLab.Data.csproj](file:///c:/caustomtwiker/app/TweakLab.Data/TweakLab.Data.csproj) | [SqliteTweakRepository.cs](file:///c:/caustomtwiker/app/TweakLab.Data/SqliteTweakRepository.cs) (инициализация [schema.sql](file:///c:/caustomtwiker/database/schema.sql), сидинг из JSON, снимки, журнал, профили) и [SettingsStore.cs](file:///c:/caustomtwiker/app/TweakLab.Data/SettingsStore.cs) с автопересчётом путей при переносе папки. |
| `TweakLab.App` | [TweakLab.App.csproj](file:///c:/caustomtwiker/app/TweakLab.App/TweakLab.App.csproj) | Desktop WPF-оболочка (10 экранов, MVVM без UI-зависимостей в ViewModel, тёмная тема и headless `--self-check`). |
| `TweakLab.Tests` | [TweakLab.Tests.csproj](file:///c:/caustomtwiker/app/TweakLab.Tests/TweakLab.Tests.csproj) | Изолированные xUnit-тесты (SQLite, `CHECK`, Safety Core под .NET 8, все Live-адаптеры на `MockCommandRunner`, портативные пути и `MainViewModel`). |
| Сборка Portable | [build_portable.ps1](file:///c:/caustomtwiker/scripts/build_portable.ps1) | Публикует самодостаточную папку `dist\TweakLab-Portable\` (`win-x64 --self-contained true`), копирует каталоги и генерирует `Run-TweakLab.bat`, `Run-TweakLab-Admin.bat`, `README-PORTABLE.txt`. |

---

## 2. Реализованные Live-адаптеры (`IOperationAdapter`)
Единый бэкенд [WindowsLiveExecutionBackend.cs](file:///c:/caustomtwiker/app/TweakLab.Core/Execution/WindowsLiveExecutionBackend.cs) маршрутизирует все 10 типов операций через `ICommandRunner` / 64-битный реестр и перед **каждой** записью и откатом повторно проверяет `!_liveApplyEnabled` и `SecurityBoundaryGuard.IsOperationBlocked`:

| Тип операции (`op_type`) | Адаптер | Реализация и откат |
| :--- | :--- | :--- |
| `registry`, `policy`, `service` | [RegistryOperationAdapter.cs](file:///c:/caustomtwiker/app/TweakLab.Core/Execution/Adapters/RegistryOperationAdapter.cs) | 64-битный `RegistryView.Registry64` (`HKLM`/`HKCU`), учёт `ExistedBefore` (удаление нового ключа либо восстановление исходного типа/значения). |
| `powercfg` | [PowerCfgOperationAdapter.cs](file:///c:/caustomtwiker/app/TweakLab.Core/Execution/Adapters/PowerCfgOperationAdapter.cs) | Независимый от локали парсинг hex-индексов `ACSettingIndex`/`DCSettingIndex`, переключение `ACTIVE_SCHEME` и `HIBERNATE`, точный откат. |
| `scheduled_task` | [ScheduledTaskOperationAdapter.cs](file:///c:/caustomtwiker/app/TweakLab.Core/Execution/Adapters/ScheduledTaskOperationAdapter.cs) | `schtasks /Query` (RU/EN статусы) и `/Change /DISABLE` / `/ENABLE`. |
| `netsh` | [NetshOperationAdapter.cs](file:///c:/caustomtwiker/app/TweakLab.Core/Execution/Adapters/NetshOperationAdapter.cs) | `autotuninglevel` (`netsh int tcp`) и DoH/DNS (`Set-DnsClientServerAddress` + `netsh dns add/delete encryption`). |
| `bcdedit` | [BcdEditOperationAdapter.cs](file:///c:/caustomtwiker/app/TweakLab.Core/Execution/Adapters/BcdEditOperationAdapter.cs) | `/enum {current}`, `/set`, `/deletevalue` при `!ExistedBefore` (при жёсткой блокировке `useplatformclock=true` и `nx=AlwaysOff`). |
| `powershell_cmdlet`, `appx`, `wmi` | [PowerShellAndSystemAdapters.cs](file:///c:/caustomtwiker/app/TweakLab.Core/Execution/Adapters/PowerShellAndSystemAdapters.cs) | Диспетчеризация строго по whitelist известных `TargetPath` (`MMAgent`, `DISM ReservedStorage`, `NetAdapter PowerManagement/RSC`, `DISM/SFC`, `Temp`, `Checkpoint-Computer`, `SoftwareDistribution`, `DnsClientCache`) и курируемому списку consumer-UWP (`BingNews`, `Solitaire`, `Clipchamp`) — Store/Runtime защищены. |

---

## 3. Реализованные 10 экранов интерфейса (полная русская локализация + переключатель режима)
Интерфейс полностью переведён на русский язык (навигация, фильтры категорий/эшелонов/доказательности, инспектор твиков, аудиты, таблица операций, журнал, ошибки и подтверждения). В верхней панели, левом меню, разделе **Панель управления** и **Настройки** встроено переключение режимов **Безопасная симуляция ↔ Боевой режим (ОС)** (с подтверждением и кнопкой перезапуска от имени администратора `--live-mode`).

1. **Панель управления** — [DashboardView.xaml](file:///c:/caustomtwiker/app/TweakLab.App/Views/DashboardView.xaml)
2. **Оборудование** — [HardwareOverviewView.xaml](file:///c:/caustomtwiker/app/TweakLab.App/Views/HardwareOverviewView.xaml)
3. **Оптимизация системы** — [TweakExplorerControl.xaml](file:///c:/caustomtwiker/app/TweakLab.App/Controls/TweakExplorerControl.xaml) (`Windows Core`, `CPU`, `RAM`, `Storage`, `Services`, `Startup`, `Maintenance`, `Debloat`, `Privacy`)
4. **Оптимизация игр** — [TweakExplorerControl.xaml](file:///c:/caustomtwiker/app/TweakLab.App/Controls/TweakExplorerControl.xaml) (`Gaming`, `GPU`, `Input Latency`)
5. **Оптимизация сети** — [TweakExplorerControl.xaml](file:///c:/caustomtwiker/app/TweakLab.App/Controls/TweakExplorerControl.xaml) (`Network`)
6. **Лаборатория замеров** — [BenchmarkLabView.xaml](file:///c:/caustomtwiker/app/TweakLab.App/Views/BenchmarkLabView.xaml)
7. **База твиков** — [TweakDatabaseView.xaml](file:///c:/caustomtwiker/app/TweakLab.App/Views/TweakDatabaseView.xaml) (134 твика + 13 проектов)
8. **Бэкап и откат** — [BackupRestoreView.xaml](file:///c:/caustomtwiker/app/TweakLab.App/Views/BackupRestoreView.xaml)
9. **История изменений** — [ChangeHistoryView.xaml](file:///c:/caustomtwiker/app/TweakLab.App/Views/ChangeHistoryView.xaml)
10. **Настройки** — [SettingsView.xaml](file:///c:/caustomtwiker/app/TweakLab.App/Views/SettingsView.xaml)

---

## 4. Результаты проверок (после финальных правок)
- **Сборка `TweakLab.sln` (`Release`):** `0` предупреждений, `0` ошибок.
- **xUnit-тесты (`TweakLab.Tests.csproj`):** **9 из 9 пройдено, 0 провалено** (включая все 4 теста `LiveAdaptersAndPortableTests`).
- **Портативная публикация (`build_portable.ps1`) + запуск без `.NET 8 Runtime`:** переменная `DOTNET_ROOT` удалена и `.dotnet` убран из `PATH`; запуск `dist\TweakLab-Portable\TweakLab.App.exe --self-check` завершился с `PORTABLE_SELF_CHECK_EXIT=0` (`status: "ok"`, `screens: 10`, `tweaks: 134`, `tier1_count: 50`, `projects: 13`, `snapshots_kept: 1`, `simulation_roundtrip: "passed"`).
- **Регрессия Benchmark Lab / Safety Engine / Catalog:** подтверждается прогонами `Test-BenchmarkLab.ps1`, `Test-SafetyEngine.ps1` и `validate_catalog.ps1`.

---

## 5. Архивация, OTA-обновления и запуск на другом компьютере
- **Архив и OTA-манифест:** скрипт [build_portable.ps1](file:///c:/caustomtwiker/scripts/build_portable.ps1) упаковывает портативную сборку в версионированный архив `dist\TweakLab-Portable-v1.0.0-win-x64.zip`, вычисляет `SHA256SUMS.txt` и формирует `update-manifest.json` для GitHub Releases (`N11VEN/tweak-lab`).
- **Обновления «по воздуху» (OTA):** сервис [OtaUpdateService.cs](file:///c:/caustomtwiker/app/TweakLab.Core/Services/OtaUpdateService.cs) проверяет `update-manifest.json` по HTTPS, скачивает `.zip`, проверяет его **SHA-256** перед запуском и вызывает [Update-TweakLab.ps1](file:///c:/caustomtwiker/scripts/Update-TweakLab.ps1), который обновляет файлы, не удаляя `safety_engine\state\snapshots\`, `change_history.jsonl`, `settings.json` и `benchmark_lab\runs\`. При обновлении `tweaks_catalog.json` база SQLite автоматически пересинхронизирует таблицы каталога по SHA-256 (`app_meta`), сохраняя историю изменений и снимки.
- **Запуск:** скопируйте папку `dist\TweakLab-Portable\` (или распакуйте `.zip`) на любой ПК с Windows 11 x64 (`21H2–26H2+`, `.NET 8` уже встроен внутрь):
  - [Run-TweakLab.bat](file:///c:/caustomtwiker/dist/TweakLab-Portable/Run-TweakLab.bat) — обычный безопасный запуск (`Safe Simulation Mode` по умолчанию).
  - [Run-TweakLab-Admin.bat](file:///c:/caustomtwiker/dist/TweakLab-Portable/Run-TweakLab-Admin.bat) — запуск от имени администратора для реального применения твиков в текущей сессии (`Settings` / верхняя панель → боевой режим).
