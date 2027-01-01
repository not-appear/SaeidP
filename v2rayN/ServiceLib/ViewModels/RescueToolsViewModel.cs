namespace ServiceLib.ViewModels;

/// <summary>One row of the Rescue Tools window (a current value or a previous value in a history drawer).</summary>
public sealed class RescueItemViewModel
{
    public string Label { get; }
    public string Value { get; }
    public string Note { get; }
    public string Kind { get; }
    public string When { get; }

    /// <summary>The label shown (or «مقدار» when the bundle left it empty).</summary>
    public string LabelText => Label.Length > 0 ? Label : "مقدار";

    /// <summary>A short preview of the value; the copy button always copies the full <see cref="Value" />.</summary>
    public string DisplayValue { get; }

    public string KindBadge => Kind switch
    {
        "clean_ip" => "IP تمیز",
        "sni" => "SNI",
        "resolver" => "ریزالور",
        "psiphon_proxy" => "پروکسی Psiphon",
        "url" => "لینک",
        "warp_masque_h3_1" or "warp_masque_h3_2" => "پریست WARP",
        "warp_wireguard" => "پریست WARP",
        _ => string.Empty,
    };

    public bool HasKindBadge => KindBadge.Length > 0;
    public bool HasNote => Note.Length > 0;
    public bool HasWhen => When.Length > 0;

    public RescueItemViewModel(string label, string value, string note = "", string kind = "", string when = "")
    {
        Label = label ?? string.Empty;
        Value = value ?? string.Empty;
        Note = note ?? string.Empty;
        Kind = kind ?? string.Empty;
        When = when ?? string.Empty;
        DisplayValue = Preview(Value);
    }

    private static string Preview(string value)
    {
        var text = value.Trim();
        if (text.Length == 0)
        {
            return string.Empty;
        }
        var lines = text.Split('\n');
        if (lines.Length > 1)
        {
            var first = lines[0].TrimEnd('\r');
            var rest = lines.Length - 1;
            var head = first.Length > 80 ? first[..80] + "…" : first;
            return $"{head}  … (+{rest} خط — کپی همه)";
        }
        return text.Length > 140 ? text[..140] + "…" : text;
    }
}

/// <summary>One rescue section: its copyable items and its collapsed «previous entries» history drawer.</summary>
public sealed class RescueSectionViewModel
{
    public string Id { get; }
    public string Title { get; }
    public string Note { get; }
    public string Warn { get; }
    public string GuideAnchor { get; }
    public bool HasNote => Note.Length > 0;
    public bool HasWarn => Warn.Length > 0;
    public ObservableCollection<RescueItemViewModel> Items { get; } = [];
    public ObservableCollection<RescueItemViewModel> History { get; } = [];
    public bool HasHistory => History.Count > 0;
    public string HistoryHeader => $"تاریخچهٔ قبلی‌ها ({History.Count})";

    /// <summary>Whether the history drawer is open; bound TwoWay to the Expander (starts closed).</summary>
    public bool IsHistoryOpen { get; set; }

    public RescueSectionViewModel(SurvivalSection section)
    {
        Id = section.Id;
        Title = section.Title;
        Note = section.Note;
        Warn = section.Warn;
        GuideAnchor = section.GuideAnchor;
        foreach (var item in section.Items)
        {
            Items.Add(new RescueItemViewModel(item.Label, item.Value, item.Note, item.Kind));
        }
        foreach (var h in section.History)
        {
            History.Add(new RescueItemViewModel(h.Label, h.Value, h.Note, h.Kind, h.LastSeenAt));
        }
    }
}

/// <summary>
/// SaeidP Sp8: the Rescue Tools window — the data-first twin of SaeidPG 2.4.9-Spg17's Rescue Tools page. It shows the
/// active survival bundle (the decrypted cache when there is one, else the built-in offline baseline): every value
/// with a one-click copy, each section's history drawer, a source/freshness badge and a Refresh button that re-runs
/// the three-tier ladder and re-renders the window on the spot. The passphrase and the optional custom mirror live
/// DPAPI-wrapped on this PC; a blank mirror box never clears a saved one. Nothing here connects or disconnects.
/// </summary>
public partial class RescueToolsViewModel : MyReactiveObject, ICloseable
{
    public event EventHandler? RequestClose;

    /// <summary>Where the Rescue Tools page's "copy" feedback goes (the window owns the clipboard).</summary>
    public Interaction<string, RxVoid> SetClipboardDataInteraction { get; } = new();

    private readonly ISecretProtector _protector;
    private readonly string _dir;
    private readonly Func<long> _nowMs;

