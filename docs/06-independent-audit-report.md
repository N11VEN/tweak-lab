# ЭТАП 3: Независимый аудит твиков и 4-эшелонная классификация

Независимый аудит проведён скриптом [apply_stage3_audit.ps1](file:///c:/caustomtwiker/scripts/apply_stage3_audit.ps1) в отношении всех **134** записей единой базы [tweaks_catalog.json](file:///c:/caustomtwiker/database/tweaks_catalog.json), результаты зафиксированы в журнале [audit_stage3.json](file:///c:/caustomtwiker/database/audit_stage3.json) и таблице `audit_runs` SQL-схемы [schema.sql](file:///c:/caustomtwiker/database/schema.sql).

## 1. Методика независимого аудита и ужесточение критериев

Заявления авторов сторонних твикеров **не принимались** за доказательство эффективности. Для допуска в базовый рекомендованный профиль (**Tier 1**) на этапе 3 введены максимально строгие критерии, закреплённые на уровне SQL `CHECK`-ограничения и валидатора [validate_catalog.ps1](file:///c:/caustomtwiker/scripts/validate_catalog.ps1):

| Эшелон (`profile_tier`) | Критерии допуска | Допуск в `recommended_profile_eligible` | Кол-во (из 134) |
|---|---|---|---:|
| **`tier1_recommended`** | `utility_classification IN ('confirmed_benefit', 'neutral')`, `evidence_level IN ('A', 'B')`, `risk_level == 'none'`, универсальность (не привязано к конкретному OEM/GPU/AC-режиму) | **Да (`true`)** | **50** |
| **`tier2_conditional`** | `conditional_benefit`, зависимость от железа/сценария (AC/DC, наличие принтера, VRR, BitLocker, корпоративный домен) или `risk_level == 'low'` | Нет (`false`) | **40** |
| **`tier3_experimental`** | `unproven_hypothesis` или спорные твики с неоднозначными эффектами на 1% / 0.1% Low и DPC/ISR — допуск только после теста в **Benchmark Lab** | Нет (`false`) | **19** |
| **`tier4_blocked`** | `useless`, `potentially_harmful` или нарушение `is_protected_security_boundary` (Defender, UAC, Firewall, Windows Update, SmartScreen, DEP/NX, VBS/HVCI) | Нет (`false`, блокируется) | **25** |

### Ключевые корректировки по сравнению с ЭТАПОМ 2
Всего по итогам независимой ревизии пересмотрен статус допуска в рекомендованный профиль у **24 твиков** (`74/134` → `50/134`), чтобы исключить любые условные, аппаратно-зависимые или неподтверждённые изменения из базового рекомендованного профиля:
- В **`tier3_experimental`** (исключены из Tier 1) переведены: `cpu.win32_priority_separation`, `gpu.hags` (требует оценки с учётом захвата/OBS и конкретного драйвера), `gpu.mpo_min_fps_fix`, `ram.memory_compression`, `storage.sysmain_disable`, `input.msi_mode_pci`, `input.global_timer_resolution`, `network.nagle_algorithm`, `gaming.mmcss.*`.
- В **`tier2_conditional`** (требуют осознанного выбора пользователя/профиля ПК) переведены: `gaming.gamedvr_disable`, `cpu.epp_ac_performance`, `cpu.pcie_aspm_off`, `cpu.boost_mode_aggressive_ac`, `cpu.hetero_policy_windows11`, `gpu.vrr_optimization`, `gpu.dwm_transparency_off`, `storage.ntfs_last_access`, `storage.ntfs_8dot3`, `storage.power_disk_idle_never`, `storage.drive_write_caching_check`, `network.nic_eee_power_saving`, `input.usb_selective_suspend_off`, `services.dmwappushservice_disable`, `startup.startup_delay_zero`, `startup.modern_standby_s0_network`, `debloat.uwp_preinstalled_curated`, `maintenance.periodic_reg_backup`, `core.wpbt_disable`.

---

## 2. Аудиторский вердикт по 14 приоритетным направлениям

| # | Направление | Вердикт аудитора | Эшелон | План проверки в Benchmark Lab (ЭТАП 4) |
|---|---|---|---|---|
| 1 | **HPET (`useplatformclock`)** | `useplatformclock=true` — **вредно** (деградация QPC); удаление стороннего значения — возврат дефолта ОС | `tier4_blocked` (включение) | Верификация отсутствия в `bcdedit /enum` и WPR Timer trace |
| 2 | **BCDedit (`disabledynamictick`, `tscsyncpolicy`, `nx`)** | `disabledynamictick` — недоказанная гипотеза (риск сна ноутбуков/ROG Ally); `tscsyncpolicy` — бесполезно; `nx AlwaysOff` — вредно | `tier3_experimental` / `tier4_blocked` | Изолированная VM: WPR Power/Timer + проверка сна |
| 3 | **Timer Resolution (`GlobalTimerResolutionRequests`)** | Условная/экспериментальная польза только для проблемных игр (цена — лишние пробуждения CPU) | `tier3_experimental` | A→B→A: PresentMon (0.1% Low) + WPR Power/Timer interrupts |
| 4 | **MSI Mode (`MSISupported`)** | У большинства устройств Win11 включён из коробки; ручное переключение допустимо только точечно при подтверждённом IRQ-конфликте | `tier3_experimental` | Аудит Device Manager IRQ + WPR DPC/ISR latency |
| 5 | **HAGS (`HwSchMode`)** | Условная польза (обязателен для DLSS 3 FG, но может мешать стримингу при 99% GPU) | `tier3_experimental` | A→B→A: PresentMon Avg/1%/0.1% Low + GPU Busy |
| 6 | **MMCSS (`SystemResponsiveness`, `Tasks\Games`, `NetworkThrottlingIndex`)** | `SystemResponsiveness` (20 vs 10) и `Tasks\Games` — недоказанная гипотеза; `NetworkThrottlingIndex=0xFFFFFFFF` — **потенциально вредно** (рост DPC под трафиком); `NoLazyMode/AlwaysOn` — миф | `tier3_experimental` / `tier4_blocked` | A→B→A: WPR DPC/ISR + PresentMon + аудио/сетевая нагрузка |
| 7 | **Nagle (`TcpAckFrequency`, `TCPNoDelay`)** | Недоказанная гипотеза (UDP-игры не затрагивает, TCP-игры сами ставят `TCP_NODELAY`) | `tier3_experimental` | Сетевой зонд (TCP RTT/Jitter) на целевом TCP-стенде |
| 8 | **TCP/IP (`Auto-Tuning`, `IPv6`, `QoS`, `Teredo`)** | `Auto-Tuning=normal` — подтверждённая польза; `QoS NonBestEffortLimit=0` и `Teredo=disabled` — бесполезно; `Disable IPv6=0xFF` — вредно | `tier1_recommended` / `tier4_blocked` | `Measure-NetworkQuality.ps1` + проверка throughput/jitter |
| 9 | **SysMain (`Superfetch`)** | Условно полезно отключать только при I/O-спайках на HDD или нехватке RAM; на NVMe SSD польза не доказана | `tier3_experimental` | A→B→A: PerfMon Disk Queue/Hard Faults + время запуска приложений |
| 10 | **Memory Compression (`Disable-MMAgent -mc`)** | Опасно при <=16 ГБ RAM; на >=32 ГБ требует прямого замера 0.1% Low против риска свопинга | `tier3_experimental` | A→B→A: `Measure-SystemTelemetry.ps1` (Pages Input/sec, Hard Faults) + PresentMon |
| 11 | **Pagefile (`PagingFiles`, `DisablePagingExecutive`, `LargeSystemCache`)** | Отключение Pagefile и `LargeSystemCache=1` — **потенциально вредно**; `DisablePagingExecutive=1` — недоказанная гипотеза | `tier4_blocked` / `tier3_experimental` | Запрет отключения в Safety Engine; тест `DisablePagingExecutive` в VM |
| 12 | **Core Parking (`CPMINCORES`)** | Условная/экспериментальная настройка; может нарушать Thread Director / X3D парковку | `tier3_experimental` | A→B→A: WPR CPU Scheduling + PresentMon 0.1% Low + LHM Temps |
| 13 | **VBS / HVCI (`HypervisorEnforcedCodeIntegrity`)** | Измеримый CPU-оверхед подтверждён Microsoft, но это **защитная граница безопасности** и требование современных античитов | `tier4_blocked` (для автопрофилей) | Только контролируемый замер разницы в VM / ручной осознанный режим |
| 14 | **Системные службы и безопасность** | `DiagTrack` — безопасно и полезно; `Xbl*`/`PcaSvc` — бесполезно отключать; **Defender / UAC / Firewall / WU / SmartScreen** — **строго защищены** | `tier1_recommended` / `tier4_blocked` | Проверка инвариантов блокировки Safety Engine |

---

## 3. Результаты Read-Only диагностики текущей системы ([audit_host_readonly.ps1](file:///c:/caustomtwiker/scripts/audit_host_readonly.ps1))

Скрипт выполнен строго в режиме чтения без модификации ОС (результат: [host_audit_readonly.json](file:///c:/caustomtwiker/research/raw_inventory/host_audit_readonly.json)):
- **Среда:** Windows Build `28000` (`AMD64 Family 25 Model 117 Stepping 2, AuthenticAMD`, 16 логических процессоров), запуск без прав администратора (`Admin: False`, внутри песочницы).
- **Подтверждённые значения реестра и служб на хосте:**
  - `VBS / HVCI`: `EnableVirtualizationBasedSecurity = 1`, `HypervisorEnforcedCodeIntegrity\Enabled = 1`, `Locked` отсутствует.
  - `MMCSS`: `SystemResponsiveness = 20`, `NetworkThrottlingIndex = 10` (эталонные значения Windows по умолчанию).
  - `PriorityControl`: `Win32PrioritySeparation = 2`, `SvcHostSplitThresholdInKB = 3670016` (`0x380000`).
  - `Memory / Timers`: `DisablePagingExecutive = 0`, `PagingFiles = ["?:\pagefile.sys"]`, `GlobalTimerResolutionRequests` отсутствует.
  - `FileSystem`: `LongPathsEnabled = 1`, `NtfsDisableLastAccessUpdate = 0x80000002` (System Managed), `NtfsDisable8dot3NameCreation = 2`.
  - `Службы безопасности`: `WinDefend` (`Running`), `mpssvc` (`Running`), `wuauserv` (`Stopped / Manual`), `EnableLUA = 1`.
  - `Привилегированные запросы` (`bcdedit`, `Get-MMAgent`, `Win32_DeviceGuard`, `HKCU\GameBar`): корректно промаркированы как `elevation_required` без падений и побочных эффектов.
