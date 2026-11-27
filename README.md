# PROJECT: TWEAK LAB — Research-Driven Windows 11 Optimizer

**TWEAK LAB** — исследовательский проект по созданию безопасного, научно обоснованного и полностью обратимого оптимизатора Windows 11 (системы, игр, отзывчивости и задержек), основанного исключительно на проверяемых оптимизациях.

## Текущий статус проекта
- **ЭТАП 1 (Глубокое исследование):** Завершён. Статически проанализированы исходные коды 11 open-source репозиториев и задокументированы 2 проприетарных инструмента (всего 13 проектов). Ни один сторонний скрипт на рабочей системе не запускался.
- **ЭТАП 2 (Единая база твиков):** Завершён. Созданы схема SQLite, каноническая база из **134** твиков по всем **13 категориям** и **13** проектам-источникам.
- **ЭТАП 3 (Независимый аудит):** Завершён. Все 134 твика прошли аудит по 4-эшелонной модели (`tier1_recommended`: 50, `tier2_conditional`: 40, `tier3_experimental`: 19, `tier4_blocked`: 25), сгенерирован журнал [audit_stage3.json](file:///c:/caustomtwiker/database/audit_stage3.json) и выполнен read-only аудит хоста.
- **ЭТАП 4 (Benchmark Lab):** Завершён. Реализованы коллекторы (`PresentMon`, `WPR/ETW`, `PDH + LibreHardwareMonitor`, `Network Probe`, `Boot Performance`, контракт `Input Latency`), статистический компаратор A→B→A (`Compare-BenchmarkRuns.ps1`), оркестратор одного твика за цикл (`Invoke-BenchmarkCycle.ps1`) и 15 модульных тестов.
- **ЭТАП 5 (Safety Engine):** Завершён. Реализованы ядро [TweakLab.SafetyCore.cs](file:///c:/caustomtwiker/safety_engine/src/TweakLab.SafetyCore.cs) (`SecurityBoundaryGuard`, проверка совместимости с Win11, `ExperimentalGate`, разрешение зависимостей/конфликтов, транзакционный `ApplyTweak` и строгий LIFO-откат), оркестратор [TweakLab.SafetyEngine.psm1](file:///c:/caustomtwiker/safety_engine/TweakLab.SafetyEngine.psm1) (неудаляемые pre-flight снимки и append-only журнал `change_history.jsonl`) и 29 изолированных тестов (`Passed=29 Failed=0`).
- **ЭТАП 6 (Приложение .NET 8 WPF + SQLite + Portable Edition + OTA):** Завершён. Создано решение [TweakLab.sln](file:///c:/caustomtwiker/app/TweakLab.sln) (`TweakLab.Core`, `TweakLab.Data`, `TweakLab.App`, `TweakLab.Tests`) с 10 экранами Fluent Dark UI на русском языке, SQLite 3, полным набором Live-адаптеров (`registry`, `policy`, `service`, `powercfg`, `scheduled_task`, `netsh`, `bcdedit`, `powershell_cmdlet`, `appx`, `wmi`), встроенным переключателем безопасного/боевого режима, поддержкой Windows 11 `21H2–26H2+`, OTA-обновлениями по HTTPS + SHA-256 (`OtaUpdateService` + `Update-TweakLab.ps1`), **13/13** xUnit-тестами и автономным релизом `TweakLab-Portable-v1.0.0-win-x64.zip`.

## Структура репозитория
```text
c:\caustomtwiker\
├── .gitignore
├── README.md
├── app\
│   ├── Launch-TweakLab.ps1                  # Запуск WPF-приложения с авто-настройкой DOTNET_ROOT
│   ├── TweakLab.sln                         # Решение .NET 8 (Core, Data, App, Tests)
│   ├── TweakLab.Core\                       # Модели, SafetyCore.cs (ссылка), ReadOnlyProbe, Backend, Bridge
│   ├── TweakLab.Data\                       # SqliteTweakRepository (schema.sql + catalog), SettingsStore
│   ├── TweakLab.App\                        # WPF Fluent Dark UI (10 экранов) + --self-check
│   └── TweakLab.Tests\                      # Автоматические xUnit-тесты (5/5)
├── benchmark_lab\
│   ├── Compare-BenchmarkRuns.ps1            # Статистический анализатор A -> B -> A
│   ├── Invoke-BenchmarkCycle.ps1            # Оркестратор цикла (строго 1 твик за цикл)
│   ├── collectors\                          # PresentMon, PDH/LHM, Network, Boot, WPR/ETW, InputLatency
│   ├── profiles\TweakLab_LatencyAndSystem.wprp # ETW-профиль WPR
│   ├── runs\                                # Сохранённые манифесты и сессии замеров
│   └── tests\Test-BenchmarkLab.ps1          # Автотесты Benchmark Lab (15 проверок)
├── database\
│   ├── schema.sql                           # Нормализованная схема SQLite 3 (с 4-tier CHECK)
│   ├── tweaks_catalog.json                  # Каноническая база твиков (134 записи, 13 категорий)
│   ├── audit_stage3.json                    # Журнал независимого аудита ЭТАПА 3 (134 записи)
│   └── seed.sql                             # Детерминированный SQL-скрипт наполнения SQLite
├── docs\
│   ├── 01-studied-projects.md               # Отчёт по 13 изученным проектам
│   ├── 02-tweak-inventory-and-classification.md # Инвентаризация и первичная классификация
│   ├── 03-controversial-optimizations.md    # Разбор спорных твиков
│   ├── 04-technical-documentation-sources.md# Каталог источников Microsoft Learn и исследований
│   ├── 05-system-architecture.md            # Архитектура TWEAK LAB
│   ├── 06-independent-audit-report.md       # Отчёт ЭТАПА 3 (независимый аудит и 4 эшелона)
│   ├── 07-benchmark-lab-protocol.md         # Отчёт ЭТАПА 4 (протокол Benchmark Lab)
│   ├── 08-safety-engine-report.md           # Отчёт ЭТАПА 5 (архитектура и тесты Safety Engine)
│   └── 09-application-ui-report.md          # Отчёт ЭТАПА 6 (.NET 8 WPF приложение, SQLite, тесты)
├── research\
│   ├── archives\                            # Загруженные официальные zip-архивы (в .gitignore)
│   ├── src\                                 # Распакованные исходники (в .gitignore)
│   └── raw_inventory\
│       ├── projects_summary.json            # Статистика статического разбора 11 репозиториев
│       └── host_audit_readonly.json         # Результат read-only диагностики текущей ОС
├── safety_engine\
│   ├── TweakLab.SafetyEngine.psm1           # PowerShell-оркестратор Safety Engine
│   ├── build_safety_core.ps1                # Сборка TweakLab.SafetyCore.dll (/warnaserror)
│   ├── bin\                                 # Собранная библиотека TweakLab.SafetyCore.dll
│   ├── src\TweakLab.SafetyCore.cs           # Захардкоженные guardrails и транзакционный движок
│   └── tests\Test-SafetyEngine.ps1          # Автотесты Safety Engine (29 проверок, MockBackend)
└── scripts\
    ├── analyze_sources.ps1                  # Read-only анализатор распакованных репозиториев
    ├── apply_stage3_audit.ps1               # Генератор аудита и 4-эшелонной классификации
    ├── audit_host_readonly.ps1              # Read-only сканер состояния хост-системы
    ├── validate_catalog.ps1                 # Валидатор полноты полей, аудита и инвариантов безопасности
    ├── generate_seed_sql.ps1                # Детерминированный генератор database/seed.sql
    └── build_portable.ps1                   # Сборка самодостаточной портативной папки dist\TweakLab-Portable\
```

## Сборка, портативный дистрибутив и самопроверка
```powershell
$dotnet = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
& $dotnet build c:\caustomtwiker\app\TweakLab.sln -c Release --no-restore --disable-build-servers -p:UseSharedCompilation=false -m:1
& $dotnet test c:\caustomtwiker\app\TweakLab.Tests\TweakLab.Tests.csproj -c Release --no-build --disable-build-servers -m:1 --verbosity normal
powershell -ExecutionPolicy Bypass -File c:\caustomtwiker\scripts\build_portable.ps1
# Запуск портативной версии (работает из любой папки без установленного .NET 8):
c:\caustomtwiker\dist\TweakLab-Portable\Run-TweakLab.bat
# Проверки базы, Benchmark Lab и Safety Engine:
powershell -ExecutionPolicy Bypass -File c:\caustomtwiker\scripts\validate_catalog.ps1
powershell -ExecutionPolicy Bypass -File c:\caustomtwiker\benchmark_lab\tests\Test-BenchmarkLab.ps1
powershell -ExecutionPolicy Bypass -File c:\caustomtwiker\safety_engine\tests\Test-SafetyEngine.ps1
```