    [Reactive] public partial string BadgeText { get; set; }
    [Reactive] public partial bool BadgeWarn { get; set; }
    [Reactive] public partial string StatusText { get; set; }
    [Reactive] public partial bool IsBusy { get; set; }
    [Reactive] public partial string PassphraseStateText { get; set; }
    [Reactive] public partial string MirrorStateText { get; set; }
    [Reactive] public partial string SettingsNote { get; set; }
    [Reactive] public partial bool HasLiveBundle { get; set; }

    public BulkObservableCollection<RescueSectionViewModel> Sections { get; } = [];

    public ReactiveCommand<RxVoid, RxVoid> RefreshCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> OpenGuideCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> CloseCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ClearPassphraseCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ClearMirrorCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ResetCacheCmd { get; }

    /// <summary>The runtime constructor: the default config folder and the Windows DPAPI protector.</summary>
    public RescueToolsViewModel()
        : this(new DpapiSecretProtector(), SurvivalBundleStore.DefaultDir, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
    {
    }

    /// <summary>Test/DI constructor: any secret protector, folder and clock.</summary>
    public RescueToolsViewModel(ISecretProtector protector, string dir, Func<long> nowMs)
    {
        _config = ConfigTextHandler.Config;
        _protector = protector;
        _dir = dir;
        _nowMs = nowMs;

        BadgeText = string.Empty;
        StatusText = string.Empty;
        PassphraseStateText = string.Empty;
        MirrorStateText = string.Empty;
        SettingsNote = "رمز بسته و آینهٔ سفارشی فقط روی همین حساب ویندوزی خوانده می‌شوند (DPAPI)، هرگز لاگ نمی‌شوند و از شبکه فرستاده نمی‌شوند.";
        Sections.Clear();

        RefreshCmd = ReactiveCommand.CreateFromTask(RefreshAsync, this.WhenAnyValue(x => x.IsBusy, busy => !busy));
        OpenGuideCmd = ReactiveCommand.Create(OpenGuide);
        CloseCmd = ReactiveCommand.Create(() => RequestClose?.Invoke(this, EventArgs.Empty));
        ClearPassphraseCmd = ReactiveCommand.Create(ClearPassphrase);
        ClearMirrorCmd = ReactiveCommand.Create(ClearMirror);
        ResetCacheCmd = ReactiveCommand.Create(ResetCache);

        Reload();
    }

    /// <summary>Re-reads the secrets, the cached bundle and the status and rebuilds every section (no network).</summary>
    public void Reload()
    {
        var bundle = SurvivalBundleStore.ActiveBundle(_dir, _protector);
        HasLiveBundle = SurvivalBundleStore.HasLiveBundle(_dir, _protector);
        var status = SurvivalBundleStore.Status(_dir, _protector, _nowMs());
        var secrets = SurvivalBundleStore.LoadSecrets(_dir, _protector);

        Sections.Clear();
        foreach (var section in bundle.RescueData.Sections)
        {
            Sections.Add(new RescueSectionViewModel(section));
        }

        BadgeText = BuildBadge(status, bundle);
        BadgeWarn = status.Warn;
        StatusText = status.Message;

        PassphraseStateText = secrets.Passphrase.Length > 0
            ? RescueSecretsLogic.StoredHint
            : "هنوز رمزی ذخیره نشده — نسخهٔ داخلی آفلاین نمایش داده می‌شود.";
        MirrorStateText = secrets.CustomMirror.Length > 0
            ? RescueSecretsLogic.BlankKeptHint
            : RescueSecretsLogic.EmptyHint;
    }

    private static string BuildBadge(SurvivalStatus status, SurvivalBundle bundle)
    {
        if (!string.Equals(status.Source, "offline", StringComparison.OrdinalIgnoreCase))
        {
            var stale = status.Warn && status.Message.Length > 0 ? " · کهنه" : string.Empty;
            var updated = status.UpdatedAt.Length > 0 ? status.UpdatedAt : bundle.UpdatedAt;
            var version = status.BundleVersion > 0 ? status.BundleVersion : bundle.BundleVersion;
            return $"منبع: {status.SourceLabel} · به‌روزرسانی: {updated} · bundleVersion {version}{stale}";
        }
        return $"آفلاین داخلی · نسخهٔ پایه {bundle.BundleVersion} · {bundle.UpdatedAt}";
    }

    // ------------------------------------------------------------------ refresh (3-tier ladder)

    private async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }
        var secrets = SurvivalBundleStore.LoadSecrets(_dir, _protector);
        if (secrets.Passphrase.Length == 0)
        {
            StatusText = "اول در «تنظیمات بسته» رمز بسته را وارد و ذخیره کن، بعد به‌روزرسانی را بزن.";
            return;
        }
        IsBusy = true;
        StatusText = "در حال به‌روزرسانی از GitHub ← Altare ← Custom…";
        try
        {
            var outcome = await SurvivalBundleStore.RefreshWithHttpAsync(_dir, _protector, _nowMs()).ConfigureAwait(true);
            Reload();
            StatusText = outcome.Ok
                ? $"به‌روزرسانی شد ✓ — {outcome.Message}" + (outcome.Bundle != null ? $" (bundleVersion {outcome.Bundle.BundleVersion})" : string.Empty)
                : outcome.Message;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(RescueToolsViewModel), ex);
            StatusText = "به‌روزرسانی ناموفق بود — نسخهٔ قبلی دست‌نخورده ماند.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ------------------------------------------------------------------ settings: passphrase and custom mirror

