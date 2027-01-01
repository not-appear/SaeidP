namespace ServiceLib.Services.NetPresets;
/// <summary>
/// SaeidP Sp7: one ready-made value an Aether editor field offers under its ▾ menu — the short label the menu
/// shows and the text a pick puts in the field.
/// </summary>
public sealed record AetherPresetPick(string Label, string Value, string? Hint = null);

/// <summary>
/// SaeidP Sp7: the ready-made values behind the ▾ menus of the Windows Aether editor and the Cloudflare dialMode
/// dialog (the same catalog the Android app offers in SaeidPG 2.4.9-Spg12, AetherPresets.kt). Every list is bundled
/// here, so it works offline and when GitHub is blocked; the SNI and Decoy lists read the shared live presets
/// (presets/network-presets.json) and keep these bundled values as the safe fallback. The first item of every
/// menu — "Auto / Off", which leaves the field blank — is added by the menu itself, so nothing changes unless a
/// value is picked. Every value is unit-tested against the validator of the option it feeds.
/// </summary>
public static class AetherPresetCatalog
{
    /// <summary>--psiphon-cdn-ips: Cloudflare edges to try as CDN fronting (blank = Psiphon's built-in list).</summary>
    public const string CdnIps = "cdn_ips";

    /// <summary>--masque-sni / --psiphon-cdn-sni: SNI server names.</summary>
    public const string Sni = "sni";

    /// <summary>Cloudflare dialMode Mode 1 decoy domain (written as Decoy222.auto.&lt;domain&gt;).</summary>
    public const string Decoy = "decoy";

    /// <summary>--dns: resolvers used inside the tunnel (blank = the core's 1.1.1.1, 1.0.0.1).</summary>
    public const string Dns = "dns";

    /// <summary>--exit-loc: DE,SE allows only those; !IR,RU refuses those (blank = any country).</summary>
    public const string ExitLoc = "exit_loc";

    /// <summary>--fragment-size: fragment chunk size in bytes, n or a-b.</summary>
    public const string FragmentSize = "fragment_size";

    /// <summary>--fragment-delay: delay between fragments in ms, n or a-b.</summary>
    public const string FragmentDelay = "fragment_delay";

    /// <summary>--peer / --wiw-outer / --wiw-inner: an ip:port WARP endpoint.</summary>
    public const string Endpoint = "endpoint";

    /// <summary>
    /// The curated SNI names (the shared presets' live list plus these, in this order): the first five are the ones
    /// added in Dec 2026 after the channels/X watch, the rest are the long-standing defaults.
    /// </summary>
    public static readonly string[] CuratedSni =
    [
        "chatgpt.com",
        "speed.cloudflare.com",
        "ws.chatgpt.com",
        "tcr9i.chat.openai.com",
        "npmjs.com",
        "www.chatgpt.com",
        "chat.openai.com",
        "www.chess.com",
        "speedtest.net",
        "github.com",
        "grok.com",
    ];

    /// <summary>The curated decoy domains, the same verified names as <see cref="CuratedSni" />.</summary>
    public static readonly string[] CuratedDecoyDomains = CuratedSni;

    /// <summary>The values of <see cref="CdnIps" />: Cloudflare anycast addresses inside the Cloudflare ranges of
    /// presets/network-presets.json (the first three answered chatgpt.com over TLS on 443 when curated).</summary>
    private static readonly (string Key, string Value)[] CdnIpChoices =
    [
        (nameof(ResUI.TbPresetCdn188), "188.114.99.0"),
        (nameof(ResUI.TbPresetCdn104), "104.16.0.1"),
        (nameof(ResUI.TbPresetCdn162), "162.159.0.1"),
        (nameof(ResUI.TbPresetCdnMix), "188.114.99.0,104.16.0.1,162.159.0.1"),
    ];

    private static readonly (string Key, string Value)[] DnsChoices =
    [
        (nameof(ResUI.TbPresetDnsCloudflare), "1.1.1.1,1.0.0.1"),
        (nameof(ResUI.TbPresetDnsGoogle), "8.8.8.8,8.8.4.4"),
        (nameof(ResUI.TbPresetDnsQuad9), "9.9.9.9,149.112.112.112"),
        (nameof(ResUI.TbPresetDnsAdGuard), "94.140.14.14,94.140.15.15"),
        (nameof(ResUI.TbPresetDnsOpenDns), "208.67.222.222,208.67.220.220"),
    ];

