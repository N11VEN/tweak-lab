# ЭТАП 2: Единая база твиков — инвентаризация и первичная классификация

Единая каноническая база сформирована в файле [tweaks_catalog.json](file:///c:/caustomtwiker/database/tweaks_catalog.json), схема реляционной БД SQLite описана в [schema.sql](file:///c:/caustomtwiker/database/schema.sql), а детерминированный SQL-скрипт наполнения сгенерирован в [seed.sql](file:///c:/caustomtwiker/database/seed.sql).

## 1. Структура карточки твика в базе данных

Каждый твик в таблицах `tweaks`, `tweak_operations`, `tweak_sources`, `tweak_relations`, `tweak_references` содержит все 16 обязательных атрибутов:
1. `id` — уникальный стабильный идентификатор (`<category_prefix>.<slug>`).
2. `name` — техническое название.
3. `category` — строго одна из 13 категорий.
4. `description` — подробное описание действия.
5. `sources` — привязка к изученным проектам, файлам и исходным ID.
6. `technical_rationale` — техническое обоснование с учётом архитектуры Windows 11.
7. `mechanism_summary` + `operations[]` — атомарные операции (`registry`, `policy`, `service`, `scheduled_task`, `powercfg`, `bcdedit`, `netsh`, `powershell_cmdlet`, `appx`, `wmi`).
8. `default_state` — исходное состояние чистой Windows 11.
9. `target_state` — применяемое состояние.
10. `verification_method` — точный способ проверки (PowerShell/CLI/ETW/PresentMon).
11. `rollback_method` + `rollback_action` — способ полного отката до исходного значения.
12. `windows_compatibility` — совместимость по версиям Windows 10 / 11 (21H2–25H2).
13. `dependencies` и `conflicts` — граф зависимостей и взаимоисключений.
14. `risk_level` (`none`/`low`/`medium`/`high`/`critical`) и `risks_detail`.
15. `utility_classification` (6 классов) + `recommended_profile_eligible` + `is_protected_security_boundary`.
16. `evidence_level` (`A`–`E`).

---

## 2. Инвентаризация по 13 категориям (первый срез: 134 записи)

> Примечание: число записей отражает очищенный от дубликатов канонический срез ключевых механизмов, извлечённых из >2500 сырых записей сторонних утилит (основной массив повторов в сторонних тулах приходится на вариации `ContentDeliveryManager` и списки удаления UWP/Edge).

| Категория | Кол-во в БД | Основные охваченные механизмы |
|---|---:|---|
| **Windows Core** | 15 | `BCDedit` (`useplatformclock`, `disabledynamictick`, `tscsyncpolicy`, `nx`), `VBS/HVCI`, `SvcHostSplitThresholdInKB`, `LongPathsEnabled`, `WPBT`, `CrashControl`, `WindowsUpdate NoAutoReboot`, `TaskbarEndTask`, классическое контекстное меню, `HideFileExt` |
| **Gaming** | 13 | `Game Mode`, `GameDVR` (`AppCaptureEnabled`/`AllowGameDVR`), `MMCSS` (`SystemResponsiveness`, `Tasks\Games`, `NoLazyMode`), `Optimizations for windowed games` (`SwapEffectUpgradeEnable`), `FSO`, `Auto HDR`, `Background Apps`, `CompositionPolicy`, `UserDuckingPreference`, `NVIDIA Telemetry` |
| **CPU** | 11 | `Core Parking` (`CPMINCORES` / `CPMINCORES1`), `Win32PrioritySeparation`, `Power Plan` (Balanced vs High/Ultimate), `PowerThrottlingOff`, `PERFEPP`, `PERFBOOSTMODE`, `PROCTHROTTLEMIN`, `PCIe ASPM`, `HETERO`, `CPU Idle (C-States)`, `Intel TSX` |
| **GPU** | 8 | `HAGS` (`HwSchMode`), `MPO` (`OverlayTestMode=5`, `OverlayMinFPS=0`, `DisableOverlays=1`), `VRR` (`VRROptimizeEnable`), `AMD ULPS`, `TdrDelay`, `DWM Transparency` |
| **RAM** | 7 | `Memory Compression` (`Disable-MMAgent -mc`), `DisablePagingExecutive`, `PagingFiles` (запрет отключения), `LargeSystemCache`, `Standby List Purge` (миф), `EnablePrefetcher`, `NtfsMemoryUsage` |
| **Storage** | 10 | `SysMain` (`Superfetch`), `DisableLastAccess`, `NtfsDisable8dot3`, `Hibernation`, `TRIM` (`DisableDeleteNotify`), `Reserved Storage`, `Write Caching`, `DISKIDLE`, `Storage Sense`, `BitLocker PreventDeviceEncryption` |
| **Network** | 13 | `Nagle` (`TcpAckFrequency`, `TCPNoDelay`), `NetworkThrottlingIndex`, `TCP Auto-Tuning`, `IPv4 over IPv6` (`0x20`) vs `Disable IPv6` (`0xFF`), `Teredo`, `Delivery Optimization` (`DODownloadMode=0`), `NIC EEE/Power Management`, `DoH DNS`, `ECN/RSC`, `QoS NonBestEffortLimit` (миф), `DNS MaxCacheTtl` (миф), `SMB Signing` |
| **Input Latency** | 9 | `MSI Mode` (`MSISupported`), `GlobalTimerResolutionRequests`, `Mouse Acceleration`, `USB Selective Suspend`, `StickyKeys`, `IFEO csrss.exe` (миф), `WaitToKillServiceTimeout`, `MouseHoverTime`, `KeyboardDelay` |
| **Services** | 13 | `DiagTrack`, `dmwappushservice`, `MapsBroker`, `RemoteRegistry`, `WSearch`, `WerSvc`, `Fax`, `Spooler`, `Xbl*` (предупреждение), `PcaSvc` (предупреждение), `Telemetry Tasks`, а также **запрещённые границы** (`WinDefend`, `mpssvc`, `wuauserv`, `UAC`) |
| **Startup** | 7 | `StartupDelayInMSec`, `Fast Startup` (`HiberbootEnabled`), `RestartApps`, `OneDrive Autorun`, `Edge Startup Boost`, `StartupApproved`, `Modern Standby S0 Network` |
| **Debloat** | 10 | `ConsumerFeatures`, `Widgets` (`Dsh`), `Copilot & Recall` (`WindowsAI`), `Bing Web Search`, выборочный `Curated UWP`, `Edge Policies` vs принудительное удаление Edge, `Spotlight`, `Start Menu Ads`, `WebView2 Search Override` |
| **Privacy** | 11 | `AllowTelemetry`, `AdvertisingID`, `Activity History`, `Tailored Experiences`, `Feedback Frequency`, `Location Services`, `Online Speech & Inking`, `Start_TrackProgs`, `Explorer Home/Gallery`, `Cloud Clipboard`, `SmartScreen` (запрет отключения) |
| **Maintenance** | 7 | `DISM /CheckHealth & SFC`, безопасный `Temp Cleanup` (с сохранением Shader Cache), `Pre-flight Restore Point`, `RegBack` (`EnablePeriodicBackup`), `WU Cache Reset`, `PowerShell ExecutionPolicy Audit`, `DNS Cache Flush` |

---

## 3. Первичная классификация полезности и доказательности

| Класс полезности (`utility_classification`) | Кол-во | Допустимость в Recommended Profile | Примеры из базы |
|---|---:|---|---|
| **`confirmed_benefit`** (Подтверждённая польза) | 36 | Да (кроме security boundaries) | `Game Mode`, `SwapEffectUpgradeEnable`, `DODownloadMode=0`, `Fast Startup=0`, `DiagTrack=Disabled`, `AllowTelemetry=0/1`, `LongPathsEnabled=1`, `TRIM=0`, `DisableWindowsConsumerFeatures=1`, `Copilot/Recall Policies` |
| **`conditional_benefit`** (Условная польза) | 46 | Только низкорисковые | `VBS/HVCI` (риск безопасности!), `HAGS`, `MPO OverlayTestMode=5`, `SysMain`, `Memory Compression`, `Core Parking`, `MSI Mode`, `GlobalTimerResolutionRequests`, `Power Plan Ultimate`, `IPv4>IPv6` |
| **`neutral`** (Нейтральное изменение) | 20 | Да | `Classic Context Menu`, `TaskbarEndTask`, `Verbose BSoD`, `UserDuckingPreference=3`, `Start_Layout`, `MouseHoverTime` |
| **`unproven_hypothesis`** (Недоказанная гипотеза) | 9 | **Нет** | `disabledynamictick`, `SystemResponsiveness`, `Tasks\Games`, `NoLazyMode/AlwaysOn`, `TcpAckFrequency/TCPNoDelay`, `DisablePagingExecutive`, `PROCTHROTTLEMIN=100%`, `csrss.exe IFEO`, `FeatureManagement WebView2` |
| **`useless`** (Бесполезное изменение) | 8 | **Нет** | `QoS NonBestEffortLimit=0`, `tscsyncpolicy`, `CompositionPolicy=0`, `DNS MaxCacheTtl`, `EnablePrefetcher=0`, `Teredo disabled`, `Xbox services disabled`, `PcaSvc disabled` |
| **`potentially_harmful`** (Потенциально вредное) | 15 | **Нет (блокируется Safety Engine)** | `WinDefend disable`, `UAC/Firewall/WU disable`, `SmartScreen disable`, `nx AlwaysOff`, `useplatformclock=true`, `PagingFiles empty`, `LargeSystemCache=1`, `Standby List Purge`, `CPU Idle Disable`, `NetworkThrottlingIndex=0xFFFFFFFF`, `DisableOverlays=1`, `Disable IPv6`, `Force Remove Edge`, `Disable SMB Signing`, `Intel TSX enable` |

### Распределение по уровням достоверности доказательств (`evidence_level`)
- **Уровень A** (Microsoft Docs + подтверждённые измерения): **69** записей.
- **Уровень B** (Microsoft Docs / архитектурный механизм ОС, требует локальной проверки): **42** записи.
- **Уровень C** (воспроизводимые исследования сообщества, требует аудита в ЭТАПЕ 3): **8** записей.
- **Уровень D** (анекдотические/недоказанные заявления твикеров): **11** записей.
- **Уровень E** (опровергнуто документацией Microsoft / тестами): **4** записи.

---

## 4. Инварианты безопасности базы данных (проверено `validate_catalog.ps1`)
- Защита границ безопасности (Defender, UAC, Firewall, Windows Update, SmartScreen, DEP/NX, VBS/HVCI, SMB Signing, BitLocker) закреплена на уровне SQL `CHECK`-ограничения в [schema.sql](file:///c:/caustomtwiker/database/schema.sql) и дублируется в [validate_catalog.ps1](file:///c:/caustomtwiker/scripts/validate_catalog.ps1).
- На текущий момент **0** твиков классов `unproven_hypothesis`, `useless`, `potentially_harmful` и **0** высокорисковых твиков допущены в `recommended_profile_eligible` (`74 / 134` допущено к рекомендованному профилю).

---

## 5. Перечень кандидатов на глубокий аудит (ЭТАП 3) и замеры (ЭТАП 4)
1. **Сетевая подсистема:** `TcpAckFrequency`/`TCPNoDelay`, `NetworkThrottlingIndex` (10 vs `0xFFFFFFFF`), `RSC` на Wi-Fi/Ethernet.
2. **Таймеры и прерывания:** `GlobalTimerResolutionRequests=1`, `MSI Mode` (`MSISupported`) на GPU/NIC/NVMe, `disabledynamictick`.
3. **Планировщик и память:** `SystemResponsiveness` (20 vs 10), `Tasks\Games`, `Win32PrioritySeparation` (2 vs 38 vs 26), `CPMINCORES`, `Disable-MMAgent -mc`, `DisablePagingExecutive`, `SysMain`.
4. **Графика и виртуализация:** `HAGS` (`HwSchMode`), `MPO` (`OverlayTestMode=5`), `VBS/HVCI` (оценка реальной разницы 1% Low и 0.1% Low в изолированной VM / тестовом стенде).
