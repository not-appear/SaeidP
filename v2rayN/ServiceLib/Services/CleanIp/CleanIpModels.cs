namespace ServiceLib.Services.CleanIp;

/// <summary>SaeidP Sp2: one clean Cloudflare IP found by the scanner.</summary>
public sealed class CleanIpResult
{
    public string Ip { get; set; } = string.Empty;

    /// <summary>Total TCP (+ TLS when an SNI was used) time of the probe, in milliseconds.</summary>
    public int LatencyMs { get; set; }

    /// <summary>"v4" or "v6".</summary>
    public string Family { get; set; } = "v4";

    /// <summary>True when a TLS handshake with the test SNI succeeded.</summary>
    public bool Tls { get; set; }

    public long FoundAtUnix { get; set; }

    [JsonIgnore]
    public string FamilyLabel => Family == "v6" ? "IPv6" : "IPv4";

    [JsonIgnore]
    public string LatencyLabel => LatencyMs > 0 ? $"{LatencyMs} ms" : "—";

    [JsonIgnore]
    public string FoundAtLabel => FoundAtUnix > 0
        ? DateTimeOffset.FromUnixTimeSeconds(FoundAtUnix).ToLocalTime().ToString("yyyy-MM-dd HH:mm")
        : string.Empty;

    [JsonIgnore]
    public string TlsLabel => Tls ? "TLS ✓" : "TCP";

    public CleanIpResult Clone() => new()
    {
        Ip = Ip,
        LatencyMs = LatencyMs,
        Family = Family,
        Tls = Tls,
        FoundAtUnix = FoundAtUnix,
    };
}

/// <summary>The shared scan result cache: scan once anywhere, use it everywhere.</summary>
public sealed class CleanIpScanCache
{
    public int Version { get; set; } = 1;
    public long ScannedAtUnix { get; set; }
    public string Sni { get; set; } = string.Empty;
    public int Port { get; set; } = 443;
    public List<CleanIpResult> Results { get; set; } = [];

    [JsonIgnore]
    public string ScannedAtLabel => ScannedAtUnix > 0
        ? DateTimeOffset.FromUnixTimeSeconds(ScannedAtUnix).ToLocalTime().ToString("yyyy-MM-dd HH:mm")
        : "never";
}

public enum CleanIpAutoRotateMode
{
    Off = 0,
    /// <summary>Rotate only when the connection failed (recommended).</summary>
    OnFail = 1,
    /// <summary>Rotate every N minutes.</summary>
    Periodic = 2,
}

/// <summary>Auto-rotate settings. Strictly OFF by default.</summary>
public sealed class CleanIpSettings
{
    public const int MinIntervalMinutes = 5;
    public const int MaxIntervalMinutes = 1440;
    public static readonly int[] SuggestedIntervals = [15, 30, 60];

    /// <summary>Master switch. Default OFF — the user must turn it on explicitly.</summary>
    public bool AutoRotateEnabled { get; set; }

    public CleanIpAutoRotateMode AutoRotateMode { get; set; } = CleanIpAutoRotateMode.OnFail;

    public int AutoRotateIntervalMinutes { get; set; } = 30;

    public CleanIpSettings Clone() => new()
    {
        AutoRotateEnabled = AutoRotateEnabled,
        AutoRotateMode = AutoRotateMode,
        AutoRotateIntervalMinutes = AutoRotateIntervalMinutes,
    };

    /// <summary>Normalized copy: an unknown mode becomes OnFail and the interval is clamped.</summary>
    public CleanIpSettings Normalized()
    {
        var mode = Enum.IsDefined(AutoRotateMode) ? AutoRotateMode : CleanIpAutoRotateMode.OnFail;
        var interval = Math.Clamp(AutoRotateIntervalMinutes, MinIntervalMinutes, MaxIntervalMinutes);
        return new CleanIpSettings
        {
            AutoRotateEnabled = AutoRotateEnabled,
            AutoRotateMode = mode,
            AutoRotateIntervalMinutes = interval,
        };
    }
}

public sealed record CleanIpScanOptions
{
    public int Port { get; init; } = 443;
    public string Sni { get; init; } = string.Empty;
    public int TimeoutMs { get; init; } = 1500;
    public int Concurrency { get; init; } = 32;
}

public sealed record CleanIpScanProgress(int Done, int Total, CleanIpResult? Latest);