    private static readonly (string Key, string Value)[] ExitLocChoices =
    [
        (nameof(ResUI.TbPresetExitDeSe), "DE,SE"),
        (nameof(ResUI.TbPresetExitNlDe), "NL,DE"),
        (nameof(ResUI.TbPresetExitUs), "US"),
        (nameof(ResUI.TbPresetExitNotIrRu), "!IR,RU"),
        (nameof(ResUI.TbPresetExitNotIr), "!IR"),
    ];

    private static readonly (string Key, string Value)[] FragmentSizeChoices =
    [
        (nameof(ResUI.TbPresetFragSizeDefault), "8-16"),
        (nameof(ResUI.TbPresetFragSizeTiny), "1-3"),
        (nameof(ResUI.TbPresetFragSizeMedium), "20-40"),
        (nameof(ResUI.TbPresetFragSizeLarge), "64-100"),
    ];

    private static readonly (string Key, string Value)[] FragmentDelayChoices =
    [
        (nameof(ResUI.TbPresetFragDelayDefault), "2-10"),
        (nameof(ResUI.TbPresetFragDelayFast), "1-3"),
        (nameof(ResUI.TbPresetFragDelaySlow), "10-30"),
    ];

    /// <summary>The WARP names aether's own help names as the MASQUE HTTP/3 gateways, and the classic WireGuard peers.</summary>
    private static readonly (string Value, bool Masque)[] EndpointChoices =
    [
        ("162.159.198.2:443", true),
        ("162.159.199.1:443", true),
        ("162.159.198.1:443", true),
        ("162.159.199.2:443", true),
        ("162.159.198.2:8443", true),
        ("162.159.192.1:2408", false),
        ("162.159.193.10:2408", false),
    ];

    /// <summary>
    /// SaeidP Sp8: the WARP anycast address the experimental port presets point at (the same gateway as
    /// 162.159.198.1:443). These are the six unusual ports SaeidPG 2.4.9-Spg14 offers — ports that stayed open on
    /// some Iranian carriers during the December 2026 UDP disruption. Experimental test values only; the editor's
    /// default stays blank (Auto / Off).
    /// </summary>
    public const string ExperimentalEndpointHost = "162.159.198.1";

    /// <summary>The six experimental WARP ports, in menu order.</summary>
    public static readonly IReadOnlyList<int> ExperimentalPorts = [27015, 27000, 8443, 2096, 53, 123];

    private static readonly (int Port, string Label)[] ExperimentalEndpointChoices =
    [
        (27015, "آزمایشی · 162.159.198.1:27015 (گیم/پیشگامان)"),
        (27000, "آزمایشی · 162.159.198.1:27000 (استیم — آسیاتک)"),
        (8443, "آزمایشی · 162.159.198.1:8443"),
        (2096, "آزمایشی · 162.159.198.1:2096"),
        (53, "آزمایشی · 162.159.198.1:53"),
        (123, "آزمایشی · 162.159.198.1:123"),
    ];

    /// <summary>The ip:port value of an experimental port preset.</summary>
    public static string ExperimentalEndpointValue(int port) => $"{ExperimentalEndpointHost}:{port}";

