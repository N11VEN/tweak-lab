using System;
using System.Collections.Generic;
using System.IO;
using TweakLab.SafetyEngine;

namespace TweakLab.Core.Execution.Adapters;

/// <summary>
/// Allowlisted PowerShell/Maintenance cmdlet adapter. Dispatches strictly by catalog TargetPath (never executes arbitrary code).
/// </summary>
public sealed class PowerShellCmdletOperationAdapter : IOperationAdapter
{
    private readonly ICommandRunner _runner;

    public PowerShellCmdletOperationAdapter(ICommandRunner runner)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    }

    public bool CanHandle(string opType) => string.Equals(opType, "powershell_cmdlet", StringComparison.OrdinalIgnoreCase);

    public CapturedValue ReadState(OperationSpec op)
    {
        string path = op.TargetPath ?? string.Empty;
        switch (path)
        {
            case @"MMAgent\MemoryCompression":
            {
                CommandResult r = RunPs("(Get-MMAgent).MemoryCompression");
                if (r.ExitCode != 0) throw new InvalidOperationException($"Get-MMAgent failed: {r.StdErr}");
                string val = r.StdOut.Trim();
                bool targetFalse = (op.TargetValue ?? string.Empty).StartsWith("False", StringComparison.OrdinalIgnoreCase);
                return new CapturedValue
                {
                    ExistedBefore = true,
                    Value = val,
                    ValueType = "Boolean",
                    VerifiedTargetState = string.Equals(val, targetFalse ? "False" : "True", StringComparison.OrdinalIgnoreCase)
                };
            }
            case @"DISM\ReservedStorageState":
            {
                CommandResult r = _runner.Run("dism.exe", "/Online /Get-ReservedStorageState");
                if (r.ExitCode != 0) throw new InvalidOperationException($"DISM Get-ReservedStorageState failed: {r.StdErr}");
                bool enabled = r.StdOut.Contains("Enabled", StringComparison.OrdinalIgnoreCase) ||
                               r.StdOut.Contains("Включено", StringComparison.OrdinalIgnoreCase);
                string cur = enabled ? "Enabled" : "Disabled";
                return new CapturedValue
                {
                    ExistedBefore = true,
                    Value = cur,
                    ValueType = "String",
                    VerifiedTargetState = string.Equals(cur, op.TargetValue, StringComparison.OrdinalIgnoreCase)
                };
            }
            case @"NetAdapter\PowerManagement":
            {
                CommandResult r = RunPs("(Get-NetAdapter | Where-Object Status -eq 'Up' | Get-NetAdapterPowerManagement | Select-Object -First 1 -ExpandProperty AllowComputerToTurnOffDevice)");
                string val = r.ExitCode == 0 ? r.StdOut.Trim() : "Unknown";
                return new CapturedValue
                {
                    ExistedBefore = r.ExitCode == 0,
                    Value = val,
                    ValueType = "String",
                    VerifiedTargetState = val.Equals("Disabled", StringComparison.OrdinalIgnoreCase)
                };
            }
            case @"NetAdapter\RSC":
            {
                CommandResult r = RunPs("(Get-NetAdapterRsc | Select-Object -First 1 -ExpandProperty IPv4Enabled)");
                string val = r.ExitCode == 0 ? r.StdOut.Trim() : "Unknown";
                return new CapturedValue
                {
                    ExistedBefore = r.ExitCode == 0,
                    Value = val,
                    ValueType = "Boolean",
                    VerifiedTargetState = val.Equals("False", StringComparison.OrdinalIgnoreCase)
                };
            }
            case @"PowerShell\ExecutionPolicy":
            {
                CommandResult r = RunPs("Get-ExecutionPolicy -Scope LocalMachine");
                string val = r.ExitCode == 0 ? r.StdOut.Trim() : "Restricted";
                return new CapturedValue
                {
                    ExistedBefore = true,
                    Value = val,
                    ValueType = "String",
                    VerifiedTargetState = !val.Equals("Bypass", StringComparison.OrdinalIgnoreCase) &&
                                          !val.Equals("Unrestricted", StringComparison.OrdinalIgnoreCase)
                };
            }
            case @"SystemMaintenance\DISM_SFC":
            case @"Filesystem\Temp":
            case @"SystemRestore\Checkpoint":
            case @"WindowsUpdate\SoftwareDistribution":
            case @"Network\DnsClientCache":
                return new CapturedValue { ExistedBefore = true, Value = "Ready", ValueType = "Action", VerifiedTargetState = true };
            default:
                throw new NotSupportedException($"Unsupported powershell_cmdlet TargetPath '{path}'.");
        }
    }

    public void ApplyOperation(OperationSpec op)
    {
        string path = op.TargetPath ?? string.Empty;
        switch (path)
        {
            case @"MMAgent\MemoryCompression":
            {
                bool disable = (op.TargetValue ?? string.Empty).StartsWith("False", StringComparison.OrdinalIgnoreCase);
                CommandResult r = RunPs(disable ? "Disable-MMAgent -MemoryCompression" : "Enable-MMAgent -MemoryCompression");
                EnsureSuccess(r, path);
                break;
            }
            case @"DISM\ReservedStorageState":
            {
                CommandResult r = _runner.Run("dism.exe", "/Online /Set-ReservedStorageState /State:Disabled");
                EnsureSuccess(r, path);
                break;
            }
            case @"NetAdapter\PowerManagement":
                EnsureSuccess(RunPs("Get-NetAdapter | Where-Object Status -eq 'Up' | Disable-NetAdapterPowerManagement -NoRestart -ErrorAction SilentlyContinue"), path);
                break;
            case @"NetAdapter\RSC":
                EnsureSuccess(RunPs("Get-NetAdapter | Where-Object Status -eq 'Up' | Disable-NetAdapterRsc -NoRestart -ErrorAction SilentlyContinue"), path);
                break;
            case @"SystemMaintenance\DISM_SFC":
                EnsureSuccess(_runner.Run("dism.exe", "/Online /Cleanup-Image /RestoreHealth", 300000), "DISM RestoreHealth");
                EnsureSuccess(_runner.Run("sfc.exe", "/scannow", 300000), "SFC /scannow");
                break;
            case @"Filesystem\Temp":
                CleanSafeTempFiles();
                break;
            case @"SystemRestore\Checkpoint":
                EnsureSuccess(RunPs("Checkpoint-Computer -Description 'TweakLab_PreFlight' -RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop"), path);
                break;
            case @"WindowsUpdate\SoftwareDistribution":
                EnsureSuccess(RunPs("Stop-Service wuauserv,bits -Force -ErrorAction SilentlyContinue; $sd = \"$env:windir\\SoftwareDistribution\"; $bak = \"$env:windir\\SoftwareDistribution.tweaklab.bak\"; if (Test-Path $sd) { if (Test-Path $bak) { Remove-Item $bak -Recurse -Force }; Rename-Item $sd $bak -Force }; Start-Service bits,wuauserv -ErrorAction SilentlyContinue"), path);
                break;
            case @"PowerShell\ExecutionPolicy":
                // Security audit-only: preserve Restricted/RemoteSigned; never weaken policy.
                break;
            case @"Network\DnsClientCache":
                EnsureSuccess(RunPs("Clear-DnsClientCache"), path);
                break;
            default:
                throw new NotSupportedException($"Unsupported powershell_cmdlet TargetPath '{path}'.");
        }
    }

    public bool VerifyOperation(OperationSpec op) => ReadState(op).VerifiedTargetState;

    public void RestoreSnapshot(OperationSnapshot opSnap)
    {
        string path = opSnap.TargetPath ?? string.Empty;
        switch (path)
        {
            case @"MMAgent\MemoryCompression":
                if (string.Equals(opSnap.OriginalValue, "True", StringComparison.OrdinalIgnoreCase))
                    EnsureSuccess(RunPs("Enable-MMAgent -MemoryCompression"), path);
                else
                    EnsureSuccess(RunPs("Disable-MMAgent -MemoryCompression"), path);
                break;
            case @"DISM\ReservedStorageState":
            {
                string state = string.Equals(opSnap.OriginalValue, "Disabled", StringComparison.OrdinalIgnoreCase) ? "Disabled" : "Enabled";
                EnsureSuccess(_runner.Run("dism.exe", $"/Online /Set-ReservedStorageState /State:{state}"), path);
                break;
            }
            case @"NetAdapter\PowerManagement":
                if (string.Equals(opSnap.OriginalValue, "Enabled", StringComparison.OrdinalIgnoreCase))
                    EnsureSuccess(RunPs("Get-NetAdapter | Where-Object Status -eq 'Up' | Enable-NetAdapterPowerManagement -NoRestart -ErrorAction SilentlyContinue"), path);
                break;
            case @"NetAdapter\RSC":
                if (string.Equals(opSnap.OriginalValue, "True", StringComparison.OrdinalIgnoreCase))
                    EnsureSuccess(RunPs("Get-NetAdapter | Where-Object Status -eq 'Up' | Enable-NetAdapterRsc -NoRestart -ErrorAction SilentlyContinue"), path);
                break;
            case @"WindowsUpdate\SoftwareDistribution":
                RunPs("Stop-Service wuauserv,bits -Force -ErrorAction SilentlyContinue; $sd = \"$env:windir\\SoftwareDistribution\"; $bak = \"$env:windir\\SoftwareDistribution.tweaklab.bak\"; if (Test-Path $bak) { if (Test-Path $sd) { Remove-Item $sd -Recurse -Force }; Rename-Item $bak $sd -Force }; Start-Service bits,wuauserv -ErrorAction SilentlyContinue");
                break;
            case @"SystemMaintenance\DISM_SFC":
            case @"Filesystem\Temp":
            case @"SystemRestore\Checkpoint":
            case @"PowerShell\ExecutionPolicy":
            case @"Network\DnsClientCache":
                break;
        }
    }

    private CommandResult RunPs(string script)
        => _runner.Run("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"{script.Replace("\"", "\\\"")}\"");

    private static void EnsureSuccess(CommandResult res, string opName)
    {
        if (res.ExitCode != 0)
            throw new InvalidOperationException($"{opName} exited with code {res.ExitCode}: {res.StdErr} {res.StdOut}");
    }

    private static void CleanSafeTempFiles()
    {
        string tempRoot = Path.GetTempPath();
        DateTime cutoff = DateTime.UtcNow.AddDays(-7);
        foreach (string file in Directory.EnumerateFiles(tempRoot, "*", SearchOption.TopDirectoryOnly))
        {
            if (file.Contains("Shader", StringComparison.OrdinalIgnoreCase) ||
                file.Contains("D3DSCache", StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                    File.Delete(file);
            }
            catch
            {
                // Ignore in-use temp files.
            }
        }
    }
}

