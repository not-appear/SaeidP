using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ServiceLib.Services.Rescue;

/// <summary>One copyable item of a rescue section; <see cref="Kind" /> is empty for a plain copy item.</summary>
public sealed record SurvivalItem(string Label, string Value, string Note = "", string Kind = "");

/// <summary>One previous entry kept in a section's collapsed history drawer (same shape plus when it was last seen).</summary>
public sealed record SurvivalHistoryItem(string Label, string Value, string Note = "", string Kind = "", string LastSeenAt = "");

/// <summary>One rescue section: a title, an optional note/warning, its copyable items and its history drawer.</summary>
public sealed record SurvivalSection(
    string Id,
    string Title,
    string Note,
    string Warn,
    string GuideAnchor,
    List<SurvivalItem> Items,
    List<SurvivalHistoryItem> History);

/// <summary>The data-first part of the bundle that the Rescue Tools window renders (no HTML).</summary>
public sealed record SurvivalRescueData(List<SurvivalSection> Sections);

/// <summary>
/// SaeidP Sp8: the decrypted live survival bundle schema (<c>schema: 1</c>) — the same JSON SaeidPG 2.4.9-Spg16
/// reads from <c>presets/survival.enc</c>.
/// </summary>
public sealed record SurvivalBundle(
    int Schema,
    int BundleVersion,
    string UpdatedAt,
    string Title,
    string GuideVersion,
    SurvivalRescueData RescueData,
    string? GuideHtml = null);

/// <summary>Pure validator/parser of the decrypted bundle JSON (unit-tested; no network, no clock).</summary>
public static class SurvivalBundleCodec
{
    public const int SupportedSchema = 1;
    public const int MaxGuideHtmlChars = 2_500_000;
    public const int MaxSections = 40;
    public const int MaxItemsPerSection = 250;
    public const int MaxHistoryPerSection = 25;
    public const int MaxValueChars = 4096;
    public const int MaxLabelChars = 300;
    public const int MaxNoteChars = 2000;

    /// <summary>Kinds that SaeidP can recognise natively (selection/copy only, never auto-connect).</summary>
    public static readonly IReadOnlySet<string> NativeKinds = new HashSet<string>(StringComparer.Ordinal)
    {
        "clean_ip",
        "sni",
        "warp_masque_h3_1",
        "warp_masque_h3_2",
        "warp_wireguard",
    };

    /// <summary>Kinds kept from the bundle; anything else becomes a plain copy item.</summary>
    private static readonly HashSet<string> KnownKinds = new(NativeKinds, StringComparer.Ordinal)
    {
        "resolver",
        "psiphon_proxy",
        "url",
    };

