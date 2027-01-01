using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ServiceLib.Services.Rescue;

/// <summary>
/// SaeidP Sp8: wraps and unwraps the two small secrets of the survival bundle (the family passphrase and the optional
/// Tier-3 mirror address) with something only this Windows user can open. The DPAPI implementation never logs,
/// prints or sends the plaintext.
/// </summary>
public interface ISecretProtector
{
    /// <summary>Whether this protector can work in the current environment.</summary>
    bool IsSupported { get; }

    byte[] Protect(byte[] plaintext);

    byte[] Unprotect(byte[] protectedBytes);
}

/// <summary>
/// SaeidP Sp8: Windows DPAPI (<c>CryptProtectData</c> / <c>CryptUnprotectData</c>, current-user scope) — the same
/// protection SaeidP's own backup and settings rely on for things only this Windows account should read. Nothing
/// here is a key of its own: Windows derives it from the logged-in user profile.
/// </summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    private const int CryptProtectUiForbidden = 0x1;

    private static readonly byte[] Entropy = "SaeidP.SurvivalBundle.Secrets.v1"u8.ToArray();

    public bool IsSupported => OperatingSystem.IsWindows();

    public byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        if (!IsSupported)
        {
            throw new PlatformNotSupportedException("DPAPI is only available on Windows.");
        }
        return Transform(plaintext, protect: true);
    }

    public byte[] Unprotect(byte[] protectedBytes)
    {
        ArgumentNullException.ThrowIfNull(protectedBytes);
        if (!IsSupported)
        {
            throw new PlatformNotSupportedException("DPAPI is only available on Windows.");
        }
        return Transform(protectedBytes, protect: false);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn, string? description, ref DataBlob optionalEntropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn, IntPtr description, ref DataBlob optionalEntropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private static byte[] Transform(byte[] input, bool protect)
    {
        var inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var entropyHandle = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        var output = new DataBlob();
        try
        {
            var dataIn = new DataBlob { Size = input.Length, Data = inputHandle.AddrOfPinnedObject() };
            var entropy = new DataBlob { Size = Entropy.Length, Data = entropyHandle.AddrOfPinnedObject() };
            var ok = protect
                ? CryptProtectData(ref dataIn, "SaeidP survival bundle", ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output)
                : CryptUnprotectData(ref dataIn, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output);
            if (!ok || output.Data == IntPtr.Zero || output.Size <= 0)
            {
                throw new CryptographicException("DPAPI transform failed");
            }
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        finally
        {
            if (output.Data != IntPtr.Zero)
            {
                LocalFree(output.Data);
            }
            inputHandle.Free();
            entropyHandle.Free();
        }
    }
}

/// <summary>The two secrets the survival bundle keeps: the passphrase and the optional https Tier-3 mirror URL.</summary>
public sealed record RescueSecrets(string Passphrase = "", string CustomMirror = "");

/// <summary>What saving a typed mirror address did.</summary>
public enum MirrorSaveResult
{
    /// <summary>The field was blank: the saved address (if any) stayed exactly as it was.</summary>
    Kept,

    /// <summary>A valid https address replaced the saved one.</summary>
    Replaced,

    /// <summary>Not a plain https address with a dotted host: nothing changed.</summary>
    Invalid,

    /// <summary>The local secret store could not be written (for example not on Windows).</summary>
    Failed,
}

/// <summary>Pure rule of the custom mirror box — the lesson of SaeidPG Spg16/Spg17, tested without a disk.</summary>
public static class RescueSecretsLogic
{
    public const string BlankKeptHint = "ذخیره شده ✓ — برای تعویض، نشانی تازه بگذار";
    public const string StoredHint = "ذخیره شده ✓ — برای تعویض رمز تازه بگذار";
    public const string EmptyHint = "https://…/survival.enc — پیش‌فرض خالی";

    /// <summary>
    /// An empty box never clears a saved mirror (it keeps it); an invalid address is refused and changes nothing;
    /// a valid https address replaces the saved one.
    /// </summary>
    public static MirrorSaveResult ApplyMirrorInput(string? entered, RescueSecrets current)
    {
        var text = entered?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return MirrorSaveResult.Kept;
        }
        return SurvivalBundleRunner.ValidCustomMirrorUrl(text) == null ? MirrorSaveResult.Invalid : MirrorSaveResult.Replaced;
    }
}

/// <summary>What the cache file remembers about the accepted bundle (source tier, when, version).</summary>
public sealed record SurvivalCacheMeta(string Source = "", long FetchedAtMs = 0, int BundleVersion = 0);

