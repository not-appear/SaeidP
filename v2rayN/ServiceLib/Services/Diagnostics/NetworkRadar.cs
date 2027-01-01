using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace ServiceLib.Services.Diagnostics;

// SaeidP Sp8: the live network radar of Diagnostics — the Windows twin of SaeidPG 2.4.9-Spg14 NetworkRadar.kt.
// One click measures three signals in parallel with a short timeout: TCP 443, UDP (a minimal DNS-over-UDP query
// to 1.1.1.1:53 and a STUN Binding Request to stun.cloudflare.com:3478) and IPv6 reachability. Every probe is a
// minimal packet to a standard public test endpoint — never an account, a private server or any of the user's
// services. The pure decision logic is unit-tested with synthetic probes only.

/// <summary>One measured signal's status.</summary>
public enum RadarStatus
{
    Ok,
    Slow,
    Blocked,
}

/// <summary>UDP is either fully open, port-filtered (DNS 53 open, STUN/other ports blocked), slow or blocked.</summary>
public enum UdpState
{
    Ok,
    Slow,
    Limited,
    Blocked,
}

/// <summary>Which side of the dual-branch ladder the radar recommends for this network.</summary>
public enum RadarBranch
{
    UdpHealthy,
    UdpBlocked,
    TcpHard,
}

/// <summary>The one-line practical verdict shown under the radar signals.</summary>
public enum RadarSummary
{
    UdpOk,
    UdpBlockedOrLimited,
    TcpHard,
}

/// <summary>One step of the recommended protocol ladder.</summary>
public enum LadderStep
{
    AetherH3Stun,
    Hysteria2,
    WireGuard,
    RealityTcp,
    VlessRealityTcpDecoy222,
    WsGrpcSni,
    PsiphonCdn,
    AetherH2,
    DnsTunnel,
}

/// <summary>One measured signal: its status and latency in milliseconds when it answered.</summary>
public sealed record RadarProbe(RadarStatus Status, int? LatencyMs = null)
{
    public bool Reachable => Status != RadarStatus.Blocked;
}

/// <summary>UDP detail: DNS-over-UDP to 1.1.1.1:53 and a STUN Binding Request to stun.cloudflare.com:3478.</summary>
public sealed record UdpProbeResult(RadarProbe Dns, RadarProbe Stun)
{
    public UdpState State => NetworkRadarEvaluator.ClassifyUdp(Dns, Stun);

    public int? LatencyMs
    {
        get
        {
            var values = new[] { Dns.LatencyMs, Stun.LatencyMs }.Where(v => v.HasValue).Select(v => v!.Value).ToList();
            return values.Count == 0 ? null : values.Min();
        }
    }
}

/// <summary>The full radar reading; branch, summary and ladder are derived from the three signals.</summary>
public sealed record RadarResult(RadarProbe Tcp443, UdpProbeResult Udp, RadarProbe Ipv6)
{
    public RadarBranch Branch => NetworkRadarEvaluator.Branch(Tcp443, Udp);

    public RadarSummary Summary => NetworkRadarEvaluator.Summary(Branch);

    public List<LadderStep> Ladder => NetworkRadarEvaluator.Ladder(Branch);
}

/// <summary>Pure decision logic of the radar — no sockets, no clock, fully unit-tested.</summary>
public static class NetworkRadarEvaluator
{
    /// <summary>At or under this latency a completed probe is healthy; above it, slow.</summary>
    public const int OkMaxMs = 1000;

    /// <summary>Classifies a completed probe: unreachable is blocked, at most <see cref="OkMaxMs" /> is OK, otherwise slow.</summary>
    public static RadarStatus Classify(bool reachable, int? latencyMs) => !reachable || latencyMs == null
        ? RadarStatus.Blocked
        : latencyMs.Value <= OkMaxMs
            ? RadarStatus.Ok
            : RadarStatus.Slow;

    /// <summary>
    /// UDP verdict:
    /// - DNS-over-UDP 53 and STUN 3478 both answer → OK (or SLOW when either was slow).
    /// - DNS 53 answers while STUN/non-53 is blocked → LIMITED: port-targeted UDP filtering, the exact shape of the
    ///   December 2026 Iran UDP disruption.
    /// - DNS 53 blocked while STUN answers → OPEN for tunnels (general UDP works; port 53 is filtered separately).
    /// - neither answers → BLOCKED.
    /// </summary>
    public static UdpState ClassifyUdp(RadarProbe dns, RadarProbe stun)
    {
        var dnsOk = dns.Reachable;
        var stunOk = stun.Reachable;
        if (dnsOk && stunOk)
        {
            return dns.Status == RadarStatus.Slow || stun.Status == RadarStatus.Slow ? UdpState.Slow : UdpState.Ok;
        }
        if (dnsOk)
        {
            return UdpState.Limited;
        }
        if (stunOk)
        {
            return stun.Status == RadarStatus.Slow ? UdpState.Slow : UdpState.Ok;
        }
        return UdpState.Blocked;
    }

