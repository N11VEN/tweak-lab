# ЭТАП 5. Отчёт о реализации Safety Engine

## 1. Цель и принципы архитектуры
**Safety Engine** обеспечивает транзакционную безопасность, контроль границ безопасности ОС и детерминированный откат для всех операций из базы [tweaks_catalog.json](file:///c:/caustomtwiker/database/tweaks_catalog.json).

Ключевые инженерные принципы:
- **Zero-Trust по отношению к JSON-каталогу:** модуль ядра содержит непереопределяемый захардкоженный барьер (`SecurityBoundaryGuard`), который блокирует отключение защитных подсистем ОС и опасных параметров ядра/BCD даже при подмене флагов в JSON.
- **Безопасность по умолчанию (`SimulationMode`):** вызовы применения твиков без явного `-LiveApply` исполняются в изолированном `InMemoryMockBackend` без изменения реестра, служб или конфигурации хост-системы.
- **Неразрушаемые резервные копии (Правило 3 Этапа 7):** pre-flight снимки состояния никогда не удаляются после отката и не перезаписываются (`Refusing to overwrite existing immutable snapshot`).
- **Портативность между PowerShell 5.1 и будущим WPF-приложением:** детерминированная бизнес-логика вынесена в C#-библиотеку [TweakLab.SafetyCore.dll](file:///c:/caustomtwiker/safety_engine/bin/TweakLab.SafetyCore.dll) (собирается встроенным компилятором `csc.exe` `.NET Framework 4.x` с флагами `/warn:4 /warnaserror` без единого предупреждения), а оркестрация и хранение состояния на диске — в модуль [TweakLab.SafetyEngine.psm1](file:///c:/caustomtwiker/safety_engine/TweakLab.SafetyEngine.psm1).

---

## 2. Состав модулей и интерфейсы

| Компонент | Файл | Назначение |
| :--- | :--- | :--- |
| C# Core | [TweakLab.SafetyCore.cs](file:///c:/caustomtwiker/safety_engine/src/TweakLab.SafetyCore.cs) | Модели (`HostContext`, `OperationSpec`, `TweakSpec`, `TweakSnapshot`, `JournalEntry`, `PreflightResult`, `ExecutionResult`), `ISystemStateBackend`, `InMemoryMockBackend`, классы проверок и `SafetyTransactionManager`. |
| Скрипт сборки | [build_safety_core.ps1](file:///c:/caustomtwiker/safety_engine/build_safety_core.ps1) | Сборка `TweakLab.SafetyCore.dll` через `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` (`/target:library /optimize+ /warn:4 /warnaserror`). |
| PowerShell-оркестратор | [TweakLab.SafetyEngine.psm1](file:///c:/caustomtwiker/safety_engine/TweakLab.SafetyEngine.psm1) | Загрузка каталога (`Get-TweakLabCatalog`), сбор контекста хоста (`Get-SafetyHostContext`), `Test-SafeTweakPreflight`, `Invoke-SafeTweakApply`, `Invoke-SafeTweakRollback`, `Get-SafetyChangeHistory`, `Get-SafetySnapshots`, `New-SafeSystemRestorePoint`. |
| Набор тестов | [Test-SafetyEngine.ps1](file:///c:/caustomtwiker/safety_engine/tests/Test-SafetyEngine.ps1) | 29 изолированных проверок на `InMemoryMockBackend` и временном каталоге `tests\tmp_state`. |

---

## 3. Восемь уровней защиты Safety Engine

1. **Захардкоженный барьер критических компонентов (`SecurityBoundaryGuard`)**  
   Независимо от полей `profile_tier` или `is_protected_security_boundary` в JSON проверяются:
   - **Защищённые службы (`ProtectedServices`):** запрещено отключение (`Start=4`, `Disabled`, `BLOCKED`) для `WinDefend`, `WdFilter`, `WdBoot`, `WdNisDrv`, `WdNisSvc`, `Sense`, `wscsvc`, `SecurityHealthService`, `mpssvc`, `BFE`, `wuauserv`, `UsoSvc`, `WaaSMedicSvc`, `TrustedInstaller`.
   - **Параметры защиты и безопасности:** запрещены `DisableAntiSpyware != 0`, `DisableRealtimeMonitoring != 0`, `DisableBehaviorMonitoring != 0`, `EnableSmartScreen = 0`, `EnableLUA = 0`, `RequireSecuritySignature = 0`, `EnableVirtualizationBasedSecurity = 0`, `HypervisorEnforcedCodeIntegrity\Enabled = 0`.
   - **Стабильность ядра, памяти и BCD:** запрещены очистка `PagingFiles` (пустое значение), `LargeSystemCache = 1`, `useplatformclock = true`, `nx = AlwaysOff`, а также отключение C-states (`IDLEDISABLE` со значением, начинающимся с `1`).
   - **Политика аудита Этапа 3:** автоматическая блокировка `tier4_blocked`, а также классификаций `potentially_harmful` и `useless` (кроме единственного audit-only разрешения для `maintenance.powershell_execution_audit`).

2. **Проверка прав доступа и совместимости (`CompatibilityAndPrivilegeChecker`)**  
   - Проверка `RequiresAdmin` против `HostContext.IsAdmin`.
   - Блокировка устаревших параметров (`Deprecated` / `Устарело после Windows 7`).
   - Проверка требования Windows 11 (`OsBuild >= 22000`, когда строка совместимости упоминает Windows 11 без Windows 10) и разбор минимальной поддерживаемой сборки (`21H2` → `22000`, `22H2` → `22621`, `23H2` → `22631`, `24H2` → `26100`, `25H2` → `26200`) через `ExtractMinimumWin11Build`.
   - Отдельная проверка UEFI Lock для `core.vbs_hvci` (`HostContext.HvciUefiLocked`): блокировка изменения, если включена аппаратная блокировка UEFI (`Locked=1`).

3. **Контроль экспериментальных твиков (`ExperimentalGate`)**  
   Для твиков уровня `tier3_experimental` или классификации `unproven_hypothesis`:
   - Полный запрет на применение в пакетном режиме (`isBatch = true`) в соответствии с правилом «один твик за изолированный цикл».
   - Запрет без явного подтверждения (`allowExperimental = true`).
   - Выдача предупреждения при попытке запуска вне изолированной VM (`!ctx.IsIsolatedVm`).

4. **Контроль зависимостей и конфликтов (`DependencyConflictResolver`)**  
   - `CheckSingle` проверяет двусторонние конфликты с уже применёнными твиками и наличие всех `Dependencies` в каталоге и списке применённых твиков.
   - `ResolveBatchOrder` проверяет парные конфликты внутри пакета и строит топологический порядок выполнения (DFS) с обнаружением циклических зависимостей и отсутствующих зависимостей.

5. **Транзакционный конвейер `SafetyTransactionManager.ApplyTweak`**  
   - **Фаза Preflight:** `EvaluatePreflight` (включая проверку наличия хотя бы одной атомарной операции `Operations.Count > 0`). При отказе возвращается статус `blocked` с записью в журнал.
   - **Фаза Snapshot (Pre-Flight):** для каждой операции до любых изменений вызывается `backend.ReadState(op)` и формируется `TweakSnapshot` с фиксацией `ExistedBefore`, `OriginalValue`, `OriginalType`, `AppliedValue`, `RollbackAction`.
   - **Фаза Sequential Apply + Verify:** последовательное выполнение `backend.ApplyOperation(op)` и немедленная проверка `backend.VerifyOperation(op)`.

6. **Автоматический LIFO-откат при сбое внутри транзакции**  
   Если любая операция или её пост-проверка `VerifyOperation` выбрасывает исключение, `ApplyTweak` автоматически откатывает уже выполненные шаги `appliedOps` в строгом обратном порядке (`for (int i = appliedOps.Count - 1; i >= 0; i--)`), удаляя вновь созданные параметры (`ExistedBefore == false`) и возвращая исходные значения (`ExistedBefore == true`), присваивая итоговый статус `reverted` (или `failed` при ошибке отката).

7. **Иммутабельные снимки состояния и журнал изменений**  
   - **Снимки (`snapshots\<SessionGuid>_<TweakId>.json`):** UTF-8 (без BOM) JSON-файлы со следующей структурой:
     - верхний уровень: `session_guid`, `tweak_id`, `tweak_name`, `captured_at_utc`, `is_simulation`, `operations[]`;
     - каждая операция: `op_order`, `op_type`, `target_path`, `value_name`, `existed_before`, `original_value`, `original_type`, `applied_value`, `rollback_action`.
   - **Журнал (`change_history.jsonl`):** append-only JSON Lines с полями `session_guid`, `tweak_id`, `action` (`apply` | `rollback`), `status`, `details`, `is_simulation`, `executed_at_utc`.
   - Метод `RollbackSnapshot` и PowerShell-функция `Invoke-SafeTweakRollback` выполняют точный ручной откат в порядке LIFO и **гарантируют сохранение** файла снимка на диске (`SnapshotKept = $true`).

8. **Обёртка точек восстановления Windows (`New-SafeSystemRestorePoint`)**  
   - В режиме `SimulationMode` (по умолчанию) возвращает симулированный статус `simulated_ok` без вмешательства в систему.
   - При явном отключении симуляции вызывает `Checkpoint-Computer -RestorePointType "MODIFY_SETTINGS"`.

---

## 4. Результаты проверки Safety Engine

Запуск [Test-SafetyEngine.ps1](file:///c:/caustomtwiker/safety_engine/tests/Test-SafetyEngine.ps1) после исправления `ExtractMinimumWin11Build` (корректная обработка диапазонов совместимости вида `Windows 10 2004+, Windows 11 21H2–25H2` и `Windows 11 21H2–25H2`):

- **Сборка:** `Built c:\caustomtwiker\safety_engine\bin\TweakLab.SafetyCore.dll successfully.` (компилятор `csc.exe`, `/warn:4 /warnaserror`, код возврата `0`).
- **Проверенные группы тестов (`Summary: Passed=29 Failed=0`):**
  1. Проверка прав администратора (блокировка `services.diagtrack_disable` без прав; разрешение user-scoped `privacy.advertising_id`).
  2. Блокировка 7 защищённых/вредных твиков (`services.protected_defender_disable`, `services.protected_uac_firewall_wu`, `privacy.smartscreen_disable`, `core.bcd.nx_policy`, `core.bcd.useplatformclock`, `ram.pagefile_disable`, `core.vbs_hvci`) даже при `AllowExperimental`.
  3. Anti-tamper проверка захардкоженного `SecurityBoundaryGuard` на поддельных спецификациях (`WinDefend Start=4` и `EnableLUA=0` с подложными `tier1_recommended` / `IsProtectedSecurityBoundary=false`).
  4. Работа `ExperimentalGate` на `input.global_timer_resolution` (запрет в batch, запрет без opt-in, чистое разрешение без предупреждений при одиночном запуске в изолированной VM с `-AllowExperimental`).
  5. Совместимость по сборкам на `core.taskbar_end_task` (блокирует `19045` и `22000`, разрешает `26100`).
  6. Обнаружение конфликта (`network.ipv4_over_ipv6` при активном `network.ipv6_disable`), топологическая сортировка зависимостей `[t.base -> t.child]` и обнаружение циклической зависимости `[cyc.a <-> cyc.b]`.
  7. Автоматический LIFO-откат при сбое на 3-й операции (`status='reverted'`, удаление созданного `NewVal`, восстановление `ExistingVal='original_42'`).
  8. Полный цикл `Apply -> Snapshot -> History -> Manual Rollback` для `core.long_paths` в `InMemoryMockBackend` (проверка записи `LongPathsEnabled=1`, отката к `0`, сохранения файла снимка и наличия записей `apply` и `rollback` в `change_history.jsonl`).
  9. Полный прогон всех 134 твиков каталога в batch-режиме на контексте Win11 24H2 (`26100`): все **50** твиков `tier1_recommended` допущены (`got 50`), и **0** твиков из `tier3_experimental` или `tier4_blocked` допущены (`got 0`).

---

## 5. Следующий шаг — выбор целевого стека для ЭТАПА 6 (Приложение)

Перед переходом к **ЭТАПУ 6 (UI-приложение)** необходимо зафиксировать технический выбор среды сборки, исходя из инструментария на текущей машине (`dotnet` SDK не установлен, но в системе присутствует встроенный `.NET Framework 4.x`):

1. **Вариант A — .NET Framework 4.8 WPF (рекомендуется для немедленной автономной сборки):**  
   Полная компиляция через встроенный `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe` без установки внешних SDK, нативная интеграция с уже собранной [TweakLab.SafetyCore.dll](file:///c:/caustomtwiker/safety_engine/bin/TweakLab.SafetyCore.dll), PowerShell-модулями и SQLite.
2. **Вариант B — .NET 8 WPF / WinUI 3:**  
   Современный SDK-style проект (`.csproj`), требующий предварительной установки `.NET 8 SDK` (для `dotnet build` / `dotnet publish`).
