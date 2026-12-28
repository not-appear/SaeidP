namespace ServiceLib.Tests.CoreConfig.V2ray;

// SaeidP (SaeidPG layer): DNS / IPv6 leak guard on the generated Xray TUN config —
// the tun/socks port 53 -> dns hijack rule is present and ahead of catch-all TUN
// rules, the DNS module queries go through the proxy, and IPv6 is protected.
public class LeakGuardConfigTests : CoreConfigV2rayServiceTestsBase
{
    [Test]
    public async Task GeneratedTunConfig_PassesLeakGuardCheck()
    {
        var config = CoreConfigTestFactory.CreateConfigWithTun(ECoreType.Xray, enableIPv6Address: false);
        config.TunModeItem.StrictRoute = true;
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray, "n-main", "main");
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray, hasGlobalIPv6Address: true)
            with { IsWindows = true };
        var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
        await result.Success.Should().BeTrue();

        var root = (JsonObject)JsonUtils.ParseJson(result.Data!.ToString())!;
        var report = LeakGuardLogic.Check(root);
        await report.TunDnsHijackPresent.Should().BeTrue();
        await report.DnsModuleProtected.Should().BeTrue();
        await report.Ipv6Protected.Should().BeTrue();
        await report.Ipv6Status.Should().BeEqualTo(LeakGuardLogic.Ipv6BlockedByWfp);
    }

    [Test]
    public async Task GeneratedTunConfig_CanonicalDnsHijackStaysAheadOfACatchAllTunDirectRule()
    {
        var config = CoreConfigTestFactory.CreateConfigWithTun(ECoreType.Xray, enableIPv6Address: false);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray, "n-main", "main");
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray) with
        {
            RoutingItem = new RoutingItem
            {
                Id = "r-tun-direct",
                Remarks = "tun-direct",
                DomainStrategy = Global.IPIfNonMatch,
                DomainStrategy4Singbox = string.Empty,
                FinalOutboundTag = Global.ProxyTag,
                RuleSet = JsonUtils.Serialize(new List<RulesItem>
                {
                    new()
                    {
                        Enabled = true,
                        RuleType = ERuleType.Routing,
                        InboundTag = ["tun"],
                        OutboundTag = Global.DirectTag,
                    },
                }),
            }
        };
        var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
        await result.Success.Should().BeTrue();

        var root = (JsonObject)JsonUtils.ParseJson(result.Data!.ToString())!;
        var rules = ((JsonArray)((JsonObject)root["routing"]!)["rules"]!).OfType<JsonObject>().ToList();
        var canonicalIndex = rules.FindIndex(LeakGuardLogic.IsTunDnsHijackRule);
        await (canonicalIndex >= 0).Should().BeTrue();
        var directTunIndex = rules.FindIndex(t =>
            t["inboundTag"] is JsonArray tags
            && tags.Any(x => x?.GetValue<string>() == "tun")
            && t["outboundTag"]?.GetValue<string>() == Global.DirectTag);
        await (directTunIndex < 0 || canonicalIndex < directTunIndex).Should().BeTrue();
        var first = rules[canonicalIndex];
        await first["port"]!.GetValue<string>().Should().BeEqualTo("53");
        await first["outboundTag"]!.GetValue<string>().Should().BeEqualTo(Global.DnsOutboundTag);
        await LeakGuardLogic.Check(root).TunDnsHijackPresent.Should().BeTrue();
    }
}
