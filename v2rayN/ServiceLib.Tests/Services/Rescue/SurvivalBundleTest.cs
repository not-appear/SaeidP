using System.Globalization;
using System.Text;
using ServiceLib.Services.Rescue;

namespace ServiceLib.Tests.Services.Rescue;

/// <summary>
/// SaeidP Sp8: the encrypted survival bundle's pure logic — codec limits, the three-tier ladder (GitHub → Altare →
/// custom https mirror, blank never clears a saved mirror), anti-rollback by bundleVersion, tamper/wrong-passphrase
/// handling that leaves the valid cache untouched, and the local store with a fake protector (never DPAPI in tests).
/// </summary>
public class SurvivalBundleTest
{
    private const int FastIterations = 1_000;
    private const string TestPassphrase = "synthetic-bundle-test-passphrase";

    // A test secret protector: the real one is Windows DPAPI; the store only needs a reversible transform.
    private sealed class FakeProtector : ISecretProtector
    {
        public bool IsSupported => true;

        public byte[] Protect(byte[] plaintext) => [.. plaintext.Reverse()];

        public byte[] Unprotect(byte[] protectedBytes) => [.. protectedBytes.Reverse()];
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "saeidp-rescue-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string BundleJson(int version = 1, string title = "Test Bundle", bool withHistory = true)
    {
        var history = withHistory
            ? ",\"history\":[{\"label\":\"Old one\",\"value\":\"old.example\",\"lastSeenAt\":\"2026-12-30\"},{\"label\":\"Dup\",\"value\":\"one.example\"}]"
            : string.Empty;
        return """
        {"schema":1,"bundleVersion":__VERSION__,"updatedAt":"2027-01-01 12:00 Asia/Tehran","title":"__TITLE__","guideVersion":"2.4.9-Spg17",
         "rescueData":{"sections":[
           {"id":"sni","title":"SNI list","note":"n","warn":"w","guideAnchor":"h-sni","items":[
             {"label":"SNI #1","value":"one.example","kind":"sni","note":"first"},
             {"label":"SNI #2","value":"two.example","kind":"weird-kind"},
             {"label":"Empty","value":"   "}
           ]__HISTORY__}
         ]}}
        """.Replace("__VERSION__", version.ToString(CultureInfo.InvariantCulture))
            .Replace("__TITLE__", title)
            .Replace("__HISTORY__", history);
    }

    private static byte[] EncryptedBundle(string json, string passphrase = TestPassphrase, int iterations = FastIterations)
        => SurvivalBundleCrypto.Encrypt(passphrase, Encoding.UTF8.GetBytes(json), iterations: iterations);

    // ------------------------------------------------------------------ codec

    [Test]
    public async Task Codec_ParsesSectionsItemsAndHistory()
    {
        var bundle = SurvivalBundleCodec.Parse(BundleJson());
        await bundle.Should().NotBeNull();
        await bundle!.BundleVersion.Should().BeEqualTo(1);
        await bundle.RescueData.Sections.Count.Should().BeEqualTo(1);
        var section = bundle.RescueData.Sections[0];
        await section.Id.Should().BeEqualTo("sni");
        await section.Items.Count.Should().BeEqualTo(2); // the blank value is dropped
        await section.Items[0].Kind.Should().BeEqualTo("sni");
        await section.Items[1].Kind.Should().BeEqualTo(string.Empty); // unknown kind becomes a plain copy item
        await section.History.Count.Should().BeEqualTo(1); // "one.example" already current -> skipped
        await section.History[0].Value.Should().BeEqualTo("old.example");
        await section.History[0].LastSeenAt.Should().BeEqualTo("2026-12-30");
    }

    [Test]
    public async Task Codec_RejectsWrongSchemaMissingVersionOrEmptyContent()
    {
        await SurvivalBundleCodec.Parse("not json").Should().BeNull();
        await SurvivalBundleCodec.Parse("[]").Should().BeNull();
        await SurvivalBundleCodec.Parse("""{"schema":2,"bundleVersion":1,"updatedAt":"x","rescueData":{"sections":[]}}""").Should().BeNull();
        await SurvivalBundleCodec.Parse("""{"schema":1,"bundleVersion":0,"updatedAt":"x","rescueData":{"sections":[]}}""").Should().BeNull();
        await SurvivalBundleCodec.Parse("""{"schema":1,"bundleVersion":1,"rescueData":{"sections":[]}}""").Should().BeNull();
        // guideHtml alone is a valid bundle (the guide can update without a new app)
        var guideOnly = SurvivalBundleCodec.Parse("""{"schema":1,"bundleVersion":3,"updatedAt":"x","guideHtml":"<html>g</html>"}""");
        await guideOnly.Should().NotBeNull();
        await guideOnly!.GuideHtml.Should().BeEqualTo("<html>g</html>");
    }

