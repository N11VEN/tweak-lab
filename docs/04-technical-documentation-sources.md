# ЭТАП 1–2: Источники технической документации и исследований

Все решения в базе твиков [tweaks_catalog.json](file:///c:/caustomtwiker/database/tweaks_catalog.json) и методике аудита опираются на официальную документацию Microsoft, спецификации оборудования и воспроизводимые инженерные исследования (а не на маркетинговые заявления авторов твикеров).

## 1. Официальная документация Microsoft (Microsoft Learn / Support / DevBlogs)

### Архитектура ядра, таймеры, питание и планирование
1. **Acquiring high-resolution time stamps (QPC & TSC):**  
   `https://learn.microsoft.com/en-us/windows/win32/sysinfo/acquiring-high-resolution-time-stamps` — базовый документ по выбору источника времени (TSC vs HPET), объясняющий, почему `useplatformclock true` замедляет `QueryPerformanceCounter`.
2. **BCDEdit Options Reference (`/set` & `/deletevalue`):**  
   `https://learn.microsoft.com/en-us/windows-hardware/drivers/devtest/bcdedit--set`
3. **Processor Power Management Options (`CPMINCORES`, `PERFEPP`, `PERFBOOSTMODE`, `IDLEDISABLE`, `HETERO`):**  
   `https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configure-processor-power-management-options`
4. **Multimedia Class Scheduler Service (MMCSS) & `NetworkThrottlingIndex`:**  
   `https://learn.microsoft.com/en-us/windows/win32/procthread/multimedia-class-scheduler-service`
5. **Process Quality of Service (`SetProcessInformation`, Timer Resolution Throttling, EcoQoS):**  
   `https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-setprocessinformation`
6. **Service Host Grouping in Windows (`SvcHostSplitThresholdInKB`):**  
   `https://learn.microsoft.com/en-us/windows/application-management/svchost-service-refactoring`
7. **Modern Standby (`S0ix`) & Network Connectivity:**  
   `https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/modern-standby`

### Графика, DirectX, Игры и Безопасность
8. **Options to optimize gaming performance in Windows 11 (VBS / HVCI):**  
   `https://support.microsoft.com/en-us/windows/options-to-optimize-gaming-performance-in-windows-11-a255f612-2949-4373-a566-ff6f3f474613`
9. **Hardware-Accelerated GPU Scheduling (DirectX DevBlog):**  
   `https://devblogs.microsoft.com/directx/hardware-accelerated-gpu-scheduling/`
10. **Demystifying Fullscreen Optimizations & Optimizations for Windowed Games (Flip Model):**  
    `https://devblogs.microsoft.com/directx/demystifying-full-screen-optimizations/`  
    `https://devblogs.microsoft.com/directx/updates-in-graphics-and-gaming/`
11. **Multiplane Overlay (MPO) Support & TDR Registry Keys:**  
    `https://learn.microsoft.com/en-us/windows-hardware/drivers/display/multiplane-overlay-support`  
    `https://learn.microsoft.com/en-us/windows-hardware/drivers/display/tdr-registry-keys`
12. **Enabling Message-Signaled Interrupts (MSI/MSI-X) in the Registry:**  
    `https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/enabling-message-signaled-interrupts-in-the-registry`
13. **Virtualization-Based Security (HVCI / DeviceGuard):**  
    `https://learn.microsoft.com/en-us/windows/security/hardware-security/enable-virtualization-based-protection-of-code-integrity`
14. **Microsoft Defender, UAC, SmartScreen & Data Execution Prevention (DEP):**  
    `https://learn.microsoft.com/en-us/defender-endpoint/microsoft-defender-antivirus-windows`  
    `https://learn.microsoft.com/en-us/windows/win32/memory/data-execution-prevention`

### Память, диски, сеть, службы и политики
15. **Page File Sizing & Commit Charge in 64-bit Windows:**  
    `https://learn.microsoft.com/en-us/troubleshoot/windows-client/performance/how-to-determine-the-appropriate-page-file-size-for-64-bit-versions-of-windows`
16. **Disable-MMAgent (Memory Compression) & Cache/Memory Manager:**  
    `https://learn.microsoft.com/en-us/powershell/module/mmagent/disable-mmagent`  
    `https://learn.microsoft.com/en-us/windows-server/administration/performance-tuning/subsystem/cache-and-memory-manager-improvements`
17. **NTFS `fsutil behavior` (`disablelastaccess`, `disable8dot3`, `DisableDeleteNotify`, `memoryusage`):**  
    `https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/fsutil-behavior`
18. **Maximum Path Length Limitation (`LongPathsEnabled`):**  
    `https://learn.microsoft.com/en-us/windows/win32/fileio/maximum-file-path-limitation`
19. **TCP/IP Tuning, Receive Window Auto-Tuning & Receive Segment Coalescing (RSC):**  
    `https://learn.microsoft.com/en-us/windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics`  
    `https://learn.microsoft.com/en-us/windows-hardware/drivers/network/overview-of-receive-segment-coalescing`
20. **Nagle's Algorithm (`TcpAckFrequency`) & QoS `NonBestEffortLimit` Clarification:**  
    `https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/registry-entry-control-tcp-acknowledgment-behavior`  
    `https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/description-of-qos-packet-scheduler`
21. **IPv6 Configuration Guidance (`DisabledComponents` 0x20 vs 0xFF):**  
    `https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/configure-ipv6-in-windows`
22. **Windows Services Guidelines & Diagnostic Data / Policy CSPs:**  
    `https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server`  
    `https://learn.microsoft.com/en-us/windows/privacy/configure-windows-diagnostic-data-in-your-organization`  
    `https://learn.microsoft.com/en-us/windows/client-management/manage-recall`

---

## 2. Независимые инженерные исследования и документация инструментов измерения

1. **Bruce Dawson (Random ASCII) — *Windows Timer Resolution: The Great Rule Change*:**  
   `https://randomascii.wordpress.com/2020/10/04/windows-timer-resolution-the-great-rule-change/` — детальный анализ изменения `timeBeginPeriod` в Windows 10 2004+ / Windows 11 и поведения `GlobalTimerResolutionRequests`.
2. **Intel PresentMon (ETW-based Frame Timing & Latency Telemetry):**  
   `https://github.com/GameTechDev/PresentMon` — стандарт индустрии для измерения FPS, 1% Low, 0.1% Low, Frametime, Display Latency, GPU Busy и PresentMode (`Hardware: Independent Flip` vs `Composed: Flip`).
3. **Windows Performance Toolkit (WPR / WPA) & Windows Boot Analyzer:**  
   `https://learn.microsoft.com/en-us/windows-hardware/test/wpt/` — профили трассировки ETW для замера DPC/ISR latency, переключений контекста планировщика, парковки ядер и времени загрузки ОС.
4. **Performance Monitor (PDH) & LibreHardwareMonitor:**  
   `https://github.com/LibreHardwareMonitor/LibreHardwareMonitor` — сбор аппаратной телеметрии (температуры, частоты P/E-ядер, загрузка GPU, энергопотребление) для контроля троттлинга во время бенчмарков.
5. **NVIDIA Support (MPO Troubleshooting KB #5157):**  
   `https://nvidia.custhelp.com/app/answers/detail/a_id/5157` — подтверждение кейсов сбоев MPO на мультимониторных конфигурациях.
6. **GamingPCSetup Research (djdallmann):**  
   Технический разбор `NetworkThrottlingIndex`, `SystemResponsiveness` и мифов игровой оптимизации (цитируется в исходниках ReviOS).