/// <summary>
/// SaeidP Sp8: local storage and network side of the zero-trust survival bundle, the Windows twin of SaeidPG's
/// SurvivalBundleStore.kt:
/// <list type="bullet">
/// <item>the passphrase and the optional custom mirror are kept together in one DPAPI-protected file — never
/// logged, never sent, never written to the repository;</item>
/// <item>the cached bundle stays <b>encrypted</b> (the original SPGENC01 bytes); decryption happens in memory on
/// demand. A wrong passphrase or tampered bytes never overwrite a valid cached bundle, and an older
/// <c>bundleVersion</c> is refused (anti-rollback);</item>
/// <item>fetch order is exactly <see cref="SurvivalBundleRunner.TierSources" />: GitHub → Altare → optional custom
/// mirror (blank by default).</item>
/// </list>
/// </summary>
public static class SurvivalBundleStore
{
    public const string DirName = "rescue";
    public const string SecretsFileName = "rescue-secrets.bin";
    public const string CacheBlobFileName = "survival-cache.bin";
    public const string CacheMetaFileName = "survival-cache.json";

    private static readonly Lock _gate = new();
    private static string _memKey = string.Empty;
    private static SurvivalBundle? _memBundle;
    private static string _lastMessage = string.Empty;

    /// <summary>The config folder of the survival bundle (next to the other SaeidP config files).</summary>
    public static string DefaultDir => Path.Combine(Utils.GetConfigPath(), DirName);

    // ------------------------------------------------------------------ secrets

    public static string SecretsPath(string dir) => Path.Combine(dir, SecretsFileName);

