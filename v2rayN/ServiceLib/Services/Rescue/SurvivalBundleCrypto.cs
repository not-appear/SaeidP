using System.Security.Cryptography;
using System.Text;

namespace ServiceLib.Services.Rescue;

/// <summary>Result kind of decrypting one <c>survival.enc</c> blob.</summary>
public enum SurvivalCryptoStatus
{
    /// <summary>The GCM tag verified and <see cref="SurvivalDecryptResult.Plaintext" /> holds the JSON bytes.</summary>
    Ok,

    /// <summary>The GCM tag did not verify: wrong passphrase or tampered bytes. Never overwrites a valid cache.</summary>
    WrongPassphrase,

    /// <summary>The bytes are not an <c>SPGENC01</c> blob at all (for example an HTML error page from a mirror).</summary>
    InvalidFormat,
}

/// <summary>SaeidP Sp8: the outcome of one decrypt attempt (<see cref="Plaintext" /> is null unless Ok).</summary>
public sealed record SurvivalDecryptResult(SurvivalCryptoStatus Status, byte[]? Plaintext = null);

/// <summary>
/// SaeidP Sp8: zero-trust crypto for the dynamic survival bundle, the exact format SaeidPG 2.4.9-Spg16 uses
/// (SurvivalBundleCrypto.kt / build_survival.py), byte for byte:
///
/// <code>
/// MAGIC("SPGENC01", 8 bytes) || salt(16) || iv(12) || AES-256-GCM ciphertext+tag(16)
/// key = PBKDF2-HMAC-SHA256(passphrase UTF-8, salt, 200_000 iterations, 256 bits)
/// AAD = MAGIC
/// </code>
///
/// The passphrase is never stored here, never logged and never sent anywhere; the caller keeps it DPAPI-wrapped
/// (see <see cref="DpapiSecretProtector" />). Only the public encrypted blob moves over the network.
/// </summary>
public static class SurvivalBundleCrypto
{
    public const string MagicText = "SPGENC01";
    private static ReadOnlySpan<byte> Magic => "SPGENC01"u8;

    public const int Iterations = 200_000;
    public const int SaltBytes = 16;
    public const int IvBytes = 12;
    public const int TagBits = 128;
    public const int TagBytes = 16;
    public const int KeyBytes = 32;
    public const int HeaderBytes = 8;
    public const int MinBlobBytes = HeaderBytes + SaltBytes + IvBytes + TagBytes;
    private const int MaxBlobBytes = 8 * 1024 * 1024;

    /// <summary>PBKDF2-HMAC-SHA256 key derivation, identical to Python's <c>hashlib.pbkdf2_hmac</c>.</summary>
    public static byte[] DeriveKey(string passphrase, byte[] salt, int iterations = Iterations)
    {
        ArgumentNullException.ThrowIfNull(salt);
        if (iterations <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations));
        }
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase ?? string.Empty), salt, iterations, HashAlgorithmName.SHA256, KeyBytes);
    }

    /// <summary>Fresh 16-byte salt from the OS CSPRNG.</summary>
    public static byte[] FreshSalt() => RandomNumberGenerator.GetBytes(SaltBytes);

    /// <summary>Fresh 12-byte IV from the OS CSPRNG.</summary>
    public static byte[] FreshIv() => RandomNumberGenerator.GetBytes(IvBytes);

    /// <summary>Encrypts <paramref name="plaintext" /> into the <c>SPGENC01</c> blob format (tests and round-trips).</summary>
    public static byte[] Encrypt(string passphrase, byte[] plaintext, byte[]? salt = null, byte[]? iv = null, int iterations = Iterations)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        salt ??= FreshSalt();
        iv ??= FreshIv();
        if (salt.Length != SaltBytes)
        {
            throw new ArgumentException($"salt must be {SaltBytes} bytes", nameof(salt));
        }
        if (iv.Length != IvBytes)
        {
            throw new ArgumentException($"iv must be {IvBytes} bytes", nameof(iv));
        }

        var key = DeriveKey(passphrase, salt, iterations);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagBytes];
        using (var aes = new AesGcm(key, TagBytes))
        {
            aes.Encrypt(iv, plaintext, ciphertext, tag, Magic);
        }

        var blob = new byte[HeaderBytes + SaltBytes + IvBytes + ciphertext.Length + TagBytes];
        Magic.CopyTo(blob);
        salt.CopyTo(blob, HeaderBytes);
        iv.CopyTo(blob, HeaderBytes + SaltBytes);
        ciphertext.CopyTo(blob, HeaderBytes + SaltBytes + IvBytes);
        tag.CopyTo(blob, HeaderBytes + SaltBytes + IvBytes + ciphertext.Length);
        return blob;
    }

    /// <summary>Decrypts one <c>SPGENC01</c> blob; never throws on bad input and returns the sealed result instead.</summary>
    public static SurvivalDecryptResult Decrypt(string passphrase, byte[]? blob, int iterations = Iterations)
    {
        if (blob == null || blob.Length < MinBlobBytes || blob.Length > MaxBlobBytes)
        {
            return new SurvivalDecryptResult(SurvivalCryptoStatus.InvalidFormat);
        }
        if (!blob.AsSpan(0, HeaderBytes).SequenceEqual(Magic))
        {
            return new SurvivalDecryptResult(SurvivalCryptoStatus.InvalidFormat);
        }

        var salt = blob.AsSpan(HeaderBytes, SaltBytes).ToArray();
        var iv = blob.AsSpan(HeaderBytes + SaltBytes, IvBytes).ToArray();
        var tagStart = blob.Length - TagBytes;
        var ciphertext = blob.AsSpan(HeaderBytes + SaltBytes + IvBytes, tagStart - (HeaderBytes + SaltBytes + IvBytes)).ToArray();
        var tag = blob.AsSpan(tagStart, TagBytes).ToArray();
        var plaintext = new byte[ciphertext.Length];
        try
        {
            var key = DeriveKey(passphrase ?? string.Empty, salt, iterations);
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(iv, ciphertext, tag, plaintext, Magic);
            return new SurvivalDecryptResult(SurvivalCryptoStatus.Ok, plaintext);
        }
        catch (CryptographicException)
        {
            // Wrong passphrase or tampered bytes (the GCM tag did not verify). Never log the passphrase.
            return new SurvivalDecryptResult(SurvivalCryptoStatus.WrongPassphrase);
        }
        catch (ArgumentException)
        {
            return new SurvivalDecryptResult(SurvivalCryptoStatus.WrongPassphrase);
        }
    }
}
