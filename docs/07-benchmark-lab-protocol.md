# ЭТАП 4: Протокол и архитектура Benchmark Lab

**Benchmark Lab** ([benchmark_lab/](file:///c:/caustomtwiker/benchmark_lab)) — воспроизводимая подсистема замеров «До / После / После отката» (**A → B → A**), гарантирующая, что погрешность измерения не будет выдана за оптимизацию.

## 1. Реализованные модули

| Модуль | Назначение | Измеряемые метрики | Поведение при отсутствии прав/инструмента |
|---|---|---|---|
| [TweakLab_LatencyAndSystem.wprp](file:///c:/caustomtwiker/benchmark_lab/profiles/TweakLab_LatencyAndSystem.wprp) | Профиль ETW для Windows Performance Recorder | CPU Scheduling, `CSwitch`, `DPC`, `Interrupt`, `Timer`, `Power`, `HardFaults`, `DiskIO`, `DXGKRNL` | Валидируется как XML |
| [Measure-PresentMon.ps1](file:///c:/caustomtwiker/benchmark_lab/collectors/Measure-PresentMon.ps1) | Обёртка Intel PresentMon + CSV-парсер | `AvgFps`, `OnePercentLowFps`, `PointOnePercentLowFps`, `Median/P95/P99/P999 Frametime`, `Stutters > 2x median`, `Hardware Independent Flip %`, `DisplayLatency` | Возвращает `tool_not_installed` (без выдуманных чисел); поддерживает `-CsvPath` |
| [Measure-SystemTelemetry.ps1](file:///c:/caustomtwiker/benchmark_lab/collectors/Measure-SystemTelemetry.ps1) | Сборщик PDH (`typeperf`) + CIM + LibreHardwareMonitor | CPU %, DPC %, Interrupt %, RAM Available/Committed, Page/Hard Faults, Disk Queue, Temps/GPU Load/Throttle | При отсутствии прав Performance Log Users возвращает `elevation_required`; если LHM не запущен — `lhm_not_running_or_restricted` |
| [Measure-NetworkQuality.ps1](file:///c:/caustomtwiker/benchmark_lab/collectors/Measure-NetworkQuality.ps1) | Сетевой зонд (ICMP + TCP fallback) | `Sent`, `Received`, `PacketLossPct`, `Min/Avg/Median/P95/Max RTT`, `Jitter RFC 3550`, `StdDev` | Если трафик заблокирован — честно возвращает `unreachable_or_blocked` |
| [Measure-BootPerformance.ps1](file:///c:/caustomtwiker/benchmark_lab/collectors/Measure-BootPerformance.ps1) | Время загрузки Windows | `BootTime`, `MainPathBootTime`, `BootPostBootTime` (Event ID `100`) + `LastBootUpTime` | При отсутствии прав на EventLog возвращает `elevation_required` |
| [Measure-WprEtw.ps1](file:///c:/caustomtwiker/benchmark_lab/collectors/Measure-WprEtw.ps1) | Управление записью ETW (`wpr.exe` / `wpaexporter.exe`) | Статус, старт/стоп сессии `TweakLabTrace`, сохранение `.etl` | При отсутствии Admin возвращает `elevation_required` |
| [Measure-InputLatencyContract.ps1](file:///c:/caustomtwiker/benchmark_lab/collectors/Measure-InputLatencyContract.ps1) | Контракт аппаратного замера Input Latency | End-to-end click-to-photon (`LDAT`, `OSLTT`, `Reflex Analyzer`, `1000fps camera`) | Без оборудования возвращает `hardware_not_present` (не эмулирует!) |
| [Compare-BenchmarkRuns.ps1](file:///c:/caustomtwiker/benchmark_lab/Compare-BenchmarkRuns.ps1) | Статистический анализатор A → B → A | `Median`, `Mean`, `StdDev`, `CV%`, `CI95`, `Welch t`, `Drift A2 vs A1` | Возвращает строгий вердикт |
| [Invoke-BenchmarkCycle.ps1](file:///c:/caustomtwiker/benchmark_lab/Invoke-BenchmarkCycle.ps1) | Мастер цикла «1 твик за 1 цикл» | Проверяет каталог, блокирует `tier4_blocked`, формирует JSON-манифест сессии | Поддерживает безопасный `-DryRun` и `-BaselineOnly` |

---

## 2. Статистический протокол воспроизводимости (A → B → A)

Чтобы исключить случайные флуктуации и дрейф системы:
1. **Один твик за один цикл:** `Invoke-BenchmarkCycle.ps1` принимает ровно один `TweakId`. Массовые прогоны запрещены.
2. **Три фазы замера (минимум `N >= 3`, рекомендовано `5` прогонов на фазу):**
   - **A1 (Baseline):** исходное состояние системы после 5-минутного прогрева и отключения фоновых обновлений.
   - **B (Post-Apply):** после применения 1 твика (и перезагрузки, если `requires_reboot = true`).
   - **A2 (Post-Rollback):** после точного отката твика и возврата системы в исходное состояние.
3. **Защита от дрейфа среды (`INVALID_ENVIRONMENT_DRIFT`):** если медиана фазы `A2` отличается от `A1` более чем на `NoiseFloorPct` (`±2.0%` по умолчанию), весь эксперимент признаётся невалидным (например, из-за фонового сканирования, троттлинга или изменения условий сервера).
4. **Порог шума (`INCONCLUSIVE_WITHIN_NOISE`):** улучшение (`CONFIRMED_IMPROVEMENT`) или регрессия (`CONFIRMED_REGRESSION`) фиксируется только при одновременном выполнении двух условий:
   - $|\Delta\%| > \max(\text{NoiseFloorPct},\ 2 \times \text{CombinedSEM\%})$
   - $|t_{\text{Welch}}| \ge 2.0$

---

## 3. Подготовка изолированной VM и инструментов (для прогонов ЭТАПА 3–4)

1. Создать чистую виртуальную машину Windows 11 (или выделенный тестовый стенд) и сделать **Snapshot гипервизора (`Clean_Baseline`)**.
2. Установить опциональные инструменты измерения:
   - **Intel PresentMon** (`PresentMon.exe` в `PATH` или `c:\caustomtwiker\tools\PresentMon\`) — для замеров игрового frametime / 1% Low / 0.1% Low.
   - **Windows Assessment and Deployment Kit (ADK) — Windows Performance Toolkit** (`wpaexporter.exe` в дополнение к системному `wpr.exe`) — для автоматической выгрузки ETW DPC/ISR отчётов.
   - **LibreHardwareMonitor** (с запущенным WMI-провайдером `root\LibreHardwareMonitor`) — для контроля теплового троттлинга CPU/GPU во время прогона.
3. Запускать циклы от имени Администратора в изолированной VM.

---

## 4. Результаты модульной и интеграционной проверки ([Test-BenchmarkLab.ps1](file:///c:/caustomtwiker/benchmark_lab/tests/Test-BenchmarkLab.ps1))

> **Важно:** в модульных тестах парсера PresentMon, LDAT-импортёра и статистического компаратора используются синтетические фикстуры, явно промаркированные `SYNTHETIC_UNIT_TEST_FIXTURE`. Это тесты корректности математики скриптов, а не результаты замеров твиков на реальном оборудовании.

Все **15** автоматических проверок `Test-BenchmarkLab.ps1` пройдены:
- Парсинг и структура XML ETW-профиля `TweakLab_LatencyAndSystem.wprp`.
- Пропуск warmup-секунд, подсчёт 100 кадров, детекция 2 статтеров (`> 2x median`), расчёт `1% Low = 40.0 FPS` и `Independent Flip = 100%` в `Measure-PresentMon.ps1`.
- Все 4 статистических вердикта `Compare-BenchmarkRuns.ps1`: `INCONCLUSIVE_WITHIN_NOISE`, `CONFIRMED_IMPROVEMENT`, `CONFIRMED_REGRESSION`, `INVALID_ENVIRONMENT_DRIFT`.
- Честная обработка отсутствия аппаратного датчика (`hardware_not_present`) и разбор LDAT-фикстуры в `Measure-InputLatencyContract.ps1`.
- Блокировка Tier 4 твика (`services.protected_defender_disable`, exit code `2`) и формирование dry-run манифеста для Tier 3 в `Invoke-BenchmarkCycle.ps1`.
- Корректная отработка `Measure-NetworkQuality.ps1` в изолированной песочнице без фабрикации RTT.
