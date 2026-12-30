using ServiceLib.ViewModels;

namespace ServiceLib.Services.SaeidPgImport;

/// <summary>What the preview dialog asks <see cref="SaeidPgImportService" /> to do.</summary>
public sealed class SaeidPgImportOptions
{
    /// <summary>Import every group in the backup.</summary>
    public const string AllScope = "all";

    /// <summary><see cref="AllScope" /> or one <see cref="SaeidPgGroup.ScopeKey" /> ("sub:&lt;guid&gt;" / "ungrouped").</summary>
    public string ScopeKey { get; set; } = AllScope;

    /// <summary>False = Merge (default), true = Replace.</summary>
    public bool Replace { get; set; }

    /// <summary>Section: subscriptions &amp; server profiles (including Aether / Custom configs).</summary>
    public bool ImportSubscriptions { get; set; } = true;

    /// <summary>Section: Direct / Own List / Routing rules (All groups only).</summary>
    public bool ImportRules { get; set; } = true;

    /// <summary>Section: Iran preset mode (All groups only).</summary>
    public bool ImportIranPreset { get; set; } = true;

    /// <summary>Make the guiBackups/SaeidP_Backup_YYYY-MM-DD_HH-mm.zip safety backup before writing.</summary>
    public bool CreateSafetyBackup { get; set; } = true;
}

/// <summary>What the import did — counts for the summary message and the report.</summary>
public sealed class SaeidPgImportResult
{
    public bool Success { get; set; }

    public string? Error { get; set; }

    public string Message { get; set; } = string.Empty;

    public string? SafetyBackupPath { get; set; }

    public int GroupsImported { get; set; }

    public int SubscriptionsAdded { get; set; }

    public int SubscriptionsUpdated { get; set; }

    public int SubscriptionsRemoved { get; set; }

    public int ProfilesAdded { get; set; }

    public int ProfilesUpdated { get; set; }

    public int ProfilesRemoved { get; set; }

    public int ProfilesSkipped { get; set; }

    public int CustomConfigsWritten { get; set; }

    /// <summary>Skip reason → count (unsupported type, missing port, h2 transport, …).</summary>
    public Dictionary<string, int> SkippedReasons { get; } = new(StringComparer.Ordinal);

    public int OwnListEntriesAdded { get; set; }

    public bool OwnListApplied { get; set; }

    public int OwnListInvalidSkipped { get; set; }

    public int RoutingRulesImported { get; set; }

    public int RoutingRulesSkipped { get; set; }

    public bool RoutingSetUpdated { get; set; }

    public bool IranPresetApplied { get; set; }

    public string? IranModeApplied { get; set; }

    public bool ConfigChanged { get; set; }

    public List<string> Notes { get; } = [];
}

/// <summary>
/// SaeidP Sp6: applies a parsed SaeidPG Android backup to SaeidP's own storage — guiNDB.db
/// (SubItem / ProfileItem / RoutingItem / SubCategoryItem) and guiNConfig.json (the Own List
/// DirectExceptionsItem and the Iran preset state).
///
/// Safety: an automatic backup archive of guiConfigs is written to
/// guiBackups/SaeidP_Backup_YYYY-MM-DD_HH-mm.zip before any write; if that fails, nothing is
/// written. Windows-only settings (TUN, system proxy, local ports, startup, hotkey, window
/// geometry, WebDAV) are never read from the backup nor touched.
/// </summary>
public static class SaeidPgImportService
{
    private static Config CurrentConfig => ConfigTextHandler.Config;

