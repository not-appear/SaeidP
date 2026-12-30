using System.Buffers.Binary;
using ServiceLib.Common;

namespace ServiceLib.Tests.Common;

/// <summary>
/// SaeidP Sp6: SaeidPG's password-protected backup envelope (BackupCrypto.kt: SNGENC01,
/// PBKDF2-HMAC-SHA256 + AES-256-GCM, 128-bit tag, header as AAD).
///
/// The encrypted fixtures were produced by a Java program that is a line-for-line port of
/// SaeidPG's BackupCrypto.kt encryptFile (javax.crypto PBKDF2WithHmacSHA256 + AES/GCM/NoPadding),
/// with fixed salt (01..10 hex) and nonce (A0..AB hex) — the same crypto stack Android uses.
/// </summary>
public class BackupCryptoTests
{
    private const string PlainB64 = "UEsDBGh0dHBzOi8vZXhhbXBsZS5pbnZhbGlkL3N1Yj90b2tlbj1zZWNyZXQ=";

    // "correct horse", 1000 iterations
    private const string EncryptedB64 =
        "U05HRU5DMDEBAAAD6BABAgMEBQYHCAkKCwwNDg8QDKChoqOkpaanqKmqq5ckbWKbv0cyBUoVwidXvI4emDHZRqmMsDc4FrVp25v7BQitUH853U9CX9m8PryrA3zQEafv2f3+tAckJA==";

    // "رمز۱۲۳" (non-ASCII UTF-8 password), 500 iterations — pins the UTF-8 password-byte convention
    private const string EncryptedFaB64 =
        "U05HRU5DMDEBAAAB9BABAgMEBQYHCAkKCwwNDg8QDKChoqOkpaanqKmqq8aOcqf4ldPESpoIf0R3C+KObGvSP8suOkjVoWKyJX/YNYoOoOfUSyVU1FvVUCMyb4YxlUxnUHljSK++cg==";

    private static readonly byte[] Plain = Convert.FromBase64String(PlainB64);
    private static readonly byte[] Encrypted = Convert.FromBase64String(EncryptedB64);
    private static readonly byte[] EncryptedFa = Convert.FromBase64String(EncryptedFaB64);

    private static byte[] FixedSalt()
    {
        var salt = new byte[16];
        for (var i = 0; i < salt.Length; i++)
        {
            salt[i] = (byte)(i + 1);
        }
        return salt;
    }

    private static byte[] FixedNonce()
    {
        var nonce = new byte[12];
        for (var i = 0; i < nonce.Length; i++)
        {
            nonce[i] = (byte)(0xA0 + i);
        }
        return nonce;
    }

    [Test]
    public async Task DecryptsTheJavaProducedFixture()
    {
        await BackupCrypto.IsEncrypted(Encrypted).Should().BeTrue();
        await BackupCrypto.IsEncrypted(Plain).Should().BeFalse();

        var plain = BackupCrypto.Decrypt(Encrypted, "correct horse");
        await plain.SequenceEqual(Plain).Should().BeTrue();
    }

    [Test]
    public async Task HeaderMatchesBackupCryptoKtLayout()
    {
        await BackupCrypto.TryReadHeader(Encrypted, out var header, out var error).Should().BeTrue();
        await error.Should().BeNull();
        await header!.Iterations.Should().BeEqualTo(1000);
        await header.Salt.Length.Should().BeEqualTo(16);
        await header.Nonce.Length.Should().BeEqualTo(12);
        // magic (8) + kdfId (1) + iterations (4 BE) + saltLength (1) + salt (16) + nonceLength (1) + nonce (12)
        await header.HeaderBytes.Length.Should().BeEqualTo(43);
        await Encoding.ASCII.GetString(header.HeaderBytes, 0, 8).Should().BeEqualTo("SNGENC01");
        await header.HeaderBytes[8].Should().BeEqualTo((byte)1); // kdfId = PBKDF2-HMAC-SHA256
        await BinaryPrimitives.ReadUInt32BigEndian(header.HeaderBytes.AsSpan(9, 4)).Should().BeEqualTo(1000u);
        await header.HeaderBytes[13].Should().BeEqualTo((byte)16); // saltLength
        await header.HeaderBytes[30].Should().BeEqualTo((byte)12); // nonceLength (after 14 + 16)
    }

    [Test]
    public async Task DecryptsWithANonAsciiUtf8Password()
    {
        var plain = BackupCrypto.Decrypt(EncryptedFa, "رمز۱۲۳");
        await plain.SequenceEqual(Plain).Should().BeTrue();
    }

    [Test]
    public async Task EncryptIsByteForByteTheSameAsBackupCryptoKt()
    {
        // Deterministic inputs: the C# encrypter must reproduce the Java fixture exactly
        // (same header, same PBKDF2 key, same GCM ciphertext + 128-bit tag, same AAD).
        var encrypted = BackupCrypto.Encrypt(Plain, "correct horse", 1000, FixedSalt(), FixedNonce());
        await encrypted.SequenceEqual(Encrypted).Should().BeTrue();
    }

