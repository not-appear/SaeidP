using ServiceLib.Services.NetPresets;

namespace ServiceLib.Tests.Services.CleanIp;

/// <summary>
/// SaeidP Sp7: the ▾ preset catalog of the Windows Aether editor (and the Cloudflare dialMode decoy domain) — the
/// curated values the menu offers, the bundled fallback when the live presets are missing, and that every value
/// parses as the Aether option it feeds.
/// </summary>
public class AetherPresetCatalogTests
{
    private static IReadOnlyList<AetherPresetPick> Picks(string kind) =>
        AetherPresetCatalog.PicksFor(kind, NetworkPresets.Fallback());

    [Test]
    public async Task EveryKindOffersPicks()
    {
        foreach (var kind in new[]
                 {
                     AetherPresetCatalog.CdnIps, AetherPresetCatalog.Sni, AetherPresetCatalog.Decoy, AetherPresetCatalog.Dns,
                     AetherPresetCatalog.ExitLoc, AetherPresetCatalog.FragmentSize, AetherPresetCatalog.FragmentDelay,
                     AetherPresetCatalog.Endpoint,
                 })
        {
            await Picks(kind).Count.Should().BeGreaterThan(0).Because(kind);
        }
        await AetherPresetCatalog.PicksFor("no-such-kind", NetworkPresets.Fallback()).Count.Should().BeEqualTo(0);
    }

    [Test]
    public async Task CdnIpsOffersTheCuratedCloudflareEdges()
    {
        var values = Picks(AetherPresetCatalog.CdnIps).Select(pick => pick.Value).ToList();
        await values.Should().Contain("188.114.99.0");
        await values.Should().Contain("104.16.0.1");
        await values.Should().Contain("162.159.0.1");
        await values.Should().Contain("188.114.99.0,104.16.0.1,162.159.0.1");
        // The presets' own default IPv4 joins the list when it is another address.
        var doc = NetworkPresets.Fallback();
        doc.DefaultIpv4 = "203.0.113.7";
        var picks = AetherPresetCatalog.PicksFor(AetherPresetCatalog.CdnIps, doc);
        await picks.Select(pick => pick.Value).Should().Contain("203.0.113.7");
        // ...and is not listed twice when it is one of the curated ones.
        await Picks(AetherPresetCatalog.CdnIps).Count(pick => pick.Value == "188.114.99.0").Should().BeEqualTo(1);
    }

    [Test]
    public async Task SniAndDecoyOfferThePlannedDec2026Names()
    {
        var planned = new[] { "chatgpt.com", "speed.cloudflare.com", "ws.chatgpt.com", "tcr9i.chat.openai.com", "npmjs.com" };
        var snis = Picks(AetherPresetCatalog.Sni);
        var decoys = Picks(AetherPresetCatalog.Decoy);
        foreach (var name in planned)
        {
            await snis.Select(pick => pick.Value).Should().Contain(name);
            await decoys.Select(pick => pick.Value).Should().Contain(name);
            // The decoy menu names the dialMode it produces, Decoy222.auto.<domain>, and puts the domain in the field.
            await decoys.Any(pick => pick.Label == $"Decoy222.auto.{name}" && pick.Value == name).Should().BeTrue();
        }
        await decoys.Select(pick => pick.Label).Should().Contain("Decoy222.auto.chatgpt.com");
    }

    [Test]
    public async Task LivePresetsLeadAndTheBundledOnesBackThemUp()
    {
        var liveFirst = AetherPresetCatalog.DomainPicks(["live.example.com", "shared.example.com"], ["shared.example.com", "other.example.com"]);
        await string.Join(",", liveFirst).Should().BeEqualTo("live.example.com,shared.example.com,other.example.com");
        // An empty live list (an old or broken presets document) still gets every bundled name.
        var fromEmpty = AetherPresetCatalog.PicksFor(AetherPresetCatalog.Sni, new NetworkPresetsDocument());
        await fromEmpty.Select(pick => pick.Value).Should().Contain("chatgpt.com");
        await fromEmpty.Select(pick => pick.Value).Should().Contain("npmjs.com");
    }