    /// <summary>Runs the import described by <paramref name="options" />.</summary>
    public static async Task<SaeidPgImportResult> ImportAsync(SaeidPgBackup backup, SaeidPgImportOptions options)
    {
        var result = new SaeidPgImportResult();
        var scopeAll = string.Equals(options.ScopeKey, SaeidPgImportOptions.AllScope, StringComparison.Ordinal);
        var groups = scopeAll
            ? backup.Groups.ToList()
            : backup.Groups.Where(g => g.ScopeKey == options.ScopeKey).ToList();
        if (options.ImportSubscriptions && groups.Count == 0)
        {
            result.Error = "No group was selected (or it is not in this backup). Nothing was imported.";
            return result;
        }

        // 1) Automatic safety backup BEFORE any write.
        if (options.CreateSafetyBackup)
        {
            var backupPath = NextSafetyBackupPath(DateTime.Now);
            var created = await BackupArchive.CreateAsync(Utils.GetConfigPath(), backupPath);
            if (!created)
            {
                result.Error = "Could not create the safety backup first — nothing was imported (the database was not touched).";
                return result;
            }
            result.SafetyBackupPath = backupPath;
        }

        var config = CurrentConfig;
        var configChanged = false;

        try
        {
            // 2) Subscriptions & server profiles
            if (options.ImportSubscriptions)
            {
                configChanged |= await ImportSubscriptionsAndProfilesAsync(backup, options, scopeAll, groups, result);
            }

            // 3) Direct / Own List / Routing rules — global, All groups only
            if (scopeAll && options.ImportRules)
            {
                configChanged |= await ImportOwnListAndRulesAsync(backup, options, result);
            }

            // 4) Iran preset mode — global, All groups only
            if (scopeAll && options.ImportIranPreset && backup.HasIranPresetMode && backup.IranPresetMode != null)
            {
                configChanged |= await ApplyIranPresetModeAsync(backup.IranPresetMode, result);
            }

            if (configChanged)
            {
                await ConfigTextHandler.SaveConfig();
                result.ConfigChanged = true;
            }
            await ProfileExManager.Instance.SaveTo();

            result.Success = true;
            result.Message = BuildSummary(result);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("SaeidPG import failed", ex);
            result.Success = false;
            result.Error = $"Import failed: {ex.Message}";
        }
        return result;
    }

    /// <summary>The next free guiBackups/SaeidP_Backup_YYYY-MM-DD_HH-mm.zip path (collision-suffixed).</summary>
    public static string NextSafetyBackupPath(DateTime now)
    {
        var path = Utils.GetBackupPath(BackupAndRestoreViewModel.BackupFileNameAt(now));
        for (var collision = 1; File.Exists(path) && collision < 100; collision++)
        {
            path = Utils.GetBackupPath(BackupAndRestoreViewModel.BackupFileNameAt(now, collision));
        }
        return path;
    }

    // ------------------------------------------------------------------ subscriptions & profiles