    /// <summary>If even TCP 443 is blocked the direct path is very limited and the DNS tunnel branch wins.</summary>
    public static RadarBranch Branch(RadarProbe tcp, UdpProbeResult udp)
    {
        if (tcp.Status == RadarStatus.Blocked)
        {
            return RadarBranch.TcpHard;
        }
        var state = udp.State;
        return state == UdpState.Ok || state == UdpState.Slow ? RadarBranch.UdpHealthy : RadarBranch.UdpBlocked;
    }

    public static RadarSummary Summary(RadarBranch branch) => branch switch
    {
        RadarBranch.UdpHealthy => RadarSummary.UdpOk,
        RadarBranch.UdpBlocked => RadarSummary.UdpBlockedOrLimited,
        _ => RadarSummary.TcpHard,
    };

    public static List<LadderStep> Ladder(RadarBranch branch) => branch switch
    {
        RadarBranch.UdpHealthy =>
        [
            LadderStep.AetherH3Stun,
            LadderStep.Hysteria2,
            LadderStep.WireGuard,
            LadderStep.RealityTcp,
        ],
        RadarBranch.UdpBlocked =>
        [
            LadderStep.VlessRealityTcpDecoy222,
            LadderStep.WsGrpcSni,
            LadderStep.PsiphonCdn,
            LadderStep.AetherH2,
        ],
        _ =>
        [
            LadderStep.DnsTunnel,
        ],
    };

    /// <summary>Every branch in display order, for the offline survival pack.</summary>
    public static readonly IReadOnlyList<RadarBranch> AllBranches =
    [
        RadarBranch.UdpHealthy,
        RadarBranch.UdpBlocked,
        RadarBranch.TcpHard,
    ];
}

/// <summary>Persian wording of the radar's pure values (shared by the Diagnostics card and the copy line).</summary>
public static class NetworkRadarText
{
    public static string StatusFa(RadarStatus status) => status switch
    {
        RadarStatus.Ok => "سالم",
        RadarStatus.Slow => "کُند",
        _ => "مسدود",
    };

    public static string UdpStateFa(UdpState state) => state switch
    {
        UdpState.Ok => "سالم",
        UdpState.Slow => "کُند",
        UdpState.Limited => "محدود (فیلتر هدفمند پورت)",
        _ => "مسدود",
    };

    public static string BranchFa(RadarBranch branch) => branch switch
    {
        RadarBranch.UdpHealthy => "شاخهٔ UDP سالم",
        RadarBranch.UdpBlocked => "شاخهٔ UDP محدود/مسدود",
        _ => "شاخهٔ TCP هم سخت",
    };

    public static string StepFa(LadderStep step) => step switch
    {
        LadderStep.AetherH3Stun => "Aether H3 + STUN",
        LadderStep.Hysteria2 => "Hysteria2",
        LadderStep.WireGuard => "WireGuard",
        LadderStep.RealityTcp => "Reality TCP",
        LadderStep.VlessRealityTcpDecoy222 => "VLESS Reality TCP + Decoy222",
        LadderStep.WsGrpcSni => "WS/gRPC + SNI وایت‌لیست",
        LadderStep.PsiphonCdn => "Psiphon CDN",
        LadderStep.AetherH2 => "Aether H2",
        _ => "تونل DNS (WhiteDNS / Unbar)",
    };

    public static string SummaryLineFa(RadarBranch branch) => branch switch
    {
        RadarBranch.UdpHealthy => "UDP و TCP هر دو سالم‌اند — Aether H3 / Hysteria2 / Reality همگی مناسب‌اند.",
        RadarBranch.UdpBlocked => "UDP مسدود/محدود است — فعلاً Hysteria2 / WireGuard / Aether H3 را نزن؛ برو سراغ Reality TCP یا WS/TLS.",
        _ => "مسیر مستقیم خیلی محدود است — تونل DNS (WhiteDNS / Unbar) را امتحان کن.",
    };

    public static string LadderFa(RadarBranch branch) => string.Join(" ← ", NetworkRadarEvaluator.Ladder(branch).Select(StepFa));

    private static string Latency(int? ms) => ms.HasValue ? $" ({ms.Value} میلی‌ثانیه)" : string.Empty;

    /// <summary>One line per signal, e.g. "TCP 443: سالم (120 میلی‌ثانیه)".</summary>
    public static string SignalsFa(RadarResult result)
    {
        var udp = result.Udp;
        var line =
            $"TCP 443: {StatusFa(result.Tcp443.Status)}{Latency(result.Tcp443.LatencyMs)}"
            + $" · UDP: {UdpStateFa(udp.State)}"
            + $" · DNS 53: {StatusFa(udp.Dns.Status)} · STUN 3478: {StatusFa(udp.Stun.Status)}"
            + $" · IPv6: {StatusFa(result.Ipv6.Status)}";
        return line;
    }

