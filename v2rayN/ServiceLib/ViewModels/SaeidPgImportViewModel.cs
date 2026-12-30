using ServiceLib.Services.SaeidPgImport;

namespace ServiceLib.ViewModels;

/// <summary>
/// SaeidP Sp6: the preview dialog of "Import from SaeidPG (Android)". Shows what the backup
/// holds (groups, profiles, Aether/Custom configs, Own List, routing rules, Iran preset mode),
/// lets the user pick the scope (All groups, one subscription/group, or Ungrouped), the mode
/// (Merge or Replace) and the sections, and only then runs <see cref="SaeidPgImportService" />.
/// </summary>
public partial class SaeidPgImportViewModel : MyReactiveObject, ICloseable
{
    public event EventHandler? RequestClose;

    private readonly SaeidPgBackup _backup;

    public SaeidPgImportPreview Preview { get; }

    public string WindowTitle => "Import from SaeidPG (Android)";

    public string SubtitleText =>
        "Review what was found in the phone backup before anything is written to guiNDB.db. " +
        "A safety backup is created automatically first; Windows-only settings (TUN, system proxy, ports, startup, hotkey, window, WebDAV) are never touched.";

    public string SummaryText => Preview.SummaryText;

    public IReadOnlyList<SaeidPgImportGroupOption> GroupOptions => Preview.GroupOptions;

    [Reactive]
    public partial SaeidPgImportGroupOption? SelectedGroup { get; set; }

    [Reactive]
    public partial bool IsMerge { get; set; }

    [Reactive]
    public partial bool IsReplace { get; set; }

    [Reactive]
    public partial bool ImportSubscriptions { get; set; }

    [Reactive]
    public partial bool ImportRules { get; set; }

    [Reactive]
    public partial bool ImportIranPreset { get; set; }

    [Reactive]
    public partial bool CanImportRules { get; set; }

    [Reactive]
    public partial bool CanImportIran { get; set; }

    public string ScopeHintText => SelectedGroup?.ScopeKey == SaeidPgImportOptions.AllScope
        ? "All groups: every subscription, profile and the global sections below."
        : "One group selected: only that group's subscription and profiles are imported. Direct / Own List / Routing rules and the Iran preset mode are global and apply with “All groups” only.";

    public string MergeText =>
        "Merge (default) — adds new subscriptions and profiles; updates matching subscriptions by URL or profiles by server key; keeps unrelated groups.";

    public string ReplaceText =>
        "Replace — single group: replaces that group's profiles; All groups: replaces all subscriptions & profiles, the Own List, the SaeidPG routing set and the Iran preset state.";

    public string SectionsTitle => "Sections to import";

    public string SectionProfilesLabel { get; }

    public string SectionRulesLabel { get; }

    public string SectionIranLabel { get; }

    public string SafetyNote =>
        "Safety: an automatic backup is written to guiBackups/SaeidP_Backup_YYYY-MM-DD_HH-mm.zip before any write. If it fails, nothing is imported.";

    [Reactive]
    public partial string ErrorText { get; set; }

    [Reactive]
    public partial string StatusText { get; set; }

    [Reactive]
    public partial bool IsBusy { get; set; }

    /// <summary>Set when the import ran: Success true (done) or false (error shown in ErrorText).</summary>
    public SaeidPgImportResult? Result { get; private set; }

