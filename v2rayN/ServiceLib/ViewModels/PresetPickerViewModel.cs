namespace ServiceLib.ViewModels;

/// <summary>
/// SaeidP Sp2: the picker behind the ↻ button beside an Aether SNI field and
/// the Cloudflare Decoy domain field. It lists the live presets from the
/// shared GitHub JSON (cached locally, built-in fallback offline) and
/// refreshes them on demand; a click returns the chosen value.
/// </summary>
public partial class PresetPickerViewModel : MyReactiveObject, ICloseable
{
    public event EventHandler? RequestClose;

    private readonly bool _isDecoy;
    private readonly bool _preferV4;

    public string PickerTitle { get; }

    public string PickerSubtitle { get; }

    public BulkObservableCollection<string> Options { get; } = [];

    [Reactive] public partial string? SelectedOption { get; set; }

    [Reactive] public partial string StatusText { get; set; }

    [Reactive] public partial bool IsRefreshing { get; set; }

    public string? ChosenValue { get; private set; }

    public ReactiveCommand<RxVoid, RxVoid> RefreshCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ChooseSelectedCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> CancelCmd { get; }

    /// <summary>
    /// <paramref name="kind"/> is "sni" for Aether SNI names or "decoy" for Cloudflare Decoy222 domains.
    /// </summary>
    public PresetPickerViewModel(string kind, string? currentValue = null)
    {
        _config = ConfigTextHandler.Config;
        _isDecoy = !kind.Equals("sni", StringComparison.OrdinalIgnoreCase);
        _preferV4 = kind.Equals("cidr4", StringComparison.OrdinalIgnoreCase);
        PickerTitle = _preferV4
            ? "Live Cloudflare IPv4 ranges (↻)"
            : _isDecoy
                ? "Live Decoy domains (↻)"
                : "Live Aether SNI names (↻)";
        PickerSubtitle = "From not-appear/SaeidPG · presets/network-presets.json (shared with SaeidPG). " +
                         "The list is cached and refreshed from GitHub; built-in defaults work offline.";
        RefreshCmd = ReactiveCommand.CreateFromTask(RefreshAsync);
        ChooseSelectedCmd = ReactiveCommand.Create(ChooseSelected,
            this.WhenAnyValue(x => x.SelectedOption, option => !option.IsNullOrEmpty()));
        CancelCmd = ReactiveCommand.Create(() => RequestClose?.Invoke(this, EventArgs.Empty));
        ApplyDocument(NetworkPresets.GetCurrent(), $"Loaded from {NetworkPresets.GetCurrent().Source}.");
        if (currentValue.IsNotEmpty())
        {
            SelectedOption = Options.FirstOrDefault(t => t.Equals(currentValue, StringComparison.OrdinalIgnoreCase))
                             ?? currentValue;
        }
        else
        {
            SelectedOption = Options.FirstOrDefault();
        }
    }

    private void ApplyDocument(NetworkPresetsDocument doc, string status)
    {
        var list = _preferV4
            ? doc.CloudflareIpv4Cidrs
            : _isDecoy ? doc.DecoyDomains : doc.AetherSni;
        RxSchedulers.MainThreadScheduler.Schedule(() =>
        {
            var previous = SelectedOption;
            Options.ReplaceRange(list);
            if (previous.IsNotEmpty() && list.Contains(previous))
            {
                SelectedOption = previous;
            }
            else if (SelectedOption.IsNullOrEmpty() || !list.Contains(SelectedOption))
            {
                SelectedOption = Options.FirstOrDefault();
            }
            StatusText = status;
        });
    }

    public async Task RefreshAsync()
    {
        if (IsRefreshing)
        {
            return;
        }
        IsRefreshing = true;
        StatusText = "Fetching the latest presets from GitHub…";
        try
        {
            var result = await NetworkPresets.FetchAsync();
            var doc = result.Document;
            var where = result.FromNetwork
                ? "fetched from GitHub and cached"
                : result.FromCache
                    ? "GitHub unreachable — using the cached copy"
                    : "GitHub unreachable — using built-in defaults";
            ApplyDocument(doc, $"Presets {where}" + (result.Error.IsNotEmpty() ? $" ({result.Error})" : "."));
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(PresetPickerViewModel), ex);
            StatusText = $"Refresh failed: {ex.Message}";
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    public void ChooseSelected()
    {
        var value = SelectedOption?.Trim();
        if (value.IsNullOrEmpty())
        {
            return;
        }
        ChosenValue = value;
        RequestClose?.Invoke(this, EventArgs.Empty);
    }
}
