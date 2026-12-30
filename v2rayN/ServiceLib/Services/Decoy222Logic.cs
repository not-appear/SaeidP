namespace ServiceLib.Services;

// SaeidP S28: Decoy222 guard. dialMode "Decoy222.*" (SNI spoofing with a
// decoy ClientHello) worked in Xray only on Linux and Android; on
// Windows/macOS that Xray refused the whole configuration and the core
// failed to start (Saeid hit this in S27 selecting such a config: the
// running core died with it).
//
// SaeidP S31: standard Decoy222 configs (VLESS/Trojan, TLS, ws/httpupgrade/
// raw/grpc, decoy SNI in the dialMode) now CONNECT on Windows through
// sing-box instead: the bundled sing-box 1.14.10 has native
// tls.spoof/spoof_method (WinDivert packet injection, like BPB VPN), so
// such a profile is routed to sing-box and its outbound carries
// tls.spoof = the decoy SNI, spoof_method = wrong-ack. Proxy mode only
// for now: WinDivert injection alongside a TUN tunnel can crash Windows
// (BPB ships proxy-only for the same reason), and it needs administrator.
// Custom/raw configs cannot be translated automatically, so the S28
// guard remains for them (and on macOS): badged, connect refused before
// any core is stopped, smart select / auto-fallback skip, delay tests
// report unsupported. Config data is never touched either way.
//
// SaeidP Sp5: the sing-box tls.spoof route is now used strictly in proxy
// mode (TUN off) AND as administrator — UseSingboxSpoof below. With TUN
// on, or without administrator rights, a Decoy222 profile is NOT blocked
// any more: it goes straight to Xray with streamSettings.sockopt.dialMode
// unchanged, exactly as upstream PattN routes it. The bundled
// patterniha/Xray-core v26.12.27 runs Decoy222 on Windows itself (no
// root; its own WinDivert only when elevated and needed), so the S28
// "Xray refuses it on Windows" guard is now macOS-only
// (IsUnsupportedPlatform). If Xray still refuses a configuration, its
// own concise error is shown in the snackbar instead.
public static class Decoy222Logic
{
    public const string BadgeText = "Decoy222 ⚠";

    public const string BadgeToolTip =
        "Decoy222 (SNI spoofing) is not supported on macOS — Xray refuses its dialMode here, so this config cannot connect on this computer. It is kept unchanged for your phone/Windows.";

    public const string SpoofBadgeText = "SNI spoof";

    public const string SpoofBadgeToolTip =
        "Decoy222 (SNI spoofing): on Windows this config connects with a decoy SNI — through sing-box tls.spoof in proxy mode as administrator, otherwise directly through Xray (dialMode, also with TUN on).";

    public const string UnsupportedTestText = "⚠ Decoy222";

    /// <summary>sing-box tls.spoof_method default (BPB recommends wrong-ack / wrong-md5 for Iran).</summary>
    public const string SpoofMethod = "wrong-ack";

    public static string TunMessage(string? remarks)
        => $"⚠ \"{remarks}\" uses SNI spoofing, which on Windows works in proxy mode only — "
           + "with TUN on it can crash Windows, so it was not connected and the running core was left untouched. "
           + "Turn TUN off, then connect (SaeidP must run as administrator).";

    public static string AdminMessage(string? remarks)
        => $"⚠ \"{remarks}\" uses SNI spoofing, which needs administrator rights on Windows (WinDivert). "
           + "It was not connected and the running core was left untouched. "
           + "Restart SaeidP as administrator, keep TUN off, then connect.";

    public static string UnsupportedMessage(string? remarks)
        => $"⚠ \"{remarks}\" uses Decoy222 (SNI spoofing), which works on Linux, Android and Windows — Xray refuses it on macOS, "
           + "so it was not connected and the running core was left untouched. "
           + "The config is kept unchanged for your phone/Windows.";

    /// <summary>
    /// Xray refuses a Decoy222 dialMode on macOS only: the bundled
    /// patterniha/Xray-core v26.12.27 runs it on Linux, Android and Windows.
    /// </summary>
    public static bool IsUnsupportedPlatform()
        => OperatingSystem.IsMacOS();

    /// <summary>
    /// SaeidP Sp5: whether a Decoy222 profile is run through sing-box
    /// tls.spoof (WinDivert packet injection) — only on Windows, in proxy
    /// mode (TUN off) and as administrator. With TUN on (WinDivert beside
    /// a TUN tunnel can crash Windows) or without administrator rights the
    /// profile goes straight to Xray with streamSettings.sockopt.dialMode
    /// unchanged, like upstream PattN.
    /// </summary>
    public static bool UseSingboxSpoof(bool isWindows, bool tunEnabled, bool isAdministrator)
        => isWindows && !tunEnabled && isAdministrator;

    /// <summary>UseSingboxSpoof for this app: current TUN switch and elevation.</summary>
    public static bool UseSingboxSpoof(Config config, bool isAdministrator)
        => UseSingboxSpoof(OperatingSystem.IsWindows(), config.TunModeItem.EnableTun, isAdministrator);

