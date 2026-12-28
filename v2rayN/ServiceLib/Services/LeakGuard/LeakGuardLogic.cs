namespace ServiceLib.Services.LeakGuard;

/// <summary>
/// SaeidP (SaeidPG layer): DNS &amp; IPv6 leak-guard verification and enforcement on the generated
/// Xray core configuration, for the Iran / TUN case where everything is routed through the tunnel.
///
/// What it enforces:
///  1. DNS hijack — with TUN on, every DNS query (port 53) that enters the TUN / local SOCKS inbound
///     must go to the DNS outbound ("dns"), never direct. If the generated config lacks that rule, or
///     an earlier catch-all rule would send TUN port 53 direct, the canonical rule
///     { inboundTag: ["tun","socks"], port: "53", outboundTag: "dns" } is put at the top so a user
///     routing rule cannot hijack DNS into a direct leak.
///  2. DNS module — queries of the DNS module itself (inboundTag "dns-module") must not go direct
///     while the final outbound is the proxy (the DNS module would otherwise query the system
///     resolver directly = DNS leak).
///  3. IPv6 — with TUN on, IPv6 is protected when the TUN routing table covers ::/0 (traffic enters
///     the tunnel), or Windows WFP leak-block is on (misconfigtun), or there is no TUN. The guard
///     reports this status; it never rewrites the routing table (a user RouteExcludeAddress
///     exclusion must be respected as written).
///
/// Pure JSON logic, unit-tested in LeakGuardLogicTests and exercised end-to-end via the Xray
/// core-config generator tests.
/// </summary>
public static class LeakGuardLogic
{
    public sealed record LeakGuardReport(
        bool Changed,
        bool TunDnsHijackPresent,
        bool DnsModuleProtected,
        bool Ipv6Protected,
        string Ipv6Status);

    public const string Ipv6RoutedIntoTun = "routed-into-tun";
    public const string Ipv6BlockedByWfp = "blocked-by-wfp";
    public const string Ipv6NoTun = "no-tun";
    public const string Ipv6Unprotected = "unprotected";

    public static bool IsTunDnsHijackRule(JsonObject rule)
    {
        if (rule["port"] is not JsonValue portValue || !portValue.TryGetValue<string>(out var port))
        {
            return false;
        }
        if (!PortListContains53(port))
        {
            return false;
        }
        if (rule["outboundTag"]?.GetValue<string>() != Global.DnsOutboundTag)
        {
            return false;
        }
        var inboundTag = rule["inboundTag"] as JsonArray;
        if (inboundTag == null)
        {
            return false;
        }
        var tags = inboundTag.Select(t => t?.GetValue<string>() ?? string.Empty).ToList();
        var coversTun = tags.Contains("tun") || (tags.Contains("socks") && !tags.Contains("socks2") && !tags.Contains("socks3"));
        return coversTun && IsCatchAllDnsRule(rule);
    }

    private static bool IsCatchAllDnsRule(JsonObject rule)
    {
        // The canonical hijack rule must catch any destination/process on port 53.
        return rule["domain"] == null && rule["ip"] == null && rule["process"] == null
               && rule["protocol"] == null && rule["network"] == null;
    }

    private static bool PortListContains53(string port)
    {
        foreach (var part in port.Split(','))
        {
            var token = part.Trim();
            if (token == "53")
            {
                return true;
            }
            var dash = token.IndexOf('-');
            if (dash > 0 && int.TryParse(token[..dash], out var lo) && int.TryParse(token[(dash + 1)..], out var hi)
                && lo <= 53 && hi >= 53)
            {
                return true;
            }
        }
        return false;
    }

    private static bool CoversTunInbound(JsonObject rule)
    {
        var inboundTag = rule["inboundTag"] as JsonArray;
        if (inboundTag == null)
        {
            return true;
        }
        var tags = inboundTag.Select(t => t?.GetValue<string>() ?? string.Empty).ToList();
        return tags.Count == 0 || tags.Contains("tun");
    }

