# ЭТАП 1–2: Архитектура будущей системы TWEAK LAB

## 1. Выбор и обоснование технологического стека

| Слой | Технология | Обоснование |
|---|---|---|
| **Ядро и Backend** | **C# / .NET 8 (LTS)** | Строгая типизация, высокая производительность, нативный доступ к `Microsoft.Win32.Registry`, `ServiceController`, WMI/CIM, Win32 P/Invoke и удобный асинхронный оркестратор. |
| **Desktop UI** | **WPF (.NET 8) + Fluent UI (`WPF-UI` / Fluent Theme)** | В отличие от WinUI 3, WPF на .NET 8 не страдает от ограничений MSIX/Windows App SDK при запуске с повышенными привилегиями (`requireAdministrator`), работает как единый самодостаточный `.exe` или папка на чистой Windows 11 без предустановки сторонних runtime и поддерживает все системные контролы и графики. *(WinUI 3 остаётся опцией, но для системного оптимизатора с elevated-правами WPF надёжнее).* |
| **Системные операции** | **Hybrid Execution: Native C# Adapters + Scoped PowerShell SDK** | Прямые операции с реестром, политиками и службами выполняются нативным C# (быстро, транзакционно, без спавна лишних процессов); `DISM`, `Appx`, `MMAgent`, `NetAdapter`, `Checkpoint-Computer` запускаются через изолированный PowerShell host с `-ExecutionPolicy Bypass` строго в области процесса. |
| **База твиков и журнал** | **SQLite 3 (`Microsoft.Data.Sqlite`)** | Нулевое администрирование, строгие `CHECK`/`FOREIGN KEY` ограничения ([schema.sql](file:///c:/caustomtwiker/database/schema.sql)), хранение каталога, аудитов ЭТАПА 3, результатов Benchmark Lab и транзакционных снапшотов. |
| **Лаборатория измерений** | **PresentMon + WPR/WPA (ETW) + PDH (PerfMon) + LibreHardwareMonitorLib** | Воспроизводимые замеры frametime, 1%/0.1% Low, DPC/ISR, времени загрузки, сетевого jitter и температур/частот без субъективных оценок. |

---

## 2. Модульная архитектура (Solution Topology)

```mermaid
flowchart TB
    UI["TweakLab.UI (WPF .NET 8, 10 экранов)"] --> APP["TweakLab.Application (UseCases / Profiles)"]
    APP --> DB["TweakLab.Database (SQLite: tweaks, audit, benchmarks)"]
    APP --> SE["TweakLab.SafetyEngine (Guardrails, Snapshots, Rollback)"]
    APP --> BL["TweakLab.BenchmarkLab (A/B/A Runner & Stats)"]
    SE --> EXEC["TweakLab.Execution (Registry / Service / PowerCfg / BCD / PS)"]
    BL --> MON["Telemetry Adapters: PresentMon, WPR/WPA, PDH, LHM, NetProbe"]
    EXEC --> OS["Windows 11 OS (Registry, SCM, BCD, PowerCfg, Policy)"]
```

### Ответственность модулей
1. **`TweakLab.Core`** — доменные модели (`TweakDefinition`, `AtomicOperation`, `UtilityClassification`, `EvidenceLevel`, `RiskLevel`), контракты и правила графа зависимостей/конфликтов.
2. **`TweakLab.Database`** — слой доступа к SQLite, миграции, импорт канонического каталога [tweaks_catalog.json](file:///c:/caustomtwiker/database/tweaks_catalog.json), запросы для фильтров (по категории, доказательности, допустимости в рекомендованный профиль).
3. **`TweakLab.SafetyEngine` (Ключевой контур безопасности):**
   - **Elevation & Privilege Check:** проверка прав администратора, целостности кустов и UEFI-блокировок (например, `Locked=1` перед операциями с HVCI).
   - **Protected Boundaries Guardrail:** жёсткий программный запрет на отключение `WinDefend`, `UAC (EnableLUA)`, `mpssvc`, `wuauserv`, `SmartScreen`, `DEP/NX` и других критических компонентов (`is_protected_security_boundary = 1`).
   - **Experiment Isolation Policy:** блокировка автоматического/пакетного применения твиков со статусом `unproven_hypothesis`, `useless`, `potentially_harmful` или `recommended_profile_eligible = 0`.
   - **Dependency & Conflict Resolver:** проверка `depends_on` / `conflicts_with` до начала транзакции (например, конфликт `IPv4 over IPv6` и `Disable IPv6`).
   - **Pre-flight Snapshot Store:** перед *каждой* атомарной операцией фиксирует, существовал ли ключ/параметр (`existed_before`), его исходный тип и бинарное/строковое/числовое значение в таблице `snapshots` + опционально создаёт System Restore Point.
   - **Transactional Change History & Exact Rollback:** журнал `change_history` и обратный откат в строгом LIFO-порядке (`DeleteValue`/`DeleteKey`, если параметра не существовало до применения, или точное восстановление прежнего значения).
4. **`TweakLab.Execution`** — детерминированные исполнители по типу `op_type`:
   - `RegistryAdapter` (64-битный `RegistryView.Registry64`, поддержка `HKLM`/`HKCU`/`HKU`),
   - `ServiceAdapter` (`ServiceController` + `HKLM\SYSTEM\CurrentControlSet\Services\*`),
   - `PowerCfgAdapter` (GUID-операции без зависимости от языка локали ОС),
   - `BcdEditAdapter` / `NetshAdapter` / `ScheduledTaskAdapter` / `PowerShellRunner` (с проверкой `ExitCode` и post-apply верификацией).
5. **`TweakLab.BenchmarkLab`** — движок воспроизводимого тестирования (ЭТАП 4):
   - Строго **1 твик за 1 тестовый цикл** (формат **A → B → A**: Baseline → Apply → Re-test → Rollback → Sanity Check).
   - Сбор метрик:
     - Игровые: FPS Avg, **1% Low**, **0.1% Low**, 99th percentile Frametime, PresentMode (`PresentMon`).
     - Системные: DPC/ISR latency, Interrupts, Context Switches (`WPR/WPA`), Boot Time (Event ID 100 / WPR Boot), CPU/GPU Load, Temps, Clocks, RAM Commit/Standby (`PDH` + `LibreHardwareMonitorLib`).
     - Сетевые: ICMP/UDP/TCP RTT, **Jitter** (std dev / p95-p50), **Packet Loss** (локальный шлюз + контрольный узел).
   - Статистический анализатор: вычисление медианы, разброса (IQR / CV%), доверительного интервала по ≥3–5 прогонам, чтобы **не выдавать погрешность измерения (±1–2%) за реальное улучшение**.

---

## 3. Транзакционный цикл Safety Engine (ЭТАП 5)

```mermaid
sequenceDiagram
    participant U as Пользователь
    participant SE as Safety Engine
    participant DB as SQLite Snapshots
    participant OS as Windows 11

    U->>SE: Запрос Apply(tweak_id)
    SE->>SE: Проверка Admin + Win11 Build + Guardrails
    SE->>SE: Проверка Dependencies & Conflicts
    alt Нарушена защитная граница или есть конфликт
        SE-->>U: БЛОКИРОВКА (Blocked + причина)
    else Проверки пройдены
        SE->>OS: Read Current State (64-bit Registry / CIM / SCM)
        OS-->>SE: Исходное состояние + existed_before
        SE->>DB: Сохранить Snapshot (session_guid)
        SE->>OS: Применить атомарные операции
        SE->>OS: Verification Check (сверка целевого состояния)
        alt Ошибка применения или верификации
            SE->>OS: Автоматический Rollback из Snapshot
            SE->>DB: Log status = reverted/failed
            SE-->>U: Откат выполнен, система в исходном состоянии
        else Успешно
            SE->>DB: Log status = success (и флаг RebootRequired)
            SE-->>U: Применено и верифицировано
        end
    end
```

---

## 4. Структура пользовательского интерфейса (10 экранов, ЭТАП 6)

1. **Dashboard** — состояние защитных механизмов (Defender/UAC/Firewall/Update/VBS), сводка активного профиля, число применённых твиков, быстрый статус отката и уведомления о перезагрузке.
2. **Hardware Overview** — детальная инвентаризация CPU (архитектура, гибридность P/E, TSC), GPU (WDDM, поддержка HAGS/MPO/VRR), RAM (объём, частота, Pagefile, Memory Compression), Storage (NVMe/SATA, TRIM, BitLocker), NIC (драйвер, MSI-X, EEE).
3. **System Optimization** — категории `Windows Core`, `CPU`, `RAM`, `Storage`, `Services`, `Startup`, `Maintenance` с фильтром по уровню доказательности (`A`–`E`).
4. **Gaming Optimization** — `Gaming`, `GPU`, `Input Latency` с маркировкой подтверждённых vs экспериментальных параметров.
5. **Network Optimization** — `Network` + диагностика DNS/DoH, Auto-Tuning, Delivery Optimization и предупреждения по мифам (`Nagle`, `NetworkThrottlingIndex`, `QoS`).
6. **Benchmark Lab** — мастер цикла «1 твик за раз», интеграция PresentMon/WPR/LHM/NetProbe, графики Frametime и статистическое сравнение «До / После».
7. **Tweak Database** — полный интерактивный каталог всех твиков из SQLite: описание, техническое обоснование, текущее состояние на машине vs целевое, риски, источники, доказательность.
8. **Backup & Restore** — управление точками восстановления, экспорт/импорт профилей и массовый/выборочный откат по сессиям.
9. **Change History** — хронологический журнал всех действий (`apply` / `rollback` / `verify`) с точными диффами до/после и кнопкой отката каждой записи.
10. **Settings** — режимы строгости (Safe Mode по умолчанию, запрет массового применения экспериментальных твиков, пути к PresentMon/WPR, настройки логирования).

---

## 5. Правила разработки и верификации (ЭТАП 7)
- **Изолированная VM:** все экспериментальные изменения и ЭТАП 3–4 (проверка спорных твиков на живой ОС) проводятся исключительно в изолированной виртуальной машине Windows 11 со снапшотами гипервизора перед тестом.
- **Git-процесс:** после инициализации Git на машине разработчика разработка ведётся по feature-веткам (`stage-3-audit`, `stage-4-benchmark-lab`, `stage-5-safety-engine`, `stage-6-ui`) с обязательным отчётом перед каждым этапом.
- **Текущее окружение:** в ходе проверки на этапе 1–2 зафиксировано, что `git`, `dotnet` SDK и `sqlite3` CLI пока не установлены в `PATH` на данной машине — это не блокирует проектирование, но должно быть учтено перед стартом кодовой реализации ЭТАПОВ 4–6.
