namespace ServiceLib.Services.Rescue;

/// <summary>SaeidP Sp8: the three fetch tiers of the encrypted survival bundle, in order.</summary>
public enum SurvivalTier
{
    GitHub,
    Altare,
    Custom,
}

/// <summary>One tier entry to try: which tier and the exact URL to fetch.</summary>
public sealed record SurvivalTierSource(SurvivalTier Tier, string Url);

/// <summary>The display label of a tier (GitHub / Altare / Custom).</summary>
public static class SurvivalTierExtensions
{
    public static string Label(this SurvivalTier tier) => tier switch
    {
        SurvivalTier.GitHub => "GitHub",
        SurvivalTier.Altare => "Altare",
        SurvivalTier.Custom => "Custom",
        _ => string.Empty,
    };

    public static string Id(this SurvivalTier tier) => tier switch
    {
        SurvivalTier.GitHub => "github",
        SurvivalTier.Altare => "altare",
        SurvivalTier.Custom => "custom",
        _ => string.Empty,
    };
}

/// <summary>Result of deciding what one fetched blob means for the currently accepted bundle version.</summary>
public abstract record SurvivalFetchDecision
{
    private SurvivalFetchDecision()
    {
    }

    public sealed record Accepted(SurvivalBundle Bundle) : SurvivalFetchDecision;

    public sealed record WrongPassphrase : SurvivalFetchDecision;

    public sealed record InvalidFormat : SurvivalFetchDecision;

    public sealed record RollbackRefused(int FoundVersion, int ExistingVersion) : SurvivalFetchDecision;
}

/// <summary>Outcome of running the tier ladder once.</summary>
public sealed record SurvivalOutcome(
    bool Ok,
    SurvivalBundle? Bundle = null,
    SurvivalTier? Source = null,
    byte[]? AcceptedBlob = null,
    bool WrongPassphrase = false,
    bool RollbackRefused = false,
    int Attempted = 0,
    string Message = "");

/// <summary>What the Rescue Tools badge and the settings panel show.</summary>
public sealed record SurvivalStatus(
    string Source,
    string SourceLabel,
    string UpdatedAt,
    int BundleVersion,
    string GuideVersion,
    bool Warn,
    string Message);

/// <summary>
/// SaeidP Sp8: pure fetch-ladder logic of the encrypted survival bundle (the same rules as SaeidPG 2.4.9-Spg16
/// SurvivalBundleRunner.kt) — tier order, https-only custom mirror, anti-rollback by <c>bundleVersion</c>, GCM
/// tamper / wrong-passphrase handling and freshness. No network and no clock here: everything is unit-tested.
/// </summary>
public static class SurvivalBundleRunner
{
    /// <summary>Tier 1 (primary): the encrypted blob committed in the public SaeidPG repository — the live file.</summary>
    public const string Tier1Url = "https://raw.githubusercontent.com/not-appear/SaeidPG/saeidpg/presets/survival.enc";

    /// <summary>Tier 2 (mirror #1): public HTTPS mirror on Altare. Encrypted blob only — zero secrets in the URL.</summary>
    public const string Tier2Url = "https://social-monitor.go.altare.global/spg16-mirror/survival.enc";

    /// <summary>A cached bundle fetched longer ago than this is marked stale (warning tint).</summary>
    public const long FreshWindowMs = 24L * 60L * 60L * 1000L;

    private const int MaxCustomUrlChars = 500;

