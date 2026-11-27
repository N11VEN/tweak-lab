# PROJECT: TWEAK LAB — Network Quality Probe (RTT, Jitter RFC 3550, Packet Loss)
# Measures ICMP ping (with fallback TCP connect latency if ICMP is blocked in sandbox/firewall).

param(
    [string]$TargetHost = "",
    [int]$Count = 20,
    [int]$IntervalMs = 100,
    [int]$TimeoutMs = 1500,
    [int]$TcpFallbackPort = 443
)

$ErrorActionPreference = "Stop"

function Resolve-DefaultGateway {
    try {
        $routes = Get-NetRoute -DestinationPrefix "0.0.0.0/0" -ErrorAction Stop | Sort-Object RouteMetric
        if ($routes -and $routes[0].NextHop -and $routes[0].NextHop -ne "0.0.0.0") {
            return $routes[0].NextHop
        }
    } catch {}
    return "127.0.0.1"
}

if (-not $TargetHost) {
    $TargetHost = Resolve-DefaultGateway
}

$rtts = [System.Collections.Generic.List[double]]::new()
$lost = 0
$mode = "icmp"
$ping = [System.Net.NetworkInformation.Ping]::new()

try {
    for ($i = 0; $i -lt $Count; $i++) {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        try {
            $reply = $ping.Send($TargetHost, $TimeoutMs)
            $sw.Stop()
            if ($reply.Status -eq [System.Net.NetworkInformation.IPStatus]::Success) {
                $ms = if ($reply.RoundtripTime -gt 0) { [double]$reply.RoundtripTime } else { [math]::Round($sw.Elapsed.TotalMilliseconds, 3) }
                $rtts.Add($ms)
            } else {
                $lost++
                if ($i -eq 0 -and $reply.Status -eq [System.Net.NetworkInformation.IPStatus]::DestinationHostUnreachable -or $reply.Status -eq [System.Net.NetworkInformation.IPStatus]::Unknown) {
                    $mode = "icmp_blocked"
                    break
                }
            }
        } catch {
            $sw.Stop()
            $lost++
            if ($i -eq 0) {
                $mode = "icmp_blocked"
                break
            }
        }
        if ($i -lt ($Count - 1) -and $IntervalMs -gt 0) { Start-Sleep -Milliseconds $IntervalMs }
    }
} finally {
    $ping.Dispose()
}

if ($mode -eq "icmp_blocked") {
    $rtts.Clear()
    $lost = 0
    $mode = "tcp_connect"
    for ($i = 0; $i -lt $Count; $i++) {
        $tcp = [System.Net.Sockets.TcpClient]::new()
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        try {
            $iar = $tcp.BeginConnect($TargetHost, $TcpFallbackPort, $null, $null)
            if ($iar.AsyncWaitHandle.WaitOne($TimeoutMs, $false)) {
                $tcp.EndConnect($iar)
                $sw.Stop()
                $rtts.Add([math]::Round($sw.Elapsed.TotalMilliseconds, 3))
            } else {
                $sw.Stop()
                $lost++
            }
        } catch {
            $sw.Stop()
            $lost++
        } finally {
            $tcp.Dispose()
        }
        if ($i -lt ($Count - 1) -and $IntervalMs -gt 0) { Start-Sleep -Milliseconds $IntervalMs }
    }
}

$received = $rtts.Count
$lossPct  = if ($Count -gt 0) { [math]::Round(($lost * 100.0) / $Count, 2) } else { 100.0 }

if ($received -eq 0) {
    [ordered]@{
        status          = "unreachable_or_blocked"
        target_host     = $TargetHost
        probe_mode      = $mode
        sent            = $Count
        received        = 0
        packet_loss_pct = 100.0
    } | ConvertTo-Json -Depth 4
    exit 0
}

$sorted = $rtts.ToArray()
[Array]::Sort($sorted)
$mean = ($sorted | Measure-Object -Average).Average

# RFC 3550 smoothed interarrival jitter
$jitter = 0.0
for ($i = 1; $i -lt $rtts.Count; $i++) {
    $d = [math]::Abs($rtts[$i] - $rtts[$i - 1])
    $jitter = $jitter + (($d - $jitter) / 16.0)
}

$sumSq = 0.0
foreach ($v in $sorted) { $sumSq += [math]::Pow(($v - $mean), 2) }
$stdDev = if ($received -gt 1) { [math]::Sqrt($sumSq / ($received - 1)) } else { 0.0 }
$p95Idx = [math]::Min($received - 1, [int][math]::Floor(0.95 * ($received - 1)))
$medIdx = [int][math]::Floor(0.50 * ($received - 1))

[ordered]@{
    status          = "ok"
    target_host     = $TargetHost
    probe_mode      = $mode
    sent            = $Count
    received        = $received
    packet_loss_pct = $lossPct
    min_ms          = [math]::Round($sorted[0], 3)
    avg_ms          = [math]::Round($mean, 3)
    median_ms       = [math]::Round($sorted[$medIdx], 3)
    p95_ms          = [math]::Round($sorted[$p95Idx], 3)
    max_ms          = [math]::Round($sorted[$received - 1], 3)
    jitter_rfc3550_ms = [math]::Round($jitter, 3)
    stddev_ms       = [math]::Round($stdDev, 3)
} | ConvertTo-Json -Depth 4
exit 0
