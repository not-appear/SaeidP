namespace ServiceLib.Services.CfDialMode;

/// <summary>
/// SaeidP (SaeidPG layer): the reversible Cloudflare dialMode preset (the patterniha recipe),
/// per config AND per subscription — a port of SaeidPG's CloudflareDialModePreset.kt.
///
/// The preset replaces five profile fields in one of two modes:
///  - Mode 1 — IPv4 Decoy222 (the default): Address = 188.114.99.0 (editable), DialMode =
///    "Decoy222.auto.&lt;domain&gt;" (default chatgpt.com, editable; exact prefix case preserved),
///    Finalmask and EchConfigList cleared (""), Fingerprint = chrome.
///  - Mode 2 — IPv6 oob.0: Address = a Cloudflare IPv6 literal (default 2606:4700:3030::6815:1001,
///    editable), DialMode = "oob.0"; Finalmask, EchConfigList and Fingerprint are kept as they are.
///
/// Turning the preset off restores all five fields byte-for-byte from the snapshot captured ONLY on the
/// transition OFF → ON (never overwritten while on), so switching Mode 1 → Mode 2 → OFF never leaves a
/// Mode 1 mutation behind.
///
/// Precedence rule: every active preset has a source — PROFILE for a per-config switch, SUBSCRIPTION for
/// the preset of the profile's subscription. A subscription preset applies to the eligible profiles of
/// that subscription whose source is none or SUBSCRIPTION and leaves explicit PROFILE overrides intact.
///
/// Everything here is pure and unit-tested in CfDialModePresetTests.
/// </summary>
public static class CfDialModePreset
{
    public const string ModeIpv4Decoy = "IPV4_DECOY";
    public const string ModeIpv6Oob = "IPV6_OOB";

    public const string SourceProfile = "PROFILE";
    public const string SourceSubscription = "SUBSCRIPTION";

    /// <summary>Mode 1 defaults — exact case as requested; the IPv4 and decoy domain are editable.</summary>
    public const string Ipv4DecoyServer = "188.114.99.0";
    public const string Ipv4DecoyDomain = "chatgpt.com";
    public const string Ipv4DecoyDialModePrefix = "Decoy222.auto.";
    public const string Ipv4DecoyDialMode = Ipv4DecoyDialModePrefix + Ipv4DecoyDomain;
    public const string Ipv4DecoyFingerprint = "chrome";

    /// <summary>Mode 2 values.</summary>
    public const string Ipv6OobDialMode = "oob.0";

    /// <summary>Cloudflare proxy IPv6 literal from 2606:4700::/32, used when the IPv6 field is blank.</summary>
    public const string DefaultIpv6 = "2606:4700:3030::6815:1001";

    public const string SkipNotEligible = "NOT_ELIGIBLE";

    private static readonly HashSet<EConfigType> EligibleTypes =
    [
        EConfigType.VLESS,
        EConfigType.VMess,
        EConfigType.Trojan,
        EConfigType.Shadowsocks,
        EConfigType.SOCKS,
        EConfigType.HTTP,
    ];

    private static readonly System.Reflection.MethodInfo MemberwiseCloneMethod =
        typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

    private static ProfileItem Clone(ProfileItem profile)
        => (ProfileItem)MemberwiseCloneMethod.Invoke(profile, null)!;

    /// <summary>Mode 1 is the default: an unknown or blank mode resolves to IPV4_DECOY.</summary>
    public static string NormalizedMode(string? mode)
        => mode == ModeIpv6Oob ? ModeIpv6Oob : ModeIpv4Decoy;

    public static bool IsEligible(ProfileItem? profile)
        => profile != null && EligibleTypes.Contains(profile.ConfigType);

    /// <summary>The short label used on the config badge: "Decoy222" or "oob.0".</summary>
    public static string ModeLabel(string? mode)
        => NormalizedMode(mode) == ModeIpv6Oob ? "oob.0" : "Decoy222";

    /// <summary>The active mode of a profile, or null when the preset is off.</summary>
    public static string? ActiveMode(ProfileItem? profile)
        => profile is { CfDialModeEnabled: true } ? NormalizedMode(profile.CfDialModeMode) : null;

    public static string? ActiveMode(bool enabled, string? mode)
        => enabled ? NormalizedMode(mode) : null;

