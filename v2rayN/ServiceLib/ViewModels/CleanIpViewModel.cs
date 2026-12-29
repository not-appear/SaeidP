namespace ServiceLib.ViewModels;

/// <summary>
/// SaeidP Sp2: the shared Clean IP scanner window's view model. Scan once
/// here (from the main menu, the profiles toolbar or the Cloudflare
/// dialMode dialog) and the results live in the shared cache; one click
/// applies a clean IP to this config or to every eligible config of the
/// active subscription (reversibly, through the Cloudflare preset snapshot).
/// The optional Auto-Rotate section is strictly OFF by default.
/// </summary>
public partial class CleanIpViewModel : MyReactiveObject, ICloseable
{
    public event EventHandler? RequestClose;

    private readonly ProfileItem? _profile;
    private readonly SubItem? _subscription;
    private readonly Action<string>? _onPickIp;
    private CancellationTokenSource? _scanCts;

    public bool IsPickMode => _onPickIp != null;

    public string TargetTitle { get; }

    public string TargetSubtitle { get; }

    public string WindowTitle => IsPickMode ? "Pick a clean Cloudflare IP" : "Clean Cloudflare IP scanner";

    [Reactive] public partial string Sni { get; set; }

    [Reactive] public partial string Port { get; set; }

    [Reactive] public partial bool IsScanning { get; set; }

    [Reactive] public partial string StatusText { get; set; }

    [Reactive] public partial string CacheInfoText { get; set; }

    [Reactive] public partial double ProgressValue { get; set; }

    [Reactive] public partial double ProgressMax { get; set; }

    [Reactive] public partial CleanIpResult? SelectedResult { get; set; }

    [Reactive] public partial bool AutoRotateEnabled { get; set; }

    [Reactive] public partial int AutoRotateModeIndex { get; set; }

    [Reactive] public partial int AutoRotateIntervalIndex { get; set; }

    public BulkObservableCollection<CleanIpResult> Results { get; } = [];

    public IReadOnlyList<string> AutoRotateModeOptions { get; } =
    [
        "Off",
        "On fail (recommended)",
        "Periodic",
    ];

    public IReadOnlyList<string> AutoRotateIntervalOptions { get; } =
        CleanIpSettings.SuggestedIntervals.Select(t => $"{t} min").ToList();

    public string AutoRotateNote =>
        "OFF by default. Needs at least 2 scanned clean IPs; only rotates the active config's clean IP " +
        "(the original address stays in the Cloudflare preset snapshot).";

    public bool CanApplyConfig => _profile != null || IsPickMode;

    public bool CanApplySubscription => !IsPickMode && !ResolveSubId().IsNullOrEmpty();

    public string ApplyConfigText => IsPickMode ? "Use this IP" : "Apply to this config";

    public string ApplySubText => "Apply to all eligible in subscription";

    public string ResultMessage { get; private set; } = string.Empty;

    public bool Applied { get; private set; }

    public bool SelectedChanged { get; private set; }

    public ReactiveCommand<RxVoid, RxVoid> ScanCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> StopScanCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> RefreshCacheCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ApplyConfigCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ApplySubCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> CloseCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ClearCacheCmd { get; }

