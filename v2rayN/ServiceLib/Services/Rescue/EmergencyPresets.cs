using System.Text.Json;
using ServiceLib.Services.NetPresets;

namespace ServiceLib.Services.Rescue;

/// <summary>One step of the recommended protocol ladder of the offline survival pack.</summary>
public sealed record LadderEntry(string Id, string Label, string Description);

/// <summary>One free DNS-tunnel app for a full international blackout — a separate app, not part of SaeidP.</summary>
public sealed record DnsTunnelEntry(string Id, string Name, string Detail, string Url);

/// <summary>The parsed public <c>emergency-presets.json</c> (same schema as SaeidPG carries in its assets).</summary>
public sealed record EmergencyPresets(
    int Version,
    string UpdatedAt,
    List<LadderEntry> Ladder,
    List<string> Sni,
    List<string> DohBootstrap,
    List<int> ExperimentalPorts,
    List<DnsTunnelEntry> DnsTunnels);

/// <summary>
/// SaeidP Sp8: pure parser/validator of the public emergency preset document, with a bundled fallback that matches
/// the public file (no private link, credential or user data — Unbar's two addresses are public constants).
/// </summary>
public static class EmergencyPresetsCodec
{
    public const int SupportedVersion = 1;

    /// <summary>Unbar's two official public subscription addresses; Unbar-app-only (not SaeidP / Xray).</summary>
    public static readonly string[] UnbarSubscriptions =
    [
        "https://sub.dnsly.cc/unbar",
        "https://sub.btb.onl/unbar",
    ];

    /// <summary>The bundled fallback of the offline survival pack (the offline-safe entry point).</summary>
    public static readonly EmergencyPresets Fallback = new(
        1,
        "2027-01-01",
        [
            new LadderEntry("aether_h3_stun", "Aether H3 + STUN", "HTTP/3 MASQUE with the STUN opener first: the fastest path when UDP is allowed."),
            new LadderEntry("aether_h2", "Aether H2", "HTTP/2 MASQUE fallback when HTTP/3 is blocked or throttled."),
            new LadderEntry("psiphon_cdn_fronting", "Psiphon CDN fronting", "Bundled Psiphon client with CDN fronting transports (FRONTED-MEEK)."),
            new LadderEntry("xray_cf_dialmode", "Xray Cloudflare dialMode", "Regular Xray config via the Cloudflare dialMode preset (Decoy222 / oob.0) on a scanned clean IP."),
        ],
        [
            "chatgpt.com",
            "www.chatgpt.com",
            "chat.openai.com",
            "www.chess.com",
            "speedtest.net",
            "github.com",
            "grok.com",
            "speed.cloudflare.com",
            "ws.chatgpt.com",
            "tcr9i.chat.openai.com",
            "npmjs.com",
        ],
        [
            "https://cloudflare-dns.com/dns-query",
            "https://dns.google/dns-query",
            "https://1.1.1.1/dns-query",
        ],
        [27015, 27000, 8443, 2096, 53, 123],
        [
            new DnsTunnelEntry(
                "unbar",
                "Unbar 1.1.2 (اندروید) · 1.1.1 (ویندوز)",
                "هستهٔ Soar v0.2.7 — پایدارتر زیر بار و اتصال سریع‌تر. در نسخهٔ 1.1.1 اندروید دکمهٔ «بررسی به‌روزرسانی» کرش می‌کند؛ 1.1.2 را دستی نصب کن. لینک‌های ساب Unbar فقط داخل خود اپ Unbar کار می‌کنند، نه در SaeidP / Xray.",
                "https://github.com/viahamed/unbar/releases/tag/v1.1.2"),
            new DnsTunnelEntry(
                "whitedns",
                "WhiteDNS",
                "کانال @whitedns؛ پست 2441 لیست ریزالورها است و پست 2444 دو کانفیگ عمومی soar:// و cottendns:// برای روز قطعی دارد.",
                "https://t.me/whitedns"),
            new DnsTunnelEntry(
                "thefeed",
                "Thefeed",
                "تنظیمات ← کانفیگ‌ها ← کانفیگ پیش‌فرض + اسکن بانک ریزالور؛ از مقاوم‌ترین‌ها برای اینترنت ملی.",
                "https://github.com/sartoopjj/thefeed"),
            new DnsTunnelEntry(
                "masterdnsvpn",
                "MasterDnsVPN",
                "تونل DNS؛ از روزهای قطعی قبلی جواب داده است.",
                "https://github.com/masterking32/MasterDnsVPN"),
            new DnsTunnelEntry(
                "gooserelayvpn",
                "GooseRelayVPN v1.1.0 (اندروید)",
                "کلاینت تونل DNS روی هستهٔ v1.7.1 با موتور gVisor و Fake-IP DNS داخلی؛ پشتیبانی فارسی.",
                "https://github.com/Hidden-Node/GooseRelayVPN-AndroidClient"),
            new DnsTunnelEntry("slipnet", "SlipNet", "کلاینت تونل DNS برای روز قطعی بین‌الملل.", string.Empty),
            new DnsTunnelEntry(
                "psiphon",
                "اپ اصلی Psiphon",
                "ترفند پروکسی بالادستی (Upstream Proxy): در تنظیمات Psiphon یک IP:پورت پروکسی (حتی کند) وارد کن تا اتصال اولیه برقرار شود؛ بعد Psiphon خودش تونل را ساعت‌ها زنده نگه می‌دارد.",
                string.Empty),
        ]);