    /// <summary>
    /// Validates an IPv6 literal, with or without surrounding brackets. Returns the address trimmed and
    /// without brackets, or null when invalid (an embedded IPv4 tail is accepted).
    /// </summary>
    public static string? NormalizeIpv6(string? raw)
    {
        if (raw == null)
        {
            return null;
        }
        var text = raw.Trim();
        if (text.Length >= 2 && text.StartsWith('[') && text.EndsWith(']'))
        {
            text = text[1..^1].Trim();
        }
        if (text.Length == 0)
        {
            return null;
        }
        if (text.Contains('[') || text.Contains(']'))
        {
            return null;
        }
        // A zone index (fe80::1%eth0) is not something a proxy address should carry.
        if (text.Contains('%'))
        {
            return null;
        }

        var firstDouble = text.IndexOf("::", StringComparison.Ordinal);
        if (firstDouble >= 0 && text.IndexOf("::", firstDouble + 2, StringComparison.Ordinal) >= 0)
        {
            return null;
        }
        var compressed = firstDouble >= 0;
        var headText = compressed ? text[..firstDouble] : text;
        var tailText = compressed ? text[(firstDouble + 2)..] : string.Empty;
        if (headText.StartsWith(':') || headText.EndsWith(':'))
        {
            return null;
        }
        if (tailText.StartsWith(':') || tailText.EndsWith(':'))
        {
            return null;
        }
        if (!compressed && (text.StartsWith(':') || text.EndsWith(':')))
        {
            return null;
        }

        var head = headText.Length == 0 ? [] : headText.Split(':');
        var tail = tailText.Length == 0 ? [] : tailText.Split(':');
        var tokens = head.Concat(tail).ToArray();
        var groups = 0;
        for (var index = 0; index < tokens.Length; index++)
        {
            var token = tokens[index];
            if (token.Length == 0)
            {
                return null;
            }
            if (token.Contains('.'))
            {
                // An embedded IPv4 tail counts as two groups and may only be the last token.
                if (index != tokens.Length - 1 || !IsIpv4Tail(token))
                {
                    return null;
                }
                groups += 2;
            }
            else
            {
                if (token.Length is < 1 or > 4)
                {
                    return null;
                }
                if (token.Any(c => !Uri.IsHexDigit(c)))
                {
                    return null;
                }
                groups += 1;
            }
        }
        return compressed
            ? groups <= 7 ? text : null
            : groups == 8 ? text : null;
    }