    [Test]
    public async Task Codec_CapsHistoryAndDropsDuplicateIds()
    {
        var items = string.Join(",", Enumerable.Range(0, 30).Select(i => $"{{\"label\":\"h{i}\",\"value\":\"h{i}.example\"}}"));
        var json = """
        {"schema":1,"bundleVersion":1,"updatedAt":"x","rescueData":{"sections":[
          {"id":"s","title":"S","items":[{"label":"a","value":"a"}],"history":[__ITEMS__]},
          {"id":"s","title":"Duplicate","items":[{"label":"b","value":"b"}]}
        ]}}
        """.Replace("__ITEMS__", items);
        var bundle = SurvivalBundleCodec.Parse(json);
        await bundle!.RescueData.Sections.Count.Should().BeEqualTo(1);
        await bundle.RescueData.Sections[0].History.Count.Should().BeEqualTo(SurvivalBundleCodec.MaxHistoryPerSection);
    }

    [Test]
    public async Task Codec_ToRescueJson_NeverCarriesGuideHtmlOrSecrets()
    {
        var json = """{"schema":1,"bundleVersion":2,"updatedAt":"x","guideHtml":"<html>guide</html>","rescueData":{"sections":[{"id":"a","title":"A","items":[{"label":"l","value":"v"}]}]}}""";
        var bundle = SurvivalBundleCodec.Parse(json)!;
        var rescue = SurvivalBundleCodec.ToRescueJson(bundle);
        await rescue.Should().Contain("\"bundleVersion\":2");
        await rescue.Should().Contain("rescueData");
        await (rescue.Contains("guideHtml", StringComparison.OrdinalIgnoreCase)).Should().BeFalse();
    }

    [Test]
    public async Task Baseline_IsEmbeddedWithThePublicSections()
    {
        var baseline = SurvivalBaseline.Current;
        await baseline.BundleVersion.Should().BeGreaterThan(0);
        await baseline.RescueData.Sections.Count.Should().BeGreaterThan(0);
        // The baseline comes from the embedded resource (8 public sections), not the tiny in-code fallback (2).
        await baseline.RescueData.Sections.Count.Should().BeGreaterThan(4);
        var values = baseline.RescueData.Sections.SelectMany(s => s.Items).Select(i => i.Value).ToList();
        await values.Should().Contain("188.114.99.0");
        await values.Should().Contain("chatgpt.com");
        var all = string.Join("\n", values);
        var privateProbe = new string([(char)0x77, (char)0x73, (char)0x70, (char)0x6d, (char)0x6f]);
        await (all.Contains(privateProbe, StringComparison.OrdinalIgnoreCase)).Should().BeFalse();
    }

    // ------------------------------------------------------------------ ladder

    [Test]
    public async Task TierSources_OrderIsGithubAltareThenOptionalHttpsCustom()
    {
        var blank = SurvivalBundleRunner.TierSources(null);
        await blank.Count.Should().BeEqualTo(2);
        await blank[0].Url.Should().BeEqualTo(SurvivalBundleRunner.Tier1Url);
        await blank[0].Tier.Should().BeEqualTo(SurvivalTier.GitHub);
        await blank[1].Url.Should().BeEqualTo(SurvivalBundleRunner.Tier2Url);
        await blank[1].Tier.Should().BeEqualTo(SurvivalTier.Altare);

        var withCustom = SurvivalBundleRunner.TierSources("  https://mirror.example/survival.enc  ");
        await withCustom.Count.Should().BeEqualTo(3);
        await withCustom[2].Tier.Should().BeEqualTo(SurvivalTier.Custom);
        await withCustom[2].Url.Should().BeEqualTo("https://mirror.example/survival.enc");
    }