    /// <summary>The short copyable status of the radar (a few lines, ready to send to Picki).</summary>
    public static string CopyText(RadarResult result, DateTime localNow)
    {
        var udp = result.Udp;
        return string.Join(Environment.NewLine,
            $"SaeidP • رادار شبکه — {localNow:yyyy-MM-dd HH:mm}",
            $"TCP 443: {StatusFa(result.Tcp443.Status)}{Latency(result.Tcp443.LatencyMs)}",
            $"UDP: {UdpStateFa(udp.State)} — DNS 53: {StatusFa(udp.Dns.Status)}{Latency(udp.Dns.LatencyMs)} · STUN 3478: {StatusFa(udp.Stun.Status)}{Latency(udp.Stun.LatencyMs)}",
            $"IPv6: {StatusFa(result.Ipv6.Status)}",
            $"شاخه: {BranchFa(result.Branch)}",
            $"ترتیب پیشنهادی: {LadderFa(result.Branch)}");
    }
}

/// <summary>
/// The live radar. All three probes run in parallel with a short timeout (~2.5 s each), so a scan finishes in about
/// three seconds even when the network drops every packet.
/// </summary>
public static class NetworkRadar
{
    public const int TcpTimeoutMs = 2500;
    public const int UdpTimeoutMs = 2500;
    public const int Ipv6TimeoutMs = 2500;
    private const int SecondTcpTimeoutMs = 1500;
    private const int StunResolveTimeoutMs = 1500;

    public const string TcpHost = "1.1.1.1";
    public const int TcpPort = 443;
    public const string TcpHostFallback = "8.8.8.8";
    public const string UdpDnsHost = "1.1.1.1";
    public const int UdpDnsPort = 53;
    public const string StunHost = "stun.cloudflare.com";
    public const string StunFallbackIp = "162.159.200.1";
    public const int StunPort = 3478;
    public const string Ipv6TestAddress = "2606:4700:4700::1111";
    public const int Ipv6TestPort = 443;

    /// <summary>Minimal DNS A query for www.google.com, id 0x1234, RD set.</summary>
    private static ReadOnlySpan<byte> DnsQuery =>
    [
        0x12, 0x34, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00,
        3, (byte)'w', (byte)'w', (byte)'w',
        6, (byte)'g', (byte)'o', (byte)'o', (byte)'g', (byte)'l', (byte)'e',
        3, (byte)'c', (byte)'o', (byte)'m',
        0x00, 0x00, 0x01, 0x00, 0x01,
    ];

    /// <summary>Measures TCP 443, UDP (DNS 53 + STUN 3478) and IPv6 in parallel.</summary>
    public static async Task<RadarResult> ProbeAsync(CancellationToken ct = default)
    {
        var tcpTask = MeasureTcp443Async(ct);
        var udpTask = MeasureUdpAsync(ct);
        var ipv6Task = MeasureIpv6Async(ct);
        await Task.WhenAll(tcpTask, udpTask, ipv6Task).ConfigureAwait(false);
        return new RadarResult(await tcpTask.ConfigureAwait(false), await udpTask.ConfigureAwait(false), await ipv6Task.ConfigureAwait(false));
    }

