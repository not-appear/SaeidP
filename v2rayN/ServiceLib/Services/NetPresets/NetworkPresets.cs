using ServiceLib.Services.CleanIp;

namespace ServiceLib.Services.NetPresets;

/// <summary>
/// SaeidP Sp2: the shared live domain presets (presets/network-presets.json)
/// published from not-appear/SaeidPG on the saeidpg branch — the exact same
/// public raw URL the Android app fetches. It carries the current Aether SNI
/// names, Cloudflare Decoy222 domains and Cloudflare CIDRs. The app caches
/// the last good copy locally and falls back to built-in Dec 2026 defaults
/// when offline, so the ↻ pickers always offer something useful.
/// </summary>
public sealed class NetworkPresetsDocument
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    [JsonPropertyName("aether_sni")]
    public List<string> AetherSni { get; set; } = [];

    [JsonPropertyName("decoy_domains")]
    public List<string> DecoyDomains { get; set; } = [];

    [JsonPropertyName("cloudflare_ipv4_cidrs")]
    public List<string> CloudflareIpv4Cidrs { get; set; } = [];

    [JsonPropertyName("cloudflare_ipv6_cidrs")]
    public List<string> CloudflareIpv6Cidrs { get; set; } = [];

    [JsonPropertyName("default_ipv4")]
    public string DefaultIpv4 { get; set; } = CfDialModePreset.Ipv4DecoyServer;

    [JsonPropertyName("default_ipv6")]
    public string DefaultIpv6 { get; set; } = CfDialModePreset.DefaultIpv6;

    [JsonIgnore]
    public bool IsFallback { get; set; }

    [JsonIgnore]
    public string Source { get; set; } = "built-in defaults";

    public NetworkPresetsDocument Clone() => new()
    {
        Version = Version,
        UpdatedAt = UpdatedAt,
        AetherSni = [.. AetherSni],
        DecoyDomains = [.. DecoyDomains],
        CloudflareIpv4Cidrs = [.. CloudflareIpv4Cidrs],
        CloudflareIpv6Cidrs = [.. CloudflareIpv6Cidrs],
        DefaultIpv4 = DefaultIpv4,
        DefaultIpv6 = DefaultIpv6,
        IsFallback = IsFallback,
        Source = Source,
    };
}

public sealed record NetworkPresetsFetchResult(NetworkPresetsDocument Document, bool FromNetwork, bool FromCache,
    string Error = "");

public static class NetworkPresets
{
    /// <summary>The shared public presets URL (the same one SaeidPG publishes and reads).</summary>
    public const string SharedUrl =
        "https://raw.githubusercontent.com/not-appear/SaeidPG/saeidpg/presets/network-presets.json";

    public const string CacheFileName = "network-presets-cache.json";
    public const int MaxDomains = 100;
    public const int MaxCidrs = 64;

    public static readonly string[] DefaultAetherSni =
    [
        "chatgpt.com",
        "www.chatgpt.com",
        "chat.openai.com",
        "www.chess.com",
        "speedtest.net",
        "github.com",
        "grok.com",
        // SaeidP Sp7: the Dec 2026 watch named these as working SNI names (shared with SaeidPG's presets JSON)
        "speed.cloudflare.com",
        "ws.chatgpt.com",
        "tcr9i.chat.openai.com",
        "npmjs.com",
    ];

    public static readonly string[] DefaultDecoyDomains =
    [
        "chatgpt.com",
        "www.chatgpt.com",
        "chat.openai.com",
        "www.chess.com",
        "speedtest.net",
        "github.com",
        "grok.com",
        // SaeidP Sp7: the same Dec 2026 verified names as decoy domains
        "speed.cloudflare.com",
        "ws.chatgpt.com",
        "tcr9i.chat.openai.com",
        "npmjs.com",
    ];

    public static string CachePath => Utils.GetConfigPath(CacheFileName);