    public static RescueSecrets LoadSecrets(string dir, ISecretProtector protector)
    {
        try
        {
            var path = SecretsPath(dir);
            if (!protector.IsSupported || !File.Exists(path))
            {
                return new RescueSecrets();
            }
            var bytes = protector.Unprotect(File.ReadAllBytes(path));
            using var doc = JsonDocument.Parse(bytes);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new RescueSecrets();
            }
            return new RescueSecrets(ReadString(doc.RootElement, "passphrase"), ReadString(doc.RootElement, "customMirror"));
        }
        catch
        {
            // A secret file this user cannot open (another account, a copied profile) simply reads as "not set".
            return new RescueSecrets();
        }
    }

    public static bool SaveSecrets(string dir, ISecretProtector protector, RescueSecrets secrets)
    {
        if (!protector.IsSupported)
        {
            return false;
        }
        try
        {
            Directory.CreateDirectory(dir);
            var json = new JsonObject
            {
                ["passphrase"] = secrets.Passphrase ?? string.Empty,
                ["customMirror"] = secrets.CustomMirror ?? string.Empty,
            }.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            var protectedBytes = protector.Protect(Encoding.UTF8.GetBytes(json));
            var path = SecretsPath(dir);
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, protectedBytes);
            File.Move(tmp, path, overwrite: true);
            InvalidateMemory();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool SavePassphrase(string dir, ISecretProtector protector, string? passphrase)
    {
        if (string.IsNullOrWhiteSpace(passphrase))
        {
            return false;
        }
        var current = LoadSecrets(dir, protector);
        var saved = SaveSecrets(dir, protector, current with { Passphrase = passphrase });
        if (saved)
        {
            _lastMessage = string.Empty;
        }
        return saved;
    }

    public static bool ClearPassphrase(string dir, ISecretProtector protector)
    {
        var current = LoadSecrets(dir, protector);
        InvalidateMemory();
        _lastMessage = "رمز بسته پاک شد؛ نسخهٔ داخلی آفلاین نمایش داده می‌شود.";
        return SaveSecrets(dir, protector, current with { Passphrase = string.Empty });
    }

    /// <summary>Saves what the user typed in the custom mirror box following <see cref="RescueSecretsLogic" />.</summary>
    public static MirrorSaveResult SaveMirrorInput(string dir, ISecretProtector protector, string? entered)
    {
        var current = LoadSecrets(dir, protector);
        var result = RescueSecretsLogic.ApplyMirrorInput(entered, current);
        if (result != MirrorSaveResult.Replaced)
        {
            return result;
        }
        var normalized = SurvivalBundleRunner.ValidCustomMirrorUrl(entered);
        if (normalized == null)
        {
            return MirrorSaveResult.Invalid;
        }
        return SaveSecrets(dir, protector, current with { CustomMirror = normalized })
            ? MirrorSaveResult.Replaced
            : MirrorSaveResult.Failed;
    }

    public static bool ClearCustomMirror(string dir, ISecretProtector protector)
    {
        var current = LoadSecrets(dir, protector);
        return SaveSecrets(dir, protector, current with { CustomMirror = string.Empty });
    }

    // ------------------------------------------------------------------ cached encrypted bundle

    public static string CacheBlobPath(string dir) => Path.Combine(dir, CacheBlobFileName);

    public static string CacheMetaPath(string dir) => Path.Combine(dir, CacheMetaFileName);

    public static byte[]? LoadCachedBlob(string dir)
    {
        try
        {
            var path = CacheBlobPath(dir);
            if (!File.Exists(path))
            {
                return null;
            }
            var bytes = File.ReadAllBytes(path);
            return bytes.Length >= SurvivalBundleCrypto.MinBlobBytes ? bytes : null;
        }
        catch
        {
            return null;
        }
    }

    public static SurvivalCacheMeta LoadMeta(string dir)
    {
        try
        {
            var path = CacheMetaPath(dir);
            if (!File.Exists(path))
            {
                return new SurvivalCacheMeta();
            }
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new SurvivalCacheMeta();
            }
            var source = doc.RootElement.TryGetProperty("source", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? string.Empty : string.Empty;
            var fetchedAt = doc.RootElement.TryGetProperty("fetchedAtMs", out var f) && f.ValueKind == JsonValueKind.Number && f.TryGetInt64(out var fv) ? fv : 0L;
            var version = doc.RootElement.TryGetProperty("bundleVersion", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var vv) ? vv : 0;
            return new SurvivalCacheMeta(source, fetchedAt, version);
        }
        catch
        {
            return new SurvivalCacheMeta();
        }
    }

    private static void SaveMeta(string dir, SurvivalCacheMeta meta)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var json = new JsonObject
            {
                ["source"] = meta.Source,
                ["fetchedAtMs"] = meta.FetchedAtMs,
                ["bundleVersion"] = meta.BundleVersion,
            }.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            var path = CacheMetaPath(dir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // A cache that cannot be written only means the next start falls back to the baseline.
        }
    }

    /// <summary>Stores an accepted blob (still encrypted) and its metadata; called only after a valid decrypt.</summary>
    public static void SaveAccepted(string dir, byte[] blob, int version, SurvivalTier tier, long nowMs)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var path = CacheBlobPath(dir);
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, blob);
            File.Move(tmp, path, overwrite: true);
            SaveMeta(dir, new SurvivalCacheMeta(tier.Id(), nowMs, version));
            InvalidateMemory();
            _lastMessage = string.Empty;
        }
        catch
        {
            // Nothing else to do: the previous cache stays in place.
        }
    }

    /// <summary>Explicit user-requested reset: forget the cached bundle and version, keep the passphrase and custom URL.</summary>
    public static void ResetCache(string dir)
    {
        InvalidateMemory();
        _lastMessage = string.Empty;
        try
        {
            foreach (var path in new[] { CacheBlobPath(dir), CacheMetaPath(dir) })
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
        catch
        {
            // Ignore: a stale cache file is overwritten by the next accepted bundle anyway.
        }
    }

    /// <summary>
    /// The active bundle: the cached encrypted blob decrypted in memory with the stored passphrase. Returns null
    /// while no passphrase is stored, when the cache is empty, or when the blob fails authentication — in which case
    /// the cache is left exactly as it is.
    /// </summary>
    public static SurvivalBundle? CurrentBundle(string dir, ISecretProtector protector)
    {
        var blob = LoadCachedBlob(dir);
        if (blob == null)
        {
            return null;
        }
        var passphrase = LoadSecrets(dir, protector).Passphrase;
        if (string.IsNullOrEmpty(passphrase))
        {
            return null;
        }
        var key = CacheKey(blob, passphrase);
        lock (_gate)
        {
            if (_memBundle != null && _memKey == key)
            {
                return _memBundle;
            }
            var result = SurvivalBundleCrypto.Decrypt(passphrase, blob);
            if (result.Status != SurvivalCryptoStatus.Ok || result.Plaintext == null)
            {
                return null;
            }
            var bundle = SurvivalBundleCodec.ParseBytes(result.Plaintext);
            if (bundle == null)
            {
                return null;
            }
            _memKey = key;
            _memBundle = bundle;
            return bundle;
        }
    }

    /// <summary>The bundle to show right now: the decrypted cached bundle when there is one, else the built-in baseline.</summary>
    public static SurvivalBundle ActiveBundle(string dir, ISecretProtector protector)
        => CurrentBundle(dir, protector) ?? SurvivalBaseline.Current;

    /// <summary>Whether the active bundle came from the cache (true) or is the built-in baseline (false).</summary>
    public static bool HasLiveBundle(string dir, ISecretProtector protector) => CurrentBundle(dir, protector) != null;

    public static SurvivalStatus Status(string dir, ISecretProtector protector, long nowMs, string? message = null)
    {
        var bundle = CurrentBundle(dir, protector);
        var meta = LoadMeta(dir);
        var hasPassphrase = LoadSecrets(dir, protector).Passphrase.Length > 0;
        return SurvivalBundleRunner.StatusFor(bundle, meta.Source, meta.FetchedAtMs, nowMs, hasPassphrase, message ?? _lastMessage);
    }

    // ------------------------------------------------------------------ refresh (the 3-tier ladder)

    /// <summary>
    /// Fetches the encrypted bundle through the tiers in order and accepts the first valid one that is not older
    /// than the accepted version. A wrong passphrase or tampered bytes leave the cached bundle untouched.
    /// </summary>
    public static async Task<SurvivalOutcome> RefreshAsync(
        string dir,
        ISecretProtector protector,
        Func<string, Task<byte[]?>> fetch,
        long nowMs,
        int iterations = SurvivalBundleCrypto.Iterations)
    {
        var passphrase = LoadSecrets(dir, protector).Passphrase;
        if (string.IsNullOrWhiteSpace(passphrase))
        {
            _lastMessage = "رمز بسته وارد نشده است";
            return new SurvivalOutcome(false, Attempted: 0, Message: _lastMessage);
        }
        var meta = LoadMeta(dir);
        var existing = Math.Max(meta.BundleVersion, CurrentBundle(dir, protector)?.BundleVersion ?? 0);
        var custom = LoadSecrets(dir, protector).CustomMirror;
        var outcome = await SurvivalBundleRunner.RunAsync(passphrase, existing, custom, fetch, iterations).ConfigureAwait(false);
        if (outcome.Ok && outcome.Bundle != null && outcome.AcceptedBlob != null)
        {
            SaveAccepted(dir, outcome.AcceptedBlob, outcome.Bundle.BundleVersion, outcome.Source ?? SurvivalTier.GitHub, nowMs);
        }
        else
        {
            _lastMessage = outcome.Message;
        }
        return outcome;
    }

    /// <summary>
    /// The runtime refresh: the three tiers are fetched over HTTPS (direct first, then through SaeidP's local mixed
    /// port when the core is running — the same route the live presets take).
    /// </summary>
    public static Task<SurvivalOutcome> RefreshWithHttpAsync(string dir, ISecretProtector protector, long nowMs)
    {
        var proxyPort = RescueFetcher.TryGetLocalPort();
        return RefreshAsync(dir, protector, url => RescueFetcher.GetBytesAsync(url, proxyPort: proxyPort), nowMs);
    }

    private static void InvalidateMemory()
    {
        lock (_gate)
        {
            _memKey = string.Empty;
            _memBundle = null;
        }
    }

    private static string CacheKey(byte[] blob, string passphrase)
    {
        var buffer = new byte[blob.Length + 1 + Encoding.UTF8.GetByteCount(passphrase)];
        blob.CopyTo(buffer, 0);
        buffer[blob.Length] = 0;
        Encoding.UTF8.GetBytes(passphrase, buffer.AsSpan(blob.Length + 1));
        return Convert.ToHexString(SHA256.HashData(buffer));
    }

    private static string ReadString(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String ? element.GetString() ?? string.Empty : string.Empty;
}

/// <summary>HTTPS download of the public encrypted blob (never carries a passphrase or any user data).</summary>
public static class RescueFetcher
{
    public const int TimeoutMs = 8000;

    /// <summary>Direct first; then through the local mixed port when one is given (core running).</summary>
    public static async Task<byte[]?> GetBytesAsync(string url, int timeoutMs = TimeoutMs, int proxyPort = 0, CancellationToken ct = default)
    {
        var direct = await TryGetAsync(url, timeoutMs, null, ct).ConfigureAwait(false);
        if (direct != null && direct.Length > 0)
        {
            return direct;
        }
        return proxyPort > 0 ? await TryGetAsync(url, timeoutMs, proxyPort, ct).ConfigureAwait(false) : null;
    }

    /// <summary>Fetches text (the public preset JSONs) with the same direct-then-local-port route.</summary>
    public static async Task<string?> GetStringAsync(string url, int timeoutMs = TimeoutMs, int proxyPort = 0, CancellationToken ct = default)
    {
        var bytes = await GetBytesAsync(url, timeoutMs, proxyPort, ct).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
        {
            return null;
        }
        try
        {
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>SaeidP's local mixed port, when the core is running; 0 otherwise (never throws).</summary>
    public static int TryGetLocalPort()
    {
        try
        {
            var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
            return port > 0 ? port : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static async Task<byte[]?> TryGetAsync(string url, int timeoutMs, int? proxyPort, CancellationToken ct)
    {
        try
        {
            using var handler = new SocketsHttpHandler
            {
                UseProxy = proxyPort.HasValue,
                Proxy = proxyPort.HasValue ? new WebProxy($"http://127.0.0.1:{proxyPort.Value}") : null,
                AutomaticDecompression = DecompressionMethods.All,
                ConnectTimeout = TimeSpan.FromMilliseconds(timeoutMs),
                AllowAutoRedirect = true,
            };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            return bytes.Length > 0 ? bytes : null;
        }
        catch
        {
            return null;
        }
    }
}
