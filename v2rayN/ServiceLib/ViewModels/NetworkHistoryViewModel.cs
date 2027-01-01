using System.Globalization;

namespace ServiceLib.ViewModels;

/// <summary>One remembered network of the Network History window (the config that last worked there).</summary>
public sealed class NetworkHistoryRowViewModel
{
    public string IndexId { get; init; } = string.Empty;
    public string ConfigName { get; init; } = string.Empty;
    public string Protocol { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public string KindLabel { get; init; } = string.Empty;
    public string WhenText { get; init; } = string.Empty;
    public string FingerprintShort { get; init; } = string.Empty;

    /// <summary>False when the config was removed from the list since; such a row is dimmed and not clickable.</summary>
    public bool Exists { get; init; }

    public bool IsMissing => !Exists;
    public bool HasProtocol => Protocol.Length > 0;
}

/// <summary>
/// SaeidP Sp8: the «تاریخچهٔ شبکه» window — a clean viewer over the network memory SaeidP already keeps
/// (SmartItem.Networks: which config last worked on which network). It lists up to 50 records newest first, filters
/// by connection kind (all / Wi-Fi / Ethernet / other), shows the last worked config of the network this PC is on
/// right now, and clears the history only after a confirmation. A click on a row only selects that config; the VPN
/// never connects or disconnects by itself.
/// </summary>
public partial class NetworkHistoryViewModel : MyReactiveObject, ICloseable
{
    public event EventHandler? RequestClose;

    /// <summary>A yes/no question to the user (the window shows it as a message box).</summary>
    public Interaction<string, bool> ShowYesNoInteraction { get; } = new();

    private readonly Func<string?> _currentFingerprint;
    private readonly Func<string> _currentKind;
    private readonly Func<DateTime> _utcNow;

    public IReadOnlyList<string> FilterLabels { get; } = ["همه", "وای‌فای", "اترنت", "سایر"];

    [Reactive] public partial int SelectedFilterIndex { get; set; }

    [Reactive] public partial string CurrentNetworkText { get; set; }

    [Reactive] public partial string StatusText { get; set; }

    [Reactive] public partial int RecordCount { get; set; }

    [Reactive] public partial bool IsEmpty { get; set; }

    public BulkObservableCollection<NetworkHistoryRowViewModel> Rows { get; } = [];

    public ReactiveCommand<RxVoid, RxVoid> ClearCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> CloseCmd { get; }

    public NetworkHistoryViewModel()
        : this(
            () => SmartSelectService.CurrentNetworkInfo().Fingerprint,
            () => SmartSelectService.CurrentNetworkInfo().Kind,
            () => DateTime.UtcNow)
    {
    }