    /// <summary>The built-in offline defaults (Dec 2026 verified domains + Cloudflare ranges).</summary>
    public static NetworkPresetsDocument Fallback()
    {
        return new NetworkPresetsDocument
        {
            Version = 1,
            UpdatedAt = string.Empty,
            AetherSni = [.. DefaultAetherSni],
            DecoyDomains = [.. DefaultDecoyDomains],
            CloudflareIpv4Cidrs = [.. CleanIpCidrs.DefaultIpv4Cidrs],
            CloudflareIpv6Cidrs = [.. CleanIpCidrs.DefaultIpv6Cidrs],
            DefaultIpv4 = CfDialModePreset.Ipv4DecoyServer,
            DefaultIpv6 = CfDialModePreset.DefaultIpv6,
            IsFallback = true,
            Source = "built-in defaults",
        };
    }

    /// <summary>
    /// Parses and validates the shared JSON safely. Unknown/missing fields
    /// fall back per field to the built-in defaults; invalid entries are
    /// dropped; oversized lists are capped; malformed JSON returns null.
    /// </summary>
    public static NetworkPresetsDocument? Parse(string? json, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "Empty presets document.";
            return null;
        }
        try
        {
            // SaeidP Sp2: DOM parsing — no reflection, so it works under
            // trimming/AOT too and keeps one malformed field from sinking the rest.
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "Presets JSON root is not an object.";
                return null;
            }
            var root = doc.RootElement;
            var parsed = new NetworkPresetsDocument
            {
                Version = ReadInt(root, "version", 1),
                UpdatedAt = ReadString(root, "updated_at", ""),
                AetherSni = ReadStringList(root, "aether_sni"),
                DecoyDomains = ReadStringList(root, "decoy_domains"),
                CloudflareIpv4Cidrs = ReadStringList(root, "cloudflare_ipv4_cidrs"),
                CloudflareIpv6Cidrs = ReadStringList(root, "cloudflare_ipv6_cidrs"),
                DefaultIpv4 = ReadString(root, "default_ipv4", CfDialModePreset.Ipv4DecoyServer),
                DefaultIpv6 = ReadString(root, "default_ipv6", CfDialModePreset.DefaultIpv6),
            };
            var normalized = Normalize(parsed);
            normalized.IsFallback = false;
            normalized.Source = "GitHub live presets";
            return normalized;
        }
        catch (Exception ex)
        {
            error = $"Invalid presets JSON: {ex.Message}";
            return null;
        }
    }

    private static string? GetProperty(JsonElement root, string name)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.Number => property.Value.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => null,
                };
            }
        }
        return null;
    }

    private static string ReadString(JsonElement root, string name, string fallback)
        => GetProperty(root, name) is { Length: > 0 } value ? value : fallback;

    private static int ReadInt(JsonElement root, string name, int fallback)
        => int.TryParse(GetProperty(root, name), out var value) && value > 0 ? value : fallback;

    private static List<string> ReadStringList(JsonElement root, string name)
    {
        var list = new List<string>();
        foreach (var property in root.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (property.Value.ValueKind != JsonValueKind.Array)
            {
                return list;
            }
            foreach (var item in property.Value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var text = item.GetString();
                    if (text.IsNotEmpty())
                    {
                        list.Add(text!);
                    }
                    if (list.Count >= MaxDomains)
                    {
                        break;
                    }
                }
            }
            return list;
        }
        return list;
    }

    /// <summary>Validates each field, falling back to defaults where a field has nothing usable.</summary>
    public static NetworkPresetsDocument Normalize(NetworkPresetsDocument raw)
    {
        var fallback = Fallback();
        var sni = CleanDomains(raw.AetherSni, fallback.AetherSni);
        var decoy = CleanDomains(raw.DecoyDomains, fallback.DecoyDomains);
        var v4 = CleanCidrs(raw.CloudflareIpv4Cidrs, fallback.CloudflareIpv4Cidrs, requireV4: true);
        var v6 = CleanCidrs(raw.CloudflareIpv6Cidrs, fallback.CloudflareIpv6Cidrs, requireV4: false);
        return new NetworkPresetsDocument
        {
            Version = raw.Version > 0 ? raw.Version : 1,
            UpdatedAt = (raw.UpdatedAt ?? string.Empty).Trim(),
            AetherSni = sni,
            DecoyDomains = decoy,
            CloudflareIpv4Cidrs = v4,
            CloudflareIpv6Cidrs = v6,
            DefaultIpv4 = CfDialModePreset.NormalizeIpv4(raw.DefaultIpv4) ?? fallback.DefaultIpv4,
            DefaultIpv6 = CfDialModePreset.NormalizeIpv6(raw.DefaultIpv6) ?? fallback.DefaultIpv6,
            IsFallback = raw.IsFallback,
            Source = raw.Source,
        };
    }

    private static List<string> CleanDomains(IEnumerable<string>? raw, IReadOnlyList<string> fallback)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in raw ?? [])
        {
            var normalized = CfDialModePreset.NormalizeDecoyDomain(item);
            if (normalized != null && seen.Add(normalized))
            {
                list.Add(normalized);
                if (list.Count >= MaxDomains)
                {
                    break;
                }
            }
        }
        return list.Count > 0 ? list : [.. fallback];
    }

    private static List<string> CleanCidrs(IEnumerable<string>? raw, IReadOnlyList<string> fallback, bool requireV4)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in raw ?? [])
        {
            var text = item?.Trim();
            if (text.IsNullOrEmpty())
            {
                continue;
            }
            var parsed = CleanIpCidrs.ParseCidr(text);
            if (parsed.Network == null)
            {
                continue;
            }
            var v4 = parsed.Network.AddressFamily == AddressFamily.InterNetwork;
            if (v4 != requireV4)
            {
                continue;
            }
            if (seen.Add(text))
            {
                list.Add(text);
                if (list.Count >= MaxCidrs)
                {
                    break;
                }
            }
        }
        return list.Count > 0 ? list : [.. fallback];
    }

    /// <summary>Writes the document JSON with Utf8JsonWriter (no reflection metadata; AOT/trim-safe).</summary>
    public static string Serialize(NetworkPresetsDocument doc)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", doc.Version);
            writer.WriteString("updated_at", doc.UpdatedAt ?? string.Empty);
            WriteArray(writer, "aether_sni", doc.AetherSni);
            WriteArray(writer, "decoy_domains", doc.DecoyDomains);
            WriteArray(writer, "cloudflare_ipv4_cidrs", doc.CloudflareIpv4Cidrs);
            WriteArray(writer, "cloudflare_ipv6_cidrs", doc.CloudflareIpv6Cidrs);
            writer.WriteString("default_ipv4", doc.DefaultIpv4);
            writer.WriteString("default_ipv6", doc.DefaultIpv6);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteArray(Utf8JsonWriter writer, string name, IEnumerable<string>? values)
    {
        writer.WriteStartArray(name);
        foreach (var value in values ?? [])
        {
            writer.WriteStringValue(value);
        }
        writer.WriteEndArray();
    }

    public static NetworkPresetsDocument LoadCached(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                if (Parse(json, out _) is { } doc)
                {
                    doc.Source = "cached GitHub presets";
                    return doc;
                }
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("NetworkPresets", ex);
        }
        return Fallback();
    }

    public static void SaveCached(string path, NetworkPresetsDocument doc)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (dir.IsNotEmpty())
            {
                Directory.CreateDirectory(dir);
            }
            var copy = doc.Clone();
            copy.IsFallback = false;
            File.WriteAllText(path, Serialize(copy));
        }
        catch (Exception ex)
        {
            Logging.SaveLog("NetworkPresets", ex);
        }
    }

    /// <summary>
    /// Fetches the shared JSON with a short timeout, validates it and caches
    /// the good copy. Offline or invalid → the cached copy, else the built-in
    /// fallback (never throws).
    /// </summary>
    public static async Task<NetworkPresetsFetchResult> FetchAsync(HttpClient? client = null, CancellationToken ct = default)
    {
        var error = string.Empty;
        try
        {
            using var owned = client == null ? new HttpClient { Timeout = TimeSpan.FromSeconds(8) } : null;
            var http = client ?? owned!;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("SaeidP");
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
            var json = await http.GetStringAsync(SharedUrl, timeoutCts.Token).ConfigureAwait(false);
            if (Parse(json, out error) is { } doc)
            {
                SaveCached(CachePath, doc);
                return new NetworkPresetsFetchResult(doc, true, false);
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        var cached = LoadCached(CachePath);
        if (!cached.IsFallback)
        {
            return new NetworkPresetsFetchResult(cached, false, true, error);
        }
        return new NetworkPresetsFetchResult(cached, false, false, error);
    }

    /// <summary>Current best list without any network call: cached copy if any, else built-in.</summary>
    public static NetworkPresetsDocument GetCurrent() => LoadCached(CachePath);
}