    private static async Task<bool> ImportSubscriptionsAndProfilesAsync(SaeidPgBackup backup, SaeidPgImportOptions options,
        bool scopeAll, List<SaeidPgGroup> groups, SaeidPgImportResult result)
    {
        var replaceAll = scopeAll && options.Replace;
        var existingSubs = await SQLiteHelper.Instance.TableAsync<SubItem>().ToListAsync();
        var config = CurrentConfig;
        var configChanged = false;

        if (replaceAll)
        {
            // Replace (All groups): wipe every subscription & profile (and their Custom config files),
            // then import the phone's set. The safety backup above holds the previous state.
            var allProfiles = await SQLiteHelper.Instance.TableAsync<ProfileItem>().ToListAsync();
            foreach (var old in allProfiles.Where(t => t.ConfigType is EConfigType.Custom or EConfigType.Outbound))
            {
                FileUtils.DeleteConfigFile(old.Address);
            }
            var allSubs = await SQLiteHelper.Instance.TableAsync<SubItem>().ToListAsync();
            result.ProfilesRemoved = allProfiles.Count;
            result.SubscriptionsRemoved = allSubs.Count;
            await SQLiteHelper.Instance.ExecuteAsync("delete from ProfileItem");
            await SQLiteHelper.Instance.ExecuteAsync("delete from SubItem");
            await SQLiteHelper.Instance.ExecuteAsync("delete from ProfileExItem");
            existingSubs = [];
        }

        var nextSort = existingSubs.Count == 0 ? 10 : existingSubs.Max(t => t.Sort) + 10;
        var removedProfileGuids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var group in groups)
        {
            // --- resolve the SaeidP SubItem this group maps to ---
            SubItem? existing = null;
            if (!replaceAll)
            {
                if (group.IsUngrouped)
                {
                    existing = existingSubs.FirstOrDefault(IsUngroupedGroup);
                }
                else
                {
                    var url = group.Subscription?.Url?.Trim();
                    existing = existingSubs.FirstOrDefault(t =>
                                    t.Id == group.AndroidId
                                    || (url.IsNotEmpty() && string.Equals(t.Url?.Trim(), url, StringComparison.Ordinal)))
                               ?? existingSubs.FirstOrDefault(t => t.Id == group.AndroidId);
                }
            }

            // Replace of one group: drop the group's existing profiles first.
            if (!scopeAll && options.Replace && existing != null)
            {
                var oldProfiles = await ConfigDbQuery.ProfileItems(existing.Id) ?? [];
                result.ProfilesRemoved += oldProfiles.Count;
                await ConfigDbHandler.RemoveServersViaSubid(existing.Id, false);
            }

            SubItem sub;
            if (existing != null)
            {
                sub = group.IsUngrouped
                    ? new SubItem { Id = existing.Id, Remarks = existing.Remarks, SubItemType = ESubItemType.Group, Url = string.Empty, Enabled = existing.Enabled, Sort = existing.Sort }
                    : SaeidPgImportMapper.MapSubscription(existing.Id, group.Subscription!, existing.Sort);
                await ConfigDbHandler.AddSubItem(sub);
                result.SubscriptionsUpdated++;
            }
            else
            {
                var id = group.IsUngrouped
                    ? SaeidPgImportMapper.UngroupedGroupId
                    : IsUsableId(group.AndroidId) ? group.AndroidId : Utils.GetGuid(false);
                sub = group.IsUngrouped
                    ? new SubItem
                    {
                        Id = id,
                        Remarks = SaeidPgImportMapper.UngroupedGroupRemarks,
                        SubItemType = ESubItemType.Group,
                        Url = string.Empty,
                        Enabled = true,
                        Sort = nextSort,
                    }
                    : SaeidPgImportMapper.MapSubscription(id, group.Subscription!, nextSort);
                nextSort += 10;
                await ConfigDbHandler.AddSubItem(sub);
                result.SubscriptionsAdded++;
            }
            existingSubs.Add(sub);

            // SaeidPG subscription categories → SaeidP subscription categories (SubCategoryItem)
            if (!group.IsUngrouped && group.Subscription?.Category.IsNotEmpty() == true)
            {
                var categoryResult = await ConfigDbHandler.GetOrCreateSubCategory(group.Subscription.Category);
                if (categoryResult is { Ok: true, Category: not null })
                {
                    await ConfigDbHandler.SetSubCategory(sub.Id, categoryResult.Category.Id);
                }
            }

            // --- profiles of this group ---
            var existingByKey = new Dictionary<string, ProfileItem>(StringComparer.Ordinal);
            if (!replaceAll)
            {
                var oldProfiles = await ConfigDbQuery.ProfileItems(sub.Id) ?? [];
                foreach (var old in oldProfiles)
                {
                    // A Custom profile's identity includes its raw configuration file.
                    var raw = old.ConfigType == EConfigType.Custom ? await TryReadCustomConfigAsync(old.Address) : null;
                    var key = SaeidPgImportMapper.BuildServerKey(old, raw);
                    existingByKey.TryAdd(key, old);
                }
            }

            foreach (var entry in group.Profiles)
            {
                var mapped = SaeidPgImportMapper.MapProfile(entry, sub.Id);
                if (mapped.IsSkipped || mapped.Profile == null)
                {
                    result.ProfilesSkipped++;
                    var reason = mapped.SkipReason ?? "skipped";
                    result.SkippedReasons[reason] = result.SkippedReasons.GetValueOrDefault(reason) + 1;
                    continue;
                }

                ProfileItem? matched = null;
                if (!replaceAll && existingByKey.TryGetValue(mapped.ServerKey, out var hit)
                                 && !removedProfileGuids.Contains(hit.IndexId))
                {
                    matched = hit;
                }

                if (matched != null)
                {
                    var updated = mapped.Profile;
                    updated.IndexId = matched.IndexId;
                    updated.IsFavorite = matched.IsFavorite;
                    updated.DisplayLog = matched.DisplayLog;
                    updated.PreSocksPort = matched.PreSocksPort;
                    updated.Subid = sub.Id;
                    if (updated.ConfigType == EConfigType.Custom && mapped.RawConfig != null)
                    {
                        // Keep the existing Custom file name when there is one.
                        if (matched.ConfigType == EConfigType.Custom && IsUsableConfigFileName(matched.Address))
                        {
                            updated.Address = matched.Address;
                        }
                        else
                        {
                            updated.Address = $"{updated.IndexId}.json";
                        }
                        await WriteCustomConfigAsync(updated.Address, mapped.RawConfig);
                        result.CustomConfigsWritten++;
                    }
                    await SQLiteHelper.Instance.ReplaceAsync(updated);
                    existingByKey[mapped.ServerKey] = updated;
                    result.ProfilesUpdated++;
                }
                else
                {
                    var profile = mapped.Profile;
                    if (profile.ConfigType == EConfigType.Custom && mapped.RawConfig != null)
                    {
                        profile.Address = $"{profile.IndexId}.json";
                        await WriteCustomConfigAsync(profile.Address, mapped.RawConfig);
                        result.CustomConfigsWritten++;
                    }
                    await ConfigDbHandler.AddServerCommon(profile, true);
                    existingByKey[mapped.ServerKey] = profile;
                    result.ProfilesAdded++;

                    // Preserve the phone's order for new rows (after everything already in the group)
                    // and its last delay test result.
                    ProfileExManager.Instance.SetSort(profile.IndexId, ProfileExManager.Instance.GetMaxSort() + 10);
                    if (entry.DelayMs > 0)
                    {
                        ProfileExManager.Instance.SetTestDelay(profile.IndexId,
                            (int)Math.Min(entry.DelayMs, int.MaxValue));
                    }
                }
            }
            result.GroupsImported++;
        }