    public CleanIpViewModel(ProfileItem? profile = null, SubItem? sub = null, string? defaultSni = null,
        Action<string>? onPickIp = null)
    {
        _config = ConfigTextHandler.Config;
        _profile = profile;
        _subscription = sub;
        _onPickIp = onPickIp;

        TargetTitle = IsPickMode
            ? "Choose a clean IP to put in the field"
            : profile != null
                ? $"Config: {profile.Remarks ?? profile.IndexId}"
                : sub != null
                    ? $"Subscription: {sub.Remarks ?? sub.Id}"
                    : "Clean Cloudflare IPs";
        TargetSubtitle = IsPickMode
            ? "Select a scanned clean IP and press Use this IP."
            : "Scan Cloudflare edge IPs (TCP + TLS handshake), then apply one with a click. " +
              "Results are shared: one scan fills this list everywhere in SaeidP.";

        var settings = CleanIpStore.GetSettings();
        AutoRotateEnabled = settings.AutoRotateEnabled;
        AutoRotateModeIndex = (int)settings.AutoRotateMode;
        AutoRotateIntervalIndex = Math.Max(0, Array.IndexOf(CleanIpSettings.SuggestedIntervals, settings.AutoRotateIntervalMinutes));
        if (AutoRotateIntervalIndex < 0)
        {
            AutoRotateIntervalIndex = 1;
        }

        var cached = CleanIpStore.GetCache();
        Sni = defaultSni.IsNotEmpty()
            ? defaultSni!
            : profile?.Sni.IsNotEmpty() == true
                ? profile!.Sni!
                : CleanIpDecoyDomain(profile) ?? NetworkPresets.GetCurrent().AetherSni.FirstOrDefault() ?? "chatgpt.com";
        Port = (profile is { Port: > 0 and <= 65535 } ? profile.Port : cached.Port > 0 ? cached.Port : 443).ToString();
        StatusText = "Ready. Press Scan to look for clean Cloudflare IPs.";
        ProgressMax = 1;
        ProgressValue = 0;
        LoadCachedResults();

        ScanCmd = ReactiveCommand.CreateFromTask(StartScanAsync, this.WhenAnyValue(x => x.IsScanning, running => !running));
        StopScanCmd = ReactiveCommand.Create(StopScan);
        RefreshCacheCmd = ReactiveCommand.Create(LoadCachedResults);
        ClearCacheCmd = ReactiveCommand.Create(() =>
        {
            CleanIpStore.ClearCache();
            LoadCachedResults();
            StatusText = "Cached clean IPs cleared.";
        });
        ApplyConfigCmd = ReactiveCommand.CreateFromTask(ApplyConfigAsync,
            this.WhenAnyValue(x => x.SelectedResult, x => x.IsScanning, (row, scanning) => row != null && !scanning && CanApplyConfig));
        ApplySubCmd = ReactiveCommand.CreateFromTask(ApplySubAsync,
            this.WhenAnyValue(x => x.SelectedResult, x => x.IsScanning, (row, scanning) => row != null && !scanning && CanApplySubscription));
        CloseCmd = ReactiveCommand.Create(() => RequestClose?.Invoke(this, EventArgs.Empty));

        this.WhenAnyValue(x => x.AutoRotateEnabled, x => x.AutoRotateModeIndex, x => x.AutoRotateIntervalIndex)
            .Subscribe(_ => SaveAutoRotate());
    }

    private static string? CleanIpDecoyDomain(ProfileItem? profile)
    {
        if (profile == null)
        {
            return null;
        }
        var domain = CleanIpApplier.ResolveDomain(profile, null);
        return CfDialModePreset.NormalizeDecoyDomain(domain);
    }

    private string? ResolveSubId()
    {
        if (_subscription != null)
        {
            return _subscription.Id;
        }
        if (_profile != null && _profile.Subid.IsNotEmpty())
        {
            return _profile.Subid;
        }
        return null;
    }

    public void LoadCachedResults()
    {
        var cache = CleanIpStore.GetCache();
        var sorted = CleanIpScanner.Sort(cache.Results.Where(t => t.Ip.IsNotEmpty() && t.LatencyMs > 0));
        RxSchedulers.MainThreadScheduler.Schedule(() =>
        {
            Results.ReplaceRange(sorted);
            SelectedResult ??= Results.FirstOrDefault();
            CacheInfoText = cache.ScannedAtUnix > 0
                ? $"Last scan: {cache.ScannedAtLabel} · {sorted.Count} clean IP(s) · SNI {(cache.Sni.IsNotEmpty() ? cache.Sni : "—")} : {cache.Port}"
                : "No scan cached yet.";
        });
    }

    private void SaveAutoRotate()
    {
        var mode = (CleanIpAutoRotateMode)Math.Clamp(AutoRotateModeIndex, 0, 2);
        var interval = CleanIpSettings.SuggestedIntervals[
            Math.Clamp(AutoRotateIntervalIndex, 0, CleanIpSettings.SuggestedIntervals.Length - 1)];
        var settings = new CleanIpSettings
        {
            AutoRotateEnabled = AutoRotateEnabled,
            AutoRotateMode = mode,
            AutoRotateIntervalMinutes = interval,
        };
        CleanIpStore.SaveSettings(settings);
        if (!settings.AutoRotateEnabled || settings.AutoRotateMode != CleanIpAutoRotateMode.Periodic)
        {
            CleanIpAutoRotateService.Instance.Stop();
        }
        else if (CoreManager.Instance.IsCoreRunning)
        {
            CleanIpAutoRotateService.Instance.OnConnected();
        }
    }

