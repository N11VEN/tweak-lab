using System;
using System.Text.RegularExpressions;
using TweakLab.SafetyEngine;

namespace TweakLab.Core.Execution.Adapters;

public sealed class NetshOperationAdapter : IOperationAdapter
{
    private static readonly Regex AutoTuningRegex = new(@"(?:Receive Window Auto-Tuning Level|Уровень автонастройки окна получения)\s*:\s*(\S+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly ICommandRunner _runner;

    public NetshOperationAdapter(ICommandRunner runner)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    }

    public bool CanHandle(string opType) => string.Equals(opType, "netsh", StringComparison.OrdinalIgnoreCase);

    public CapturedValue ReadState(OperationSpec op)
    {
        string path = op.TargetPath ?? string.Empty;
        if (path.Equals(@"netsh\int\tcp\global", StringComparison.OrdinalIgnoreCase))
        {
            CommandResult res = _runner.Run("netsh.exe", "int tcp show global");
            if (res.ExitCode != 0) throw new InvalidOperationException($"netsh int tcp show global failed: {res.StdErr}");
            Match m = AutoTuningRegex.Match(res.StdOut);
            string level = m.Success ? m.Groups[1].Value.Trim().ToLowerInvariant() : "normal";
            return new CapturedValue
            {
                ExistedBefore = true,
                Value = level,
                ValueType = "String",
                VerifiedTargetState = string.Equals(level, op.TargetValue, StringComparison.OrdinalIgnoreCase)
            };
        }

        if (path.Equals(@"NetAdapter\DNS", StringComparison.OrdinalIgnoreCase))
        {
            CommandResult res = _runner.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"Get-DnsClientServerAddress -AddressFamily IPv4 | Where-Object { $_.ServerAddresses.Count -gt 0 } | Select-Object InterfaceIndex,ServerAddresses | ConvertTo-Json -Compress\"");
            string current = res.ExitCode == 0 ? res.StdOut.Trim() : string.Empty;
            bool isCloudflare = current.Contains("1.1.1.1", StringComparison.Ordinal);
            return new CapturedValue
            {
                ExistedBefore = !string.IsNullOrWhiteSpace(current),
                Value = string.IsNullOrWhiteSpace(current) ? "DHCP" : current,
                ValueType = "Json",
                VerifiedTargetState = isCloudflare
            };
        }

        throw new NotSupportedException($"Unsupported netsh operation path: '{path}'.");
    }

    public void ApplyOperation(OperationSpec op)
    {
        string path = op.TargetPath ?? string.Empty;
        if (path.Equals(@"netsh\int\tcp\global", StringComparison.OrdinalIgnoreCase))
        {
            string target = (op.TargetValue ?? "normal").Trim().ToLowerInvariant();
            CommandResult res = _runner.Run("netsh.exe", $"int tcp set global autotuninglevel={target}");
            if (res.ExitCode != 0) throw new InvalidOperationException($"netsh set autotuninglevel failed: {res.StdErr}");
            return;
        }

        if (path.Equals(@"NetAdapter\DNS", StringComparison.OrdinalIgnoreCase))
        {
            CommandResult setDns = _runner.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"Get-NetAdapter | Where-Object Status -eq 'Up' | ForEach-Object { Set-DnsClientServerAddress -InterfaceIndex $_.InterfaceIndex -ServerAddresses ('1.1.1.1','1.0.0.1') }\"");
            if (setDns.ExitCode != 0) throw new InvalidOperationException($"Set-DnsClientServerAddress failed: {setDns.StdErr}");
            CommandResult doh = _runner.Run("netsh.exe", "dns add encryption server=1.1.1.1 dohtemplate=https://cloudflare-dns.com/dns-query autoupgrade=yes udpfallback=no");
            if (doh.ExitCode != 0) throw new InvalidOperationException($"netsh dns add encryption failed: {doh.StdErr}");
            return;
        }

        throw new NotSupportedException($"Unsupported netsh operation path: '{path}'.");
    }

    public bool VerifyOperation(OperationSpec op) => ReadState(op).VerifiedTargetState;

    public void RestoreSnapshot(OperationSnapshot opSnap)
    {
        string path = opSnap.TargetPath ?? string.Empty;
        if (path.Equals(@"netsh\int\tcp\global", StringComparison.OrdinalIgnoreCase))
        {
            string orig = string.IsNullOrWhiteSpace(opSnap.OriginalValue) ? "normal" : opSnap.OriginalValue;
            CommandResult res = _runner.Run("netsh.exe", $"int tcp set global autotuninglevel={orig}");
            if (res.ExitCode != 0) throw new InvalidOperationException($"netsh restore failed: {res.StdErr}");
            return;
        }

        if (path.Equals(@"NetAdapter\DNS", StringComparison.OrdinalIgnoreCase))
        {
            CommandResult reset = _runner.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"Get-NetAdapter | Where-Object Status -eq 'Up' | ForEach-Object { Set-DnsClientServerAddress -InterfaceIndex $_.InterfaceIndex -ResetServerAddresses }\"");
            if (reset.ExitCode != 0) throw new InvalidOperationException($"Reset DNS failed: {reset.StdErr}");
            _runner.Run("netsh.exe", "dns delete encryption server=1.1.1.1");
            return;
        }

        throw new NotSupportedException($"Unsupported netsh rollback path: '{path}'.");
    }
}
