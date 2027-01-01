using ServiceLib.Services.Rescue;

namespace ServiceLib.Tests.Services.Rescue;

/// <summary>
/// SaeidP Sp8: the SPGENC01 crypto of the encrypted survival bundle. The vector below was encrypted by the Python
/// builder's algorithm (<c>hashlib.pbkdf2_hmac('sha256', …, 200000)</c> + <c>AESGCM.encrypt(iv, plain, b"SPGENC01")</c>)
/// with a SYNTHETIC passphrase — the user's real passphrase is never in the repository or a test.
/// </summary>
public class SurvivalBundleCryptoTest
{
    private const string SyntheticPassphrase = "synthetic-test-passphrase-2027-not-real";
    private const string VectorPlaintext = "{\"vector\":\"SPGENC01-interop\",\"bundleVersion\":1,\"note\":\"synthetic\"}";
    private const string PythonVectorBase64 =
        "U1BHRU5DMDEAAQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobbKghzHrboMgAowZ+VYND8aiXnYH0II6wjO3jgce9AOzKPV0KAV3fTo8xgXHJCtEpENo5PNl0hFxStc/xhdueS44LMLmWG4BobGvhiHePAjOtKQ==";

    private static byte[] PythonVector() => Convert.FromBase64String(PythonVectorBase64);

    [Test]
    public async Task Decrypt_ReadsThePythonBuiltVector()
    {
        var result = SurvivalBundleCrypto.Decrypt(SyntheticPassphrase, PythonVector());
        await result.Status.Should().BeEqualTo(SurvivalCryptoStatus.Ok);
        await result.Plaintext.Should().NotBeNull();
        await System.Text.Encoding.UTF8.GetString(result.Plaintext!).Should().BeEqualTo(VectorPlaintext);
    }

    [Test]
    public async Task Decrypt_WrongPassphrase_IsRejectedWithoutPlaintext()
    {
        var result = SurvivalBundleCrypto.Decrypt(SyntheticPassphrase + "x", PythonVector());
        await result.Status.Should().BeEqualTo(SurvivalCryptoStatus.WrongPassphrase);
        await result.Plaintext.Should().BeNull();
    }

    [Test]
    public async Task Decrypt_TamperedCiphertext_IsRejected()
    {
        var blob = PythonVector();
        blob[^1] ^= 0x01;
        var result = SurvivalBundleCrypto.Decrypt(SyntheticPassphrase, blob);
        await result.Status.Should().BeEqualTo(SurvivalCryptoStatus.WrongPassphrase);
    }

    [Test]
    public async Task Decrypt_TamperedHeader_IsRejected()
    {
        var blob = PythonVector();
        blob[10] ^= 0x7F; // a salt byte: the derived key no longer matches the GCM tag
        var result = SurvivalBundleCrypto.Decrypt(SyntheticPassphrase, blob);
        await result.Status.Should().BeEqualTo(SurvivalCryptoStatus.WrongPassphrase);
    }

    [Test]
    public async Task Decrypt_NotAnSpgenc01Blob_IsInvalidFormat()
    {
        await SurvivalBundleCrypto.Decrypt(SyntheticPassphrase, "<html>404</html>"u8.ToArray()).Status
            .Should().BeEqualTo(SurvivalCryptoStatus.InvalidFormat);
        await SurvivalBundleCrypto.Decrypt(SyntheticPassphrase, null).Status
            .Should().BeEqualTo(SurvivalCryptoStatus.InvalidFormat);
        await SurvivalBundleCrypto.Decrypt(SyntheticPassphrase, new byte[10]).Status
            .Should().BeEqualTo(SurvivalCryptoStatus.InvalidFormat);
    }

    [Test]
    public async Task Encrypt_RoundTripsAndMatchesTheHeaderLayout()
    {
        var salt = new byte[SurvivalBundleCrypto.SaltBytes];
        var iv = new byte[SurvivalBundleCrypto.IvBytes];
        for (var i = 0; i < salt.Length; i++)
        {
            salt[i] = (byte)i;
        }
        for (var i = 0; i < iv.Length; i++)
        {
            iv[i] = (byte)(0x10 + i);
        }
        var plain = System.Text.Encoding.UTF8.GetBytes(VectorPlaintext);
        var blob = SurvivalBundleCrypto.Encrypt(SyntheticPassphrase, plain, salt, iv);

        // The same salt/iv/passphrase as the Python vector must give the exact same bytes.
        await Convert.ToBase64String(blob).Should().BeEqualTo(PythonVectorBase64);
        await blob.Length.Should().BeEqualTo(8 + 16 + 12 + plain.Length + 16);
        await System.Text.Encoding.ASCII.GetString(blob, 0, 8).Should().BeEqualTo("SPGENC01");

        var decrypted = SurvivalBundleCrypto.Decrypt(SyntheticPassphrase, blob);
        await decrypted.Status.Should().BeEqualTo(SurvivalCryptoStatus.Ok);
        await System.Text.Encoding.UTF8.GetString(decrypted.Plaintext!).Should().BeEqualTo(VectorPlaintext);
    }

    [Test]
    public async Task DeriveKey_IsDeterministicAnd256Bits()
    {
        var salt = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
        var first = SurvivalBundleCrypto.DeriveKey(SyntheticPassphrase, salt);
        var second = SurvivalBundleCrypto.DeriveKey(SyntheticPassphrase, salt);
        await first.Length.Should().BeEqualTo(32);
        await first.SequenceEqual(second).Should().BeTrue();
        var other = SurvivalBundleCrypto.DeriveKey(SyntheticPassphrase, [.. salt, 0]);
        await first.SequenceEqual(other).Should().BeFalse();
    }
}
