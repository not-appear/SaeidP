namespace ServiceLib.ViewModels;

/// <summary>
/// SaeidP Sp8: the «بستهٔ بقای آفلاین» window opened from the Diagnostics radar card — the Windows twin of SaeidPG's
/// offline survival dialog. It shows the public emergency presets (ladder of all branches, SNI list, DoH, the
/// experimental WARP ports, the free DNS-tunnel apps and Unbar's two official addresses, each with a copy button).
/// It works with no network at all (code fallback), and a Refresh tries the public GitHub copies first.
/// Nothing private is stored here; Unbar's links are labelled Unbar-app-only (not SaeidP / Xray).
/// </summary>
public partial class SurvivalPackViewModel : MyReactiveObject, ICloseable
{
    public event EventHandler? RequestClose;

    /// <summary>Raised when <see cref="Snapshot" /> changed, so the window rebuilds its list.</summary>
    public event EventHandler? SnapshotChanged;

    public Interaction<string, RxVoid> SetClipboardDataInteraction { get; } = new();

    [Reactive] public partial bool IsBusy { get; set; }
    [Reactive] public partial string StatusText { get; set; }

    /// <summary>The current presets (code fallback or the last valid online copy).</summary>
    public SurvivalSnapshot Snapshot { get; private set; }

    /// <summary>Source line shown at the top: bundled or cached copy, with the updated dates.</summary>
    public string SourceText { get; private set; }

    public ReactiveCommand<RxVoid, RxVoid> RefreshCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> CloseCmd { get; }

    public SurvivalPackViewModel()
    {
        _config = ConfigTextHandler.Config;
        Snapshot = EmergencyPresetsStore.Snapshot();
        SourceText = BuildSourceText(Snapshot);
        StatusText = "این بسته بدون اینترنت هم کار می‌کند؛ هر مقدار را با دکمهٔ کپی بردار.";
        RefreshCmd = ReactiveCommand.CreateFromTask(async () => { await RefreshAsync(); }, this.WhenAnyValue(x => x.IsBusy, busy => !busy));
        CloseCmd = ReactiveCommand.Create(() => RequestClose?.Invoke(this, EventArgs.Empty));
    }

    private static string BuildSourceText(SurvivalSnapshot snapshot)
    {
        var emergency = snapshot.EmergencyOnline ? "نسخهٔ کش‌شدهٔ آنلاین" : "نسخهٔ همراه اپ";
        var network = snapshot.NetworkOnline ? "نسخهٔ کش‌شدهٔ آنلاین" : "نسخهٔ همراه اپ";
        return $"اضطراری: {emergency} ({snapshot.Emergency.UpdatedAt}) · شبکه: {network}"
               + (snapshot.Network.UpdatedAt.Length > 0 ? $" ({snapshot.Network.UpdatedAt})" : string.Empty);
    }

    public async Task<bool> RefreshAsync()
    {
        if (IsBusy)
        {
            return false;
        }
        IsBusy = true;
        StatusText = "در حال به‌روزرسانی از GitHub…";
        var ok = false;
        try
        {
            ok = await EmergencyPresetsStore.RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(SurvivalPackViewModel), ex);
        }
        finally
        {
            Snapshot = EmergencyPresetsStore.Snapshot();
            SourceText = BuildSourceText(Snapshot);
            SnapshotChanged?.Invoke(this, EventArgs.Empty);
            StatusText = ok
                ? "نسخهٔ آنلاین به‌روز و کش شد ✓"
                : "آفلاین — نسخهٔ همراه/کش‌شده نمایش داده می‌شود";
            IsBusy = false;
        }
        return ok;
    }

    public async Task CopyAsync(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }
        await SetClipboardDataInteraction.HandleSafe(value);
        StatusText = "کپی شد ✓" + (value.Contains('\n') ? " (همهٔ خطوط)" : string.Empty);
    }
}
