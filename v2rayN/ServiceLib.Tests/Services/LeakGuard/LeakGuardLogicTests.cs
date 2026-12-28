namespace ServiceLib.Tests.Services.LeakGuard;

// SaeidP (SaeidPG layer): DNS / IPv6 leak guard on the generated Xray config.
public class LeakGuardLogicTests
{
    private static JsonObject Settings(params string[] routes)
    {
        var arr = new JsonArray();
        foreach (var r in routes)
        {
            arr.Add(JsonValue.Create(r));
        }
        return new JsonObject
        {
            ["autoSystemRoutingTable"] = arr,
            ["gateway"] = new JsonArray(JsonValue.Create("172.19.0.1/30")),
        };
    }

    private static JsonObject RootWithTun(JsonArray rules, JsonObject? settings = null)
    {
        settings ??= Settings("0.0.0.0/0");
        return new JsonObject
        {
            ["inbounds"] = new JsonArray(new JsonObject
            {
                ["tag"] = "tun",
                ["protocol"] = "tun",
                ["settings"] = settings,
            }),
            ["routing"] = new JsonObject { ["rules"] = rules },
        };
    }

    private static JsonArray Rules(params JsonObject[] rules)
    {
        var arr = new JsonArray();
        foreach (var r in rules)
        {
            arr.Add(r);
        }
        return arr;
    }

    private static JsonObject CanonicalRule() => new()
    {
        ["inboundTag"] = new JsonArray(JsonValue.Create("tun"), JsonValue.Create("socks")),
        ["port"] = "53",
        ["outboundTag"] = Global.DnsOutboundTag,
    };

    [Test]
    public async Task Ensure_PutsCanonicalTunDnsHijackAheadOfAnUnsafeDirectCatchAll()
    {
        var rules = Rules(
            new JsonObject
            {
                ["inboundTag"] = new JsonArray(JsonValue.Create("tun")),
                ["outboundTag"] = "direct",
            },
            new JsonObject
            {
                ["inboundTag"] = new JsonArray(JsonValue.Create("dns-module")),
                ["outboundTag"] = "proxy",
            });
        var root = RootWithTun(rules);

        var before = LeakGuardLogic.Check(root);
        await before.TunDnsHijackPresent.Should().BeFalse();

        var report = LeakGuardLogic.Ensure(root);
        await report.Changed.Should().BeTrue();
        await report.TunDnsHijackPresent.Should().BeTrue();

        var first = (JsonObject)rules[0]!;
        await first["port"]!.GetValue<string>().Should().BeEqualTo("53");
        await first["outboundTag"]!.GetValue<string>().Should().BeEqualTo(Global.DnsOutboundTag);
        await LeakGuardLogic.IsTunDnsHijackRule(first).Should().BeTrue();
        // Another pass changes nothing.
        await LeakGuardLogic.Ensure(root).Changed.Should().BeFalse();
    }

    [Test]
    public async Task Ensure_MovesExistingCanonicalRuleAboveAnUnsafeRuleWithoutDuplicating()
    {
        var rules = Rules(
            new JsonObject
            {
                ["inboundTag"] = new JsonArray(JsonValue.Create("tun")),
                ["outboundTag"] = "direct",
            },
            CanonicalRule());
        var root = RootWithTun(rules);

        await LeakGuardLogic.Check(root).TunDnsHijackPresent.Should().BeFalse();
        var report = LeakGuardLogic.Ensure(root);
        await report.Changed.Should().BeTrue();
        await rules.Count.Should().BeEqualTo(2);
        await LeakGuardLogic.IsTunDnsHijackRule((JsonObject)rules[0]!).Should().BeTrue();
    }

