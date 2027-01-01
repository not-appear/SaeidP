using ServiceLib.Services.Diagnostics;

namespace ServiceLib.Tests.Services.Diagnostics;

/// <summary>
/// SaeidP Sp8: the pure decision logic of the live network radar (no sockets): status classification, the UDP
/// verdict that tells general UDP blocking apart from port-targeted filtering (DNS 53 open, STUN 3478 blocked),
/// the branch it picks, the ladder of each branch and the Persian copy line.
/// </summary>
public class NetworkRadarTest
{
    private static RadarProbe Ok(int ms = 80) => new(RadarStatus.Ok, ms);
    private static RadarProbe Slow(int ms = 1500) => new(RadarStatus.Slow, ms);
    private static RadarProbe Blocked() => new(RadarStatus.Blocked);

    [Test]
    public async Task Classify_BlockedSlowOk()
    {
        await NetworkRadarEvaluator.Classify(false, null).Should().BeEqualTo(RadarStatus.Blocked);
        await NetworkRadarEvaluator.Classify(true, null).Should().BeEqualTo(RadarStatus.Blocked);
        await NetworkRadarEvaluator.Classify(true, 1).Should().BeEqualTo(RadarStatus.Ok);
        await NetworkRadarEvaluator.Classify(true, NetworkRadarEvaluator.OkMaxMs).Should().BeEqualTo(RadarStatus.Ok);
        await NetworkRadarEvaluator.Classify(true, NetworkRadarEvaluator.OkMaxMs + 1).Should().BeEqualTo(RadarStatus.Slow);
    }

    [Test]
    public async Task UdpState_TellsPortTargetedFilteringApart()
    {
        await NetworkRadarEvaluator.ClassifyUdp(Ok(), Ok()).Should().BeEqualTo(UdpState.Ok);
        await NetworkRadarEvaluator.ClassifyUdp(Slow(), Ok()).Should().BeEqualTo(UdpState.Slow);
        await NetworkRadarEvaluator.ClassifyUdp(Ok(), Slow()).Should().BeEqualTo(UdpState.Slow);
        // The December 2026 Iran shape: DNS on 53 answers, STUN on 3478 does not.
        await NetworkRadarEvaluator.ClassifyUdp(Ok(), Blocked()).Should().BeEqualTo(UdpState.Limited);
        await NetworkRadarEvaluator.ClassifyUdp(Slow(), Blocked()).Should().BeEqualTo(UdpState.Limited);
        // Port 53 filtered while other UDP works: open for tunnels.
        await NetworkRadarEvaluator.ClassifyUdp(Blocked(), Ok()).Should().BeEqualTo(UdpState.Ok);
        await NetworkRadarEvaluator.ClassifyUdp(Blocked(), Blocked()).Should().BeEqualTo(UdpState.Blocked);
    }

    [Test]
    public async Task Branch_ChoosesTheLadderSide()
    {
        await NetworkRadarEvaluator.Branch(Ok(), new UdpProbeResult(Ok(), Ok())).Should().BeEqualTo(RadarBranch.UdpHealthy);
        await NetworkRadarEvaluator.Branch(Ok(), new UdpProbeResult(Slow(), Slow())).Should().BeEqualTo(RadarBranch.UdpHealthy);
        await NetworkRadarEvaluator.Branch(Ok(), new UdpProbeResult(Ok(), Blocked())).Should().BeEqualTo(RadarBranch.UdpBlocked);
        await NetworkRadarEvaluator.Branch(Ok(), new UdpProbeResult(Blocked(), Blocked())).Should().BeEqualTo(RadarBranch.UdpBlocked);
        await NetworkRadarEvaluator.Branch(Blocked(), new UdpProbeResult(Ok(), Ok())).Should().BeEqualTo(RadarBranch.TcpHard);
    }

    [Test]
    public async Task Ladder_MatchesEachBranch()
    {
        await NetworkRadarEvaluator.Ladder(RadarBranch.UdpHealthy).SequenceEqual(
            [LadderStep.AetherH3Stun, LadderStep.Hysteria2, LadderStep.WireGuard, LadderStep.RealityTcp]).Should().BeTrue();
        await NetworkRadarEvaluator.Ladder(RadarBranch.UdpBlocked).SequenceEqual(
            [LadderStep.VlessRealityTcpDecoy222, LadderStep.WsGrpcSni, LadderStep.PsiphonCdn, LadderStep.AetherH2]).Should().BeTrue();
        await NetworkRadarEvaluator.Ladder(RadarBranch.TcpHard).SequenceEqual([LadderStep.DnsTunnel]).Should().BeTrue();
        await NetworkRadarEvaluator.AllBranches.Count.Should().BeEqualTo(3);
    }

    [Test]
    public async Task Result_DerivesBranchAndSummaryFromTheSignals()
    {
        var limited = new RadarResult(Ok(), new UdpProbeResult(Ok(), Blocked()), Blocked());
        await limited.Branch.Should().BeEqualTo(RadarBranch.UdpBlocked);
        await limited.Summary.Should().BeEqualTo(RadarSummary.UdpBlockedOrLimited);
        await limited.Ladder.Should().Contain(LadderStep.VlessRealityTcpDecoy222);

        var healthy = new RadarResult(Ok(), new UdpProbeResult(Ok(), Ok()), Ok());
        await healthy.Summary.Should().BeEqualTo(RadarSummary.UdpOk);

        var hard = new RadarResult(Blocked(), new UdpProbeResult(Ok(), Ok()), Blocked());
        await hard.Summary.Should().BeEqualTo(RadarSummary.TcpHard);
        await hard.Ladder.Count.Should().BeEqualTo(1);

        // UDP latency is the fastest answered probe.
        await healthy.Udp.LatencyMs.Should().BeEqualTo(80);
    }

    [Test]
    public async Task Text_SignalsSummaryAndCopyLineExplainPortFiltering()
    {
        var limited = new RadarResult(Ok(120), new UdpProbeResult(Ok(40), Blocked()), Blocked());
        var signals = NetworkRadarText.SignalsFa(limited);
        await signals.Should().Contain("TCP 443: سالم");
        await signals.Should().Contain("محدود (فیلتر هدفمند پورت)");
        await signals.Should().Contain("DNS 53: سالم");
        await signals.Should().Contain("STUN 3478: مسدود");
        await signals.Should().Contain("IPv6: مسدود");
        await NetworkRadarText.SummaryLineFa(limited.Branch).Should().Contain("Reality TCP");
        await NetworkRadarText.SummaryLineFa(RadarBranch.UdpHealthy).Should().Contain("Aether H3");
        await NetworkRadarText.SummaryLineFa(RadarBranch.TcpHard).Should().Contain("WhiteDNS");

        var copy = NetworkRadarText.CopyText(limited, new DateTime(2027, 1, 1, 22, 45, 0));
        await copy.Should().Contain("SaeidP • رادار شبکه");
        await copy.Should().Contain("2027-01-01 22:45");
        await copy.Should().Contain("شاخهٔ UDP محدود/مسدود");
        await copy.Should().Contain("VLESS Reality TCP + Decoy222");
        await copy.Should().Contain("120 میلی‌ثانیه");
        await copy.Should().Contain("40 میلی‌ثانیه");
    }

    [Test]
    public async Task LadderText_IsInReadingOrder()
    {
        var line = NetworkRadarText.LadderFa(RadarBranch.UdpHealthy);
        await line.Should().BeEqualTo("Aether H3 + STUN ← Hysteria2 ← WireGuard ← Reality TCP");
        await NetworkRadarText.LadderFa(RadarBranch.TcpHard).Should().Contain("تونل DNS");
    }
}