    /// <summary>Test/DI constructor with the current network supplied by the caller.</summary>
    public NetworkHistoryViewModel(Func<string?> currentFingerprint, Func<string> currentKind, Func<DateTime> utcNow)
    {
        _config = ConfigTextHandler.Config;
        _currentFingerprint = currentFingerprint;
        _currentKind = currentKind;
        _utcNow = utcNow;
        CurrentNetworkText = string.Empty;
        StatusText = string.Empty;
        SelectedFilterIndex = 0;
        ClearCmd = ReactiveCommand.CreateFromTask(ClearAsync);
        CloseCmd = ReactiveCommand.Create(() => RequestClose?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>The filter key of a chip index: all / wifi / ethernet / other.</summary>
    public static string FilterKey(int index) => index switch
    {
        1 => SmartLogic.NetworkKindWifi,
        2 => SmartLogic.NetworkKindEthernet,
        3 => SmartLogic.NetworkKindOther,
        _ => SmartLogic.NetworkFilterAll,
    };

    /// <summary>Rebuilds the rows for the selected filter (profile names come from the config database).</summary>
    public async Task ReloadAsync()
    {
        var smart = ConfigTextHandler.Config.SmartItem ?? new SmartItem();
        var items = SmartLogic.NetworkHistory(smart, FilterKey(SelectedFilterIndex));
        var now = _utcNow();
        var rows = new List<NetworkHistoryRowViewModel>();
        foreach (var item in items)
        {
            var profile = item.IndexId.IsNotEmpty() ? await ConfigDbQuery.GetProfileItem(item.IndexId) : null;
            var name = profile?.Remarks.IsNotEmpty() == true ? profile!.Remarks : (profile != null ? profile.ConfigType.ToString() : "کانفیگ حذف‌شده");
            rows.Add(new NetworkHistoryRowViewModel
            {
                IndexId = item.IndexId,
                ConfigName = name,
                Protocol = item.Protocol ?? string.Empty,
                Kind = SmartLogic.NormalizeNetworkKind(item.Kind),
                KindLabel = SmartLogic.NetworkKindLabel(item.Kind),
                WhenText = RelativeFa(now, item.UpdatedUtc),
                FingerprintShort = ShortFingerprint(item.Fingerprint),
                Exists = profile != null,
            });
        }

        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(row);
        }
        RecordCount = rows.Count;
        IsEmpty = rows.Count == 0;

        var fingerprint = _currentFingerprint();
        var currentKind = _currentKind();
        var current = SmartLogic.NetworkForFingerprint(smart, fingerprint);
        if (current == null)
        {
            CurrentNetworkText = $"شبکهٔ فعلی ({SmartLogic.NetworkKindLabel(currentKind)}) هنوز رکوردی ندارد — اولین اتصال موفق اینجا ثبت می‌شود.";
            return;
        }
        var currentProfile = current.IndexId.IsNotEmpty() ? await ConfigDbQuery.GetProfileItem(current.IndexId) : null;
        var currentName = currentProfile?.Remarks.IsNotEmpty() == true ? currentProfile!.Remarks : "کانفیگ حذف‌شده";
        CurrentNetworkText = $"آخرین کانفیگ سالم در شبکهٔ فعلی ({SmartLogic.NetworkKindLabel(currentKind)}): {currentName}"
            + (current.Protocol.IsNotEmpty() ? $" · {current.Protocol}" : string.Empty)
            + $" · {RelativeFa(now, current.UpdatedUtc)}";
    }

    /// <summary>
    /// Selects a config of the history: only sets it as the active config (never connects or disconnects); a record
    /// of a removed config is refused.
    /// </summary>
    public async Task<bool> SelectAsync(NetworkHistoryRowViewModel? row)
    {
        if (row == null)
        {
            return false;
        }
        if (!row.Exists)
        {
            StatusText = "این کانفیگ دیگر در لیست نیست — انتخاب نمی‌شود.";
            return false;
        }
        if (await ConfigTextHandler.SetDefaultServerIndex(row.IndexId) != 0)
        {
            StatusText = "انتخاب کانفیگ ممکن نشد.";
            return false;
        }
        StatusText = $"انتخاب شد: {row.ConfigName} — VPN خودکار وصل یا قطع نمی‌شود.";
        try
        {
            var notify = SmartSelectService.Instance.DefaultServerChangedAsync;
            if (notify != null)
            {
                await notify(row.IndexId);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(NetworkHistoryViewModel), ex);
        }
        return true;
    }

    private async Task ClearAsync()
    {
        var smart = ConfigTextHandler.Config.SmartItem;
        var count = smart?.Networks?.Count ?? 0;
        if (count == 0)
        {
            StatusText = "تاریخچه از قبل خالی است.";
            return;
        }
        var confirmed = await ShowYesNoInteraction.HandleSafe($"تاریخچهٔ شبکه ({count} رکورد) پاک شود؟ این کار فقط همین تاریخچه را پاک می‌کند و به کانفیگ‌ها و تنظیمات دیگر کاری ندارد.");
        if (!confirmed)
        {
            return;
        }
        ConfigTextHandler.Config.SmartItem ??= new SmartItem();
        ConfigTextHandler.Config.SmartItem.Networks = [];
        await ConfigTextHandler.SaveConfig();
        await ReloadAsync();
        StatusText = "تاریخچهٔ شبکه پاک شد.";
    }

    /// <summary>"just now" / "N minutes ago" / "N hours ago" / "N days ago" / a date — in Persian.</summary>
    public static string RelativeFa(DateTime utcNow, DateTime whenUtc)
    {
        if (whenUtc == default)
        {
            return "—";
        }
        var when = whenUtc.Kind == DateTimeKind.Utc ? whenUtc : DateTime.SpecifyKind(whenUtc, DateTimeKind.Utc);
        var span = utcNow - when;
        if (span.TotalSeconds < 60)
        {
            return "همین حالا";
        }
        if (span.TotalMinutes < 60)
        {
            return $"{Fa((int)span.TotalMinutes)} دقیقه پیش";
        }
        if (span.TotalHours < 24)
        {
            return $"{Fa((int)span.TotalHours)} ساعت پیش";
        }
        if (span.TotalDays < 30)
        {
            return $"{Fa((int)span.TotalDays)} روز پیش";
        }
        return when.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static string Fa(int number)
    {
        const string digits = "۰۱۲۳۴۵۶۷۸۹";
        return string.Concat(number.ToString(CultureInfo.InvariantCulture).Select(c => char.IsDigit(c) ? digits[c - '0'] : c));
    }

    private static string ShortFingerprint(string? fingerprint)
    {
        var text = fingerprint ?? string.Empty;
        if (text.Length <= 14)
        {
            return text;
        }
        return text[..13] + "…";
    }
}