    /// <summary>
    /// Normalizes the optional Tier-3 custom mirror URL. Blank stays blank (null); anything that is not a plain
    /// https URL with a dotted host, no credentials and no whitespace is rejected. The app hardcodes no custom URL.
    /// </summary>
    public static string? ValidCustomMirrorUrl(string? raw)
    {
        var text = raw?.Trim() ?? string.Empty;
        if (text.Length == 0 || text.Length > MaxCustomUrlChars)
        {
            return null;
        }
        if (text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return null;
        }
        if (text.Contains('@'))
        {
            return null;
        }
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            return null;
        }
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return null;
        }
        var host = uri.Host.ToLowerInvariant();
        if (host.Length == 0 || !host.Contains('.') || host == "localhost")
        {
            return null;
        }
        return text;
    }

    /// <summary>The exact fetch order: GitHub, then Altare, then the user's custom mirror only when one is entered.</summary>
    public static List<SurvivalTierSource> TierSources(string? customUrl)
    {
        var output = new List<SurvivalTierSource>
        {
            new(SurvivalTier.GitHub, Tier1Url),
            new(SurvivalTier.Altare, Tier2Url),
        };
        var custom = ValidCustomMirrorUrl(customUrl);
        if (custom != null)
        {
            output.Add(new SurvivalTierSource(SurvivalTier.Custom, custom));
        }
        return output;
    }

    /// <summary>
    /// Decides what one fetched blob means. Tampered bytes / a wrong passphrase fail GCM authentication and are
    /// reported as <see cref="SurvivalFetchDecision.WrongPassphrase" />; an older <c>bundleVersion</c> than the
    /// accepted one is refused as <see cref="SurvivalFetchDecision.RollbackRefused" />.
    /// </summary>
    public static SurvivalFetchDecision Decide(int existingVersion, byte[]? blob, string passphrase, int iterations = SurvivalBundleCrypto.Iterations)
    {
        if (blob == null || blob.Length == 0)
        {
            return new SurvivalFetchDecision.InvalidFormat();
        }
        var result = SurvivalBundleCrypto.Decrypt(passphrase, blob, iterations);
        if (result.Status == SurvivalCryptoStatus.InvalidFormat)
        {
            return new SurvivalFetchDecision.InvalidFormat();
        }
        if (result.Status == SurvivalCryptoStatus.WrongPassphrase || result.Plaintext == null)
        {
            return new SurvivalFetchDecision.WrongPassphrase();
        }
        var bundle = SurvivalBundleCodec.ParseBytes(result.Plaintext);
        if (bundle == null)
        {
            return new SurvivalFetchDecision.InvalidFormat();
        }
        if (bundle.BundleVersion < existingVersion)
        {
            return new SurvivalFetchDecision.RollbackRefused(bundle.BundleVersion, existingVersion);
        }
        return new SurvivalFetchDecision.Accepted(bundle);
    }

    /// <summary>
    /// Runs the whole ladder: tries each tier in order with <paramref name="fetch" /> (null = unavailable), accepts
    /// the first valid bundle that is not older than <paramref name="existingVersion" />, continues past
    /// invalid/old responses, and reports a wrong passphrase when a fetched blob failed GCM authentication on every
    /// tier that answered. Nothing is written here.
    /// </summary>
    public static async Task<SurvivalOutcome> RunAsync(
        string passphrase,
        int existingVersion,
        string? customUrl,
        Func<string, Task<byte[]?>> fetch,
        int iterations = SurvivalBundleCrypto.Iterations)
    {
        if (string.IsNullOrWhiteSpace(passphrase))
        {
            return new SurvivalOutcome(false, Attempted: 0, Message: "رمز بسته وارد نشده است");
        }
        var attempted = 0;
        var wrongPassphrase = false;
        SurvivalFetchDecision.RollbackRefused? rollback = null;
        foreach (var source in TierSources(customUrl))
        {
            byte[]? bytes;
            try
            {
                bytes = await fetch(source.Url).ConfigureAwait(false);
            }
            catch
            {
                bytes = null;
            }
            if (bytes == null || bytes.Length == 0)
            {
                continue;
            }
            attempted++;
            switch (Decide(existingVersion, bytes, passphrase, iterations))
            {
                case SurvivalFetchDecision.Accepted accepted:
                    return new SurvivalOutcome(
                        true,
                        accepted.Bundle,
                        source.Tier,
                        bytes,
                        Attempted: attempted,
                        Message: $"از {source.Tier.Label()} خوانده شد");

                case SurvivalFetchDecision.WrongPassphrase:
                    wrongPassphrase = true;
                    break;

                case SurvivalFetchDecision.RollbackRefused refused:
                    rollback = refused;
                    break;
            }
        }

        if (wrongPassphrase)
        {
            return new SurvivalOutcome(
                false,
                WrongPassphrase: true,
                Attempted: attempted,
                Message: "رمز نادرست است یا بایت‌های بسته دست‌کاری شده‌اند؛ بستهٔ سالم قبلی دست‌نخورده ماند");
        }
        if (rollback != null)
        {
            return new SurvivalOutcome(
                false,
                RollbackRefused: true,
                Attempted: attempted,
                Message: $"نسخهٔ {rollback.FoundVersion} قدیمی‌تر از نسخهٔ پذیرفته‌شدهٔ {rollback.ExistingVersion} است؛ رد شد");
        }
        if (attempted == 0)
        {
            return new SurvivalOutcome(false, Attempted: 0, Message: "هیچ منبعی در دسترس نبود");
        }
        return new SurvivalOutcome(false, Attempted: attempted, Message: "پاسخ منابع بستهٔ معتبر نبود");
    }

    /// <summary>True when the cached bundle was never fetched or is older than <see cref="FreshWindowMs" />.</summary>
    public static bool IsStale(long fetchedAtMs, long nowMs) => fetchedAtMs <= 0L || nowMs - fetchedAtMs > FreshWindowMs;

    /// <summary>Builds the status badge from the active bundle and the stored source metadata.</summary>
    public static SurvivalStatus StatusFor(
        SurvivalBundle? bundle,
        string? sourceId,
        long fetchedAtMs,
        long nowMs,
        bool hasPassphrase,
        string message = "")
    {
        if (bundle == null)
        {
            var offlineText = !hasPassphrase
                ? "رمز بسته وارد نشده — از «تنظیمات بسته» رمز را وارد کن."
                : message.Length > 0
                    ? message
                    : "بستهٔ کش سالم نیست یا رمز درست نیست — نسخهٔ داخلی آفلاین نمایش داده می‌شود.";
            return new SurvivalStatus("offline", "آفلاین داخلی", string.Empty, 1, string.Empty, true, offlineText);
        }
        var namedLabel = sourceId?.ToLowerInvariant() switch
        {
            "github" => "GitHub",
            "altare" => "Altare",
            "custom" => "Custom",
            _ => "Cache",
        };
        var stale = IsStale(fetchedAtMs, nowMs);
        var label = stale ? "Cache" : namedLabel;
        var text = message.Length > 0
            ? message
            : stale
                ? "نسخهٔ کش ذخیره‌شده قدیمی است (بیش از ۲۴ ساعت)؛ اگر اینترنت داری به‌روزرسانی را بزن."
                : string.Empty;
        return new SurvivalStatus(
            stale ? "cache" : sourceId?.ToLowerInvariant() ?? "cache",
            label,
            bundle.UpdatedAt,
            bundle.BundleVersion,
            bundle.GuideVersion,
            stale || message.Length > 0,
            text);
    }
}