    [Test]
    [Arguments("http://mirror.example/survival.enc", false)]
    [Arguments("https://localhost/survival.enc", false)]
    [Arguments("https://user:pass@mirror.example/survival.enc", false)]
    [Arguments("https://mirror.example/sur vival.enc", false)]
    [Arguments("ftp://mirror.example/survival.enc", false)]
    [Arguments("https://mirror.example/survival.enc", true)]
    [Arguments("HTTPS://Mirror.Example/survival.enc", true)]
    public async Task ValidCustomMirrorUrl_OnlyPlainHttpsWithDottedHost(string url, bool valid)
    {
        await (SurvivalBundleRunner.ValidCustomMirrorUrl(url) != null).Should().BeEqualTo(valid);
    }

    [Test]
    public async Task Decide_AcceptsValidBundleAndRefusesOlderVersion()
    {
        var blob = EncryptedBundle(BundleJson(2));
        var accepted = SurvivalBundleRunner.Decide(2, blob, TestPassphrase, FastIterations);
        await (accepted is SurvivalFetchDecision.Accepted { Bundle.BundleVersion: 2 }).Should().BeTrue();

        var rollback = SurvivalBundleRunner.Decide(3, blob, TestPassphrase, FastIterations);
        await (rollback is SurvivalFetchDecision.RollbackRefused).Should().BeTrue();
        await ((rollback as SurvivalFetchDecision.RollbackRefused)?.FoundVersion ?? -1).Should().BeEqualTo(2);

        await (SurvivalBundleRunner.Decide(0, blob, "wrong", FastIterations) is SurvivalFetchDecision.WrongPassphrase).Should().BeTrue();
        await (SurvivalBundleRunner.Decide(0, "<html>nope</html>"u8.ToArray(), TestPassphrase, FastIterations) is SurvivalFetchDecision.InvalidFormat).Should().BeTrue();
        await (SurvivalBundleRunner.Decide(0, null, TestPassphrase, FastIterations) is SurvivalFetchDecision.InvalidFormat).Should().BeTrue();
    }

    [Test]
    public async Task RunAsync_ContinuesPastBlockedTiersToTheNextOne()
    {
        var blob = EncryptedBundle(BundleJson(4));
        var fetched = new List<string>();
        var outcome = await SurvivalBundleRunner.RunAsync(TestPassphrase, 0, null, url =>
        {
            fetched.Add(url);
            return Task.FromResult<byte[]?>(url == SurvivalBundleRunner.Tier2Url ? blob : null);
        }, FastIterations);

        await outcome.Ok.Should().BeTrue();
        await outcome.Source.Should().BeEqualTo(SurvivalTier.Altare);
        await outcome.Bundle!.BundleVersion.Should().BeEqualTo(4);
        await fetched.Count.Should().BeEqualTo(2);
    }

    [Test]
    public async Task RunAsync_WrongPassphraseOnEveryTier_ReportsItAndWritesNothing()
    {
        var blob = EncryptedBundle(BundleJson(1), "another-passphrase");
        var outcome = await SurvivalBundleRunner.RunAsync(TestPassphrase, 0, null, _ => Task.FromResult<byte[]?>(blob), FastIterations);
        await outcome.Ok.Should().BeFalse();
        await outcome.WrongPassphrase.Should().BeTrue();
        await outcome.AcceptedBlob.Should().BeNull();
    }

    [Test]
    public async Task RunAsync_NoSourceReachable_ReportsIt()
    {
        var outcome = await SurvivalBundleRunner.RunAsync(TestPassphrase, 0, null, _ => Task.FromResult<byte[]?>(null), FastIterations);
        await outcome.Ok.Should().BeFalse();
        await outcome.Attempted.Should().BeEqualTo(0);
        await outcome.Message.Should().Contain("هیچ منبعی");
    }

    [Test]
    public async Task RunAsync_BlankPassphrase_DoesNotEvenTry()
    {
        var calls = 0;
        var outcome = await SurvivalBundleRunner.RunAsync("  ", 0, null, _ =>
        {
            calls++;
            return Task.FromResult<byte[]?>(null);
        }, FastIterations);
        await outcome.Ok.Should().BeFalse();
        await calls.Should().BeEqualTo(0);
    }