    private static bool IsIpv4Tail(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 4)
        {
            return false;
        }
        return parts.All(part =>
            part.Length is > 0 and <= 3
            && part.All(char.IsAsciiDigit)
            && int.TryParse(part, out var value) && value is >= 0 and <= 255);
    }

    public static bool IsValidIpv6(string? raw) => NormalizeIpv6(raw) != null;

    /// <summary>The IPv6 address actually written to the profile: the valid custom one, else DefaultIpv6.</summary>
    public static string ResolvedIpv6(string? custom) => NormalizeIpv6(custom) ?? DefaultIpv6;

    /// <summary>
    /// Validates a clean IPv4 address ("188.114.99.0"): four dotted decimal octets 0..255,
    /// no leading zeros, no brackets/port/whitespace inside; null when invalid.
    /// </summary>
    public static string? NormalizeIpv4(string? raw)
    {
        var text = raw?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }
        var parts = text.Split('.');
        if (parts.Length != 4)
        {
            return null;
        }
        foreach (var part in parts)
        {
            if (part.Length is 0 or > 3)
            {
                return null;
            }
            if (part.Length > 1 && part.StartsWith('0'))
            {
                return null;
            }
            if (part.Any(c => !char.IsAsciiDigit(c)))
            {
                return null;
            }
            if (int.TryParse(part, out var value) && value is < 0 or > 255)
            {
                return null;
            }
        }
        return text;
    }

    public static bool IsValidIpv4(string? raw) => NormalizeIpv4(raw) != null;

    /// <summary>The IPv4 address actually written: the valid custom one, else Ipv4DecoyServer.</summary>
    public static string ResolvedIpv4(string? custom) => NormalizeIpv4(custom) ?? Ipv4DecoyServer;

    /// <summary>
    /// Validates the decoy domain ("chatgpt.com"): dotted host name of letters, digits and hyphens
    /// with at least two labels (no scheme, path, port or whitespace), each label 1..63 chars not
    /// starting or ending with '-', the last label not all digits. Case kept as written.
    /// </summary>
    public static string? NormalizeDecoyDomain(string? raw)
    {
        var text = raw?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 253)
        {
            return null;
        }
        if (text.Any(char.IsWhiteSpace))
        {
            return null;
        }
        if (text.Contains("://", StringComparison.Ordinal) || text.Contains('/') || text.Contains(':')
            || text.Contains('?') || text.Contains('#') || text.Contains('@')
            || text.Contains('[') || text.Contains(']'))
        {
            return null;
        }
        var labels = text.Split('.');
        if (labels.Length < 2)
        {
            return null;
        }
        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63)
            {
                return null;
            }
            if (label.StartsWith('-') || label.EndsWith('-'))
            {
                return null;
            }
            if (!label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            {
                return null;
            }
        }
        if (labels[^1].All(char.IsAsciiDigit))
        {
            return null;
        }
        return text;
    }

    public static bool IsValidDecoyDomain(string? raw) => NormalizeDecoyDomain(raw) != null;

    /// <summary>The decoy domain actually written: the valid custom one, else Ipv4DecoyDomain.</summary>
    public static string ResolvedDecoyDomain(string? custom) => NormalizeDecoyDomain(custom) ?? Ipv4DecoyDomain;

    /// <summary>The Mode 1 dialMode string: "Decoy222.auto.&lt;domain&gt;", exact prefix case.</summary>
    public static string DecoyDialMode(string? domain) => Ipv4DecoyDialModePrefix + ResolvedDecoyDomain(domain);

    /// <summary>A snapshot of the five fields as they are now.</summary>
    public static CfDialModeSnapshot SnapshotOf(ProfileItem profile) => new(
        profile.Address, profile.DialMode, profile.Finalmask, profile.EchConfigList, profile.Fingerprint);

    /// <summary>The saved original snapshot of a profile, or null when none was captured.</summary>
    public static CfDialModeSnapshot? GetOriginal(ProfileItem profile) => profile.CfDialModeHasOriginal
        ? new(profile.CfDialModeOrigAddress, profile.CfDialModeOrigDialMode, profile.CfDialModeOrigFinalmask,
            profile.CfDialModeOrigEchConfigList, profile.CfDialModeOrigFingerprint)
        : null;

    private static ProfileItem WriteOriginal(ProfileItem profile, CfDialModeSnapshot snapshot)
    {
        profile.CfDialModeHasOriginal = true;
        profile.CfDialModeOrigAddress = snapshot.Address;
        profile.CfDialModeOrigDialMode = snapshot.DialMode;
        profile.CfDialModeOrigFinalmask = snapshot.Finalmask;
        profile.CfDialModeOrigEchConfigList = snapshot.EchConfigList;
        profile.CfDialModeOrigFingerprint = snapshot.Fingerprint;
        return profile;
    }

    private static ProfileItem ClearPresetMetadata(ProfileItem profile)
    {
        profile.CfDialModeEnabled = false;
        profile.CfDialModeMode = null;
        profile.CfDialModeIpv6 = null;
        profile.CfDialModeIpv4 = null;
        profile.CfDialModeDomain = null;
        profile.CfDialModeSource = null;
        profile.CfDialModeHasOriginal = false;
        profile.CfDialModeOrigAddress = null;
        profile.CfDialModeOrigDialMode = null;
        profile.CfDialModeOrigFinalmask = null;
        profile.CfDialModeOrigEchConfigList = null;
        profile.CfDialModeOrigFingerprint = null;
        return profile;
    }

    /// <summary>Puts the five fields back exactly as the snapshot holds them (null stays null, "" stays "").</summary>
    public static ProfileItem Restore(ProfileItem profile, CfDialModeSnapshot snapshot)
    {
        var next = Clone(profile);
        next.Address = snapshot.Address!;
        next.DialMode = snapshot.DialMode!;
        next.Finalmask = snapshot.Finalmask!;
        next.EchConfigList = snapshot.EchConfigList!;
        next.Fingerprint = snapshot.Fingerprint!;
        return next;
    }

    /// <summary>
    /// Applies <paramref name="mode"/> to a profile that is in its original (non-preset) state.
    /// Mode 1 sets the exact recipe values and clears Finalmask and EchConfigList; Mode 2 sets the
    /// IPv6 address and oob.0 and leaves the other three fields as they are.
    /// </summary>
    public static ProfileItem ApplyMode(ProfileItem profile, string? mode, string? customIpv6 = null,
        string? customIpv4 = null, string? customDomain = null)
    {
        var next = Clone(profile);
        if (NormalizedMode(mode) == ModeIpv6Oob)
        {
            next.Address = ResolvedIpv6(customIpv6);
            next.DialMode = Ipv6OobDialMode;
        }
        else
        {
            next.Address = ResolvedIpv4(customIpv4);
            next.DialMode = DecoyDialMode(customDomain);
            next.Finalmask = string.Empty;
            next.EchConfigList = string.Empty;
            next.Fingerprint = Ipv4DecoyFingerprint;
        }
        return next;
    }

    public sealed record CfProfileOutcome(ProfileItem Profile, string? ActiveMode, bool Skipped = false, string? SkipReason = null);

    /// <summary>
    /// Turns the preset on or off on one profile. When turning it on, the true original snapshot is captured
    /// only if none is saved yet, and every mode change starts from that snapshot, so switching Mode 1 ↔
    /// Mode 2 never keeps the previous mode's mutations. Turning it off restores all five fields from the
    /// snapshot and clears the snapshot.
    /// </summary>
    public static CfProfileOutcome SetProfile(ProfileItem profile, bool enabled, string? mode = null,
        string? ipv6 = null, string? ipv4 = null, string? domain = null, string source = SourceProfile)
    {
        if (!enabled)
        {
            var original = GetOriginal(profile);
            var baseItem = original != null ? Restore(profile, original) : Clone(profile);
            return new CfProfileOutcome(ClearPresetMetadata(baseItem), null);
        }
        if (!IsEligible(profile))
        {
            return new CfProfileOutcome(profile, null, Skipped: true, SkipReason: SkipNotEligible);
        }
        var snapshot = GetOriginal(profile) ?? SnapshotOf(profile);
        var restored = Restore(profile, snapshot);
        var normalized = NormalizedMode(mode);
        var updated = ApplyMode(restored, normalized, ipv6, ipv4, domain);
        updated.CfDialModeEnabled = true;
        updated.CfDialModeMode = normalized;
        updated.CfDialModeIpv6 = NormalizeIpv6(ipv6);
        updated.CfDialModeIpv4 = NormalizeIpv4(ipv4);
        updated.CfDialModeDomain = NormalizeDecoyDomain(domain);
        updated.CfDialModeSource = source;
        WriteOriginal(updated, snapshot);
        return new CfProfileOutcome(updated, normalized);
    }

    public sealed record CfSubscriptionOutcome(
        Dictionary<string, ProfileItem> Profiles, int Applied, int Restored, int Skipped, HashSet<string> ChangedGuids);

    /// <summary>
    /// Applies the subscription's preset setting to its profiles. With enabled on, every eligible profile
    /// whose source is none or SUBSCRIPTION is (re)applied from its saved snapshot; ineligible profiles and
    /// explicit PROFILE overrides are left untouched and counted as skipped. With enabled off, every
    /// SUBSCRIPTION profile is restored to its exact original snapshot; PROFILE overrides stay.
    /// </summary>
    public static CfSubscriptionOutcome ApplyToSubscriptionProfiles(
        IReadOnlyDictionary<string, ProfileItem> profiles, bool enabled, string? mode = null,
        string? ipv6 = null, string? ipv4 = null, string? domain = null)
    {
        var result = new Dictionary<string, ProfileItem>(profiles.Count);
        var changed = new HashSet<string>();
        var applied = 0;
        var restored = 0;
        var skipped = 0;
        foreach (var (guid, profile) in profiles)
        {
            var source = profile.CfDialModeSource;
            if (enabled)
            {
                if (!IsEligible(profile) || source == SourceProfile)
                {
                    result[guid] = profile;
                    skipped++;
                    continue;
                }
                var outcome = SetProfile(profile, true, mode, ipv6, ipv4, domain, SourceSubscription);
                result[guid] = outcome.Profile;
                applied++;
                if (!AreEquivalent(outcome.Profile, profile))
                {
                    changed.Add(guid);
                }
            }
            else
            {
                if (source == SourceSubscription)
                {
                    var outcome = SetProfile(profile, false);
                    result[guid] = outcome.Profile;
                    restored++;
                    if (!AreEquivalent(outcome.Profile, profile))
                    {
                        changed.Add(guid);
                    }
                }
                else
                {
                    result[guid] = profile;
                    if (source == SourceProfile)
                    {
                        skipped++;
                    }
                }
            }
        }
        return new CfSubscriptionOutcome(result, applied, restored, skipped, changed);
    }

    /// <summary>
    /// Subscription refresh: given the old profile and the freshly fetched one (its five fields are the
    /// new originals), returns the fresh profile with the active preset carried over:
    ///  - a per-config PROFILE override keeps its own mode/values, its snapshot becomes the fresh values;
    ///  - a SUBSCRIPTION profile follows the subscription setting (re-applied when on, cleared when off);
    ///  - with the subscription preset on, an eligible fresh profile gets the subscription preset;
    ///  - otherwise the fresh profile is returned unchanged.
    /// </summary>
    public static ProfileItem RefreshProfile(ProfileItem current, ProfileItem incoming, bool subEnabled,
        string? subMode = null, string? subIpv6 = null, string? subIpv4 = null, string? subDomain = null)
    {
        var source = current.CfDialModeSource;
        if (source == SourceProfile)
        {
            var original = SnapshotOf(incoming);
            var baseItem = WriteOriginal(incoming, original);
            return SetProfile(baseItem, true, current.CfDialModeMode, current.CfDialModeIpv6,
                current.CfDialModeIpv4, current.CfDialModeDomain, SourceProfile).Profile;
        }
        if (source == SourceSubscription && subEnabled)
        {
            var original = SnapshotOf(incoming);
            var baseItem = WriteOriginal(incoming, original);
            return SetProfile(baseItem, true, subMode, subIpv6, subIpv4, subDomain, SourceSubscription).Profile;
        }
        if (source == SourceSubscription && !subEnabled)
        {
            return ClearPresetMetadata(incoming);
        }
        if (subEnabled && IsEligible(incoming))
        {
            var original = SnapshotOf(incoming);
            var baseItem = WriteOriginal(incoming, original);
            return SetProfile(baseItem, true, subMode, subIpv6, subIpv4, subDomain, SourceSubscription).Profile;
        }
        return incoming;
    }

    /// <summary>
    /// True when the two profiles hold the same preset state and the same five preset-managed fields —
    /// the only fields CfDialModePreset ever changes.
    /// </summary>
    public static bool AreEquivalent(ProfileItem left, ProfileItem right)
        => left.Address == right.Address
           && left.DialMode == right.DialMode
           && left.Finalmask == right.Finalmask
           && left.EchConfigList == right.EchConfigList
           && left.Fingerprint == right.Fingerprint
           && left.CfDialModeEnabled == right.CfDialModeEnabled
           && left.CfDialModeMode == right.CfDialModeMode
           && left.CfDialModeIpv6 == right.CfDialModeIpv6
           && left.CfDialModeIpv4 == right.CfDialModeIpv4
           && left.CfDialModeDomain == right.CfDialModeDomain
           && left.CfDialModeSource == right.CfDialModeSource
           && left.CfDialModeHasOriginal == right.CfDialModeHasOriginal
           && left.CfDialModeOrigAddress == right.CfDialModeOrigAddress
           && left.CfDialModeOrigDialMode == right.CfDialModeOrigDialMode
           && left.CfDialModeOrigFinalmask == right.CfDialModeOrigFinalmask
           && left.CfDialModeOrigEchConfigList == right.CfDialModeOrigEchConfigList
           && left.CfDialModeOrigFingerprint == right.CfDialModeOrigFingerprint;
}

/// <summary>
/// The exact values of the five profile fields the reversible Cloudflare dialMode preset replaces —
/// Address (server), DialMode, Finalmask, EchConfigList and Fingerprint — captured once when the preset
/// is first turned on, so turning it off (or switching modes) restores them byte-for-byte. Null stands
/// for an absent field; an empty string stays an empty string.
/// </summary>
public sealed record CfDialModeSnapshot(
    string? Address, string? DialMode, string? Finalmask, string? EchConfigList, string? Fingerprint);