    public void StopScan()
    {
        try
        {
            _scanCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already finished.
        }
    }

    public async Task StartScanAsync()
    {
        if (IsScanning)
        {
            return;
        }
        if (!int.TryParse(Port?.Trim(), out var parsedPort) || parsedPort is < 1 or > 65535)
        {
            StatusText = "Port must be a number between 1 and 65535 (usually 443).";
            return;
        }
        var port = parsedPort;
        var sni = Sni?.Trim() ?? string.Empty;
        var presets = NetworkPresets.GetCurrent();
        var candidates = CleanIpCidrs.BuildCandidates(presets.CloudflareIpv4Cidrs, presets.CloudflareIpv6Cidrs);
        var cts = new CancellationTokenSource();
        _scanCts = cts;
        IsScanning = true;
        ProgressMax = Math.Max(1, candidates.Count);
        ProgressValue = 0;
        StatusText = $"Scanning {candidates.Count} Cloudflare edge candidates on port {port}" +
                     (sni.IsNotEmpty() ? $" with TLS SNI {sni}…" : " (TCP only)…");
        var found = 0;
        var options = new CleanIpScanOptions { Port = port, Sni = sni, TimeoutMs = 1500, Concurrency = 32 };
        var progress = new Progress<CleanIpScanProgress>(p =>
        {
            RxSchedulers.MainThreadScheduler.Schedule(() =>
            {
                ProgressValue = p.Done;
                if (p.Latest != null)
                {
                    found++;
                    StatusText = $"Scanning… {p.Done}/{p.Total} · {found} clean IP(s) found (last {p.Latest.Ip} · {p.Latest.LatencyMs} ms)";
                }
                else
                {
                    StatusText = $"Scanning… {p.Done}/{p.Total} · {found} clean IP(s) found";
                }
            });
        });
        try
        {
            var results = await CleanIpScanner.ScanAsync(candidates, options, progress, cts.Token);
            if (cts.IsCancellationRequested)
            {
                // Keep what was found before Stop in the shared cache too.
                if (results.Count > 0)
                {
                    CleanIpStore.SaveScanResults(results, sni, port);
                }
                StatusText = $"Scan stopped — {results.Count} clean IP(s) found and kept.";
            }
            else
            {
                CleanIpStore.SaveScanResults(results, sni, port);
                StatusText = results.Count > 0
                    ? $"Scan finished — {results.Count} clean IP(s), fastest {results[0].Ip} ({results[0].LatencyMs} ms)."
                    : "Scan finished — no clean IP answered. Try again later or another SNI.";
            }
            LoadCachedResults();
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(CleanIpViewModel), ex);
            StatusText = $"Scan failed: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
            if (ReferenceEquals(_scanCts, cts))
            {
                _scanCts = null;
            }
            cts.Dispose();
        }
    }

    public async Task ApplyConfigAsync()
    {
        var ip = SelectedResult?.Ip;
        if (ip.IsNullOrEmpty())
        {
            return;
        }
        if (_onPickIp != null)
        {
            _onPickIp!(ip!);
            ResultMessage = ip!;
            RequestClose?.Invoke(this, EventArgs.Empty);
            return;
        }
        var indexId = _profile?.IndexId ?? ConfigTextHandler.Config?.IndexId;
        var result = await CleanIpApplier.ApplyToProfileAsync(indexId, ip);
        ResultMessage = result.Message;
        StatusText = result.Message;
        if (result.Ok)
        {
            Applied = true;
            SelectedChanged = result.SelectedChanged;
            if (result.SelectedChanged)
            {
                StatusBarViewModel.Instance.ReloadRequested.Publish();
            }
        }
    }

    public async Task ApplySubAsync()
    {
        var ip = SelectedResult?.Ip;
        if (ip.IsNullOrEmpty())
        {
            return;
        }
        var subId = ResolveSubId();
        var result = await CleanIpApplier.ApplyToSubscriptionAsync(subId, ip);
        ResultMessage = result.Message;
        StatusText = result.Message;
        if (result.Ok)
        {
            Applied = true;
            SelectedChanged = result.SelectedChanged;
            if (result.SelectedChanged)
            {
                StatusBarViewModel.Instance.ReloadRequested.Publish();
            }
        }
    }
}