    /// <summary>A rule that, coming before the DNS hijack, would send TUN DNS queries somewhere else.</summary>
    private static bool IsUnsafeTunDnsRule(JsonObject rule)
    {
        if (!CoversTunInbound(rule))
        {
            return false;
        }
        if (rule["outboundTag"]?.GetValue<string>() == Global.DnsOutboundTag)
        {
            return false;
        }
        // Only catch-all rules (no narrowing) can hijack every DNS query; a narrowed rule
        // (domain/ip/process) is left to the user.
        if (rule["domain"] != null || rule["ip"] != null || rule["process"] != null)
        {
            return false;
        }
        if (rule["port"] is JsonValue portValue && portValue.TryGetValue<string>(out var port))
        {
            return PortListContains53(port);
        }
        // No port at all: catches every port of the TUN inbound, DNS included.
        return true;
    }

    public static bool HasTunInbound(JsonObject root)
    {
        return root["inbounds"] is JsonArray inbounds
               && inbounds.OfType<JsonObject>().Any(t =>
                   t["protocol"]?.GetValue<string>() == "tun" || t["tag"]?.GetValue<string>() == "tun");
    }

    private static JsonObject? FindTunInbound(JsonObject root)
    {
        if (root["inbounds"] is not JsonArray inbounds)
        {
            return null;
        }
        return inbounds.OfType<JsonObject>().FirstOrDefault(t =>
            t["protocol"]?.GetValue<string>() == "tun" || t["tag"]?.GetValue<string>() == "tun");
    }

    /// <summary>The generated config's IPv6 leak protection status.</summary>
    public static string Ipv6ProtectionStatus(JsonObject root)
    {
        var tun = FindTunInbound(root);
        if (tun == null)
        {
            return Ipv6NoTun;
        }
        if (tun["settings"] is JsonObject settings)
        {
            if (settings["autoSystemWfpBlockLeak"] is JsonArray leak
                && leak.Select(t => t?.GetValue<string>() ?? string.Empty).Contains("misconfigtun"))
            {
                return Ipv6BlockedByWfp;
            }
            if (settings["autoSystemRoutingTable"] is JsonArray table
                && table.Select(t => t?.GetValue<string>() ?? string.Empty).Any(r => r is "::/0" or "0:0:0:0:0:0:0:0/0"))
            {
                return Ipv6RoutedIntoTun;
            }
        }
        return Ipv6Unprotected;
    }

    private static bool DnsModuleProtected(JsonObject root)
    {
        // With TUN on and the final outbound proxy, the DNS module's own queries must be proxied.
        if (root["routing"] is not JsonObject routing || routing["rules"] is not JsonArray rules)
        {
            return true;
        }
        var finalIsProxy = FinalOutboundIsProxy(rules);
        foreach (var rule in rules.OfType<JsonObject>())
        {
            var inboundTag = rule["inboundTag"] as JsonArray;
            if (inboundTag == null)
            {
                continue;
            }
            var tags = inboundTag.Select(t => t?.GetValue<string>() ?? string.Empty).ToList();
            if (!tags.Contains(Global.DnsTag))
            {
                continue;
            }
            var outbound = rule["outboundTag"]?.GetValue<string>();
            if (outbound == Global.ProxyTag || rule["balancerTag"] != null)
            {
                return true;
            }
            if (outbound == Global.DirectTag && !finalIsProxy)
            {
                return true;
            }
        }
        return false;
    }

    private static bool FinalOutboundIsProxy(JsonArray rules)
    {
        for (var i = rules.Count - 1; i >= 0; i--)
        {
            if (rules[i] is not JsonObject rule)
            {
                continue;
            }
            if (rule["domain"] == null && rule["ip"] == null && rule["port"] == null
                && rule["process"] == null && rule["inboundTag"] == null && rule["network"] == null
                && rule["protocol"] == null)
            {
                // An explicit catch-all rule decides what remains.
                return rule["outboundTag"]?.GetValue<string>() == Global.ProxyTag || rule["balancerTag"] != null;
            }
        }
        // No catch-all: Xray falls through to the first outbound.
        return true;
    }