    private static async Task<RadarProbe> TcpAttemptAsync(string host, int port, int timeoutMs, CancellationToken ct)
    {
        var started = Environment.TickCount64;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            await socket.ConnectAsync(IPAddress.Parse(host), port, timeout.Token).ConfigureAwait(false);
            var latency = (int)Math.Clamp(Environment.TickCount64 - started, 0, int.MaxValue);
            return new RadarProbe(NetworkRadarEvaluator.Classify(true, latency), latency);
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            return new RadarProbe(RadarStatus.Blocked);
        }
    }

    private static async Task<RadarProbe> MeasureTcp443Async(CancellationToken ct)
    {
        var first = await TcpAttemptAsync(TcpHost, TcpPort, TcpTimeoutMs, ct).ConfigureAwait(false);
        if (first.Reachable)
        {
            return first;
        }
        // One standard fallback endpoint, only when the first was blocked.
        return await TcpAttemptAsync(TcpHostFallback, TcpPort, SecondTcpTimeoutMs, ct).ConfigureAwait(false);
    }

    private static async Task<UdpProbeResult> MeasureUdpAsync(CancellationToken ct)
    {
        var dnsTask = DnsProbeAsync(ct);
        var stunTask = StunProbeAsync(ct);
        await Task.WhenAll(dnsTask, stunTask).ConfigureAwait(false);
        return new UdpProbeResult(await dnsTask.ConfigureAwait(false), await stunTask.ConfigureAwait(false));
    }

    private static async Task<RadarProbe> DnsProbeAsync(CancellationToken ct)
    {
        var started = Environment.TickCount64;
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(IPAddress.Parse(UdpDnsHost), UdpDnsPort);
            await socket.SendAsync(DnsQuery.ToArray(), SocketFlags.None, ct).ConfigureAwait(false);
            var buffer = new byte[512];
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(UdpTimeoutMs);
            var length = await socket.ReceiveAsync(buffer, SocketFlags.None, timeout.Token).ConfigureAwait(false);
            var valid = length >= 12 && buffer[0] == 0x12 && buffer[1] == 0x34 && (buffer[2] & 0x80) != 0;
            var latency = (int)Math.Clamp(Environment.TickCount64 - started, 0, int.MaxValue);
            return valid ? new RadarProbe(NetworkRadarEvaluator.Classify(true, latency), latency) : new RadarProbe(RadarStatus.Blocked);
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            return new RadarProbe(RadarStatus.Blocked);
        }
    }

    private static async Task<RadarProbe> StunProbeAsync(CancellationToken ct)
    {
        var started = Environment.TickCount64;
        try
        {
            var target = await ResolveStunTargetAsync(ct).ConfigureAwait(false);
            var transaction = RandomNumberGenerator.GetBytes(12);
            var request = new byte[20];
            request[0] = 0x00;
            request[1] = 0x01; // Binding Request
            request[4] = 0x21;
            request[5] = 0x12;
            request[6] = 0xA4;
            request[7] = 0x42;
            transaction.CopyTo(request, 8);

            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(target, StunPort);
            await socket.SendAsync(request, SocketFlags.None, ct).ConfigureAwait(false);
            var buffer = new byte[512];
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(UdpTimeoutMs);
            var length = await socket.ReceiveAsync(buffer, SocketFlags.None, timeout.Token).ConfigureAwait(false);
            var valid = length >= 20 && buffer[4] == 0x21 && buffer[5] == 0x12 && buffer[6] == 0xA4 && buffer[7] == 0x42;
            for (var i = 8; valid && i < 20; i++)
            {
                valid = buffer[i] == transaction[i - 8];
            }
            var latency = (int)Math.Clamp(Environment.TickCount64 - started, 0, int.MaxValue);
            return valid ? new RadarProbe(NetworkRadarEvaluator.Classify(true, latency), latency) : new RadarProbe(RadarStatus.Blocked);
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            return new RadarProbe(RadarStatus.Blocked);
        }
    }

    /// <summary>
    /// Resolves the STUN host with a short cap; if the system resolver cannot answer (a filtered DNS is exactly the
    /// situation this radar diagnoses) the well-known Cloudflare STUN anycast address is used directly.
    /// </summary>
    private static async Task<IPAddress> ResolveStunTargetAsync(CancellationToken ct)
    {
        try
        {
            var resolve = Dns.GetHostAddressesAsync(StunHost, ct);
            var finished = await Task.WhenAny(resolve, Task.Delay(StunResolveTimeoutMs, ct)).ConfigureAwait(false);
            if (finished == resolve)
            {
                var addresses = await resolve.ConfigureAwait(false);
                var v4 = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (v4 != null)
                {
                    return v4;
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException)
        {
            // fall through to the fixed address
        }
        return IPAddress.Parse(StunFallbackIp);
    }

    private static bool HasGlobalIpv6()
    {
        try
        {
            foreach (var iface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (iface.OperationalStatus != OperationalStatus.Up || iface.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }
                foreach (var unicast in iface.GetIPProperties().UnicastAddresses)
                {
                    var address = unicast.Address;
                    if (address.AddressFamily != AddressFamily.InterNetworkV6)
                    {
                        continue;
                    }
                    if (!IPAddress.IsLoopback(address) && !address.IsIPv6LinkLocal && !address.IsIPv6SiteLocal && !address.IsIPv6Multicast && !address.Equals(IPAddress.IPv6Any))
                    {
                        return true;
                    }
                }
            }
        }
        catch
        {
            return false;
        }
        return false;
    }

    private static async Task<RadarProbe> MeasureIpv6Async(CancellationToken ct)
    {
        if (!HasGlobalIpv6())
        {
            return new RadarProbe(RadarStatus.Blocked);
        }
        var started = Environment.TickCount64;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Ipv6TimeoutMs);
        try
        {
            using var socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            await socket.ConnectAsync(IPAddress.Parse(Ipv6TestAddress), Ipv6TestPort, timeout.Token).ConfigureAwait(false);
            var latency = (int)Math.Clamp(Environment.TickCount64 - started, 0, int.MaxValue);
            return new RadarProbe(NetworkRadarEvaluator.Classify(true, latency), latency);
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            return new RadarProbe(RadarStatus.Blocked);
        }
    }
}
