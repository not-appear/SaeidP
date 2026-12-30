using System.IO.Compression;

namespace ServiceLib.Services.SaeidPgImport;

public enum SaeidPgOpenStatus
{
    Ok,
    NeedsPassword,
    WrongPassword,
    Error,
}

/// <summary>The outcome of opening a SaeidPG backup: the parsed backup, a password request, or a clear error.</summary>
public sealed class SaeidPgOpenResult
{
    public SaeidPgOpenStatus Status { get; private init; }

    public SaeidPgBackup? Backup { get; private init; }

    public string? ErrorMessage { get; private init; }

    public static SaeidPgOpenResult Ok(SaeidPgBackup backup) => new() { Status = SaeidPgOpenStatus.Ok, Backup = backup };

    public static SaeidPgOpenResult NeedsPassword() => new() { Status = SaeidPgOpenStatus.NeedsPassword };

    public static SaeidPgOpenResult WrongPassword() => new()
    {
        Status = SaeidPgOpenStatus.WrongPassword,
        ErrorMessage = "Wrong backup password. Nothing was imported — try again.",
    };

    public static SaeidPgOpenResult Error(string message) => new()
    {
        Status = SaeidPgOpenStatus.Error,
        ErrorMessage = message,
    };
}

/// <summary>
/// SaeidP Sp6: reads a SaeidPG Android backup (<c>SaeidPG_*.zip</c>) into a <see cref="SaeidPgBackup" />.
///
/// A plain backup is a ZIP of the app's MMKV stores at the archive root (ZipUtil.zipFromFolder):
/// MAIN, PROFILE_FULL_CONFIG, SERVER_RAW, SERVER_AFF, SUB, ASSET, SETTING, plus optional
/// <c>.crc</c> metadata files (ignored). A password-protected backup is that ZIP wrapped in
/// SaeidPG's SNGENC01 AES-256-GCM envelope (see <see cref="BackupCrypto" />).
///
/// Nothing is written to disk or to guiNDB.db here — parsing only.
/// </summary>
public static class SaeidPgBackupReader
{
    private const long MaxStoreBytes = 512L * 1024 * 1024;

    private static readonly string[] KnownStores =
    [
        "MAIN", "PROFILE_FULL_CONFIG", "SERVER_RAW", "SERVER_AFF", "SUB", "ASSET", "SETTING",
    ];

    private static readonly string[] CoreStores = ["MAIN", "PROFILE_FULL_CONFIG", "SUB"];

    /// <summary>The SETTING keys the importer reads (AppConfig.kt).</summary>
    private const string KeyIranPresetMode = "pref_iran_preset_mode";
    private const string KeyDirectExceptions = "pref_direct_exceptions";
    private const string KeyDirectExceptionsEnabled = "pref_direct_exceptions_enabled";
    private const string KeyRoutingRuleset = "pref_routing_ruleset";

    private const string KeySubIds = "SUB_IDS";
    private const string KeySubServersPrefix = "SUB_SERVERS_";

    /// <summary>Whether the file bytes are an SNGENC01-encrypted backup (needs a password).</summary>
    public static bool IsEncrypted(byte[] fileBytes) => BackupCrypto.IsEncrypted(fileBytes);

    /// <summary>
    /// Opens a SaeidPG backup file's bytes. An encrypted backup needs <paramref name="password" />;
    /// a wrong password yields <see cref="SaeidPgOpenStatus.WrongPassword" /> and never throws.
    /// </summary>
    public static SaeidPgOpenResult Open(byte[] fileBytes, string fileName = "", string? password = null)
    {
        byte[] zipBytes;
        var encrypted = BackupCrypto.IsEncrypted(fileBytes);
        if (encrypted)
        {
            if (string.IsNullOrEmpty(password))
            {
                return SaeidPgOpenResult.NeedsPassword();
            }
            try
            {
                zipBytes = BackupCrypto.Decrypt(fileBytes, password);
            }
            catch (BackupWrongPasswordException)
            {
                return SaeidPgOpenResult.WrongPassword();
            }
            catch (BackupCryptoFormatException ex)
            {
                return SaeidPgOpenResult.Error(ex.Message);
            }
        }
        else
        {
            zipBytes = fileBytes;
        }

        try
        {
            return SaeidPgOpenResult.Ok(ReadZip(zipBytes, fileName, encrypted));
        }
        catch (SaeidPgBackupFormatException ex)
        {
            return SaeidPgOpenResult.Error(ex.Message);
        }
        catch (InvalidDataException)
        {
            return SaeidPgOpenResult.Error(
                "The file is not a ZIP archive. Pick a SaeidPG backup exported from the Android app (SaeidPG_*.zip).");
        }
    }

