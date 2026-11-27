using System;
using System.Collections.Generic;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;
using TweakLab.Core.Models;
using TweakLab.SafetyEngine;

namespace TweakLab.Core.Probes;

public sealed class WindowsReadOnlyStateProbe
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus lpSystemPowerStatus);

    public string ReadOsDisplayVersion()
    {
        object dv = ReadRegistryValueSafe(
            RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion",
            "DisplayVersion",
            out _);
        return dv?.ToString()?.Trim() ?? string.Empty;
    }

    public bool DetectHasBattery()
    {
        try
        {
            if (GetSystemPowerStatus(out SystemPowerStatus st))
            {
                // BatteryFlag 128 = No system battery, 255 = Unknown status
                return st.BatteryFlag != 128 && st.BatteryFlag != 255;
            }
        }
        catch
        {
            // Ignore restricted power query
        }
        return false;
    }

    public HostContext BuildHostContext(AppSettings settings)
    {
        bool isAdmin = false;
        try
        {
            using WindowsIdentity id = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(id);
            isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            isAdmin = false;
        }

        int osBuild = Environment.OSVersion.Version.Build;
        bool hvciLocked = false;
        object lockedVal = ReadRegistryValueSafe(
            RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity",
            "Locked",
            out _);

        if (lockedVal != null && int.TryParse(lockedVal.ToString(), out int lInt) && lInt == 1)
        {
            hvciLocked = true;
        }

        return new HostContext
        {
            IsAdmin = isAdmin,
            OsBuild = osBuild,
            IsWindows11 = osBuild >= 22000,
            IsLaptopBattery = DetectHasBattery(),
            IsIsolatedVm = settings?.IsIsolatedVm ?? false,
            HvciUefiLocked = hvciLocked
        };
    }

    public HardwareOverviewModel ProbeHardwareOverview(string fallbackHostAuditJsonPath = null)
    {
        var hostCtx = BuildHostContext(null);
        var model = new HardwareOverviewModel
        {
            OsCaption = Environment.OSVersion.VersionString,
            OsDisplayVersion = ReadOsDisplayVersion(),
            OsBuild = hostCtx.OsBuild,
            IsWindows11 = hostCtx.IsWindows11,
            IsAdmin = hostCtx.IsAdmin,
            HasBattery = hostCtx.IsLaptopBattery,
            LogicalProcessors = Environment.ProcessorCount
        };

        object cpuObj = ReadRegistryValueSafe(
            RegistryHive.LocalMachine,
            @"HARDWARE\DESCRIPTION\System\CentralProcessor\0",
            "ProcessorNameString",
            out _);
        if (cpuObj != null && !string.IsNullOrWhiteSpace(cpuObj.ToString()))
        {
            model.CpuName = cpuObj.ToString().Trim();
        }

        var mem = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf(typeof(MemoryStatusEx)) };
        if (GlobalMemoryStatusEx(ref mem))
        {
            model.TotalRamGb = Math.Round(mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0), 2);
            model.AvailableRamGb = Math.Round(mem.ullAvailPhys / (1024.0 * 1024.0 * 1024.0), 2);
        }

        object gpuDesc = ReadRegistryValueSafe(
            RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0000",
            "DriverDesc",
            out _);
        if (gpuDesc != null && !string.IsNullOrWhiteSpace(gpuDesc.ToString()))
        {
            model.GpuHint = gpuDesc.ToString().Trim();
        }

        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady) continue;
                model.StorageDrives.Add(new DriveInfoModel
                {
                    Name = drive.Name,
                    Format = drive.DriveFormat,
                    DriveType = drive.DriveType.ToString(),
                    TotalGb = Math.Round(drive.TotalSize / (1024.0 * 1024.0 * 1024.0), 1),
                    FreeGb = Math.Round(drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 1)
                });
            }
        }
        catch
        {
            // Ignore restricted drive probes in constrained sandboxes.
        }

        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                model.NetworkAdapters.Add(new NicInfoModel
                {
                    Name = nic.Name,
                    Description = nic.Description,
                    Status = nic.OperationalStatus.ToString(),
                    SpeedMbps = nic.Speed > 0 ? nic.Speed / 1_000_000 : 0
                });
            }
        }
        catch
        {
            // Ignore restricted NIC probes.
        }

        AddFlagProbe(model.SystemFlags, "HAGS (HwSchMode)", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", "2 = Включено, 1/Отсутствует = По умолчанию");
        AddFlagProbe(model.SystemFlags, "MPO (OverlayTestMode)", RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", "Отсутствует = Включено (по умолчанию), 5 = Отключено");
        AddFlagProbe(model.SystemFlags, "Win32PrioritySeparation", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", "2 = Клиент по умолчанию, 38 (0x26) = Игровой/Короткий переменный");
        AddFlagProbe(model.SystemFlags, "PagingFiles (Файл подкачки)", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles", "?:\\pagefile.sys = Управляется системой");
        AddFlagProbe(model.SystemFlags, "NTFS LastAccess", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate", "0x80000002 = Управляется системой (по умолчанию в Win11)");
        AddFlagProbe(model.SystemFlags, "LongPathsEnabled", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", "1 = Длинные пути >260 символов включены");
        AddFlagProbe(model.SystemFlags, "VBS (Виртуализация безопасности)", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", "1 = Включено");
        AddFlagProbe(model.SystemFlags, "HVCI (Целостность памяти)", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", "1 = Включено");

        if (!string.IsNullOrWhiteSpace(fallbackHostAuditJsonPath) && File.Exists(fallbackHostAuditJsonPath))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(fallbackHostAuditJsonPath));
                if (doc.RootElement.TryGetProperty("host_hardware", out var hw))
                {
                    if ((model.CpuName == "Неизвестный процессор" || model.CpuName == "Unknown CPU") && hw.TryGetProperty("cpu_name", out var c))
                        model.CpuName = c.GetString() ?? model.CpuName;
                }
            }
            catch
            {
                // Non-fatal fallback
            }
        }

        return model;
    }

    public SecurityHealthModel ProbeSecurityHealth()
    {
        var items = new List<SecurityHealthItem>();

        object wdStart = ReadRegistryValueSafe(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\WinDefend", "Start", out string wdErr);
        bool wdHealthy = wdStart == null ? wdErr == null : Convert.ToInt32(wdStart) != 4;
        items.Add(new SecurityHealthItem
        {
            Component = "Защитник Windows (WinDefend)",
            IsHealthy = wdHealthy,
            StatusText = wdErr != null ? "Ограниченное чтение" : (wdStart != null ? $"Start={wdStart}" : "Защищён / Активен"),
            Detail = "Защита от вредоносного ПО (Guardrail: никогда не отключается)"
        });

        object luaVal = ReadRegistryValueSafe(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", out string luaErr);
        bool luaHealthy = luaVal == null || Convert.ToInt32(luaVal) == 1;
        items.Add(new SecurityHealthItem
        {
            Component = "Контроль учётных записей UAC (EnableLUA)",
            IsHealthy = luaHealthy,
            StatusText = luaErr != null ? "Ограниченное чтение" : (luaVal != null ? $"EnableLUA={luaVal}" : "Включён по умолчанию"),
            Detail = "Контроль учётных записей Windows"
        });

        object fwVal = ReadRegistryValueSafe(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\mpssvc", "Start", out string fwErr);
        bool fwHealthy = fwVal == null || Convert.ToInt32(fwVal) != 4;
        items.Add(new SecurityHealthItem
        {
            Component = "Брандмауэр Windows (mpssvc)",
            IsHealthy = fwHealthy,
            StatusText = fwErr != null ? "Ограниченное чтение" : (fwVal != null ? $"Start={fwVal}" : "Включён"),
            Detail = "Брандмауэр Защитника Windows"
        });

        object wuVal = ReadRegistryValueSafe(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\wuauserv", "Start", out string wuErr);
        bool wuHealthy = wuVal == null || Convert.ToInt32(wuVal) != 4;
        items.Add(new SecurityHealthItem
        {
            Component = "Центр обновления Windows (wuauserv)",
            IsHealthy = wuHealthy,
            StatusText = wuErr != null ? "Ограниченное чтение" : (wuVal != null ? $"Start={wuVal}" : "Вручную (по умолчанию)"),
            Detail = "Служба обновлений безопасности"
        });

        object ssVal = ReadRegistryValueSafe(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", out string ssErr);
        bool ssHealthy = ssVal == null || ssVal.ToString() != "0";
        items.Add(new SecurityHealthItem
        {
            Component = "Фильтр Microsoft Defender SmartScreen",
            IsHealthy = ssHealthy,
            StatusText = ssErr != null ? "Ограниченное чтение" : (ssVal != null ? $"EnableSmartScreen={ssVal}" : "Включён по умолчанию"),
            Detail = "Репутационная проверка загрузок и приложений"
        });

        object hvciVal = ReadRegistryValueSafe(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", out _);
        items.Add(new SecurityHealthItem
        {
            Component = "VBS / HVCI (Целостность памяти)",
            IsHealthy = true,
            StatusText = hvciVal != null ? $"Enabled={hvciVal}" : "Не задано / По умолчанию",
            Detail = "Изоляция ядра на базе гипервизора"
        });

        bool allHealthy = true;
        foreach (var item in items)
        {
            if (!item.IsHealthy) { allHealthy = false; break; }
        }

        return new SecurityHealthModel
        {
            Items = items,
            AllCoreProtectionsHealthy = allHealthy
        };
    }

    public TweakCurrentState ProbeTweakState(TweakCatalogItem tweak)
    {
        if (tweak == null || tweak.Operations == null || tweak.Operations.Count == 0)
        {
            return new TweakCurrentState { Status = "Unknown", DisplayValue = "Операции не заданы" };
        }

        OperationSpec op = tweak.Operations[0];
        if (!TryParseRegistryPath(op.TargetPath, out RegistryHive hive, out string subKey))
        {
            return new TweakCurrentState
            {
                Status = "UnsupportedInReadOnly",
                DisplayValue = $"Проверяется адаптером «{op.OpType}»"
            };
        }

        object val = ReadRegistryValueSafe(hive, subKey, op.ValueName, out string err);
        if (err != null)
        {
            return new TweakCurrentState
            {
                Status = "ElevationRequired",
                DisplayValue = err
            };
        }

        if (val == null)
        {
            bool targetAbsent = !string.IsNullOrEmpty(op.TargetValue) &&
                                op.TargetValue.Contains("Absent", StringComparison.OrdinalIgnoreCase);
            return new TweakCurrentState
            {
                Status = targetAbsent ? "MatchesTarget" : "Absent",
                DisplayValue = "<Отсутствует>"
            };
        }

        string strVal = FormatRegistryObject(val);
        bool matches = !string.IsNullOrEmpty(op.TargetValue) &&
                       (string.Equals(strVal, ExtractComparableToken(op.TargetValue), StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(strVal, op.TargetValue, StringComparison.OrdinalIgnoreCase));

        return new TweakCurrentState
        {
            Status = matches ? "MatchesTarget" : "DefaultOrNotApplied",
            DisplayValue = strVal
        };
    }

    public static bool TryParseRegistryPath(string path, out RegistryHive hive, out string subKey)
    {
        hive = RegistryHive.LocalMachine;
        subKey = string.Empty;
        if (string.IsNullOrWhiteSpace(path)) return false;

        string normalized = path.Trim();
        if (normalized.StartsWith(@"HKLM\", StringComparison.OrdinalIgnoreCase))
        {
            hive = RegistryHive.LocalMachine;
            subKey = normalized.Substring(5);
            return true;
        }
        if (normalized.StartsWith(@"HKEY_LOCAL_MACHINE\", StringComparison.OrdinalIgnoreCase))
        {
            hive = RegistryHive.LocalMachine;
            subKey = normalized.Substring(19);
            return true;
        }
        if (normalized.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase))
        {
            hive = RegistryHive.CurrentUser;
            subKey = normalized.Substring(5);
            return true;
        }
        if (normalized.StartsWith(@"HKEY_CURRENT_USER\", StringComparison.OrdinalIgnoreCase))
        {
            hive = RegistryHive.CurrentUser;
            subKey = normalized.Substring(18);
            return true;
        }
        return false;
    }

    public static object ReadRegistryValueSafe(RegistryHive hive, string subKey, string valueName, out string error)
    {
        error = null;
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using RegistryKey key = baseKey.OpenSubKey(subKey, writable: false);
            if (key == null) return null;
            return key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }
        catch (UnauthorizedAccessException)
        {
            error = "Требуются права администратора";
            return null;
        }
        catch (SecurityException)
        {
            error = "Ограничено политикой безопасности";
            return null;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    private static void AddFlagProbe(List<KeyValueProbeItem> list, string name, RegistryHive hive, string subKey, string valName, string notes)
    {
        object val = ReadRegistryValueSafe(hive, subKey, valName, out string err);
        list.Add(new KeyValueProbeItem
        {
            Key = name,
            Value = err != null ? err : (val != null ? FormatRegistryObject(val) : "<Отсутствует>"),
            Notes = notes
        });
    }

    private static string FormatRegistryObject(object val)
    {
        if (val is string[] arr) return string.Join("; ", arr);
        if (val is byte[] bytes) return BitConverter.ToString(bytes);
        return val.ToString() ?? string.Empty;
    }

    private static string ExtractComparableToken(string targetValue)
    {
        int paren = targetValue.IndexOf('(');
        if (paren > 0)
            return targetValue.Substring(0, paren).Trim();
        return targetValue.Trim();
    }
}
