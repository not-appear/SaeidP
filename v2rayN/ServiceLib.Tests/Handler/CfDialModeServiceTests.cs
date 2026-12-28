using ServiceLib.Tests.CoreConfig;

namespace ServiceLib.Tests.Handler;

// SaeidP (SaeidPG layer): DB-backed reversible Cloudflare dialMode preset —
// per-config & per-subscription set/off round-trip, PROFILE-over-SUBSCRIPTION
// priority, and preservation across a subscription refresh.
[NotInParallel]
public class CfDialModeServiceTests
{
    private const string Uuid = "5783a3e7-e373-51cd-8642-c83782b807c5";

    private static void Setup()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);
        TestDatabase.Initialize();
    }

    private static string Link(string remarks, string address = "example.com", int port = 443)
        => $"vless://{Uuid}@{address}:{port}?encryption=none&security=tls&type=tcp&fp=firefox#{remarks}";

    private static async Task Cleanup(string subId)
    {
        foreach (var profile in await ConfigDbQuery.ProfileItems(subId) ?? [])
        {
            await SQLiteHelper.Instance.DeleteAsync(profile);
        }
        var sub = await ConfigDbQuery.GetSubItem(subId);
        if (sub != null)
        {
            await SQLiteHelper.Instance.DeleteAsync(sub);
        }
    }

    private static async Task SeedSub(string subId)
    {
        await ConfigDbHandler.AddSubItem(new SubItem
        {
            Id = subId,
            Remarks = "cf-sub",
            SubItemType = ESubItemType.Subscription,
            Url = $"https://example.test/{subId}",
        });
    }

    [Test]
    public async Task ProfilePreset_AppliesMode1AndRestoresOriginalExactly()
    {
        Setup();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var subId = $"cf-p-{suffix}";
        try
        {
            await SeedSub(subId);
            await (await ConfigDbHandler.AddBatchServers(
                Link($"a-{suffix}", "a.example.com"), subId, true)).Should().BeEqualTo(1);
            var profile = (await ConfigDbQuery.ProfileItems(subId)!).Single();
            var originalAddress = profile.Address;
            var originalFingerprint = profile.Fingerprint;

            var on = await CloudflareDialModeService.SetProfileAsync(profile.IndexId, true,
                CfDialModePreset.ModeIpv4Decoy);
            await on.Ok.Should().BeTrue();
            await on.Changed.Should().BeTrue();
            await on.ActiveMode.Should().BeEqualTo(CfDialModePreset.ModeIpv4Decoy);

            var stored = await ConfigDbQuery.GetProfileItem(profile.IndexId);
            await stored!.Address.Should().BeEqualTo("188.114.99.0");
            await stored.DialMode.Should().BeEqualTo("Decoy222.auto.chatgpt.com");
            await stored.Finalmask.Should().BeEqualTo("");
            await stored.EchConfigList.Should().BeEqualTo("");
            await stored.Fingerprint.Should().BeEqualTo("chrome");
            await stored.CfDialModeEnabled.Should().BeTrue();
            await stored.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceProfile);

            // The model query carries the badge fields.
            var model = (await ConfigDbQuery.ProfileModels(subId, string.Empty)!).Single();
            await model.CfDialModeEnabled.Should().BeTrue();
            await model.CfIsDecoy.Should().BeTrue();
            await model.CfBadgeText.Should().BeEqualTo("CF · Decoy222");

            // Off restores the exact original values.
            var off = await CloudflareDialModeService.SetProfileAsync(profile.IndexId, false, null);
            await off.Ok.Should().BeTrue();
            await off.Changed.Should().BeTrue();
            var restored = await ConfigDbQuery.GetProfileItem(profile.IndexId);
            await restored!.Address.Should().BeEqualTo(originalAddress);
            await restored.DialMode.Should().BeEqualTo("");
            await restored.Fingerprint.Should().BeEqualTo(originalFingerprint);
            await restored.CfDialModeEnabled.Should().BeFalse();
            await restored.CfDialModeHasOriginal.Should().BeFalse();
        }
        finally
        {
            await Cleanup(subId);
        }
    }

    [Test]
    public async Task SubscriptionPreset_RespectsProfileOverride_AndRefreshPreservesIt()
    {
        Setup();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var subId = $"cf-s-{suffix}";
        try
        {
            await SeedSub(subId);
            await (await ConfigDbHandler.AddBatchServers(
                string.Join("\n", Link($"a-{suffix}", "a.example.com"), Link($"b-{suffix}", "b.example.com")),
                subId, true)).Should().BeEqualTo(2);
            var profiles = await ConfigDbQuery.ProfileItems(subId) ?? [];
            var a = profiles.First(t => t.Remarks == $"a-{suffix}");
            var b = profiles.First(t => t.Remarks == $"b-{suffix}");

            // Per-config override on "a" (Mode 1).
            var own = await CloudflareDialModeService.SetProfileAsync(a.IndexId, true,
                CfDialModePreset.ModeIpv4Decoy);
            await own.Ok.Should().BeTrue();

            // Subscription preset in Mode 2: applies to "b" only, skips the PROFILE override "a".
            var sub = await CloudflareDialModeService.SetSubscriptionAsync(subId, true,
                CfDialModePreset.ModeIpv6Oob, "2a06:98c1:3120::");
            await sub.Ok.Should().BeTrue();
            await sub.Applied.Should().BeEqualTo(1);
            await sub.Skipped.Should().BeEqualTo(1);

            var aAfter = await ConfigDbQuery.GetProfileItem(a.IndexId);
            var bAfter = await ConfigDbQuery.GetProfileItem(b.IndexId);
            await aAfter!.Address.Should().BeEqualTo("188.114.99.0");
            await aAfter.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceProfile);
            await bAfter!.Address.Should().BeEqualTo("2a06:98c1:3120::");
            await bAfter.DialMode.Should().BeEqualTo("oob.0");
            await bAfter.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceSubscription);

            var storedSub = await ConfigDbQuery.GetSubItem(subId);
            await storedSub!.CfDialModeEnabled.Should().BeTrue();
            await storedSub.CfDialModeMode.Should().BeEqualTo(CfDialModePreset.ModeIpv6Oob);
            await storedSub.CfDialModeIpv6.Should().BeEqualTo("2a06:98c1:3120::");

            // Refresh with new addresses: both presets survive; the new fetched values become the snapshot.
            await (await ConfigDbHandler.AddBatchServers(
                string.Join("\n", Link($"a-{suffix}", "a2.example.com"), Link($"b-{suffix}", "b2.example.com")),
                subId, true)).Should().BeEqualTo(2);
            var freshProfiles = await ConfigDbQuery.ProfileItems(subId) ?? [];
            var aFresh = freshProfiles.First(t => t.Remarks == $"a-{suffix}");
            var bFresh = freshProfiles.First(t => t.Remarks == $"b-{suffix}");
            await aFresh.Address.Should().BeEqualTo("188.114.99.0");
            await aFresh.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceProfile);
            await aFresh.CfDialModeOrigAddress.Should().BeEqualTo("a2.example.com");
            await bFresh.Address.Should().BeEqualTo("2a06:98c1:3120::");
            await bFresh.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceSubscription);
            await bFresh.CfDialModeOrigAddress.Should().BeEqualTo("b2.example.com");

            // Turning the subscription preset off restores "b" to the latest fetched values, keeps "a".
            var off = await CloudflareDialModeService.SetSubscriptionAsync(subId, false, null);
            await off.Ok.Should().BeTrue();
            await off.Restored.Should().BeEqualTo(1);
            var bRestored = await ConfigDbQuery.GetProfileItem(bFresh.IndexId);
            await bRestored!.Address.Should().BeEqualTo("b2.example.com");
            await bRestored.CfDialModeEnabled.Should().BeFalse();
            var aStill = await ConfigDbQuery.GetProfileItem(aFresh.IndexId);
            await aStill!.Address.Should().BeEqualTo("188.114.99.0");
            await aStill.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceProfile);
        }
        finally
        {
            await Cleanup(subId);
        }
    }
}
