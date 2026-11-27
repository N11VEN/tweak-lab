# ЭТАП 1: Список изученных проектов и аудит исходного кода

Все 11 open-source репозиториев были загружены из официальных GitHub-источников в [research/archives/](file:///c:/caustomtwiker/research/archives) и распакованы в [research/src/](file:///c:/caustomtwiker/research/src) исключительно для **статического анализа кода**. Ни один скрипт, `.reg`, `.cmd` или бинарный файл сторонних проектов не запускался на рабочей системе. Два закрытых проприетарных проекта (`O&O ShutUp10++` и `W10Privacy`) документированы по публичным спецификациям без скачивания и дизассемблирования бинарников.

Машиночитаемая сводка первичного сканирования: [projects_summary.json](file:///c:/caustomtwiker/research/raw_inventory/projects_summary.json).

## 1. Сводная таблица изученных проектов (13 проектов)

| # | Проект | Репозиторий / Источник | Лицензия | Стек | Извлечённый объём | Механизм отката | Статус для Windows 11 |
|---|---|---|---|---|---|---|---|
| 1 | **Chris Titus WinUtil** | [ChrisTitusTech/winutil](https://github.com/ChrisTitusTech/winutil) | **MIT** | PowerShell / WPF (XAML) / JSON | `69` ключей в `tweaks.json`, `33` в `feature.json`, `239` приложений, `160` путей реестра | Частичный (`OriginalValue` / `UndoScript` для части твиков) | Активно поддерживается (вкл. 24H2/25H2) |
| 2 | **Win11Debloat** | [Raphire/Win11Debloat](https://github.com/Raphire/Win11Debloat) | **MIT** | PowerShell / `.reg` | `184` `.reg`-файла применения, `68` Undo `.reg`-файлов, `147` путей реестра | Частичный (`Regfiles/Undo/*.reg`, покрытие ~37%) | Активно поддерживается (23H2–25H2) |
| 3 | **Sophia Script for Windows** | [farag2/Sophia-Script-for-Windows](https://github.com/farag2/Sophia-Script-for-Windows) | **MIT** | PowerShell Module (`.psm1`/`.ps1`) | `121` функция в Win11 `Sophia.psm1`, `161` путь реестра | Высокий (симметричные параметры функций) | Активно поддерживается (выделенный модуль Win11) |
| 4 | **SophiApp** | [Sophia-Community/SophiApp](https://github.com/Sophia-Community/SophiApp) | **MIT** | C# / .NET / WinUI 3 / JSON | `229` `.cs`-файлов, нативные сервисы поверх методологии Sophia | Высокий (проверка состояния через Win32/CIM) | Активно поддерживается (WinUI 3) |
| 5 | **Hellzerg Optimizer** | [hellzerg/optimizer](https://github.com/hellzerg/optimizer) | **GPL-3.0** | C# / .NET Framework / WinForms | `114` `.cs`-файлов, `358` путей реестра, ~`78` операций | Парные методы `Enable*`/`Disable*` без снапшотов | Поддерживается, но содержит устаревшие/ошибочные правки |
| 6 | **Winhance** | [memstechtips/Winhance](https://github.com/memstechtips/Winhance) | **PolyForm Shield 1.0.0** (source-available, non-compete) | C# / .NET / WPF / PowerShell | `294` `SettingDefinition` в 6 C#-моделях (`174` Gaming/Perf, `60` Power, `122` Privacy и др.; `432` пути реестра) | Высокий (`DefaultValue` / `ChangeHistoryService`) | Активно поддерживается (Win11 24H2+) |
| 7 | **CrapFixer** | [builtbybel/CrapFixer](https://github.com/builtbybel/CrapFixer) | **MIT** | C# / .NET / WinForms / INI | `61` секция в `Wintweak2.ini` + `Winappx.ini`, `49` путей реестра | Высокий (`DefaultValue` / `<delete>` / `<deletevalue>`) | Активно поддерживается (`OsVersion=10/11`) |
| 8 | **DSOptimizer** | [ds99-01/DSOptimizer](https://github.com/ds99-01/DSOptimizer) | **MPL-2.0** | C# / .NET / WPF / JSON / PS | `74` элемента в 9 JSON-каталогах (`247` путей реестра) | Эталонный (`detect`/`capture`/`apply`/`undo`, журнал, отказ при UEFI `Locked=1`) | Создан специально для Windows 11 (вкл. 24H2) |
| 9 | **AtlasOS Playbook** | [Atlas-OS/Atlas](https://github.com/Atlas-OS/Atlas) | **GPL-3.0** | AME Wizard Playbook / PS / Batch / `.reg` | `188` `.cmd` и `241` `.ps1` скриптов, `343` пути реестра | Ограниченный (скрипты `AtlasDesktop`; откат Defender/компонентов сложен) | Активно поддерживается (23H2/24H2) |
| 10 | **ReviOS Playbook** | [meetrevision/playbook](https://github.com/meetrevision/playbook) | **CC BY-SA 4.0** | AME Wizard Playbook (YAML) / `revitool` | `58` YAML-файлов задач, `328` путей реестра | Частичный (`revert.yml` + `revitool.exe`) | Активно поддерживается (Win10/Win11) |
| 11 | **privacy.sexy** | [undergroundwires/privacy.sexy](https://github.com/undergroundwires/privacy.sexy) | **AGPL-3.0** | TypeScript / Vue / Electron / YAML | `44 746` строк в `windows.yaml`, `1201` именованный узел скриптов/категорий, `860` путей реестра | Частичный (`code` / `revertCode` в YAML) | Активно поддерживается (содержит агрессивные отключения защиты) |
| 12 | **O&O ShutUp10++** | [oo-software.com](https://www.oo-software.com/en/shutup10) | **Proprietary Freeware** | Native C++ / Win32 + `.cfg` | ~`100+` переключателей конфиденциальности (3 уровня риска) | Высокий (сброс в заводские значения, импорт/экспорт `.cfg`) | Активно поддерживается (Win10/Win11) |
| 13 | **W10Privacy** | [w10privacy.de](https://www.w10privacy.de/) | **Proprietary Freeware** | Native GUI + `W10Privacy.ini` + CLI | ~`150+` настроек (включая Firewall-блокировки) | Средний (`W10Privacy.ini` / `/s 1..3`) | Поддерживается (риск поломки Store/WU при блоке Firewall) |

---

## 2. Детальный технический разбор по проектам

### 2.1. Chris Titus WinUtil (`MIT`)
- **Назначение:** унифицированный инструмент пост-настройки Windows (установка ПО через `winget`, системные твики, сетевые/UI-настройки).
- **Ключевые файлы:** [config/tweaks.json](file:///c:/caustomtwiker/research/src/winutil/winutil-70c23c80641d7370532af2f619b2842658600842/config/tweaks.json) (2014 строк, 69 определений).
- **Механизмы:** декларативные массивы `registry` (`OriginalValue`), `service`, а также `InvokeScript`/`UndoScript` (PowerShell, `powercfg`, `DISM`, `netsh`, `icacls`).
- **Побочные эффекты и замечания:**
  - `WPFTweaksRemoveEdge` удаляет Edge через создание фиктивного `MicrosoftEdge.exe` и вызов `--force-uninstall` — риск поломки WebView2-зависимостей и восстановления при KB-обновлениях.
  - `WPFTweaksDisableStoreSearch` вешает `icacls /deny *S-1-1-0:F` на `store.db`.
  - В то же время `WPFTweaksSvcHostSplitting` корректно вычисляет объём ОЗУ в КБ и умеет откатывать к `3670016` (`0x380000`), а `WPFMultiplaneOverlay` чётко разделяет мягкий режим (`OverlayTestMode=5`) и агрессивный (`DisableOverlays=1`).

### 2.2. Win11Debloat (`MIT`)
- **Назначение:** лёгкий PowerShell-инструмент удаления предустановленных UWP-приложений и настройки интерфейса/приватности Windows 11.
- **Ключевые файлы:** `Win11Debloat.ps1`, `Appslist.txt`, каталог `Regfiles/` (`184` файла) и `Regfiles/Undo/` (`68` файлов).
- **Механизмы:** импорт `.reg`-файлов для `HKCU`/`HKLM`, удаление Appx, политики AI (`Recall`, `ClickToDo`, `Copilot`, `Paint/Notepad/Edge/Chrome AI`).
- **Замечания:** аккуратная ориентация на современные сборки Windows 11 (включая 24H2/25H2), но откат `.reg`-файлами покрывает не все сценарии и не снимает индивидуальные предварительные снапшоты.

### 2.3. Sophia Script for Windows (`MIT`) и SophiApp (`MIT`)
- **Назначение:** модульный эталон аккуратного администрирования Windows 10/11 (`Sophia Script` — PowerShell, `SophiApp` — нативное WinUI 3 приложение).
- **Ключевые файлы:** `src/Sophia_Script_for_Windows_11/Module/Sophia.psm1` (`121` функция); в `SophiApp` — сервисные контракты `IRegistryService`, `IGroupPolicyService`, `IRestorePointService`, `IFirewallService`.
- **Сильные стороны:** не отключают критическую защиту (Defender/UAC/Firewall/Windows Update), наоборот — включают полезные защитные опции (`NetworkProtection`, `PUAppsDetection`, `DefenderSandbox`), используют штатные PowerShell cmdlet (`Disable-ScheduledTask`, `Checkpoint-Computer`, `DISM`, `Set-NetAdapterPowerManagement`), избегают сомнительных «игровых» реестровых мифов (нет BCDedit HPET, нет `TcpAckFrequency`).

### 2.4. Hellzerg Optimizer (`GPL-3.0`)
- **Назначение:** монолитная WinForms-утилита (.NET Framework) для отключения служб, телеметрии, очистки и твиков реестра.
- **Ключевые файлы:** [OptimizeHelper.cs](file:///c:/caustomtwiker/research/src/optimizer/optimizer-475ff86ca13db27aef665eee6ac6614b4a5a6097/Optimizer/OptimizeHelper.cs) (2105 строк), [Utilities.cs](file:///c:/caustomtwiker/research/src/optimizer/optimizer-475ff86ca13db27aef665eee6ac6614b4a5a6097/Optimizer/Utilities.cs), `PingerHelper.cs`.
- **Выявленные дефекты и опасные практики:**
  1. **Баг в `EnableSvcHostProcessSplitting()`** ([Utilities.cs#L739](file:///c:/caustomtwiker/research/src/optimizer/optimizer-475ff86ca13db27aef665eee6ac6614b4a5a6097/Optimizer/Utilities.cs#L735-L745)): записывается **десятичное `380000`** (~371 МБ) вместо **`0x380000` (`3670016` КБ = 3.5 ГБ)**.
  2. **`DisableHPET()`** ([Utilities.cs#L747-L759](file:///c:/caustomtwiker/research/src/optimizer/optimizer-475ff86ca13db27aef665eee6ac6614b4a5a6097/Optimizer/Utilities.cs#L747-L759)) включает `disabledynamictick yes`, игнорируя проблемы сна ноутбуков.
  3. **Агрессивные твики MMCSS** (`SystemResponsiveness=1`, `NoLazyMode=1`, `AlwaysOn=1`) и `NetworkThrottlingIndex=0xFFFFFFFF` + `NonBestEffortLimit=0`.
  4. **Снижение безопасности:** `DisableSmartScreen()`, `DisableDefenderTelemetry()`, `DisableSystemRestore()` (с удалением теневых копий `vssadmin delete shadows`), взлом процессов через `IFEO\*\Debugger = taskkill.exe`.
  5. **Ломающие сервисные правки:** отключение всех служб Xbox Live (`Xbl*`), `PcaSvc`, отключение `EnablePrefetcher=0`.

### 2.5. Winhance (`PolyForm Shield 1.0.0`)
- **Назначение:** современное WPF-приложение для тонкой настройки Windows 10/11 с богатой моделью `PowerCfg` и `Gaming`.
- **Ключевые файлы:** [GamingAndPerformanceOptimizations.cs](file:///c:/caustomtwiker/research/src/winhance/Winhance-db80ecfcf6762a7b856860930d9f4ee17bf1e67c/src/Winhance.Core/Features/Optimize/Models/GamingAndPerformanceOptimizations.cs) (4153 строки), [PowerOptimizations.cs](file:///c:/caustomtwiker/research/src/winhance/Winhance-db80ecfcf6762a7b856860930d9f4ee17bf1e67c/src/Winhance.Core/Features/Optimize/Models/PowerOptimizations.cs) (1469 строк).
- **Сильные стороны:** хранит `DefaultValue`, `RecommendedValue`, `EnabledValue`/`DisabledValue`, отслеживает зависимости (`SettingDependency`) и историю изменений. В описаниях честно предупреждает об опасности `DisableOverlays=1` (ломает Steam/Discord/RTSS) и рекомендует оставлять `NetworkThrottlingIndex=10`.
- **Ограничение лицензии:** **PolyForm Shield 1.0.0** — это *не* OSI open-source, а лицензия с запретом конкурирующего использования. Исходный код изучен исключительно аналитически; заимствование кода **строго исключено**.

### 2.6. CrapFixer (`MIT`)
- **Назначение:** компактная WinForms-утилита с декларативной базой сигнатур [Wintweak2.ini](file:///c:/caustomtwiker/research/src/crapfixer/CrapFixer-58e280aeb6e6a3655537775c6ca8b16150b89196/Wintweak2.ini) (749 строк, 61 секция).
- **Сильные стороны:** простая и прозрачная декларативная модель (`Path`, `ValueName`, `ValueType`, `RecommendedValue`, `DefaultValue`, `OsVersion`, `Restart`), аккуратный откат через `<delete>` / `<deletevalue>`, хорошие политики для Ads / AI / Edge / Taskbar.
- **Замечания:** включает спорный твик `NetworkThrottlingIndex=4294967295` (`0xFFFFFFFF`) в группе `System` по умолчанию.

### 2.7. DSOptimizer (`MPL-2.0`)
- **Назначение:** современный WPF-оптимизатор специально под Windows 11, построенный вокруг проверяемости состояния и безопасного отката.
- **Ключевые файлы:** [src/DSOptimizer.Catalog/catalog/*.json](file:///c:/caustomtwiker/research/src/dsoptimizer/DSOptimizer-ecb1c764cb5bd4a8a6774ac72d5377ff6ea94239/src/DSOptimizer.Catalog/catalog/perf.json) (`74` элемента).
- **Сильные стороны (ориентир для Safety Engine):**
  - 4-фазный цикл: `detect` → `capture` (снимок исходного состояния до записи!) → `apply` → `undo`.
  - Явная классификация рисков (`Safe`, `Caution`, `Experimental`).
  - Строгая проверка `Win32_DeviceGuard` и `Locked=1` в UEFI перед изменением HVCI.
  - Честная документация прямо в описаниях: для `SysMain` и `DisablePagingExecutive` прямо указано, что Microsoft не подтверждает выгоду на Windows 11.

### 2.8. AtlasOS Playbook (`GPL-3.0`) и ReviOS Playbook (`CC BY-SA 4.0`)
- **Назначение:** глубокая модификация свежеустановленной Windows 10/11 через AME Wizard.
- **Факты из кода:**
  - **AtlasOS** активно использует PowerShell/Batch-скрипты (429 файлов в `package/`), содержит утилиту `SetTimerResolution.exe` + `GlobalTimerResolutionRequests`, отключение `CPU Idle`, `SysMain`, опциональное удаление Microsoft Edge и **Windows Defender** (`toggleDefender.cmd` / `NoDefender`).
  - **ReviOS** примечателен прагматичным пересмотром ряда старых мифов: в [FINALIZE.cmd](file:///c:/caustomtwiker/research/src/revios/playbook-c9cdbd1b7d92666d4bffe67326cf1c8631eedef3/src/Configuration/Scripts/FINALIZE.cmd#L56-L59) удаляется `useplatformclock`, а `disabledynamictick yes` закомментирован с пометкой `breaks ROG Ally sleep, see #167`; в [multimedia.yml](file:///c:/caustomtwiker/research/src/revios/playbook-c9cdbd1b7d92666d4bffe67326cf1c8631eedef3/src/Configuration/Tasks/registry/system/multimedia.yml) оставляется `NetworkThrottlingIndex=10`. В то же время ReviOS включает `Disable-MMAgent -mc` (`final.yml`), отключает `VBS` (`vbs.yml`) и разрешает устаревший `intel-tsx` (`kernel.yml`).
- **Ограничения:** playbooks ориентированы на одноразовую установку на чистую ОС, а не на безопасную обратимую эксплуатацию в живой системе.

### 2.9. privacy.sexy (`AGPL-3.0`)
- **Назначение:** генератор скриптов приватности и деблоатинга из огромной YAML-коллекции (`windows.yaml`, 44 746 строк, `860` уникальных путей реестра).
- **Сильные стороны:** наличие `revertCode` для многих сценариев и прозрачный предпросмотр сгенерированных скриптов.
- **Риски:** содержит опасные категории отключения `Windows Defender`, `SmartScreen`, `UAC` и `Windows Update`, а также экспериментальные сетевые/системные правки без разделения на подтверждённые и мифические. Лицензия **AGPL-3.0** (сильный копилефт) исключает любое заимствование кода.

### 2.10. O&O ShutUp10++ и W10Privacy (Proprietary Freeware)
- **Статус:** закрытый исходный код; анализировались только документированные подходы и архитектура конфигурации без запуска/реверс-инжиниринга.
- **O&O ShutUp10++:** эталонная 3-ступенчатая UX-модель категоризации (`Recommended` / `Limited` / `Not Recommended`) и профили `.cfg`, преимущественно через `Policies` и `HKCU`.
- **W10Privacy:** гранулярное разбиение по вкладкам, автоматизация через `W10Privacy.ini` (`/s 1..3`), но агрессивные опции (блокировка IP-диапазонов через Firewall и правка системных служб) часто нарушают работу Microsoft Store, синхронизации и Windows Update.

---

## 3. Выводы по лицензионной чистоте и стратегии TWEAK LAB

1. Для проекта **TWEAK LAB** применяется **строгая clean-room разработка** на базе официальных спецификаций Microsoft Learn, WDK и собственного кода на `.NET 8 / C# / PowerShell / SQLite`.
2. Сторонний код из репозиториев с копилефт-лицензиями (`GPL-3.0` — Optimizer, AtlasOS; `AGPL-3.0` — privacy.sexy; `CC BY-SA 4.0` — ReviOS; `MPL-2.0` — DSOptimizer) и несвободной лицензией (`PolyForm Shield 1.0.0` — Winhance) **не копируется**.
3. Использованы исключительно факты о существовании системных параметров Windows (пути реестра, имена политик, командлеты `powercfg`/`bcdedit`/`netsh`/`fsutil`/`DISM`), верифицированные по официальной документации Microsoft.