    /// <summary>Read-only verification of the generated config's leak guards.</summary>
    public static LeakGuardReport Check(JsonObject root)
    {
        var tunOn = HasTunInbound(root);
        var rules = (root["routing"] as JsonObject)?["rules"] as JsonArray;
        var hijackPresent = false;
        var unsafeOverridden = false;
        if (tunOn && rules != null)
        {
            foreach (var rule in rules.OfType<JsonObject>())
            {
                if (IsTunDnsHijackRule(rule))
                {
                    hijackPresent = true;
                    break;
                }
                if (IsUnsafeTunDnsRule(rule))
                {
                    unsafeOverridden = true;
                    break;
                }
            }
        }
        var ipv6 = Ipv6ProtectionStatus(root);
        return new LeakGuardReport(
            Changed: false,
            TunDnsHijackPresent: !tunOn || (hijackPresent && !unsafeOverridden),
            DnsModuleProtected: !tunOn || DnsModuleProtected(root),
            Ipv6Protected: !tunOn || ipv6 != Ipv6Unprotected,
            Ipv6Status: ipv6);
    }

    /// <summary>
    /// Enforces the leak guards on a generated Xray config (in place). Returns what was changed.
    /// Safe to call on every generated config; does nothing when TUN is off.
    /// </summary>
    public static LeakGuardReport Ensure(JsonObject root)
    {
        var tun = FindTunInbound(root);
        if (tun == null)
        {
            var report = Check(root);
            return report with { Ipv6Status = Ipv6NoTun };
        }
        var changed = false;

        if (root["routing"] is not JsonObject routing)
        {
            routing = new JsonObject();
            root["routing"] = routing;
        }
        if (routing["rules"] is not JsonArray rules)
        {
            rules = new JsonArray();
            routing["rules"] = rules;
        }

        // 1) DNS hijack: a canonical tun/socks port 53 -> dns rule must precede any catch-all TUN rule.
        var canonicalAt = -1;
        var unsafeAt = int.MaxValue;
        for (var i = 0; i < rules.Count; i++)
        {
            if (rules[i] is not JsonObject rule)
            {
                continue;
            }
            if (IsTunDnsHijackRule(rule))
            {
                if (canonicalAt < 0)
                {
                    canonicalAt = i;
                }
                continue;
            }
            if (IsUnsafeTunDnsRule(rule))
            {
                unsafeAt = i;
                break;
            }
        }
        if (canonicalAt < 0 || canonicalAt > unsafeAt)
        {
            // Drop any stale canonical rule and put a fresh one at the top.
            for (var i = rules.Count - 1; i >= 0; i--)
            {
                if (rules[i] is JsonObject rule && IsTunDnsHijackRule(rule))
                {
                    rules.RemoveAt(i);
                }
            }
            var canonical = new JsonObject
            {
                ["inboundTag"] = new JsonArray(JsonValue.Create("tun"), JsonValue.Create("socks")),
                ["port"] = "53",
                ["outboundTag"] = Global.DnsOutboundTag,
            };
            rules.Insert(0, canonical);
            changed = true;
        }

        // 2) IPv6: PattN's generator already routes ::/0 into the TUN when the host has IPv6 (or
        //    blocks it with Windows WFP leak-block under strict route), and a user IPv6 exclusion
        //    (RouteExcludeAddress) is respected as written — injecting ::/0 back would defeat the
        //    exclusion, so IPv6 is reported, never rewritten here.
        var ipv6Status = Ipv6ProtectionStatus(root);
        var result = Check(root);
        return result with { Changed = changed, Ipv6Status = ipv6Status };
    }
}
