namespace ServiceLib.Services.CfDialMode;

/// <summary>Result of toggling the Cloudflare dialMode preset on one config.</summary>
public sealed record CfProfileSummary(
    string IndexId,
    bool Ok,
    bool NotFound = false,
    bool SkippedIneligible = false,
    string? ActiveMode = null,
    bool Changed = false,
    bool SelectedChanged = false);

/// <summary>Result of applying the Cloudflare dialMode preset to a subscription.</summary>
public sealed record CfSubscriptionSummary(
    string SubscriptionId,
    bool Ok,
    bool Enabled = false,
    string Mode = CfDialModePreset.ModeIpv4Decoy,
    int Applied = 0,
    int Restored = 0,
    int Skipped = 0,
    bool Changed = false,
    bool SelectedChanged = false);

/// <summary>
/// SaeidP (SaeidPG layer): storage side of the reversible Cloudflare dialMode preset on top of
/// guiNDB.db — a port of SaeidPG's CloudflareDialModeStore.kt. The profile JSON (with its saved
/// snapshot columns) lives in ProfileItem and the subscription settings in SubItem, so both travel
/// with the backup zip.
/// </summary>
public static class CloudflareDialModeService
{
    /// <summary>Turns the preset on/off (or changes its mode) on one config.</summary>
    public static async Task<CfProfileSummary> SetProfileAsync(string? indexId, bool enabled, string? mode,
        string? ipv6 = null, string? ipv4 = null, string? domain = null)
    {
        if (indexId.IsNullOrEmpty())
        {
            return new CfProfileSummary(indexId ?? string.Empty, false, NotFound: true);
        }
        var profile = await ConfigDbQuery.GetProfileItem(indexId);
        if (profile == null)
        {
            return new CfProfileSummary(indexId, false, NotFound: true);
        }
        var outcome = CfDialModePreset.SetProfile(profile, enabled, mode, ipv6, ipv4, domain,
            CfDialModePreset.SourceProfile);
        if (outcome.Skipped)
        {
            return new CfProfileSummary(indexId, false, SkippedIneligible: true);
        }
        var changed = !CfDialModePreset.AreEquivalent(outcome.Profile, profile);
        if (changed)
        {
            try
            {
                await SQLiteHelper.Instance.UpdateAsync(outcome.Profile);
            }
            catch (Exception ex)
            {
                Logging.SaveLog($"Cloudflare dialMode: failed to save profile {indexId}", ex);
                return new CfProfileSummary(indexId, false);
            }
        }
        return new CfProfileSummary(indexId, true,
            ActiveMode: outcome.ActiveMode,
            Changed: changed,
            SelectedChanged: changed && ConfigTextHandler.Config.IndexId == indexId);
    }

    /// <summary>Turns the subscription's preset on/off (or changes its mode) and re-applies it to its profiles.</summary>
    public static async Task<CfSubscriptionSummary> SetSubscriptionAsync(string? subId, bool enabled,
        string? mode, string? ipv6 = null, string? ipv4 = null, string? domain = null)
    {
        if (subId.IsNullOrEmpty())
        {
            return new CfSubscriptionSummary(subId ?? string.Empty, false);
        }
        var subscription = await ConfigDbQuery.GetSubItem(subId);
        if (subscription == null)
        {
            return new CfSubscriptionSummary(subId, false);
        }
        var summary = await ApplyToStoredProfilesAsync(subscription, enabled, mode, ipv6, ipv4, domain);
        if (!summary.Ok)
        {
            return summary;
        }
        // Persist the subscription's own setting after the profiles were written.
        subscription.CfDialModeEnabled = enabled;
        subscription.CfDialModeMode = CfDialModePreset.NormalizedMode(mode);
        subscription.CfDialModeIpv6 = CfDialModePreset.NormalizeIpv6(ipv6);
        subscription.CfDialModeIpv4 = CfDialModePreset.NormalizeIpv4(ipv4);
        subscription.CfDialModeDomain = CfDialModePreset.NormalizeDecoyDomain(domain);
        try
        {
            await SQLiteHelper.Instance.UpdateAsync(subscription);
        }
        catch (Exception ex)
        {
            Logging.SaveLog($"Cloudflare dialMode: failed to save subscription {subId}", ex);
            return summary with { Ok = false };
        }
        return summary;
    }

    /// <summary>
    /// Re-applies the subscription's already stored preset setting to its profiles — called after the
    /// subscription editor saved the subscription (the fields are stored there already).
    /// </summary>
    public static async Task<CfSubscriptionSummary> ApplySavedSubscriptionAsync(string? subId)
    {
        if (subId.IsNullOrEmpty())
        {
            return new CfSubscriptionSummary(subId ?? string.Empty, false);
        }
        var subscription = await ConfigDbQuery.GetSubItem(subId);
        if (subscription == null)
        {
            return new CfSubscriptionSummary(subId, false);
        }
        if (!subscription.CfDialModeEnabled && subscription.CfDialModeMode.IsNullOrEmpty()
            && subscription.CfDialModeIpv6.IsNullOrEmpty() && subscription.CfDialModeIpv4.IsNullOrEmpty()
            && subscription.CfDialModeDomain.IsNullOrEmpty())
        {
            return new CfSubscriptionSummary(subId, false);
        }
        return await ApplyToStoredProfilesAsync(subscription,
            subscription.CfDialModeEnabled,
            subscription.CfDialModeMode,
            subscription.CfDialModeIpv6,
            subscription.CfDialModeIpv4,
            subscription.CfDialModeDomain);
    }

    private static async Task<CfSubscriptionSummary> ApplyToStoredProfilesAsync(SubItem subscription,
        bool enabled, string? mode, string? ipv6, string? ipv4, string? domain)
    {
        var list = await ConfigDbQuery.ProfileItems(subscription.Id) ?? [];
        var profiles = new Dictionary<string, ProfileItem>(list.Count);
        foreach (var item in list)
        {
            if (item.IndexId.IsNotEmpty())
            {
                profiles[item.IndexId] = item;
            }
        }
        var outcome = CfDialModePreset.ApplyToSubscriptionProfiles(profiles, enabled, mode, ipv6, ipv4, domain);
        foreach (var guid in outcome.ChangedGuids)
        {
            if (!outcome.Profiles.TryGetValue(guid, out var updated))
            {
                continue;
            }
            try
            {
                await SQLiteHelper.Instance.UpdateAsync(updated);
            }
            catch (Exception ex)
            {
                Logging.SaveLog($"Cloudflare dialMode: failed to save profile {guid}", ex);
                return new CfSubscriptionSummary(subscription.Id, false);
            }
        }
        var selectedGuid = ConfigTextHandler.Config.IndexId;
        var normalizedMode = CfDialModePreset.NormalizedMode(mode);
        return new CfSubscriptionSummary(
            subscription.Id,
            Ok: true,
            Enabled: enabled,
            Mode: normalizedMode,
            Applied: outcome.Applied,
            Restored: outcome.Restored,
            Skipped: outcome.Skipped,
            Changed: outcome.ChangedGuids.Count > 0,
            SelectedChanged: selectedGuid.IsNotEmpty() && outcome.ChangedGuids.Contains(selectedGuid));
    }
}
