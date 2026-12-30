namespace ServiceLib.ViewModels;

/// <summary>
/// SaeidP (SaeidPG layer): the Cloudflare dialMode preset dialog — one window for a single config
/// and for a subscription. Switch + Mode 1 (IPv4 Decoy222) / Mode 2 (IPv6 oob.0) + the editable
/// IPv4, decoy domain and IPv6 fields. Turning it off restores the original five fields exactly.
/// </summary>
public partial class CfDialModeViewModel : MyReactiveObject, ICloseable
{
    public event EventHandler? RequestClose;

    private readonly ProfileItem? _profile;
    private readonly SubItem? _subscription;

    public bool IsSubscription => _subscription != null;

    public string TargetTitle { get; }

    public string TargetSubtitle { get; }

    public bool IsEligible { get; }

    public string EligibilityText { get; }

    [Reactive]
    public partial bool Enabled { get; set; }

    [Reactive]
    public partial bool IsMode1 { get; set; }

    [Reactive]
    public partial bool IsMode2 { get; set; }

    [Reactive]
    public partial string Ipv4 { get; set; }

    [Reactive]
    public partial string DecoyDomain { get; set; }

    [Reactive]
    public partial string Ipv6 { get; set; }

    [Reactive]
    public partial string ErrorText { get; set; }

    public string Mode1Defaults => $"IPv4 {CfDialModePreset.Ipv4DecoyServer} · dialMode Decoy222.auto.<domain> · finalMask/ECH cleared · fingerprint chrome";

    public string Mode2Defaults => $"IPv6 {CfDialModePreset.DefaultIpv6} · dialMode oob.0 · finalMask/ECH/fingerprint kept";

    public string Ipv4Hint => $"Cloudflare IPv4 address to dial (default {CfDialModePreset.Ipv4DecoyServer}). Blank uses the default.";

    public string DecoyHint => $"Decoy domain used as Decoy222.auto.<domain> (default {CfDialModePreset.Ipv4DecoyDomain}). Blank uses the default; ↻ lists the live domains.";

    public string Ipv6Hint => $"Cloudflare IPv6 address to dial (default {CfDialModePreset.DefaultIpv6}). Blank uses the default.";

    public bool IsModified { get; private set; }

    public bool SelectedChanged { get; private set; }

    public string ResultMessage { get; private set; } = string.Empty;

    public ReactiveCommand<RxVoid, RxVoid> SaveCmd { get; }

    public CfDialModeViewModel(ProfileItem profile)
    {
        _config = ConfigTextHandler.Config;
        _profile = profile;
        TargetTitle = profile.Remarks ?? profile.IndexId;
        TargetSubtitle = "Per-config override: it wins over the subscription preset and is kept on subscription refresh.";
        IsEligible = CfDialModePreset.IsEligible(profile);
        EligibilityText = IsEligible
            ? string.Empty
            : "This config type does not carry a standard server address/dialMode (skipped by the preset).";
        LoadState(profile.CfDialModeEnabled, profile.CfDialModeMode, profile.CfDialModeIpv4,
            profile.CfDialModeDomain, profile.CfDialModeIpv6);
        SaveCmd = ReactiveCommand.CreateFromTask(SaveAsync);
    }

    public CfDialModeViewModel(SubItem subscription)
    {
        _config = ConfigTextHandler.Config;
        _subscription = subscription;
        TargetTitle = subscription.Remarks ?? subscription.Id;
        TargetSubtitle = "Subscription preset: applies to eligible configs of this subscription whose source is none or this subscription — per-config overrides are never touched.";
        IsEligible = true;
        EligibilityText = string.Empty;
        LoadState(subscription.CfDialModeEnabled, subscription.CfDialModeMode, subscription.CfDialModeIpv4,
            subscription.CfDialModeDomain, subscription.CfDialModeIpv6);
        SaveCmd = ReactiveCommand.CreateFromTask(SaveAsync);
    }