    /// <summary>Parses a plain (decrypted) backup ZIP.</summary>
    public static SaeidPgBackup ReadZip(byte[] zipBytes, string fileName = "", bool wasEncrypted = false)
    {
        using var stream = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);

        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            if (entry.Name.Length == 0)
            {
                continue; // directory entry
            }
            var name = Path.GetFileName(entry.FullName.Replace('\\', '/'));
            if (name.EndsWith(".crc", StringComparison.OrdinalIgnoreCase))
            {
                continue; // MMKV metadata (.crc): read separately below as the meta fallback
            }
            if (!KnownStores.Contains(name, StringComparer.Ordinal))
            {
                continue;
            }
            entries.TryAdd(name, entry);
        }

        if (!CoreStores.Any(entries.ContainsKey))
        {
            // Also accept an archive wrapped in one folder (…/MAIN) — the reader above already
            // matches by file name, so landing here means none of the stores exist at all.
            throw new SaeidPgBackupFormatException(
                "This ZIP is not a SaeidPG backup: none of the MMKV stores (MAIN, SUB, PROFILE_FULL_CONFIG) were found inside.");
        }

        // Optional .crc meta files: newer MMKV (2.4+) keeps a store's data length only there.
        var metaEntries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            if (entry.Name.Length == 0)
            {
                continue;
            }
            var name = Path.GetFileName(entry.FullName.Replace('\\', '/'));
            if (name.EndsWith(".crc", StringComparison.OrdinalIgnoreCase))
            {
                metaEntries.TryAdd(name, entry);
            }
        }

        var stores = new Dictionary<string, MmkvStore>(StringComparer.Ordinal);
        foreach (var name in KnownStores)
        {
            if (!entries.TryGetValue(name, out var entry))
            {
                continue;
            }
            if (entry.Length > MaxStoreBytes)
            {
                throw new SaeidPgBackupFormatException(
                    $"The backup's {name} store is too large ({entry.Length:N0} bytes) to be a real SaeidPG store.");
            }
            try
            {
                var storeBytes = ReadEntry(entry);
                byte[] meta = metaEntries.TryGetValue(name + ".crc", out var metaEntry) && metaEntry.Length <= MaxStoreBytes
                    ? ReadEntry(metaEntry)
                    : [];
                stores[name] = MmkvReader.Read(storeBytes, meta);
            }
            catch (MmkvFormatException ex)
            {
                throw new SaeidPgBackupFormatException($"The backup's {name} store is corrupt: {ex.Message}");
            }
        }

        return BuildModel(stores, fileName, wasEncrypted);
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        using var input = entry.Open();
        using var buffer = new MemoryStream((int)Math.Min(entry.Length, int.MaxValue));
        input.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static SaeidPgBackup BuildModel(Dictionary<string, MmkvStore> stores, string fileName, bool wasEncrypted)
    {
        var warnings = new List<string>();
        stores.TryGetValue("MAIN", out var main);
        stores.TryGetValue("SUB", out var sub);
        stores.TryGetValue("PROFILE_FULL_CONFIG", out var profileStore);
        stores.TryGetValue("SERVER_RAW", out var rawStore);
        stores.TryGetValue("SERVER_AFF", out var affStore);
        stores.TryGetValue("SETTING", out var settings);

        // --- subscriptions (SUB store: key = subscription GUID, value = SubscriptionItem JSON) ---
        var subscriptions = new Dictionary<string, SaeidPgSubscriptionJson>(StringComparer.Ordinal);
        var subStoreOrder = new List<string>();
        if (sub != null)
        {
            foreach (var key in sub.Keys)
            {
                if (key == SaeidPgBackup.AndroidDefaultSubscriptionId)
                {
                    continue; // the ungrouped bucket key, not a subscription row
                }
                subStoreOrder.Add(key);
                var json = sub.GetString(key);
                var item = ParseJson<SaeidPgSubscriptionJson>(json, $"subscription '{key}'", warnings);
                if (item != null)
                {
                    subscriptions[key] = item;
                }
            }
        }

        var subIds = ReadStringArray(main, KeySubIds);
        if (subIds == null || subIds.Count == 0)
        {
            // initSubsList(): an empty SUB_IDS stands for every subscription stored.
            subIds = [.. subStoreOrder];
        }
        else
        {
            // Keep any stored subscription the list missed as well, after the listed ones.
            foreach (var key in subStoreOrder)
            {
                if (!subIds.Contains(key))
                {
                    subIds.Add(key);
                }
            }
        }

        // --- profiles (PROFILE_FULL_CONFIG: key = GUID, value = ProfileItem JSON) ---
        var profiles = new Dictionary<string, SaeidPgProfileEntry>(StringComparer.Ordinal);
        if (profileStore != null)
        {
            foreach (var guid in profileStore.Keys)
            {
                var json = profileStore.GetString(guid);
                var profile = ParseJson<SaeidPgProfileJson>(json, $"profile '{guid}'", warnings);
                if (profile == null)
                {
                    continue;
                }
                var raw = rawStore?.GetString(guid);
                long delay = 0;
                var affJson = affStore?.GetString(guid);
                if (!affJson.IsNullOrEmpty())
                {
                    var aff = ParseJson<SaeidPgServerAffiliationJson>(affJson, $"test result of '{guid}'", warnings);
                    delay = aff?.TestDelayMillis ?? 0;
                }
                profiles[guid] = new SaeidPgProfileEntry(guid, profile, raw, delay);
            }
        }
        var profileRowsFound = profiles.Count;

        // --- groups: SUB_SERVERS_<subId> in MAIN lists the profile GUIDs of each subscription, in order ---
        var consumed = new HashSet<string>(StringComparer.Ordinal);
        var groups = new List<SaeidPgGroup>();
        foreach (var subId in subIds)
        {
            if (!subscriptions.TryGetValue(subId, out var subItem))
            {
                subItem = null;
            }
            var guids = ReadStringArray(main, KeySubServersPrefix + subId) ?? [];
            var entries = new List<SaeidPgProfileEntry>();
            var missing = 0;
            foreach (var guid in guids)
            {
                if (guid.IsNullOrEmpty() || !consumed.Add(guid))
                {
                    continue;
                }
                if (profiles.TryGetValue(guid, out var entry))
                {
                    entries.Add(entry);
                }
                else
                {
                    missing++;
                }
            }
            if (missing > 0)
            {
                warnings.Add($"{missing} profile(s) listed under '{subItem?.Remarks ?? subId}' had no stored configuration and were left out.");
            }
            var name = subItem?.Remarks.TrimEx();
            if (name.IsNullOrEmpty())
            {
                name = subItem != null ? "(Unnamed subscription)" : $"({subId})";
            }
            groups.Add(new SaeidPgGroup(subId, false, name!, subItem, entries));
        }

        // --- ungrouped: SUB_SERVERS___default_subscription__ plus any profile no list mentioned ---
        var ungrouped = new List<SaeidPgProfileEntry>();
        var defaultList = ReadStringArray(main, KeySubServersPrefix + SaeidPgBackup.AndroidDefaultSubscriptionId) ?? [];
        foreach (var guid in defaultList)
        {
            if (guid.IsNullOrEmpty() || !consumed.Add(guid))
            {
                continue;
            }
            if (profiles.TryGetValue(guid, out var entry))
            {
                ungrouped.Add(entry);
            }
            else
            {
                warnings.Add("An ungrouped profile listed in the backup had no stored configuration and was left out.");
            }
        }
        var orphans = 0;
        foreach (var (guid, entry) in profiles)
        {
            if (!consumed.Add(guid))
            {
                continue;
            }
            orphans++;
            ungrouped.Add(entry);
        }
        if (orphans > 0)
        {
            warnings.Add($"{orphans} profile(s) were not listed under any group; they were placed in Ungrouped.");
        }
        // A profile JSON whose subscriptionId names a group it was not listed under (a broken index)
        // still lands in Ungrouped above; the index is what the phone itself reads.
        if (ungrouped.Count > 0)
        {
            groups.Add(new SaeidPgGroup(string.Empty, true, "Ungrouped", null, ungrouped));
        }

        // --- SETTING: Own List, user routing rules, Iran preset mode ---
        var directLines = new List<string>();
        var hasDirect = false;
        var directEnabled = true;
        var routingRules = new List<SaeidPgRulesetJson>();
        var hasRouting = false;
        string? iranMode = null;
        var hasIran = false;
        if (settings != null)
        {
            if (settings.ContainsKey(KeyDirectExceptions) || settings.ContainsKey(KeyDirectExceptionsEnabled))
            {
                hasDirect = true;
                var text = settings.GetString(KeyDirectExceptions) ?? string.Empty;
                directLines.AddRange(text.Split('\n').Select(t => t.Trim()).Where(t => t.Length > 0));
                directEnabled = settings.GetBool(KeyDirectExceptionsEnabled) ?? true;
            }

            var routingJson = settings.GetString(KeyRoutingRuleset);
            if (!routingJson.IsNullOrEmpty())
            {
                try
                {
                    var list = SaeidPgJson.Deserialize<List<SaeidPgRulesetJson>>(routingJson);
                    if (list != null)
                    {
                        routingRules = list.Where(t => t != null).ToList();
                        hasRouting = routingRules.Count > 0;
                    }
                }
                catch (JsonException)
                {
                    warnings.Add("The phone's routing rules (pref_routing_ruleset) could not be decoded and were left out.");
                }
            }

            var iranRaw = settings.GetString(KeyIranPresetMode);
            if (!iranRaw.IsNullOrEmpty())
            {
                hasIran = true;
                iranMode = iranRaw.Trim().ToLowerInvariant() switch
                {
                    SaeidPgBackup.IranModeIran => SaeidPgBackup.IranModeIran,
                    SaeidPgBackup.IranModeGlobal => SaeidPgBackup.IranModeGlobal,
                    SaeidPgBackup.IranModeOwn => SaeidPgBackup.IranModeOwn,
                    _ => SaeidPgBackup.IranModeOwn,
                };
                if (iranMode != iranRaw.Trim().ToLowerInvariant())
                {
                    warnings.Add($"Unknown Iran preset mode '{iranRaw}' was read as 'own'.");
                }
            }
        }

        return new SaeidPgBackup
        {
            FileName = fileName,
            WasEncrypted = wasEncrypted,
            Groups = groups,
            ProfileRowsFound = profileRowsFound,
            DirectExceptionLines = directLines,
            DirectExceptionsEnabled = directEnabled,
            HasDirectExceptions = hasDirect,
            RoutingRules = routingRules,
            HasRoutingRules = hasRouting,
            IranPresetMode = iranMode,
            HasIranPresetMode = hasIran,
            Warnings = warnings,
        };
    }

    private static List<string>? ReadStringArray(MmkvStore? main, string key)
    {
        if (main == null)
        {
            return null;
        }
        var json = main.GetString(key);
        if (json.IsNullOrEmpty())
        {
            return null;
        }
        try
        {
            var list = SaeidPgJson.Deserialize<List<string>>(json);
            return list == null ? null : list.Where(t => !string.IsNullOrEmpty(t)).ToList();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static T? ParseJson<T>(string? json, string what, List<string> warnings) where T : class
    {
        if (json.IsNullOrEmpty())
        {
            return null;
        }
        try
        {
            var item = SaeidPgJson.Deserialize<T>(json);
            if (item == null)
            {
                warnings.Add($"The {what} was empty and was skipped.");
            }
            return item;
        }
        catch (JsonException)
        {
            warnings.Add($"The {what} could not be read and was skipped.");
            return null;
        }
    }
}