    /// <summary>
    /// The picks for <paramref name="kind" />, in menu order, without the leading "Auto / Off" item the menu adds.
    /// The SNI and Decoy lists take the live presets document when one is given (its entries first, then any curated
    /// name it lacks); the others are bundled. A document of its own is for the offline cache the app already has, and
    /// without one <see cref="NetworkPresets.GetCurrent" /> is read (cache, else the built-in defaults).
    /// </summary>
    public static IReadOnlyList<AetherPresetPick> PicksFor(string kind, NetworkPresetsDocument? document = null)
    {
        switch (kind)
        {
            case CdnIps:
            {
                var picks = CdnIpChoices.Select(choice => new AetherPresetPick(ResUI.ResourceManager.GetString(choice.Key) ?? choice.Value, choice.Value)).ToList();
                var doc = document ?? NetworkPresets.GetCurrent();
                var presetDefault = CfDialModePreset.NormalizeIpv4(doc.DefaultIpv4);
                if (presetDefault != null && picks.All(pick => pick.Value != presetDefault))
                {
                    picks.Add(new AetherPresetPick($"{presetDefault} — {ResUI.TbPresetCdnPresetDefault}", presetDefault));
                }
                return picks;
            }
            case Sni:
            {
                var doc = document ?? NetworkPresets.GetCurrent();
                return DomainPicks(doc.AetherSni, CuratedSni)
                    .Select(domain => new AetherPresetPick(domain, domain))
                    .ToList();
            }
            case Decoy:
            {
                var doc = document ?? NetworkPresets.GetCurrent();
                return DomainPicks(doc.DecoyDomains, CuratedDecoyDomains)
                    .Select(domain => new AetherPresetPick(
                        CfDialModePreset.Ipv4DecoyDialModePrefix + domain, domain, $"Decoy domain: {domain}"))
                    .ToList();
            }
            case Dns:
                return Labeled(DnsChoices);
            case ExitLoc:
                return Labeled(ExitLocChoices);
            case FragmentSize:
                return Labeled(FragmentSizeChoices);
            case FragmentDelay:
                return Labeled(FragmentDelayChoices);
            case Endpoint:
            {
                var picks = EndpointChoices
                    .Select(choice => new AetherPresetPick(
                        $"{choice.Value} — {(choice.Masque ? ResUI.TbPresetEndpointMasque : ResUI.TbPresetEndpointWg)}", choice.Value))
                    .ToList();
                // SaeidP Sp8: the six experimental open-port WARP picks come after the standard ones; the menu's
                // leading "Auto / Off" item still leaves the field blank unless one is chosen.
                picks.AddRange(ExperimentalEndpointChoices.Select(choice => new AetherPresetPick(
                    choice.Label, ExperimentalEndpointValue(choice.Port), "پورت آزمایشی — فقط برای تست کوتاه")));
                return picks;
            }
            default:
                return [];
        }
    }

    private static List<AetherPresetPick> Labeled(IEnumerable<(string Key, string Value)> choices)
    {
        return choices
            .Select(choice => new AetherPresetPick(ResUI.ResourceManager.GetString(choice.Key) ?? choice.Value, choice.Value))
            .ToList();
    }

    /// <summary>The live names of <paramref name="live" /> first, then the curated ones they lack, each once, in order.</summary>
    public static List<string> DomainPicks(IEnumerable<string>? live, IReadOnlyList<string> curated)
    {
        var picks = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in (live ?? []).Concat(curated))
        {
            var normalized = CfDialModePreset.NormalizeDecoyDomain(name);
            if (normalized != null && seen.Add(normalized))
            {
                picks.Add(normalized);
            }
        }
        return picks;
    }

    /// <summary>Whether <paramref name="value" /> is a comma/space separated list of IPv4 addresses (CDN fronting IPs).</summary>
    public static bool IsValidIpv4List(string? value)
    {
        var tokens = SplitTokens(value);
        return tokens.Count > 0 && tokens.All(token => CfDialModePreset.NormalizeIpv4(token) != null);
    }

    /// <summary>Whether <paramref name="value" /> is a comma/space separated list of resolver IPs or ip:port (DNS inside the tunnel).</summary>
    public static bool IsValidResolverList(string? value)
    {
        var tokens = SplitTokens(value);
        // Same reading as AetherFmt.NormalizeDns: an address on its own, or with its port.
        return tokens.Count > 0 && tokens.All(token => AetherEndpoint.Parse(token) != null || AetherEndpoint.Of(token, "53") != null);
    }

    /// <summary>Whether <paramref name="value" /> is an --exit-loc spec: two-letter country codes, an optional leading '!'.</summary>
    public static bool IsValidExitLocSpec(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }
        var codes = text.TrimStart('!').Split(',');
        return codes.Length > 0 && codes.All(code => code.Length == 2 && code.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z'));
    }

    /// <summary>Whether <paramref name="value" /> is an ip:port endpoint (--peer / --wiw-outer / --wiw-inner).</summary>
    public static bool IsValidEndpoint(string? value)
    {
        return AetherEndpoint.Parse(value?.Trim() ?? string.Empty) != null;
    }

    private static List<string> SplitTokens(string? value)
    {
        return (value ?? string.Empty)
            .Split([',', ' ', ';', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
    }
}