    private void LoadState(bool enabled, string? mode, string? ipv4, string? domain, string? ipv6)
    {
        Enabled = enabled;
        var normalized = CfDialModePreset.NormalizedMode(mode);
        IsMode1 = normalized != CfDialModePreset.ModeIpv6Oob;
        IsMode2 = !IsMode1;
        // SaeidP Sp2: pre-fill the effective values (not blank boxes) so the
        // dialog shows what will actually be saved; a blank still resolves to
        // the same default on save.
        Ipv4 = CfDialModePreset.ResolvedIpv4(ipv4);
        DecoyDomain = CfDialModePreset.ResolvedDecoyDomain(domain);
        Ipv6 = CfDialModePreset.ResolvedIpv6(ipv6);
        ErrorText = string.Empty;
    }

    public async Task SaveAsync()
    {
        // SaeidP Sp3: a failing save shows its reason in the dialog; it
        // never throws out of the Confirm button handler.
        try
        {
            await SaveCoreAsync();
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(CfDialModeViewModel), ex);
            ErrorText = $"Could not save the preset: {ex.Message}";
        }
    }

    private async Task SaveCoreAsync()
    {
        ErrorText = string.Empty;
        var mode = IsMode2 ? CfDialModePreset.ModeIpv6Oob : CfDialModePreset.ModeIpv4Decoy;
        if (Enabled)
        {
            if (!IsEligible)
            {
                ErrorText = EligibilityText;
                return;
            }
            if (!string.IsNullOrWhiteSpace(Ipv4) && CfDialModePreset.NormalizeIpv4(Ipv4) == null)
            {
                ErrorText = "IPv4 is not a clean dotted-quad address (e.g. 188.114.99.0). Leave it empty for the default.";
                return;
            }
            if (!string.IsNullOrWhiteSpace(DecoyDomain) && CfDialModePreset.NormalizeDecoyDomain(DecoyDomain) == null)
            {
                ErrorText = "Decoy domain is not a valid host name (e.g. chatgpt.com). Leave it empty for the default.";
                return;
            }
            if (!string.IsNullOrWhiteSpace(Ipv6) && CfDialModePreset.NormalizeIpv6(Ipv6) == null)
            {
                ErrorText = "IPv6 is not a valid literal (e.g. 2606:4700:3030::6815:1001). Leave it empty for the default.";
                return;
            }
        }

        if (_profile != null)
        {
            var summary = await CloudflareDialModeService.SetProfileAsync(_profile.IndexId, Enabled, mode,
                Ipv6, Ipv4, DecoyDomain);
            if (summary.NotFound)
            {
                ErrorText = "This config no longer exists.";
                return;
            }
            if (summary.SkippedIneligible)
            {
                ErrorText = EligibilityText;
                return;
            }
            if (!summary.Ok)
            {
                ErrorText = "Could not save the preset.";
                return;
            }
            IsModified = summary.Changed;
            SelectedChanged = summary.SelectedChanged;
            ResultMessage = Enabled
                ? $"Preset applied — Mode {(summary.ActiveMode == CfDialModePreset.ModeIpv6Oob ? "2 · oob.0" : "1 · Decoy222")}."
                : "Preset off — original values restored.";
        }
        else if (_subscription != null)
        {
            var summary = await CloudflareDialModeService.SetSubscriptionAsync(_subscription.Id, Enabled, mode,
                Ipv6, Ipv4, DecoyDomain);
            if (!summary.Ok)
            {
                ErrorText = "Could not save the subscription preset.";
                return;
            }
            IsModified = summary.Changed;
            SelectedChanged = summary.SelectedChanged;
            ResultMessage = Enabled
                ? $"Applied to {summary.Applied} configs, skipped {summary.Skipped}."
                : $"Restored {summary.Restored} configs, skipped {summary.Skipped}.";
        }
        RequestClose?.Invoke(this, EventArgs.Empty);
    }
}