        if (replaceAll)
        {
            // The old selected group and active profile are gone: point the app at the imported set.
            var first = await SQLiteHelper.Instance.TableAsync<ProfileItem>().FirstOrDefaultAsync();
            config.IndexId = first?.IndexId ?? string.Empty;
            config.SubIndexId = string.Empty;
            configChanged = true;
        }
        return configChanged;
    }

    private static bool IsUngroupedGroup(SubItem item)
        => item.Id == SaeidPgImportMapper.UngroupedGroupId
           || (item.SubItemType == ESubItemType.Group && item.Remarks == SaeidPgImportMapper.UngroupedGroupRemarks);

    private static bool IsUsableId(string? id)
        => id.IsNotEmpty() && Guid.TryParse(id, out _);

    private static bool IsUsableConfigFileName(string? name)
        => name.IsNotEmpty() && !name!.Contains('/') && !name.Contains('\\') && !name.Contains(':');

    private static async Task WriteCustomConfigAsync(string fileName, string rawConfig)
    {
        await File.WriteAllTextAsync(Utils.GetConfigPath(fileName), rawConfig);
    }

    private static async Task<string?> TryReadCustomConfigAsync(string? fileName)
    {
        try
        {
            if (!IsUsableConfigFileName(fileName))
            {
                return null;
            }
            var path = Utils.GetConfigPath(fileName!);
            return File.Exists(path) ? await File.ReadAllTextAsync(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ Direct / Own List / Routing rules

    private static async Task<bool> ImportOwnListAndRulesAsync(SaeidPgBackup backup, SaeidPgImportOptions options,
        SaeidPgImportResult result)
    {
        var config = CurrentConfig;
        var configChanged = false;

        // Own List (Direct exceptions) → guiNConfig.json DirectExceptionsItem
        if (backup.HasDirectExceptions)
        {
            var mapped = SaeidPgImportMapper.MapDirectExceptions(backup.DirectExceptionLines);
            config.DirectExceptionsItem ??= new DirectExceptionsItem();
            var existing = DirectExceptionsLogic.Parse(config.DirectExceptionsItem.Entries).Texts;
            result.OwnListInvalidSkipped = mapped.Invalid.Count;
            if (options.Replace)
            {
                result.OwnListEntriesAdded = mapped.Entries.Count;
                config.DirectExceptionsItem.Entries = mapped.Entries;
            }
            else
            {
                var seen = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
                var merged = new List<string>(existing);
                foreach (var entry in mapped.Entries)
                {
                    if (seen.Add(entry))
                    {
                        merged.Add(entry);
                        result.OwnListEntriesAdded++;
                    }
                }
                config.DirectExceptionsItem.Entries = merged;
            }
            config.DirectExceptionsItem.Enabled = backup.DirectExceptionsEnabled;
            result.OwnListApplied = true;
            configChanged = true;
        }

        // The phone's own routing rules → the SaeidP routing set "SaeidPG"
        if (backup.HasRoutingRules)
        {
            var mapped = SaeidPgImportMapper.MapRules(backup.RoutingRules);
            result.RoutingRulesSkipped = mapped.SkippedProcessRules + mapped.SkippedUnknownOutbound + mapped.SkippedEmpty;
            if (mapped.SkippedProcessRules > 0)
            {
                result.Notes.Add($"{mapped.SkippedProcessRules} phone routing rule(s) matched Android package names and were skipped.");
            }
            if (mapped.Rules.Count > 0)
            {
                var routings = await ConfigDbQuery.RoutingItems() ?? [];
                var set = routings.FirstOrDefault(t => string.Equals(t.Remarks, SaeidPgImportMapper.PhoneRoutingRemarks, StringComparison.Ordinal));
                set ??= new RoutingItem
                {
                    Remarks = SaeidPgImportMapper.PhoneRoutingRemarks,
                    Url = string.Empty,
                    Sort = (routings.Count == 0 ? 0 : routings.Max(t => t.Sort)) + 1,
                    RuleVersion = RoutingItem.CurrentRuleVersion,
                };
                await ConfigDbHandler.AddBatchRoutingRules(set, JsonUtils.Serialize(mapped.Rules, false));
                result.RoutingRulesImported = mapped.Rules.Count;
                result.RoutingSetUpdated = true;
            }
        }

        return configChanged;
    }

    // ------------------------------------------------------------------ Iran preset mode

    private static async Task<bool> ApplyIranPresetModeAsync(string mode, SaeidPgImportResult result)
    {
        var config = CurrentConfig;
        config.SmartItem ??= new SmartItem();
        result.IranModeApplied = mode;

        switch (mode)
        {
            case SaeidPgBackup.IranModeIran:
                // Same state as the app's "Iran preset ON" button (without the reload).
                await ApplyIranPresetOnAsync(config);
                result.IranPresetApplied = true;
                break;

            case SaeidPgBackup.IranModeGlobal:
                // "Everything via tunnel": the app's preset-OFF state (Global routing set).
                await SwitchToGlobalRoutingAsync(config);
                result.IranPresetApplied = true;
                break;

            default:
                // "own": the phone's own routing rules — activate the imported SaeidPG set when there is one.
                var routings = await ConfigDbQuery.RoutingItems() ?? [];
                var phoneSet = routings.FirstOrDefault(t => string.Equals(t.Remarks, SaeidPgImportMapper.PhoneRoutingRemarks, StringComparison.Ordinal));
                if (phoneSet != null)
                {
                    await ConfigDbHandler.SetDefaultRouting(phoneSet);
                    LeaveIranPresetState(config);
                    result.IranPresetApplied = true;
                }
                else if (config.SmartItem.IranPresetEnabled)
                {
                    await SwitchToGlobalRoutingAsync(config);
                    result.IranPresetApplied = true;
                }
                else
                {
                    config.SmartItem.IranPresetEnabled = false;
                    config.SmartItem.PreviousRoutingId = null;
                }
                break;
        }
        return true;
    }

    private static async Task ApplyIranPresetOnAsync(Config config)
    {
        var routings = await ConfigDbQuery.RoutingItems() ?? [];
        var preset = routings.FirstOrDefault(t => t.Remarks == SmartLogic.IranPresetRoutingRemarks);
        var active = routings.FirstOrDefault(t => t.IsActive);
        if (active != null && active.Remarks != SmartLogic.IranPresetRoutingRemarks)
        {
            config.SmartItem.PreviousRoutingId = active.Id;
        }
        preset ??= new RoutingItem
        {
            Remarks = SmartLogic.IranPresetRoutingRemarks,
            Url = string.Empty,
            Sort = (routings.Count == 0 ? 0 : routings.Max(t => t.Sort)) + 1,
            RuleVersion = RoutingItem.CurrentRuleVersion,
        };
        await ConfigDbHandler.AddBatchRoutingRules(preset, JsonUtils.Serialize(SmartLogic.BuildIranPresetRules(), false));
        await ConfigDbHandler.SetDefaultRouting(preset);
        config.SimpleDNSItem ??= ConfigDbHandler.InitBuiltinSimpleDNS();
        SmartLogic.ApplyIranDns(config.SimpleDNSItem, config.SmartItem);
        config.SmartItem.IranPresetEnabled = true;
    }

    /// <summary>Preset OFF = the Global routing set (SmartSelectService.RemoveIranPresetAsync's state).</summary>
    private static async Task SwitchToGlobalRoutingAsync(Config config)
    {
        var routings = await ConfigDbQuery.RoutingItems() ?? [];
        var global = routings.FirstOrDefault(SmartLogic.IsGlobalRouting);
        if (global == null)
        {
            global = new RoutingItem
            {
                Remarks = SmartLogic.GlobalRoutingRemarks,
                Url = string.Empty,
                Sort = (routings.Count == 0 ? 0 : routings.Max(t => t.Sort)) + 1,
                RuleVersion = RoutingItem.CurrentRuleVersion,
            };
            await ConfigDbHandler.AddBatchRoutingRules(global, JsonUtils.Serialize(SmartLogic.BuildGlobalRules(), false));
        }
        await ConfigDbHandler.SetDefaultRouting(global);
        LeaveIranPresetState(config);
    }

    private static void LeaveIranPresetState(Config config)
    {
        if (config.SmartItem.IranPresetEnabled && config.SimpleDNSItem != null)
        {
            SmartLogic.RestoreIranDns(config.SimpleDNSItem, config.SmartItem);
        }
        config.SmartItem.IranPresetEnabled = false;
        config.SmartItem.PreviousRoutingId = null;
    }

    // ------------------------------------------------------------------ summary

    private static string BuildSummary(SaeidPgImportResult r)
    {
        var parts = new List<string>();
        if (r.GroupsImported > 0)
        {
            parts.Add($"{r.GroupsImported} group(s): +{r.SubscriptionsAdded} subscription(s), {r.SubscriptionsUpdated} updated; " +
                      $"profiles +{r.ProfilesAdded} added, {r.ProfilesUpdated} updated" +
                      (r.ProfilesRemoved > 0 ? $", {r.ProfilesRemoved} removed" : string.Empty) +
                      (r.ProfilesSkipped > 0 ? $", {r.ProfilesSkipped} skipped" : string.Empty));
        }
        if (r.OwnListApplied)
        {
            parts.Add($"Own List: {r.OwnListEntriesAdded} entr{(r.OwnListEntriesAdded == 1 ? "y" : "ies")}" +
                      (r.OwnListInvalidSkipped > 0 ? $" ({r.OwnListInvalidSkipped} unsupported skipped)" : string.Empty));
        }
        if (r.RoutingSetUpdated)
        {
            parts.Add($"routing rules: {r.RoutingRulesImported} in the SaeidPG set" +
                      (r.RoutingRulesSkipped > 0 ? $" ({r.RoutingRulesSkipped} skipped)" : string.Empty));
        }
        if (r.IranModeApplied != null)
        {
            parts.Add($"Iran preset mode: {r.IranModeApplied}");
        }
        if (parts.Count == 0)
        {
            parts.Add("nothing to import");
        }
        var summary = "SaeidPG import done — " + string.Join("; ", parts) + ".";
        if (r.SafetyBackupPath.IsNotEmpty())
        {
            summary += $" Safety backup: {Path.GetFileName(r.SafetyBackupPath)}";
        }
        return summary;
    }
}