    public static SurvivalBundle? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            return ParseObject(doc.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static SurvivalBundle? ParseBytes(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0)
        {
            return null;
        }
        try
        {
            return Parse(System.Text.Encoding.UTF8.GetString(bytes));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static SurvivalBundle? ParseObject(JsonElement obj)
    {
        var schema = Int(obj, "schema");
        if (schema != SupportedSchema)
        {
            return null;
        }
        var bundleVersion = Int(obj, "bundleVersion");
        if (bundleVersion is null or < 1)
        {
            return null;
        }
        var updatedAt = Str(obj, "updatedAt").Trim();
        if (updatedAt.Length == 0 || updatedAt.Length > 80)
        {
            return null;
        }
        var title = Str(obj, "title").Trim();
        title = title.Length > MaxLabelChars ? title[..MaxLabelChars] : title;
        if (title.Length == 0)
        {
            title = "SaeidP Survival Bundle";
        }
        var guideVersion = Str(obj, "guideVersion").Trim();
        guideVersion = guideVersion.Length > 80 ? guideVersion[..80] : guideVersion;
        var rescueData = RescueData(obj);
        var guideHtml = Str(obj, "guideHtml").Trim();
        if (guideHtml.Length == 0 || guideHtml.Length > MaxGuideHtmlChars)
        {
            guideHtml = null!;
        }
        if (rescueData.Sections.Count == 0 && guideHtml == null)
        {
            return null;
        }
        return new SurvivalBundle(schema.Value, bundleVersion.Value, updatedAt, title, guideVersion, rescueData, guideHtml);
    }

    private static SurvivalRescueData RescueData(JsonElement root)
    {
        if (!root.TryGetProperty("rescueData", out var obj) || obj.ValueKind != JsonValueKind.Object)
        {
            return new SurvivalRescueData([]);
        }
        if (!obj.TryGetProperty("sections", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return new SurvivalRescueData([]);
        }
        var output = new List<SurvivalSection>();
        foreach (var item in array.EnumerateArray())
        {
            if (output.Count >= MaxSections)
            {
                break;
            }
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var id = SanitizeId(Str(item, "id"));
            var title = CleanText(Str(item, "title"), MaxLabelChars);
            if (id.Length == 0 || title.Length == 0)
            {
                continue;
            }
            if (output.Any(s => s.Id == id))
            {
                continue;
            }
            var currentItems = Items(item);
            output.Add(new SurvivalSection(
                id,
                title,
                CleanText(Str(item, "note"), MaxNoteChars),
                CleanText(Str(item, "warn"), MaxNoteChars),
                SanitizeId(Str(item, "guideAnchor")),
                currentItems,
                History(item, currentItems)));
        }
        return new SurvivalRescueData(output);
    }

    private static List<SurvivalItem> Items(JsonElement section)
    {
        var output = new List<SurvivalItem>();
        if (!section.TryGetProperty("items", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return output;
        }
        foreach (var row in array.EnumerateArray())
        {
            if (output.Count >= MaxItemsPerSection)
            {
                break;
            }
            if (row.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var value = CleanValue(Str(row, "value"));
            if (value.Length == 0)
            {
                continue;
            }
            var rawKind = Str(row, "kind").Trim().ToLowerInvariant();
            output.Add(new SurvivalItem(
                CleanText(Str(row, "label"), MaxLabelChars),
                value,
                CleanText(Str(row, "note"), MaxNoteChars),
                KnownKinds.Contains(rawKind) ? rawKind : string.Empty));
        }
        return output;
    }

    /// <summary>
    /// Optional per-section history. Values that are already current items are skipped, duplicates by value keep the
    /// first (newest-first) row, malformed rows are skipped individually and the list is capped at
    /// <see cref="MaxHistoryPerSection" />.
    /// </summary>
    private static List<SurvivalHistoryItem> History(JsonElement section, List<SurvivalItem> currentItems)
    {
        var output = new List<SurvivalHistoryItem>();
        if (!section.TryGetProperty("history", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return output;
        }
        var seen = new HashSet<string>(currentItems.Select(i => i.Value), StringComparer.Ordinal);
        foreach (var row in array.EnumerateArray())
        {
            if (output.Count >= MaxHistoryPerSection)
            {
                break;
            }
            if (row.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var value = CleanValue(Str(row, "value"));
            if (value.Length == 0 || !seen.Add(value))
            {
                continue;
            }
            var rawKind = Str(row, "kind").Trim().ToLowerInvariant();
            output.Add(new SurvivalHistoryItem(
                CleanText(Str(row, "label"), MaxLabelChars),
                value,
                CleanText(Str(row, "note"), MaxNoteChars),
                KnownKinds.Contains(rawKind) ? rawKind : string.Empty,
                CleanText(Str(row, "lastSeenAt"), 40)));
        }
        return output;
    }

    private static string SanitizeId(string raw)
    {
        var text = raw.Trim().ToLowerInvariant();
        var chars = text.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').Take(64).ToArray();
        return new string(chars);
    }

    /// <summary>Strips control characters (except newline/tab) so a bundle value can never confuse the page.</summary>
    private static string CleanValue(string raw)
    {
        var text = raw.Trim();
        var chars = text.Where(c => c == '\n' || c == '\t' || !char.IsControl(c)).Take(MaxValueChars).ToArray();
        return new string(chars);
    }

    private static string CleanText(string raw, int max)
    {
        var text = raw.Trim();
        var chars = text.Where(c => c == '\n' || !char.IsControl(c)).Take(max).ToArray();
        return new string(chars);
    }

    private static int? Int(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number)
        {
            return null;
        }
        return element.TryGetInt32(out var value) ? value : null;
    }

    private static string Str(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }
        return element.GetString() ?? string.Empty;
    }

    /// <summary>
    /// The bundle as JSON for the Rescue Tools page and the offline export: metadata + <c>rescueData</c> only —
    /// never <c>guideHtml</c>, which can be hundreds of kilobytes and is not part of the rescue data.
    /// </summary>
    public static string ToRescueJson(SurvivalBundle bundle)
    {
        var root = new JsonObject
        {
            ["schema"] = bundle.Schema,
            ["bundleVersion"] = bundle.BundleVersion,
            ["updatedAt"] = bundle.UpdatedAt,
            ["title"] = bundle.Title,
            ["guideVersion"] = bundle.GuideVersion,
        };
        var sections = new JsonArray();
        foreach (var sec in bundle.RescueData.Sections)
        {
            var s = new JsonObject
            {
                ["id"] = sec.Id,
                ["title"] = sec.Title,
            };
            if (sec.Note.Length > 0)
            {
                s["note"] = sec.Note;
            }
            if (sec.Warn.Length > 0)
            {
                s["warn"] = sec.Warn;
            }
            if (sec.GuideAnchor.Length > 0)
            {
                s["guideAnchor"] = sec.GuideAnchor;
            }
            var items = new JsonArray();
            foreach (var item in sec.Items)
            {
                var i = new JsonObject
                {
                    ["label"] = item.Label,
                    ["value"] = item.Value,
                };
                if (item.Note.Length > 0)
                {
                    i["note"] = item.Note;
                }
                if (item.Kind.Length > 0)
                {
                    i["kind"] = item.Kind;
                }
                items.Add(i);
            }
            s["items"] = items;
            if (sec.History.Count > 0)
            {
                var history = new JsonArray();
                foreach (var h in sec.History)
                {
                    var o = new JsonObject
                    {
                        ["label"] = h.Label,
                        ["value"] = h.Value,
                    };
                    if (h.Note.Length > 0)
                    {
                        o["note"] = h.Note;
                    }
                    if (h.Kind.Length > 0)
                    {
                        o["kind"] = h.Kind;
                    }
                    if (h.LastSeenAt.Length > 0)
                    {
                        o["lastSeenAt"] = h.LastSeenAt;
                    }
                    history.Add(o);
                }
                s["history"] = history;
            }
            sections.Add(s);
        }
        root["rescueData"] = new JsonObject { ["sections"] = sections };
        return root.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }
}

/// <summary>
/// SaeidP Sp8: the built-in offline baseline of the Rescue Tools window — the same public baseline SaeidPG carries
/// in its quick-tips page, embedded as <c>rescue-baseline.json</c> so the window works with no network and no
/// passphrase at all. It holds only public values (CDN IPs, SNIs, resolvers, public links).
/// </summary>
public static class SurvivalBaseline
{
    public const string ResourceName = "ServiceLib.Assets.rescue-baseline.json";

    private static readonly Lazy<SurvivalBundle?> _current = new(Load);

    /// <summary>The embedded baseline bundle (never null at runtime; a tiny in-code copy stands in if the resource is missing).</summary>
    public static SurvivalBundle Current => _current.Value ?? Minimal;

    private static SurvivalBundle? Load()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream == null)
            {
                return null;
            }
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return SurvivalBundleCodec.ParseBytes(memory.ToArray());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Last-resort copy in code in case the embedded resource is ever stripped by a build.</summary>
    private static SurvivalBundle Minimal => new(
        1,
        1,
        "2027-01-01",
        "SaeidP Survival Bundle (offline baseline)",
        "8.0.7-Sp8",
        new SurvivalRescueData(
        [
            new SurvivalSection(
                "cdn-ips",
                "آی‌پی‌های تمیز CDN (Cloudflare)",
                "در dialMode (Decoy222) و CDN fronting IPs در Aether استفاده می‌شوند.",
                string.Empty,
                "h-cdn-ips",
                [
                    new SurvivalItem("Cloudflare · dialMode Decoy222 (پیش‌فرض)", "188.114.99.0", Kind: "clean_ip"),
                    new SurvivalItem("Cloudflare CDN · گزینهٔ دوم", "104.16.0.1", Kind: "clean_ip"),
                    new SurvivalItem("Cloudflare CDN · گزینهٔ سوم", "162.159.0.1", Kind: "clean_ip"),
                ],
                []),
            new SurvivalSection(
                "sni",
                "دامنه‌های SNI / Decoy",
                "برای MASQUE SNI، Decoy222 و CDN fronting.",
                string.Empty,
                "h-sni",
                [
                    new SurvivalItem("SNI #1", "chatgpt.com", Kind: "sni"),
                    new SurvivalItem("SNI #2", "www.chatgpt.com", Kind: "sni"),
                    new SurvivalItem("SNI #3", "chat.openai.com", Kind: "sni"),
                ],
                []),
        ]));
}
