namespace ServiceLib.Models.Dto;

public partial class ProfileItemModel : ReactiveObject
{
    // SaeidP S11: reactive, so smart select / auto-fallback moving the
    // active marker updates the grid row without a full list refresh.
    [Reactive]
    public partial bool IsActive { get; set; }

    // SaeidP S28: starred (Favorites). Reactive so the star button
    // flips in place without a list refresh.
    [Reactive]
    public partial bool IsFavorite { get; set; }

    // SaeidP S33: this config has speed-test history ("Speed" mark
    // in the list; its context menu opens that history).
    [Reactive]
    public partial bool HasSpeedTest { get; set; }
    public string IndexId { get; set; }
    public EConfigType ConfigType { get; set; }
    public string Remarks { get; set; }
    public string Address { get; set; }
    public int Port { get; set; }
    public string Network { get; set; }
    public string StreamSecurity { get; set; }
    public string Subid { get; set; }
    public string SubRemarks { get; set; }
    public string DialMode { get; set; }

    // SaeidP (SaeidPG layer): reversible Cloudflare dialMode preset marker.
    // Filled from ProfileItem.CfDialModeEnabled / CfDialModeMode.
    public bool CfDialModeEnabled { get; set; }
    public string? CfDialModeMode { get; set; }
    public bool CfIsOob => CfDialModeEnabled && CfDialModeMode == CfDialModePreset.ModeIpv6Oob;
    public bool CfIsDecoy => CfDialModeEnabled && !CfIsOob;
    public string CfBadgeText => !CfDialModeEnabled ? string.Empty
        : CfIsOob ? "CF · oob.0" : "CF · Decoy222";
    public string CfBadgeToolTip => !CfDialModeEnabled ? string.Empty
        : CfIsOob
            ? "Cloudflare dialMode preset: Mode 2 (IPv6 oob.0). Turn it off in the config menu to restore the original values."
            : "Cloudflare dialMode preset: Mode 1 (IPv4 Decoy222). Turn it off in the config menu to restore the original values.";

    // SaeidP S28/S31: Decoy222 (SNI spoofing) badge in the list.
    // IsSpoofable = standard config sing-box tls.spoof can run (Windows).
    // IsDecoy222  = any other Decoy222 profile. Since Sp5 Xray v26.12.27 runs
    //               DialMode itself on Windows, so the ⚠ warning is shown
    //               only where the platform core still refuses it (macOS;
    //               see Decoy222Logic.IsUnsupportedPlatform).
    public bool IsDecoy222 { get; set; }
    public bool IsSpoofable { get; set; }
    public bool IsDecoyUnsupported => IsDecoy222 && Decoy222Logic.IsUnsupportedPlatform();

    public string ConfigTypeDisplay => IsSpoofable ? $"{ConfigType} · SNI"
        : IsDecoyUnsupported ? $"{ConfigType} ⚠" : ConfigType.ToString();

    public string? DecoyToolTip => IsSpoofable ? Decoy222Logic.SpoofBadgeToolTip
        : IsDecoyUnsupported ? Decoy222Logic.BadgeToolTip : null;

    public string DecoyBadgeText => IsSpoofable
        ? Decoy222Logic.SpoofBadgeText : Decoy222Logic.BadgeText;
    public int Sort { get; set; }

    [Reactive]
    public partial int Delay { get; set; }

    public decimal Speed { get; set; }

    [Reactive]
    public partial string DelayVal { get; set; }

    [Reactive]
    public partial string SpeedVal { get; set; }

    [Reactive]
    public partial string IpInfo { get; set; }

    [Reactive]
    public partial string TodayUp { get; set; }

    [Reactive]
    public partial string TodayDown { get; set; }

    [Reactive]
    public partial string TotalUp { get; set; }

    [Reactive]
    public partial string TotalDown { get; set; }

    public string GetSummary()
    {
        var summary = $"[{ConfigType}] {Remarks}";
        if (!ConfigType.IsComplexType())
        {
            summary += $"({Address}:{Port})";
        }

        return summary;
    }
}
