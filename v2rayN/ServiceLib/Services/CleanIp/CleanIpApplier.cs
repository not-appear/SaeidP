namespace ServiceLib.Services.CleanIp;

public sealed record CleanIpApplyResult(
    bool Ok,
    int Applied = 0,
    int Skipped = 0,
    bool Changed = false,
    bool SelectedChanged = false,
    string Message = "");

/// <summary>
/// SaeidP Sp2: 1-click apply of a scanned clean IP to one config or to every
/// eligible config of a subscription. It rides on the existing reversible
/// Cloudflare dialMode preset (CfDialModePreset): the config becomes a Mode 1
/// (IPv4 Decoy222) preset carrying the chosen IP, its original five fields
/// are snapshotted once and turning the preset off restores them exactly.
/// </summary>
public static class CleanIpApplier
{
    /// <summary>The pure transform: one profile with <paramref name="ip"/> as its Mode 1 IPv4 address.</summary>
    public static ProfileItem ApplyToProfile(ProfileItem profile, string ip, string? fallbackDomain = null)
    {
        var domain = CfDialModePreset.ResolvedDecoyDomain(ResolveDomain(profile, fallbackDomain));
        return CfDialModePreset.SetProfile(profile, true, CfDialModePreset.ModeIpv4Decoy,
            null, ip, domain, CfDialModePreset.SourceProfile).Profile;
    }

    public static string? ResolveDomain(ProfileItem profile, string? fallbackDomain)
    {
        if (CfDialModePreset.NormalizeDecoyDomain(profile.CfDialModeDomain) is { } own)
        {
            return own;
        }
        var dialMode = profile.DialMode ?? string.Empty;
        if (dialMode.StartsWith(CfDialModePreset.Ipv4DecoyDialModePrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (CfDialModePreset.NormalizeDecoyDomain(dialMode[CfDialModePreset.Ipv4DecoyDialModePrefix.Length..]) is { } fromCurrent)
            {
                return fromCurrent;
            }
        }
        return CfDialModePreset.NormalizeDecoyDomain(fallbackDomain);
    }

    /// <summary>Applies to one stored config.</summary>
    public static async Task<CleanIpApplyResult> ApplyToProfileAsync(string? indexId, string? ip)
    {
        var cleanIp = CfDialModePreset.NormalizeIpv4(ip);
        if (indexId.IsNullOrEmpty() || cleanIp == null)
        {
            return new CleanIpApplyResult(false, Message: "Not a valid clean IPv4 address.");
        }
        var profile = await ConfigDbQuery.GetProfileItem(indexId);
        if (profile == null)
        {
            return new CleanIpApplyResult(false, Message: "This config no longer exists.");
        }
        if (!CfDialModePreset.IsEligible(profile))
        {
            return new CleanIpApplyResult(false, Skipped: 1, Message: "This config type has no server address to replace.");
        }
        var updated = ApplyToProfile(profile, cleanIp);
        var changed = !CfDialModePreset.AreEquivalent(updated, profile);
        if (changed)
        {
            try
            {
                await SQLiteHelper.Instance.UpdateAsync(updated);
            }
            catch (Exception ex)
            {
                Logging.SaveLog("CleanIpApplier", ex);
                return new CleanIpApplyResult(false, Message: "Could not save the config.");
            }
        }
        var selectedChanged = changed && ConfigTextHandler.Config.IndexId == indexId;
        return new CleanIpApplyResult(true, Applied: 1, Changed: changed, SelectedChanged: selectedChanged,
            Message: changed
                ? $"Clean IP {cleanIp} applied to this config (turn the Cloudflare preset off to restore the original address)."
                : $"This config already uses {cleanIp}.");
    }

    /// <summary>Applies to every eligible config of a subscription (each one reversible on its own).</summary>
    public static async Task<CleanIpApplyResult> ApplyToSubscriptionAsync(string? subId, string? ip)
    {
        var cleanIp = CfDialModePreset.NormalizeIpv4(ip);
        if (subId.IsNullOrEmpty() || cleanIp == null)
        {
            return new CleanIpApplyResult(false, Message: "Not a valid clean IPv4 address.");
        }
        var sub = await ConfigDbQuery.GetSubItem(subId);
        if (sub == null)
        {
            return new CleanIpApplyResult(false, Message: "This subscription no longer exists.");
        }
        var list = await ConfigDbQuery.ProfileItems(subId) ?? [];
        return await ApplyToProfilesAsync(list, cleanIp, sub.CfDialModeDomain);
    }

    /// <summary>Applies to an in-memory list (stored by the Async overloads); pure enough for tests.</summary>
    public static async Task<CleanIpApplyResult> ApplyToProfilesAsync(List<ProfileItem> list, string cleanIp,
        string? fallbackDomain = null, Func<ProfileItem, Task>? save = null)
    {
        save ??= updated => SQLiteHelper.Instance.UpdateAsync(updated);
        var applied = 0;
        var skipped = 0;
        var changedCount = 0;
        var selectedChanged = false;
        var selectedGuid = ConfigTextHandler.Config?.IndexId ?? string.Empty;
        foreach (var profile in list)
        {
            if (!CfDialModePreset.IsEligible(profile))
            {
                skipped++;
                continue;
            }
            var updated = ApplyToProfile(profile, cleanIp, fallbackDomain);
            applied++;
            if (CfDialModePreset.AreEquivalent(updated, profile))
            {
                continue;
            }
            try
            {
                await save(updated);
            }
            catch (Exception ex)
            {
                Logging.SaveLog("CleanIpApplier", ex);
                return new CleanIpApplyResult(false, applied, skipped, changedCount > 0, selectedChanged,
                    "Could not save a config.");
            }
            changedCount++;
            if (profile.IndexId == selectedGuid)
            {
                selectedChanged = true;
            }
        }
        return new CleanIpApplyResult(true, applied, skipped, changedCount > 0, selectedChanged,
            $"Clean IP {cleanIp} applied to {applied} config(s)" +
            (skipped > 0 ? $", skipped {skipped} ineligible." : ".") +
            " Turn the Cloudflare preset off to restore any original address.");
    }
}