    [Test]
    public async Task Check_DnsModuleProtected_RequiresProxyOrBalancerForDnsModuleQueries()
    {
        var proxyRoot = RootWithTun(Rules(
            CanonicalRule(),
            new JsonObject
            {
                ["inboundTag"] = new JsonArray(JsonValue.Create("dns-module")),
                ["outboundTag"] = "proxy",
            }));
        await LeakGuardLogic.Check(proxyRoot).DnsModuleProtected.Should().BeTrue();

        var directRoot = RootWithTun(Rules(
            CanonicalRule(),
            new JsonObject
            {
                ["inboundTag"] = new JsonArray(JsonValue.Create("dns-module")),
                ["outboundTag"] = "direct",
            }));
        await LeakGuardLogic.Check(directRoot).DnsModuleProtected.Should().BeFalse();
    }

    [Test]
    public async Task Check_Ipv6Status_CoversRouteWfpNoTunAndUnprotected()
    {
        var wfpSettings = new JsonObject
        {
            ["autoSystemRoutingTable"] = new JsonArray(JsonValue.Create("0.0.0.0/0")),
            ["autoSystemWfpBlockLeak"] = new JsonArray(JsonValue.Create("dns"), JsonValue.Create("misconfigtun")),
        };
        var wfp = RootWithTun(Rules(CanonicalRule()), wfpSettings);
        await LeakGuardLogic.Check(wfp).Ipv6Status.Should().BeEqualTo(LeakGuardLogic.Ipv6BlockedByWfp);
        await LeakGuardLogic.Check(wfp).Ipv6Protected.Should().BeTrue();

        var routed = RootWithTun(Rules(CanonicalRule()), Settings("0.0.0.0/0", "::/0"));
        await LeakGuardLogic.Check(routed).Ipv6Status.Should().BeEqualTo(LeakGuardLogic.Ipv6RoutedIntoTun);
        await LeakGuardLogic.Check(routed).Ipv6Protected.Should().BeTrue();

        var noTun = new JsonObject
        {
            ["inbounds"] = new JsonArray(),
            ["routing"] = new JsonObject { ["rules"] = Rules(CanonicalRule()) },
        };
        await LeakGuardLogic.Check(noTun).Ipv6Status.Should().BeEqualTo(LeakGuardLogic.Ipv6NoTun);
        await LeakGuardLogic.Check(noTun).Ipv6Protected.Should().BeTrue();

        var unprotected = RootWithTun(Rules(CanonicalRule()));
        await LeakGuardLogic.Check(unprotected).Ipv6Status.Should().BeEqualTo(LeakGuardLogic.Ipv6Unprotected);
        await LeakGuardLogic.Check(unprotected).Ipv6Protected.Should().BeFalse();
    }

    [Test]
    public async Task Ensure_NeverRewritesTheIpv6RoutingTable()
    {
        var settings = new JsonObject
        {
            ["autoSystemRoutingTable"] = new JsonArray(JsonValue.Create("0.0.0.0/0")),
            ["gateway"] = new JsonArray(JsonValue.Create("172.19.0.1/30"), JsonValue.Create("fdfe:dcba:9876::1/126")),
        };
        var root = RootWithTun(Rules(CanonicalRule()), settings);
        var report = LeakGuardLogic.Ensure(root);
        await report.Changed.Should().BeFalse();
        await report.Ipv6Status.Should().BeEqualTo(LeakGuardLogic.Ipv6Unprotected);
        await ((JsonArray)settings["autoSystemRoutingTable"]!).Select(t => t!.GetValue<string>())
            .Should().NotContain("::/0");
    }

    [Test]
    public async Task Ensure_DoesNothingWhenTunIsOff()
    {
        var root = new JsonObject
        {
            ["inbounds"] = new JsonArray(new JsonObject { ["tag"] = "mixed", ["protocol"] = "mixed" }),
            ["routing"] = new JsonObject { ["rules"] = new JsonArray() },
        };
        var report = LeakGuardLogic.Ensure(root);
        await report.Changed.Should().BeFalse();
        await ((JsonArray)((JsonObject)root["routing"]!)["rules"]!).Count.Should().BeEqualTo(0);
    }
}