public sealed class AppxOperationAdapter : IOperationAdapter
{
    private static readonly HashSet<string> AllowedConsumerBloat = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.BingNews",
        "Microsoft.MicrosoftSolitaireCollection",
        "Clipchamp.Clipchamp"
    };

    private readonly ICommandRunner _runner;

    public AppxOperationAdapter(ICommandRunner runner)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    }

    public bool CanHandle(string opType) => string.Equals(opType, "appx", StringComparison.OrdinalIgnoreCase);

    public CapturedValue ReadState(OperationSpec op)
    {
        string[] requested = ParsePackageNames(op.ValueName);
        ValidateAllowlist(requested);

        CommandResult res = _runner.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"Get-AppxPackage | Select-Object -ExpandProperty Name\"");
        if (res.ExitCode != 0) throw new InvalidOperationException($"Get-AppxPackage failed: {res.StdErr}");

        var present = new List<string>();
        foreach (string pkg in requested)
        {
            if (res.StdOut.Contains(pkg, StringComparison.OrdinalIgnoreCase))
                present.Add(pkg);
        }

        return new CapturedValue
        {
            ExistedBefore = present.Count > 0,
            Value = present.Count > 0 ? string.Join(",", present) : "Absent",
            ValueType = "AppxList",
            VerifiedTargetState = present.Count == 0
        };
    }

    public void ApplyOperation(OperationSpec op)
    {
        string[] requested = ParsePackageNames(op.ValueName);
        ValidateAllowlist(requested);

        foreach (string pkg in requested)
        {
            CommandResult res = _runner.Run("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"Get-AppxPackage -Name '{pkg}' | Remove-AppxPackage -ErrorAction SilentlyContinue\"");
            if (res.ExitCode != 0)
                throw new InvalidOperationException($"Remove-AppxPackage failed for '{pkg}': {res.StdErr}");
        }
    }

    public bool VerifyOperation(OperationSpec op) => ReadState(op).VerifiedTargetState;

    public void RestoreSnapshot(OperationSnapshot opSnap)
    {
        if (!opSnap.ExistedBefore || string.Equals(opSnap.OriginalValue, "Absent", StringComparison.OrdinalIgnoreCase))
            return;

        foreach (string pkg in (opSnap.OriginalValue ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!AllowedConsumerBloat.Contains(pkg.Trim())) continue;
            _runner.Run("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"if (Get-Command winget -ErrorAction SilentlyContinue) {{ winget install --id '{pkg.Trim()}' --silent --accept-package-agreements --accept-source-agreements }}\"");
        }
    }

    private static string[] ParsePackageNames(string raw)
        => (raw ?? string.Empty).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void ValidateAllowlist(string[] packages)
    {
        foreach (string pkg in packages)
        {
            if (!AllowedConsumerBloat.Contains(pkg))
                throw new InvalidOperationException($"Appx safety boundary: '{pkg}' is not in curated consumer bloat allowlist (Store/Runtime protected).");
        }
    }
}

public sealed class WmiAuditOperationAdapter : IOperationAdapter
{
    private readonly ICommandRunner _runner;

    public WmiAuditOperationAdapter(ICommandRunner runner)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    }

    public bool CanHandle(string opType) => string.Equals(opType, "wmi", StringComparison.OrdinalIgnoreCase);

    public CapturedValue ReadState(OperationSpec op)
    {
        CommandResult res = _runner.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"Get-PhysicalDisk | Select-Object FriendlyName,BusType | ConvertTo-Json -Compress\"");
        string val = res.ExitCode == 0 ? res.StdOut.Trim() : "AuditUnavailable";
        return new CapturedValue
        {
            ExistedBefore = res.ExitCode == 0,
            Value = val,
            ValueType = "Json",
            VerifiedTargetState = res.ExitCode == 0
        };
    }

    public void ApplyOperation(OperationSpec op)
    {
        // Audit-only check: preserves Windows disk write-caching policy safely.
        _ = ReadState(op);
    }

    public bool VerifyOperation(OperationSpec op) => ReadState(op).VerifiedTargetState;

    public void RestoreSnapshot(OperationSnapshot opSnap)
    {
        // Audit-only operation does not mutate hardware caching settings.
    }
}