    [Test]
    public async Task RunAsync_OldBundleFromMirror_IsRollbackRefused()
    {
        var blob = EncryptedBundle(BundleJson(1));
        var outcome = await SurvivalBundleRunner.RunAsync(TestPassphrase, 5, null, _ => Task.FromResult<byte[]?>(blob), FastIterations);
        await outcome.Ok.Should().BeFalse();
        await outcome.RollbackRefused.Should().BeTrue();
        await outcome.Message.Should().Contain("1");
    }

    // ------------------------------------------------------------------ status

    [Test]
    public async Task Status_NoBundleNoPassphrase_SaysSo()
    {
        var status = SurvivalBundleRunner.StatusFor(null, null, 0, 1_000, hasPassphrase: false);
        await status.Source.Should().BeEqualTo("offline");
        await status.Warn.Should().BeTrue();
        await status.Message.Should().Contain("رمز");
    }

    [Test]
    public async Task Status_FreshCacheIsNotStaleAndAgesOutAfter24Hours()
    {
        var bundle = SurvivalBundleCodec.Parse(BundleJson())!;
        var fresh = SurvivalBundleRunner.StatusFor(bundle, "github", 1_000, 1_000 + 60_000, true);
        await fresh.Source.Should().BeEqualTo("github");
        await fresh.SourceLabel.Should().BeEqualTo("GitHub");
        await fresh.Warn.Should().BeFalse();

        var stale = SurvivalBundleRunner.StatusFor(bundle, "github", 1_000, 1_000 + SurvivalBundleRunner.FreshWindowMs + 1, true);
        await stale.Source.Should().BeEqualTo("cache");
        await stale.SourceLabel.Should().BeEqualTo("Cache");
        await stale.Warn.Should().BeTrue();
        await stale.Message.Should().Contain("قدیمی");
    }

    // ------------------------------------------------------------------ custom mirror box rule

    [Test]
    public async Task MirrorInput_BlankKeepsSlashInvalidRefusedValidReplaces()
    {
        var current = new RescueSecrets("pass", "https://old.example/survival.enc");
        await RescueSecretsLogic.ApplyMirrorInput("", current).Should().BeEqualTo(MirrorSaveResult.Kept);
        await RescueSecretsLogic.ApplyMirrorInput("   ", current).Should().BeEqualTo(MirrorSaveResult.Kept);
        await RescueSecretsLogic.ApplyMirrorInput("http://bad.example/x.enc", current).Should().BeEqualTo(MirrorSaveResult.Invalid);
        await RescueSecretsLogic.ApplyMirrorInput("https://new.example/survival.enc", current).Should().BeEqualTo(MirrorSaveResult.Replaced);
    }

    // ------------------------------------------------------------------ store (fake protector, temp folder)

