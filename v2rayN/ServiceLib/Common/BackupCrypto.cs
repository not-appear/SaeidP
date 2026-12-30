using System.Buffers.Binary;

namespace ServiceLib.Common;

/// <summary>Wrong password (or tampered ciphertext): the GCM tag check failed. Nothing was decrypted.</summary>
public sealed class BackupWrongPasswordException : Exception
{
    public BackupWrongPasswordException()
        : base("Wrong backup password or corrupted encrypted backup")
    {
    }
}

/// <summary>The file is not a readable SNGENC01 encrypted backup (bad magic, unsupported header values, truncated).</summary>
public sealed class BackupCryptoFormatException : Exception
{
    public BackupCryptoFormatException(string message) : base(message)
    {
    }
}

/// <summary>The parsed header of an SNGENC01 encrypted backup.</summary>
public sealed class BackupCryptoHeader
{
    internal BackupCryptoHeader(int iterations, byte[] salt, byte[] nonce, byte[] headerBytes)
    {
        Iterations = iterations;
        Salt = salt;
        Nonce = nonce;
        HeaderBytes = headerBytes;
    }

    public int Iterations { get; }

    public byte[] Salt { get; }

    public byte[] Nonce { get; }

    /// <summary>The exact header bytes (magic through nonce), fed to AES-GCM as additional authenticated data.</summary>
    public byte[] HeaderBytes { get; }
}

/// <summary>
/// SaeidP Sp6: reader for SaeidPG's password-protected Android backups — a port of
/// SaeidPG's <c>util/BackupCrypto.kt</c> (AES-256-GCM, PBKDF2-HMAC-SHA256, 128-bit tag).
///
/// File format (all integers big-endian):
///   magic        8 bytes  "SNGENC01"
///   kdfId        1 byte   1 = PBKDF2-HMAC-SHA256
///   iterations   4 bytes  PBKDF2 iteration count used for this file
///   saltLength   1 byte
///   salt         saltLength bytes (16)
///   nonceLength  1 byte
///   nonce        nonceLength bytes (12, AES-GCM IV)
///   ciphertext   rest of file: AES-256-GCM(plain zip), 128-bit tag appended
///
/// The header (magic through nonce) is the GCM additional authenticated data, so tampering with
/// any header field fails authentication; a wrong password fails the tag check as well.
/// Files without the magic are plain (unencrypted) backups.
/// </summary>
public static class BackupCrypto
{
    private static readonly byte[] Magic = "SNGENC01"u8.ToArray();

    private const byte KdfPbkdf2Sha256 = 1;
    private const int SaltLength = 16;
    private const int NonceLength = 12;
    private const int KeyLengthBytes = 32;
    private const int TagLengthBytes = 16;
    private const int HeaderFixedLength = 8 + 1 + 4 + 1; // magic, kdfId, iterations, saltLength

    /// <summary>OWASP-recommended PBKDF2-HMAC-SHA256 work factor for new backups (BackupCrypto.DEFAULT_ITERATIONS).</summary>
    public const int DefaultIterations = 600_000;

    /// <summary>The bounds BackupCrypto.kt's readHeader enforces on a header it will process.</summary>
    private const int MaxIterations = 5_000_000;
    private const int MinSaltLength = 8;
    private const int MaxSaltLength = 64;

    /// <summary>Whether the data starts with SNGENC01 (an encrypted backup rather than a plain ZIP).</summary>
    public static bool IsEncrypted(ReadOnlySpan<byte> data)
        => data.Length >= Magic.Length && data[..Magic.Length].SequenceEqual(Magic);

    /// <summary>Whether the file starts with SNGENC01.</summary>
    public static bool IsEncryptedFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> head = stackalloc byte[Magic.Length];
            return stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length
                   && head.SequenceEqual(Magic);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Parses and validates the header. Mirrors BackupCrypto.kt readHeader: kdfId must be 1,
    /// iterations 1..5,000,000, salt length 8..64, nonce length 8..32.
    /// </summary>
    public static bool TryReadHeader(ReadOnlySpan<byte> data, out BackupCryptoHeader? header, out string? error)
    {
        header = null;
        error = null;
        if (data.Length < HeaderFixedLength)
        {
            error = $"Encrypted backup is truncated: header needs at least {HeaderFixedLength} bytes, got {data.Length}.";
            return false;
        }
        if (!data[..Magic.Length].SequenceEqual(Magic))
        {
            error = "Not an SNGENC01 encrypted backup (magic header missing).";
            return false;
        }
        if (data[8] != KdfPbkdf2Sha256)
        {
            error = $"Unsupported backup encryption KDF id {data[8]} (only PBKDF2-HMAC-SHA256 = 1 is supported).";
            return false;
        }
        // CheckForOverflowUnderflow is on project-wide: the byte splits of the big-endian count are unchecked.
        var iterations = unchecked((int)(((uint)data[9] << 24) | ((uint)data[10] << 16) | ((uint)data[11] << 8) | data[12]));
        if (iterations <= 0 || iterations > MaxIterations)
        {
            error = $"Unsupported backup encryption iteration count {iterations}.";
            return false;
        }
        int saltLength = data[13];
        if (saltLength < MinSaltLength || saltLength > MaxSaltLength)
        {
            error = $"Invalid backup encryption salt length {saltLength}.";
            return false;
        }
        var pos = HeaderFixedLength;
        if (data.Length < pos + saltLength + 1)
        {
            error = "Encrypted backup is truncated inside the header (salt).";
            return false;
        }
        var salt = data.Slice(pos, saltLength).ToArray();
        pos += saltLength;
        int nonceLength = data[pos++];
        if (nonceLength < 8 || nonceLength > 32)
        {
            error = $"Invalid backup encryption nonce length {nonceLength}.";
            return false;
        }
        if (data.Length < pos + nonceLength)
        {
            error = "Encrypted backup is truncated inside the header (nonce).";
            return false;
        }
        var nonce = data.Slice(pos, nonceLength).ToArray();
        pos += nonceLength;
        header = new BackupCryptoHeader(iterations, salt, nonce, data[..pos].ToArray());
        return true;
    }