    /// <summary>Parses the document; null when it is not usable at all (the caller then keeps the bundled copy).</summary>
    public static EmergencyPresets? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }
        try
        {
            using var doc = JsonDocument.Parse(raw, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            var root = doc.RootElement;
            if (!root.TryGetProperty("version", out var versionEl) || versionEl.ValueKind != JsonValueKind.Number || !versionEl.TryGetInt32(out var version) || version < SupportedVersion)
            {
                return null;
            }
            var updatedAt = ReadString(root, "updated_at");
            if (updatedAt.Length == 0)
            {
                updatedAt = Fallback.UpdatedAt;
            }
            var ladder = Ladder(root);
            var sni = Sni(root);
            if (ladder.Count == 0 && sni.Count == 0)
            {
                return null;
            }
            var doh = HttpsUrls(root, "doh_bootstrap");
            if (doh.Count == 0)
            {
                doh = Fallback.DohBootstrap;
            }
            var ports = ExperimentalPorts(root);
            if (ports.Count == 0)
            {
                ports = Fallback.ExperimentalPorts;
            }
            var tunnels = DnsTunnels(root);
            if (tunnels.Count == 0)
            {
                tunnels = Fallback.DnsTunnels;
            }
            return new EmergencyPresets(version, updatedAt, ladder, sni, doh, ports, tunnels);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Parsed document, or <see cref="Fallback" /> when the raw text is null/malformed.</summary>
    public static EmergencyPresets Resolve(string? raw) => Parse(raw) ?? Fallback;

    private static List<LadderEntry> Ladder(JsonElement root)
    {
        var output = new List<LadderEntry>();
        if (!root.TryGetProperty("recommended_ladder", out var space) || space.ValueKind != JsonValueKind.Array)
        {
            return output;
        }
        foreach (var item in space.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var id = ReadString(item, "id").Trim();
            var label = ReadString(item, "label").Trim();
            if (id.Length == 0 || label.Length == 0 || output.Any(x => x.Id == id))
            {
                continue;
            }
            output.Add(new LadderEntry(id, label, ReadString(item, "description").Trim()));
            if (output.Count >= 20)
            {
                break;
            }
        }
        return output;
    }

    private static List<string> Sni(JsonElement root)
    {
        var output = new List<string>();
        if (!root.TryGetProperty("cdn_fronting_hints", out var hints) || hints.ValueKind != JsonValueKind.Object)
        {
            return output;
        }
        if (!hints.TryGetProperty("sni", out var space) || space.ValueKind != JsonValueKind.Array)
        {
            return output;
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in space.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                continue;
            }
            // SNI names are case-insensitive: the list is kept lowercase so duplicates collapse cleanly.
            var domain = CfDialModePreset.NormalizeDecoyDomain(item.GetString())?.ToLowerInvariant();
            if (domain != null && seen.Add(domain))
            {
                output.Add(domain);
            }
            if (output.Count >= NetworkPresets.MaxDomains)
            {
                break;
            }
        }
        return output;
    }

    private static List<string> HttpsUrls(JsonElement root, string name)
    {
        var output = new List<string>();
        if (!root.TryGetProperty(name, out var space) || space.ValueKind != JsonValueKind.Array)
        {
            return output;
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in space.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                continue;
            }
            var url = (item.GetString() ?? string.Empty).Trim();
            if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps && seen.Add(url))
            {
                output.Add(url);
            }
        }
        return output;
    }

    private static List<int> ExperimentalPorts(JsonElement root)
    {
        var output = new List<int>();
        if (!root.TryGetProperty("experimental_warp_ports", out var element))
        {
            return output;
        }
        JsonElement array;
        if (element.ValueKind == JsonValueKind.Array)
        {
            array = element;
        }
        else if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty("ports", out var ports) && ports.ValueKind == JsonValueKind.Array)
        {
            array = ports;
        }
        else
        {
            return output;
        }
        var seen = new HashSet<int>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var port) && port is >= 1 and <= 65535 && seen.Add(port))
            {
                output.Add(port);
            }
        }
        return output;
    }

    private static List<DnsTunnelEntry> DnsTunnels(JsonElement root)
    {
        var output = new List<DnsTunnelEntry>();
        if (!root.TryGetProperty("dns_tunnels", out var element))
        {
            return output;
        }
        JsonElement array;
        if (element.ValueKind == JsonValueKind.Array)
        {
            array = element;
        }
        else if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            array = items;
        }
        else
        {
            return output;
        }
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var id = ReadString(item, "id").Trim();
            var name = ReadString(item, "name").Trim();
            if (id.Length == 0 || name.Length == 0 || output.Any(x => x.Id == id))
            {
                continue;
            }
            var url = ReadString(item, "url").Trim();
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = string.Empty;
            }
            output.Add(new DnsTunnelEntry(id, name, ReadString(item, "detail").Trim(), url));
            if (output.Count >= 30)
            {
                break;
            }
        }
        return output;
    }

    private static string ReadString(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String ? element.GetString() ?? string.Empty : string.Empty;
}