    public SaeidPgImportViewModel(SaeidPgBackup backup)
    {
        _config = ConfigTextHandler.Config;
        _backup = backup;
        Preview = SaeidPgImportPreview.Build(backup);
        ErrorText = string.Empty;
        StatusText = string.Empty;

        SelectedGroup = GroupOptions.FirstOrDefault();
        IsMerge = true;
        IsReplace = false;

        ImportSubscriptions = Preview.ImportableProfiles > 0 || Preview.ProfilesTotal > 0;
        ImportRules = IsRulesAvailable();
        ImportIranPreset = Preview.HasIranPresetMode;
        CanImportRules = IsRulesAvailable();
        CanImportIran = Preview.HasIranPresetMode;

        SectionProfilesLabel =
            $"Subscriptions & server profiles — {Preview.GroupCount} group(s), {Preview.ImportableProfiles} importable profile(s)" +
            $" ({Preview.AetherProfiles} Aether, {Preview.CustomProfiles} Custom)" +
            (Preview.SkippedProfiles > 0 ? $", {Preview.SkippedProfiles} will be skipped" : string.Empty);

        SectionRulesLabel = Preview.HasDirectExceptions || Preview.HasRoutingRules
            ? $"Direct / Own List / Routing rules — Own List: {Preview.OwnListEntries} entr{(Preview.OwnListEntries == 1 ? "y" : "ies")}" +
              $" · routing rules: {Preview.RoutingRules}" +
              (Preview.RoutingRulesSkipped > 0 ? $" ({Preview.RoutingRulesSkipped} skipped)" : string.Empty)
            : "Direct / Own List / Routing rules — not in this backup";

        SectionIranLabel = Preview.HasIranPresetMode
            ? $"Iran preset mode: {Preview.IranPresetMode} (from the phone's settings)"
            : "Iran preset mode — not in this backup";

        this.WhenAnyValue(x => x.SelectedGroup)
            .Subscribe(group =>
            {
                var all = group?.ScopeKey == SaeidPgImportOptions.AllScope;
                CanImportRules = all && IsRulesAvailable();
                CanImportIran = all && Preview.HasIranPresetMode;
                this.RaisePropertyChanged(nameof(ScopeHintText));
            });
    }

    private bool IsRulesAvailable() => Preview.HasDirectExceptions || Preview.HasRoutingRules;

    /// <summary>Runs the import with the chosen options (called by the window's Import button).</summary>
    public async Task ConfirmAsync()
    {
        if (IsBusy)
        {
            return;
        }
        ErrorText = string.Empty;
        var scopeKey = SelectedGroup?.ScopeKey ?? SaeidPgImportOptions.AllScope;
        var scopeAll = scopeKey == SaeidPgImportOptions.AllScope;
        var options = new SaeidPgImportOptions
        {
            ScopeKey = scopeKey,
            Replace = IsReplace,
            ImportSubscriptions = ImportSubscriptions,
            ImportRules = scopeAll && ImportRules && CanImportRules,
            ImportIranPreset = scopeAll && ImportIranPreset && CanImportIran,
            CreateSafetyBackup = true,
        };
        if (!options.ImportSubscriptions && !options.ImportRules && !options.ImportIranPreset)
        {
            ErrorText = "Select at least one section to import.";
            return;
        }

        IsBusy = true;
        StatusText = "Creating the safety backup and importing…";
        try
        {
            var result = await SaeidPgImportService.ImportAsync(_backup, options);
            Result = result;
            if (!result.Success)
            {
                ErrorText = result.Error ?? "Import failed.";
                StatusText = string.Empty;
                return;
            }

            var message = result.Message +
                          (result.SkippedReasons.Count > 0
                              ? " Skipped: " + string.Join(", ", result.SkippedReasons.Select(t => $"{t.Value}× {t.Key}")) + "."
                              : string.Empty);
            foreach (var note in result.Notes)
            {
                message += " " + note;
            }
            NoticeManager.Instance.SendMessageEx(message);
            NoticeManager.Instance.Enqueue(message);
            StatusText = "Done.";

            // Let the main window pick up the imported groups / profiles / routing changes.
            try
            {
                StatusBarViewModel.Instance.ReloadRequested.Publish();
            }
            catch (Exception ex)
            {
                Logging.SaveLog("SaeidPG import: reload request failed", ex);
            }
            RequestClose?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("SaeidPG import failed", ex);
            ErrorText = $"Import failed: {ex.Message}";
            StatusText = string.Empty;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Cancel()
    {
        if (IsBusy)
        {
            return;
        }
        RequestClose?.Invoke(this, EventArgs.Empty);
    }
}