    [Test]
    public async Task EveryPickParsesAsTheOptionItFeeds()
    {
        foreach (var pick in Picks(AetherPresetCatalog.CdnIps))
        {
            await AetherPresetCatalog.IsValidIpv4List(pick.Value).Should().BeTrue().Because($"cdn_ips: {pick.Value}");
        }
        foreach (var pick in Picks(AetherPresetCatalog.Dns))
        {
            await AetherPresetCatalog.IsValidResolverList(pick.Value).Should().BeTrue().Because($"dns: {pick.Value}");
        }
        foreach (var pick in Picks(AetherPresetCatalog.ExitLoc))
        {
            await AetherPresetCatalog.IsValidExitLocSpec(pick.Value).Should().BeTrue().Because($"exit_loc: {pick.Value}");
        }
        foreach (var pick in Picks(AetherPresetCatalog.FragmentSize))
        {
            await (AetherRange.Parse(pick.Value, AetherRange.FragmentSize) != null).Should().BeTrue().Because($"fragment_size: {pick.Value}");
        }
        foreach (var pick in Picks(AetherPresetCatalog.FragmentDelay))
        {
            await (AetherRange.Parse(pick.Value, AetherRange.FragmentDelay) != null).Should().BeTrue().Because($"fragment_delay: {pick.Value}");
        }
        foreach (var pick in Picks(AetherPresetCatalog.Endpoint))
        {
            await AetherPresetCatalog.IsValidEndpoint(pick.Value).Should().BeTrue().Because($"endpoint: {pick.Value}");
        }
        foreach (var pick in Picks(AetherPresetCatalog.Sni))
        {
            await (AetherFmt.MasqueSniOf(pick.Value) != null).Should().BeTrue().Because($"sni: {pick.Value}");
        }
        foreach (var pick in Picks(AetherPresetCatalog.Decoy))
        {
            await CfDialModePreset.IsValidDecoyDomain(pick.Value).Should().BeTrue().Because($"decoy: {pick.Value}");
            await CfDialModePreset.DecoyDialMode(pick.Value).Should().BeEqualTo(pick.Label);
        }
    }

    [Test]
    public async Task ValidatorsAcceptGoodAndRefuseBadValues()
    {
        await AetherPresetCatalog.IsValidIpv4List("188.114.99.0, 104.16.0.1").Should().BeTrue();
        await AetherPresetCatalog.IsValidIpv4List("188.114.99.0, not-an-ip").Should().BeFalse();
        await AetherPresetCatalog.IsValidIpv4List("  ").Should().BeFalse();

        await AetherPresetCatalog.IsValidResolverList("1.1.1.1,1.0.0.1").Should().BeTrue();
        await AetherPresetCatalog.IsValidResolverList("1.1.1.1:53,2606:4700:4700::1111").Should().BeTrue();
        await AetherPresetCatalog.IsValidResolverList("1.1.1.1:99999").Should().BeFalse();
        await AetherPresetCatalog.IsValidResolverList("dns.example.com").Should().BeFalse();

        await AetherPresetCatalog.IsValidExitLocSpec("DE,SE").Should().BeTrue();
        await AetherPresetCatalog.IsValidExitLocSpec("!IR,RU").Should().BeTrue();
        await AetherPresetCatalog.IsValidExitLocSpec("Germany").Should().BeFalse();
        await AetherPresetCatalog.IsValidExitLocSpec("").Should().BeFalse();

        await AetherPresetCatalog.IsValidEndpoint("162.159.198.2:443").Should().BeTrue();
        await AetherPresetCatalog.IsValidEndpoint("162.159.198.2").Should().BeFalse();
    }

    [Test]
    public async Task BundledFallbackCarriesTheNewSniNames()
    {
        var fallback = NetworkPresets.Fallback();
        foreach (var name in new[] { "speed.cloudflare.com", "ws.chatgpt.com", "tcr9i.chat.openai.com", "npmjs.com" })
        {
            await fallback.AetherSni.Should().Contain(name);
            await fallback.DecoyDomains.Should().Contain(name);
        }
    }

    /// <summary>
    /// SaeidP Sp8: the six experimental open-port WARP picks (the set SaeidPG 2.4.9-Spg14 offers) are appended after
    /// the standard endpoints, each a valid ip:port and clearly labelled آزمایشی. The menu's leading Auto / Off item
    /// is still added by the menu itself, so the default stays blank.
    /// </summary>
    [Test]
    public async Task Endpoint_OffersTheSixExperimentalOpenPortsAfterTheStandardOnes()
    {
        var picks = Picks(AetherPresetCatalog.Endpoint);
        var values = picks.Select(pick => pick.Value).ToList();
        var ports = new[] { 27015, 27000, 8443, 2096, 53, 123 };
        await AetherPresetCatalog.ExperimentalPorts.SequenceEqual(ports).Should().BeTrue();
        foreach (var port in ports)
        {
            var expected = $"162.159.198.1:{port}";
            await values.Should().Contain(expected);
            await AetherPresetCatalog.IsValidEndpoint(expected).Should().BeTrue();
        }
        // The experimental picks come after every standard endpoint.
        var lastStandard = values.IndexOf("162.159.193.10:2408");
        await lastStandard.Should().BeGreaterThan(-1);
        await values.IndexOf("162.159.198.1:27015").Should().BeGreaterThan(lastStandard);
        await values.IndexOf("162.159.198.1:123").Should().BeGreaterThan(lastStandard);
        foreach (var pick in picks.Where(pick => ports.Any(port => pick.Value == $"162.159.198.1:{port}")))
        {
            await pick.Label.Should().Contain("آزمایشی");
        }
    }
}
