namespace ServiceLib.Services.CleanIp;

/// <summary>
/// SaeidP Sp2: the shared clean-IP store. One JSON cache file holds the last
/// scan results and one holds the auto-rotate settings, both in SaeidP's
/// config folder — so a scan started from the main menu, the config dialog or
/// the dialMode dialog fills the same list everywhere, and the settings travel
/// with the backup zip. All file access goes through the path-taking methods
/// so tests never touch the real config folder.
/// </summary>
public static class CleanIpStore
{
    public const string CacheFileName = "clean-ip-cache.json";
    public const string SettingsFileName = "clean-ip-settings.json";

    private static readonly Lock _lock = new();

    public static string CachePath => Utils.GetConfigPath(CacheFileName);
    public static string SettingsPath => Utils.GetConfigPath(SettingsFileName);

    public static CleanIpScanCache LoadCache(string path) => Load<CleanIpScanCache>(path) ?? new CleanIpScanCache();

    public static void SaveCache(string path, CleanIpScanCache cache) => Save(path, cache);

    public static CleanIpSettings LoadSettings(string path)
        => (Load<CleanIpSettings>(path) ?? new CleanIpSettings()).Normalized();

    public static void SaveSettings(string path, CleanIpSettings settings) => Save(path, settings.Normalized());

    /// <summary>The cached clean IPs, fastest first.</summary>
    public static List<CleanIpResult> GetCachedResults()
        => CleanIpScanner.Sort(LoadCache(CachePath).Results.Where(t => t.Ip.IsNotEmpty() && t.LatencyMs > 0));

    public static CleanIpScanCache GetCache()
    {
        lock (_lock)
        {
            return LoadCache(CachePath);
        }
    }

    public static CleanIpSettings GetSettings()
    {
        lock (_lock)
        {
            return LoadSettings(SettingsPath);
        }
    }

    public static void SaveSettings(CleanIpSettings settings)
    {
        lock (_lock)
        {
            SaveSettings(SettingsPath, settings);
        }
    }

    /// <summary>Persists a scan's results as the new shared cache (sorted, deduplicated).</summary>
    public static CleanIpScanCache SaveScanResults(IEnumerable<CleanIpResult> results, string sni, int port, DateTimeOffset? scannedAt = null)
    {
        var clean = CleanIpScanner.Sort(results.Where(t => t.Ip.IsNotEmpty() && t.LatencyMs > 0)
            .GroupBy(t => t.Ip)
            .Select(g => g.OrderBy(t => t.LatencyMs).First()));
        var cache = new CleanIpScanCache
        {
            ScannedAtUnix = (scannedAt ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds(),
            Sni = sni ?? string.Empty,
            Port = port,
            Results = clean,
        };
        lock (_lock)
        {
            SaveCache(CachePath, cache);
        }
        return cache;
    }

    /// <summary>Removes every cached result (settings untouched).</summary>
    public static void ClearCache()
    {
        lock (_lock)
        {
            SaveCache(CachePath, new CleanIpScanCache());
        }
    }

    private static T? Load<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }
            var json = File.ReadAllText(path);
            return JsonUtils.Deserialize<T>(json);
        }
        catch
        {
            return null;
        }
    }

    private static void Save<T>(string path, T value)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (dir.IsNotEmpty())
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(path, JsonUtils.Serialize(value, indented: true));
        }
        catch (Exception ex)
        {
            Logging.SaveLog("CleanIpStore", ex);
        }
    }
}