    [Test]
    public async Task Store_BlankMirrorNeverClearsTheSavedOne()
    {
        var dir = NewTempDir();
        var protector = new FakeProtector();
        try
        {
            await SurvivalBundleStore.SaveMirrorInput(dir, protector, "https://mirror.example/a/survival.enc").Should().BeEqualTo(MirrorSaveResult.Replaced);
            await SurvivalBundleStore.SaveMirrorInput(dir, protector, "").Should().BeEqualTo(MirrorSaveResult.Kept);
            await SurvivalBundleStore.SaveMirrorInput(dir, protector, null).Should().BeEqualTo(MirrorSaveResult.Kept);
            await SurvivalBundleStore.SaveMirrorInput(dir, protector, "https://[bad").Should().BeEqualTo(MirrorSaveResult.Invalid);
            await SurvivalBundleStore.LoadSecrets(dir, protector).CustomMirror.Should().BeEqualTo("https://mirror.example/a/survival.enc");

            await SurvivalBundleStore.ClearCustomMirror(dir, protector).Should().BeTrue();
            await SurvivalBundleStore.LoadSecrets(dir, protector).CustomMirror.Should().BeEqualTo(string.Empty);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task Store_RefreshSavesAcceptedBundleThenCurrentBundleDecryptsIt()
    {
        var dir = NewTempDir();
        var protector = new FakeProtector();
        try
        {
            await SurvivalBundleStore.SavePassphrase(dir, protector, TestPassphrase).Should().BeTrue();
            // The secret file is the protector's output, never the plaintext passphrase.
            var raw = await File.ReadAllBytesAsync(SurvivalBundleStore.SecretsPath(dir));
            await Encoding.UTF8.GetString(raw).Contains(TestPassphrase).Should().BeFalse();

            var blob = EncryptedBundle(BundleJson(7, "Live"), iterations: SurvivalBundleCrypto.Iterations);
            var outcome = await SurvivalBundleStore.RefreshAsync(dir, protector, _ => Task.FromResult<byte[]?>(blob), 5_000, SurvivalBundleCrypto.Iterations);
            await outcome.Ok.Should().BeTrue();

            var current = SurvivalBundleStore.CurrentBundle(dir, protector);
            await current.Should().NotBeNull();
            await current!.BundleVersion.Should().BeEqualTo(7);
            await current.Title.Should().BeEqualTo("Live");
            await SurvivalBundleStore.Status(dir, protector, 6_000).Source.Should().BeEqualTo("github");

            // The cached blob stays encrypted on disk.
            var cached = (await File.ReadAllBytesAsync(SurvivalBundleStore.CacheBlobPath(dir)));
            await cached.AsSpan(0, 8).SequenceEqual("SPGENC01"u8).Should().BeTrue();
            await (Encoding.UTF8.GetString(cached).Contains("Live", StringComparison.Ordinal)).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task Store_WrongPassphraseOrRollback_NeverOverwritesTheValidCache()
    {
        var dir = NewTempDir();
        var protector = new FakeProtector();
        try
        {
            await SurvivalBundleStore.SavePassphrase(dir, protector, TestPassphrase).Should().BeTrue();
            var good = EncryptedBundle(BundleJson(5, "Good"), iterations: SurvivalBundleCrypto.Iterations);
            var first = await SurvivalBundleStore.RefreshAsync(dir, protector, _ => Task.FromResult<byte[]?>(good), 1_000, SurvivalBundleCrypto.Iterations);
            await first.Ok.Should().BeTrue();

            // A tampered blob (same passphrase, flipped byte) is refused and the cache stays at version 5.
            var tampered = EncryptedBundle(BundleJson(6, "Bad"), iterations: SurvivalBundleCrypto.Iterations);
            tampered[^3] ^= 0x40;
            var second = await SurvivalBundleStore.RefreshAsync(dir, protector, _ => Task.FromResult<byte[]?>(tampered), 2_000, SurvivalBundleCrypto.Iterations);
            await second.Ok.Should().BeFalse();
            await second.WrongPassphrase.Should().BeTrue();
            await SurvivalBundleStore.CurrentBundle(dir, protector)!.BundleVersion.Should().BeEqualTo(5);

            // An older bundleVersion from a stale mirror is refused too.
            var older = EncryptedBundle(BundleJson(3, "Older"), iterations: SurvivalBundleCrypto.Iterations);
            var third = await SurvivalBundleStore.RefreshAsync(dir, protector, _ => Task.FromResult<byte[]?>(older), 3_000, SurvivalBundleCrypto.Iterations);
            await third.RollbackRefused.Should().BeTrue();
            await SurvivalBundleStore.CurrentBundle(dir, protector)!.Title.Should().BeEqualTo("Good");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task Store_ClearPassphraseFallsBackToBaselineAndKeepsMirror()
    {
        var dir = NewTempDir();
        var protector = new FakeProtector();
        try
        {
            await SurvivalBundleStore.SavePassphrase(dir, protector, TestPassphrase).Should().BeTrue();
            await SurvivalBundleStore.SaveMirrorInput(dir, protector, "https://mirror.example/survival.enc").Should().BeEqualTo(MirrorSaveResult.Replaced);
            var blob = EncryptedBundle(BundleJson(2), iterations: SurvivalBundleCrypto.Iterations);
            await SurvivalBundleStore.RefreshAsync(dir, protector, _ => Task.FromResult<byte[]?>(blob), 1_000, SurvivalBundleCrypto.Iterations);

            await SurvivalBundleStore.ClearPassphrase(dir, protector).Should().BeTrue();
            await SurvivalBundleStore.CurrentBundle(dir, protector).Should().BeNull();
            await ReferenceEquals(SurvivalBundleStore.ActiveBundle(dir, protector), SurvivalBaseline.Current).Should().BeTrue();
            await SurvivalBundleStore.LoadSecrets(dir, protector).CustomMirror.Should().BeEqualTo("https://mirror.example/survival.enc");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