    public static bool IsDecoy222DialMode(string? dialMode)
        => dialMode.IsNotEmpty()
           && dialMode.TrimEx().StartsWith("Decoy222", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Does this profile carry a Decoy222 dialMode — in its DialMode
    /// field, or inside a Custom/Outbound config file? File content is
    /// cached by path + length + write time, so badging a whole Custom
    /// group does not re-read every file on each refresh.
    /// </summary>
    public static bool ProfileUsesDecoy222(ProfileItem? profile)
    {
        if (profile == null)
        {
            return false;
        }
        if (IsDecoy222DialMode(profile.DialMode))
        {
            return true;
        }
        return profile.ConfigType is EConfigType.Custom or EConfigType.Outbound
               && CustomConfigUsesDecoy222(profile.Address);
    }

    /// <summary>The decoy SNI inside a dialMode "Decoy222.&lt;decoy&gt;", or null.</summary>
    public static string? TryGetDecoySni(string? dialMode)
    {
        if (!IsDecoy222DialMode(dialMode))
        {
            return null;
        }
        var value = dialMode!.TrimEx();
        var decoy = value.Length > "Decoy222".Length && value["Decoy222".Length] == '.'
            ? value[("Decoy222".Length + 1)..].Trim()
            : string.Empty;
        return IsHostname(decoy) ? decoy : null;
    }

    private static bool IsHostname(string value)
        => value.Length is > 0 and <= 253
           && value.Contains('.')
           && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.')
           && !value.StartsWith('.') && !value.EndsWith('.')
           && !value.Contains("..");

    /// <summary>
    /// A standard profile sing-box can run with tls.spoof instead of
    /// Xray's dialMode: VLESS/Trojan over TLS on a transport sing-box
    /// carries, with the decoy SNI named in the dialMode. Custom/raw
    /// configs, Reality, and decoy-less dialModes are not translatable.
    /// </summary>
    public static bool IsTranslatable(EConfigType configType, string? network,
        string? streamSecurity, string? dialMode)
        => configType is EConfigType.VLESS or EConfigType.Trojan
           && streamSecurity == Global.StreamSecurity
           && (network.IsNullOrEmpty()
               || network is nameof(ETransport.ws) or nameof(ETransport.httpupgrade)
                   or nameof(ETransport.raw) or nameof(ETransport.grpc))
           && TryGetDecoySni(dialMode) != null;

    public static bool IsTranslatable(ProfileItem? profile)
        => profile != null
           && IsTranslatable(profile.ConfigType, profile.GetNetwork(),
               profile.StreamSecurity, profile.DialMode);

    /// <summary>
    /// Translatable Decoy222 profile that sing-box could run with tls.spoof
    /// on Windows (whether it actually does is UseSingboxSpoof: proxy mode
    /// and administrator only).
    /// </summary>
    public static bool IsSpoofableHere(ProfileItem? profile)
        => OperatingSystem.IsWindows() && IsTranslatable(profile);

    public static bool IsUnsupportedHere(ProfileItem? profile)
        => IsUnsupportedPlatform() && ProfileUsesDecoy222(profile)
           && !IsSpoofableHere(profile);

    /// <summary>
    /// First profile in a generated core config that would make Xray
    /// refuse it on this platform (macOS — Windows Xray v26.12.27 runs
    /// Decoy222 itself), or null. Covers the selected config,
    /// policy-group/chain children and prev/next hops (AllProxiesMap),
    /// custom outbound contents and ECH outbounds — any one Decoy222
    /// outbound poisons the whole generated config.
    /// </summary>
    public static ProfileItem? FindUnsupportedInContext(CoreConfigContext? context)
    {
        if (context == null || !IsUnsupportedPlatform())
        {
            return null;
        }
        foreach (var profile in context.AllProxiesMap.Values)
        {
            if (IsUnsupportedInContext(profile))
            {
                return profile;
            }
        }
        if (IsUnsupportedInContext(context.Node))
        {
            return context.Node;
        }
        foreach (var content in context.CustomOutboundContent.Values)
        {
            if (content.Contains("Decoy222", StringComparison.OrdinalIgnoreCase))
            {
                return context.Node;
            }
        }
        foreach (var ech in context.EchOutbounds)
        {
            if (ech.Outbound.ToJsonString().Contains("Decoy222", StringComparison.OrdinalIgnoreCase))
            {
                return context.Node;
            }
        }
        return null;
    }

    // Reached only where IsUnsupportedPlatform() is true (macOS), where Xray
    // refuses any Decoy222 outbound. On Windows nothing is blocked: Xray
    // v26.12.27 runs dialMode itself, or sing-box tls.spoof translates it.
    private static bool IsUnsupportedInContext(ProfileItem? profile)
        => ProfileUsesDecoy222(profile);

    /// <summary>
    /// First translatable Decoy222 profile in a context, or null. MainWindowViewModel
    /// uses it for the last-line-of-defence check that a sing-box tls.spoof
    /// context (WinDivert) never starts with TUN on or without administrator.
    /// </summary>
    public static ProfileItem? FindSpoofableInContext(CoreConfigContext? context)
    {
        if (context == null || !OperatingSystem.IsWindows())
        {
            return null;
        }
        foreach (var profile in context.AllProxiesMap.Values)
        {
            if (IsSpoofableHere(profile))
            {
                return profile;
            }
        }
        return IsSpoofableHere(context.Node) ? context.Node : null;
    }

    private static readonly ConcurrentDictionary<string, (long Length, long WriteTicks, bool Result)>
        CustomContentCache = new();

    public static bool CustomConfigUsesDecoy222(string? address)
    {
        if (address.IsNullOrEmpty())
        {
            return false;
        }
        try
        {
            var path = Path.IsPathRooted(address) ? address : Utils.GetConfigPath(address);
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return false;
            }
            if (CustomContentCache.TryGetValue(path, out var cached)
                && cached.Length == info.Length
                && cached.WriteTicks == info.LastWriteTimeUtc.Ticks)
            {
                return cached.Result;
            }
            var result = File.ReadAllText(path)
                .Contains("Decoy222", StringComparison.OrdinalIgnoreCase);
            CustomContentCache[path] = (info.Length, info.LastWriteTimeUtc.Ticks, result);
            return result;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(CustomConfigUsesDecoy222), ex);
            return false;
        }
    }
}