    /// <summary>
    /// Decrypts an SNGENC01 encrypted backup with <paramref name="password" />.
    /// Throws <see cref="BackupWrongPasswordException" /> when the password is wrong or the
    /// ciphertext/header was tampered with (the GCM tag fails), and
    /// <see cref="BackupCryptoFormatException" /> when the file is not a valid encrypted backup.
    /// </summary>
    public static byte[] Decrypt(byte[] encrypted, string password) => Decrypt(encrypted.AsSpan(), password);

    /// <summary>Decrypts an SNGENC01 encrypted backup. See <see cref="Decrypt(byte[], string)" />.</summary>
    public static byte[] Decrypt(ReadOnlySpan<byte> encrypted, string password)
    {
        if (!IsEncrypted(encrypted))
        {
            throw new BackupCryptoFormatException("Not an SNGENC01 encrypted backup (magic header missing).");
        }
        if (!TryReadHeader(encrypted, out var header, out var error))
        {
            throw new BackupCryptoFormatException(error ?? "Invalid encrypted backup header.");
        }
        var parsed = header!;
        // .NET's AesGcm takes a 12-byte nonce; SaeidPG always writes 12 (NONCE_LENGTH = 12).
        if (parsed.Nonce.Length != NonceLength)
        {
            throw new BackupCryptoFormatException(
                $"Unsupported AES-GCM nonce length {parsed.Nonce.Length}: only 12-byte nonces (as SaeidPG writes) are supported.");
        }
        var cipherLength = encrypted.Length - parsed.HeaderBytes.Length;
        if (cipherLength < TagLengthBytes + 1)
        {
            throw new BackupCryptoFormatException("Encrypted backup is truncated: there is no ciphertext after the header.");
        }
        var cipherAndTag = encrypted[parsed.HeaderBytes.Length..];
        var ciphertext = cipherAndTag[..^TagLengthBytes];
        var tag = cipherAndTag[^TagLengthBytes..];

        var key = DeriveKey(password, parsed.Salt, parsed.Iterations);
        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, TagLengthBytes);
            aes.Decrypt(parsed.Nonce, ciphertext, tag, plaintext, parsed.HeaderBytes);
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw new BackupWrongPasswordException();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
        return plaintext;
    }

    /// <summary>PBKDF2-HMAC-SHA256, 256-bit key, UTF-8 password bytes (as PBEKeySpec/PBKDF2WithHmacSHA256 on Android).</summary>
    public static byte[] DeriveKey(string password, byte[] salt, int iterations)
    {
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(passwordBytes, salt, iterations, HashAlgorithmName.SHA256, KeyLengthBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    /// <summary>
    /// Encrypts <paramref name="plain" /> into the SNGENC01 envelope — the exact inverse of
    /// <see cref="Decrypt(byte[], string)" />, mirroring BackupCrypto.kt encryptFile. Used by the
    /// tests to build round-trip and cross-language fixtures; the importer itself only decrypts.
    /// </summary>
    public static byte[] Encrypt(byte[] plain, string password, int iterations = DefaultIterations,
        byte[]? salt = null, byte[]? nonce = null)
    {
        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException("Backup password must not be empty.", nameof(password));
        }
        salt ??= RandomNumberGenerator.GetBytes(SaltLength);
        nonce ??= RandomNumberGenerator.GetBytes(NonceLength);
        if (salt.Length != SaltLength)
        {
            throw new ArgumentException($"Salt must be {SaltLength} bytes.", nameof(salt));
        }
        if (nonce.Length != NonceLength)
        {
            throw new ArgumentException($"Nonce must be {NonceLength} bytes.", nameof(nonce));
        }

        var header = new byte[HeaderFixedLength + salt.Length + 1 + nonce.Length];
        var pos = 0;
        Magic.CopyTo(header, pos);
        pos += Magic.Length;
        header[pos++] = KdfPbkdf2Sha256;
        header[pos++] = unchecked((byte)(iterations >> 24));
        header[pos++] = unchecked((byte)(iterations >> 16));
        header[pos++] = unchecked((byte)(iterations >> 8));
        header[pos++] = unchecked((byte)iterations);
        header[pos++] = (byte)salt.Length;
        salt.CopyTo(header, pos);
        pos += salt.Length;
        header[pos++] = (byte)nonce.Length;
        nonce.CopyTo(header, pos);

        var ciphertext = new byte[plain.Length];
        var tag = new byte[TagLengthBytes];
        var key = DeriveKey(password, salt, iterations);
        try
        {
            using var aes = new AesGcm(key, TagLengthBytes);
            aes.Encrypt(nonce, plain, ciphertext, tag, header);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        var result = new byte[header.Length + ciphertext.Length + tag.Length];
        Buffer.BlockCopy(header, 0, result, 0, header.Length);
        Buffer.BlockCopy(ciphertext, 0, result, header.Length, ciphertext.Length);
        Buffer.BlockCopy(tag, 0, result, header.Length + ciphertext.Length, tag.Length);
        return result;
    }
}