    [Test]
    public async Task RoundTripWithRandomSaltAndNonce()
    {
        var payload = Encoding.UTF8.GetBytes("PK" + new string('x', 5000));
        var encrypted = BackupCrypto.Encrypt(payload, "s3cret pass");
        await BackupCrypto.IsEncrypted(encrypted).Should().BeTrue();
        await BackupCrypto.IsEncrypted(payload).Should().BeFalse();
        var decrypted = BackupCrypto.Decrypt(encrypted, "s3cret pass");
        await decrypted.SequenceEqual(payload).Should().BeTrue();

        // The ciphertext differs each time (random salt/nonce).
        var again = BackupCrypto.Encrypt(payload, "s3cret pass");
        await encrypted.SequenceEqual(again).Should().BeFalse();
    }

    [Test]
    public async Task WrongPasswordThrowsWithoutLeakingPlaintext()
    {
        Action wrong = () => BackupCrypto.Decrypt(Encrypted, "wrong password");
        await wrong.Should().Throw<BackupWrongPasswordException>();
        Action empty = () => BackupCrypto.Decrypt(Encrypted, "");
        await empty.Should().Throw<BackupWrongPasswordException>();
        Action wrongFa = () => BackupCrypto.Decrypt(EncryptedFa, "رمز123");
        await wrongFa.Should().Throw<BackupWrongPasswordException>();
    }

    [Test]
    public async Task TamperedCiphertextOrHeaderFailsAuthentication()
    {
        var badTag = (byte[])Encrypted.Clone();
        badTag[^1] ^= 1;
        Action tamperTag = () => BackupCrypto.Decrypt(badTag, "correct horse");
        await tamperTag.Should().Throw<BackupWrongPasswordException>();

        var badCipher = (byte[])Encrypted.Clone();
        badCipher[^20] ^= 0x40;
        Action tamperCipher = () => BackupCrypto.Decrypt(badCipher, "correct horse");
        await tamperCipher.Should().Throw<BackupWrongPasswordException>();

        // The header is AAD: changing a header field that still passes readHeader's range checks
        // (iterations 1000 → 1001) must fail the GCM tag check.
        var badHeader = (byte[])Encrypted.Clone();
        badHeader[12] ^= 1;
        Action tamperHeader = () => BackupCrypto.Decrypt(badHeader, "correct horse");
        await tamperHeader.Should().Throw<BackupWrongPasswordException>();
    }

    [Test]
    public async Task MalformedEnvelopesThrowFormatExceptions()
    {
        Action plainZip = () => BackupCrypto.Decrypt(Plain, "correct horse");
        await plainZip.Should().Throw<BackupCryptoFormatException>();

        Action shortHeader = () => BackupCrypto.Decrypt(Encrypted[..10], "correct horse");
        await shortHeader.Should().Throw<BackupCryptoFormatException>();

        // kdfId 2 (unsupported)
        var badKdf = (byte[])Encrypted.Clone();
        badKdf[8] = 2;
        Action kdf = () => BackupCrypto.Decrypt(badKdf, "correct horse");
        await kdf.Should().Throw<BackupCryptoFormatException>();

        // iterations 0 and over 5,000,000 (BackupCrypto.kt readHeader bounds)
        var zeroIter = (byte[])Encrypted.Clone();
        zeroIter[9] = zeroIter[10] = zeroIter[11] = zeroIter[12] = 0;
        Action zero = () => BackupCrypto.Decrypt(zeroIter, "correct horse");
        await zero.Should().Throw<BackupCryptoFormatException>();
        var hugeIter = (byte[])Encrypted.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(hugeIter.AsSpan(9, 4), 5_000_001);
        Action huge = () => BackupCrypto.Decrypt(hugeIter, "correct horse");
        await huge.Should().Throw<BackupCryptoFormatException>();

        // saltLength out of 8..64
        var badSaltLength = (byte[])Encrypted.Clone();
        badSaltLength[13] = 4;
        Action saltLen = () => BackupCrypto.Decrypt(badSaltLength, "correct horse");
        await saltLen.Should().Throw<BackupCryptoFormatException>();

        // nonceLength 16 is within BackupCrypto.kt's 8..32 but .NET AesGcm only takes a 12-byte nonce
        var nonce16 = new byte[43 + 16 - 12 + 16];
        Array.Copy(Encrypted, 0, nonce16, 0, 30);
        nonce16[30] = 16;
        Action nonceLen = () => BackupCrypto.Decrypt(nonce16, "correct horse");
        await nonceLen.Should().Throw<BackupCryptoFormatException>();

        // header fits, but there is no ciphertext after it
        Action noCipher = () => BackupCrypto.Decrypt(Encrypted[..43], "correct horse");
        await noCipher.Should().Throw<BackupCryptoFormatException>();
    }

    [Test]
    public async Task IterationBoundsFollowBackupCryptoKt()
    {
        // 5,000,000 is the highest accepted iteration count in readHeader.
        var header = new byte[14 + 16 + 1 + 12];
        "SNGENC01"u8.CopyTo(header);
        header[8] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(9, 4), 5_000_000);
        header[13] = 16;
        header[30] = 12;
        await BackupCrypto.TryReadHeader(header, out _, out _).Should().BeTrue();

        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(9, 4), 0);
        await BackupCrypto.TryReadHeader(header, out _, out _).Should().BeFalse();
    }
}
