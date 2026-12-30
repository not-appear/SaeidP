namespace ServiceLib.Common;

/// <summary>
/// SaeidP S-Sp1 (SaeidPG layer): the calm AMOLED palette mirrored from SaeidPG's
/// Compose theme (Theme.kt) — pure values and state mapping so the WPF/Avalonia
/// themes and the unit tests share one source of truth.
///
/// Rules (SaeidP Sp3 — the same AMOLED Dark + Emerald Mint palette as the
/// WPF App.xaml resources):
///  - background #0B0F14, surface/card #111820, hairline border #1E293B;
///  - emerald #10B981 is the UI accent AND is reserved for LIVE / CONNECTED status
///    (connected power circle + border, active pill);
///  - warm amber #F59E0B / #FBBF24 means CONNECTING (and the Mode 1 CF marker);
///  - muted cool gray #94A3B8 is for protocol/secondary labels.
/// </summary>
public static class SaeidPTheme
{
    public const string BackgroundHex = "#0B0F14";
    public const string SurfaceHex = "#111820";
    public const string SurfaceBorderHex = "#1E293B";
    public const string SurfaceHighHex = "#1B2430";
    public const string DividerHex = "#1E293B";

    public const string EmeraldHex = "#10B981";
    public const string EmeraldDeepHex = "#059669";
    public const string OnEmeraldHex = "#04231A";

    public const string ConnectAmberHex = "#F59E0B";
    public const string ConnectAmberTextHex = "#FBBF24";

    public const string MutedGrayHex = "#94A3B8";
    public const string OobCyanHex = "#38BDF8";

    public const string TextPrimaryHex = "#E6EDF3";
    public const string TextSecondaryHex = "#8B98A9";

    // Neutral slate used for the general UI accent, so emerald stays for live/connected only.
    public const string SlatePrimaryHex = "#64748B";
    public const string SlatePrimaryLightHex = "#94A3B8";
    public const string SlatePrimaryDarkHex = "#475569";

    // Neutral fill for an "on" pill toggle (not a connection state).
    public const string ToggleOnHex = "#334155";

    public enum ConnectionVisualState
    {
        Disconnected,
        Connecting,
        Connected,
    }

    /// <summary>
    /// The three-state connection visual: running core = connected (emerald);
    /// a start/stop in flight while the core is not up = connecting (amber);
    /// otherwise disconnected (neutral).
    /// </summary>
    public static ConnectionVisualState ResolveConnectionState(bool isCoreRunning, bool isPowerBusy)
        => isCoreRunning
            ? ConnectionVisualState.Connected
            : isPowerBusy
                ? ConnectionVisualState.Connecting
                : ConnectionVisualState.Disconnected;

    /// <summary>Fill of the round power button.</summary>
    public static string PowerCircleHex(ConnectionVisualState state) => state switch
    {
        ConnectionVisualState.Connected => EmeraldHex,
        ConnectionVisualState.Connecting => ConnectAmberHex,
        _ => SurfaceHighHex,
    };

    /// <summary>Foreground of the power icon / "Enable/Disable" caption.</summary>
    public static string PowerTextHex(ConnectionVisualState state) => state switch
    {
        ConnectionVisualState.Connected => OnEmeraldHex,
        ConnectionVisualState.Connecting => ConnectAmberTextHex,
        _ => MutedGrayHex,
    };

    /// <summary>Caption next to the power button (readable on the dark surface).</summary>
    public static string PowerCaptionHex(ConnectionVisualState state) => state switch
    {
        ConnectionVisualState.Connected => EmeraldHex,
        ConnectionVisualState.Connecting => ConnectAmberTextHex,
        _ => MutedGrayHex,
    };

    /// <summary>Border of the connection section in the bottom bar.</summary>
    public static string ConnectionBorderHex(ConnectionVisualState state) => state switch
    {
        ConnectionVisualState.Connected => EmeraldHex,
        ConnectionVisualState.Connecting => ConnectAmberHex,
        _ => SurfaceBorderHex,
    };

    /// <summary>Tray tooltip prefix shown with the running state.</summary>
    public static string ConnectionStateLabel(ConnectionVisualState state) => state switch
    {
        ConnectionVisualState.Connected => "Connected",
        ConnectionVisualState.Connecting => "Connecting…",
        _ => "Not connected",
    };
}