    /// <summary>Saves a newly typed passphrase (DPAPI wrapped); returns false for a blank one.</summary>
    public bool SavePassphrase(string? entered)
    {
        if (string.IsNullOrWhiteSpace(entered))
        {
            StatusText = "کادر رمز خالی است — رمز قبلی دست‌نخورده ماند.";
            return false;
        }
        var ok = SurvivalBundleStore.SavePassphrase(_dir, _protector, entered);
        Reload();
        StatusText = ok
            ? "رمز بسته ذخیره شد ✓ — حالا اگر اینترنت داری «به‌روزرسانی» را بزن."
            : "ذخیرهٔ رمز روی این سیستم ممکن نشد.";
        return ok;
    }

    public void ClearPassphrase()
    {
        SurvivalBundleStore.ClearPassphrase(_dir, _protector);
        Reload();
        StatusText = "رمز بسته پاک شد؛ نسخهٔ داخلی آفلاین نمایش داده می‌شود.";
    }

    /// <summary>
    /// Saves what the user typed in the custom mirror box: a blank box keeps the saved address, an invalid one is
    /// refused, a valid https address replaces it.
    /// </summary>
    public MirrorSaveResult SaveMirror(string? entered)
    {
        var result = SurvivalBundleStore.SaveMirrorInput(_dir, _protector, entered);
        Reload();
        StatusText = result switch
        {
            MirrorSaveResult.Kept => "کادر خالی بود؛ آدرس آینهٔ سفارشی قبلی دست‌نخورده ماند.",
            MirrorSaveResult.Replaced => "آدرس آینهٔ سفارشی ذخیره شد ✓ (فقط https).",
            MirrorSaveResult.Invalid => "نشانی نامعتبر است — فقط یک آدرس کامل https:// با دامنهٔ نقطه‌دار پذیرفته می‌شود؛ چیزی عوض نشد.",
            _ => "ذخیرهٔ آینهٔ سفارشی ممکن نشد.",
        };
        return result;
    }

    public void ClearMirror()
    {
        SurvivalBundleStore.ClearCustomMirror(_dir, _protector);
        Reload();
        StatusText = "آینهٔ سفارشی پاک شد.";
    }

    public void ResetCache()
    {
        SurvivalBundleStore.ResetCache(_dir);
        Reload();
        StatusText = "بستهٔ کش پاک شد؛ رمز و آینهٔ سفارشی دست‌نخورده ماند.";
    }

    // ------------------------------------------------------------------ export + guide

    /// <summary>
    /// The offline HTML of what the window shows right now — the active bundle's rescue data, never the guide HTML
    /// and never a passphrase or the mirror address (the export has its own guard as well).
    /// </summary>
    public string BuildOfflineHtml()
    {
        var bundle = SurvivalBundleStore.ActiveBundle(_dir, _protector);
        var secrets = SurvivalBundleStore.LoadSecrets(_dir, _protector);
        return RescueExport.BuildHtml(bundle, [secrets.Passphrase, secrets.CustomMirror]);
    }

    /// <summary>Saves the offline HTML to <paramref name="path" />; returns false with the reason on failure.</summary>
    public bool SaveOfflineHtml(string path, out string error)
    {
        error = string.Empty;
        try
        {
            var html = BuildOfflineHtml();
            File.WriteAllText(path, html, new UTF8Encoding(false));
            StatusText = $"خروجی آفلاین ذخیره شد ✓ — {System.IO.Path.GetFileName(path)} (بدون رمز و آدرس آینه)";
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            StatusText = "ذخیرهٔ خروجی آفلاین ممکن نشد: " + ex.Message;
            return false;
        }
    }

    private void OpenGuide()
    {
        if (RescueGuide.OpenInBrowser())
        {
            StatusText = "آموزش کامل آفلاین در مرورگر پیش‌فرض باز شد.";
        }
        else
        {
            StatusText = "فایل آموزش آفلاین آماده نشد.";
        }
    }

    /// <summary>Copies one value through the window's clipboard interaction (used by the row buttons).</summary>
    public async Task CopyValueAsync(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }
        await SetClipboardDataInteraction.HandleSafe(value);
        StatusText = value.Contains('\n') ? "مقدار چندخطی کامل در کلیپ‌بورد کپی شد ✓" : "کپی شد ✓";
    }
}