/// <summary>What the offline survival dialog shows: the cached/bundled presets and the public Unbar addresses.</summary>
public sealed record SurvivalSnapshot(
    EmergencyPresets Emergency,
    NetworkPresetsDocument Network,
    bool EmergencyOnline,
    bool NetworkOnline)
{
    public List<string> Sni => Network.AetherSni.Count > 0 ? Network.AetherSni : Emergency.Sni;

    public List<int> ExperimentalPorts => Emergency.ExperimentalPorts.Count > 0 ? Emergency.ExperimentalPorts : EmergencyPresetsCodec.Fallback.ExperimentalPorts;

    public IReadOnlyList<string> UnbarSubscriptions => EmergencyPresetsCodec.UnbarSubscriptions;

    public List<DnsTunnelEntry> DnsTunnels => Emergency.DnsTunnels;
}

/// <summary>
/// SaeidP Sp8: local store of the offline survival pack — the last valid online copy of the public
/// <c>emergency-presets.json</c> on top, the in-code <see cref="EmergencyPresetsCodec.Fallback" /> below. Nothing
/// here stores a private link, a credential or any user data.
/// </summary>
public static class EmergencyPresetsStore
{
    public const string EmergencyUrl = "https://raw.githubusercontent.com/not-appear/SaeidPG/saeidpg/presets/emergency-presets.json";
    public const string CacheFileName = "emergency-presets-cache.json";

    public static string CachePath => Utils.GetConfigPath(CacheFileName);

    /// <summary>The emergency presets to show now: the cached online copy, else the code fallback.</summary>
    public static EmergencyPresets Load(string? path = null)
    {
        try
        {
            var file = path ?? CachePath;
            if (File.Exists(file))
            {
                var parsed = EmergencyPresetsCodec.Parse(File.ReadAllText(file));
                if (parsed != null)
                {
                    return parsed;
                }
            }
        }
        catch
        {
            // A broken cache falls through to the bundled fallback.
        }
        return EmergencyPresetsCodec.Fallback;
    }

    /// <summary>Saves valid emergency JSON in the local cache; invalid JSON is rejected and changes nothing.</summary>
    public static bool Save(string? raw, string? path = null)
    {
        if (EmergencyPresetsCodec.Parse(raw) == null)
        {
            return false;
        }
        try
        {
            var file = path ?? CachePath;
            var dir = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(file, raw);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Whether an online-fetched emergency copy is cached locally.</summary>
    public static bool HasOnlineCopy(string? path = null)
    {
        try
        {
            var file = path ?? CachePath;
            return File.Exists(file) && EmergencyPresetsCodec.Parse(File.ReadAllText(file)) != null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>The snapshot of both public preset files as they are right now (no network).</summary>
    public static SurvivalSnapshot Snapshot()
    {
        var network = NetworkPresets.GetCurrent();
        return new SurvivalSnapshot(Load(), network, HasOnlineCopy(), !network.IsFallback);
    }

    /// <summary>
    /// Fetches both public preset files and caches whichever is valid. Direct first, then through the app's local
    /// mixed port when one is running. Never throws; a failure simply leaves the cached/bundled copy in place.
    /// </summary>
    public static async Task<bool> RefreshAsync()
    {
        var updated = false;
        try
        {
            var proxyPort = RescueFetcher.TryGetLocalPort();
            var raw = await RescueFetcher.GetStringAsync(EmergencyUrl, proxyPort: proxyPort).ConfigureAwait(false);
            if (raw != null && Save(raw))
            {
                updated = true;
            }
        }
        catch
        {
            // keep the cached/bundled copy
        }
        try
        {
            var result = await NetworkPresets.FetchAsync().ConfigureAwait(false);
            if (result.FromNetwork)
            {
                updated = true;
            }
        }
        catch
        {
            // keep the cached/bundled copy
        }
        return updated;
    }
}
