namespace ServiceLib.Tests.Services.CfDialMode;

// SaeidP (SaeidPG layer): port of SaeidPG's CloudflareDialModePresetTest.kt —
// reversible Cloudflare dialMode preset (Mode 1 IPv4 Decoy222 / Mode 2 IPv6 oob.0).
public class CfDialModePresetTests
{
    private static ProfileItem Profile(EConfigType type = EConfigType.VLESS, string? server = "cdn.example.com", string remarks = "cfg")
    {
        return new ProfileItem
        {
            IndexId = Guid.NewGuid().ToString("N"),
            ConfigType = type,
            Remarks = remarks,
            Address = server!,
            Port = 443,
            Password = "11111111-2222-3333-4444-555555555555",
            StreamSecurity = Global.StreamSecurity,
            Sni = "cdn.example.com",
            Network = "ws",
            DialMode = "original.dial",
            Finalmask = "{\"tcp\":[{\"type\":\"fragment\"}]}",
            EchConfigList = "ORIGINAL_ECH",
            Fingerprint = "firefox",
            Subid = "sub-1",
        };
    }

    private static ProfileItem On(ProfileItem profile, string? mode, string? ipv6 = null,
        string? ipv4 = null, string? domain = null, string source = CfDialModePreset.SourceProfile)
    {
        var outcome = CfDialModePreset.SetProfile(profile, true, mode, ipv6, ipv4, domain, source);
        if (outcome.Skipped)
        {
            throw new InvalidOperationException($"unexpected skip: {outcome.SkipReason}");
        }
        return outcome.Profile;
    }

    private static ProfileItem Off(ProfileItem profile) => CfDialModePreset.SetProfile(profile, false).Profile;

    private static CfDialModeSnapshot Five(ProfileItem p) => CfDialModePreset.SnapshotOf(p);

    [Test]
    public async Task OffToMode1_AppliesTheExactRecipe()
    {
        var original = Profile();
        var applied = On(original, CfDialModePreset.ModeIpv4Decoy);

        await applied.Address.Should().BeEqualTo("188.114.99.0");
        await applied.DialMode.Should().BeEqualTo("Decoy222.auto.chatgpt.com");
        await applied.DialMode.StartsWith("Decoy222.auto").Should().BeTrue();
        await applied.Finalmask.Should().BeEqualTo("");
        await applied.EchConfigList.Should().BeEqualTo("");
        await applied.Fingerprint.Should().BeEqualTo("chrome");

        await applied.CfDialModeEnabled.Should().BeTrue();
        await applied.CfDialModeMode.Should().BeEqualTo(CfDialModePreset.ModeIpv4Decoy);
        await applied.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceProfile);
        await applied.CfDialModeHasOriginal.Should().BeTrue();

        // Everything else is untouched.
        await applied.Password.Should().BeEqualTo(original.Password);
        await applied.Port.Should().BeEqualTo(original.Port);
        await applied.Sni.Should().BeEqualTo(original.Sni);
        await applied.Network.Should().BeEqualTo(original.Network);
        await applied.Remarks.Should().BeEqualTo(original.Remarks);
    }

    [Test]
    public async Task Mode1_IsTheDefaultWhenModeIsBlankOrUnknown()
    {
        await CfDialModePreset.NormalizedMode(null).Should().BeEqualTo(CfDialModePreset.ModeIpv4Decoy);
        await CfDialModePreset.NormalizedMode("").Should().BeEqualTo(CfDialModePreset.ModeIpv4Decoy);
        await CfDialModePreset.NormalizedMode("something").Should().BeEqualTo(CfDialModePreset.ModeIpv4Decoy);
        await CfDialModePreset.NormalizedMode(CfDialModePreset.ModeIpv6Oob).Should().BeEqualTo(CfDialModePreset.ModeIpv6Oob);
        await CfDialModePreset.ModeLabel(null).Should().BeEqualTo("Decoy222");
        await CfDialModePreset.ModeLabel(CfDialModePreset.ModeIpv4Decoy).Should().BeEqualTo("Decoy222");
        await CfDialModePreset.ModeLabel(CfDialModePreset.ModeIpv6Oob).Should().BeEqualTo("oob.0");

        var applied = On(Profile(), null);
        await applied.Address.Should().BeEqualTo("188.114.99.0");
        await applied.DialMode.Should().BeEqualTo("Decoy222.auto.chatgpt.com");
        await applied.CfDialModeMode.Should().BeEqualTo(CfDialModePreset.ModeIpv4Decoy);
    }

    [Test]
    public async Task Mode1ToOff_RestoresAllFiveFieldsByteForByte()
    {
        var original = Profile();
        var restored = Off(On(original, CfDialModePreset.ModeIpv4Decoy));

        await restored.Address.Should().BeEqualTo(original.Address);
        await restored.DialMode.Should().BeEqualTo(original.DialMode);
        await restored.Finalmask.Should().BeEqualTo(original.Finalmask);
        await restored.EchConfigList.Should().BeEqualTo(original.EchConfigList);
        await restored.Fingerprint.Should().BeEqualTo(original.Fingerprint);
        await restored.CfDialModeEnabled.Should().BeFalse();
        await restored.CfDialModeMode.Should().BeNull();
        await restored.CfDialModeIpv6.Should().BeNull();
        await restored.CfDialModeSource.Should().BeNull();
        await restored.CfDialModeHasOriginal.Should().BeFalse();
        await CfDialModePreset.AreEquivalent(original, restored).Should().BeTrue();
    }

    [Test]
    public async Task NullAndEmptyOriginalValues_StayNullAndEmptyOnRestore()
    {
        var original = Profile();
        original.Address = null!;
        original.DialMode = null!;
        original.Finalmask = "";
        original.EchConfigList = null!;
        original.Fingerprint = "";

        var applied = On(original, CfDialModePreset.ModeIpv4Decoy);
        await applied.Address.Should().BeEqualTo("188.114.99.0");
        await applied.Fingerprint.Should().BeEqualTo("chrome");

        var restored = Off(applied);
        await (restored.Address == null).Should().BeTrue();
        await (restored.DialMode == null).Should().BeTrue();
        await restored.Finalmask.Should().BeEqualTo("");
        await (restored.EchConfigList == null).Should().BeTrue();
        await restored.Fingerprint.Should().BeEqualTo("");
        await Five(restored).Should().BeEqualTo(Five(original));
    }

    [Test]
    public async Task OffToMode2_AppliesCloudflareIpv6AndOobWhileKeepingTheOtherThreeFields()
    {
        var original = Profile();
        var applied = On(original, CfDialModePreset.ModeIpv6Oob);

        await applied.Address.Should().BeEqualTo(CfDialModePreset.DefaultIpv6);
        await CfDialModePreset.IsValidIpv6(applied.Address).Should().BeTrue();
        await applied.DialMode.Should().BeEqualTo("oob.0");
        await applied.Finalmask.Should().BeEqualTo(original.Finalmask);
        await applied.EchConfigList.Should().BeEqualTo(original.EchConfigList);
        await applied.Fingerprint.Should().BeEqualTo(original.Fingerprint);
        await applied.CfDialModeMode.Should().BeEqualTo(CfDialModePreset.ModeIpv6Oob);
        await applied.CfDialModeIpv6.Should().BeNull();
    }

    [Test]
    public async Task TheDefaultIpv6_IsAValidCloudflareProxyLiteral()
    {
        var defaultValue = CfDialModePreset.DefaultIpv6;
        await CfDialModePreset.IsValidIpv6(defaultValue).Should().BeTrue();
        await (defaultValue.StartsWith("2606:4700:") || defaultValue.StartsWith("2a06:98c1:")).Should().BeTrue();
    }

    [Test]
    public async Task Mode2_UsesCustomIpv6WithOrWithoutBrackets()
    {
        var original = Profile();
        var plain = On(original, CfDialModePreset.ModeIpv6Oob, "2a06:98c1:3120::");
        await plain.Address.Should().BeEqualTo("2a06:98c1:3120::");
        await plain.CfDialModeIpv6.Should().BeEqualTo("2a06:98c1:3120::");
        await plain.DialMode.Should().BeEqualTo("oob.0");

        var bracketed = On(original, CfDialModePreset.ModeIpv6Oob, " [2a06:98c1:3120::3] ");
        await bracketed.Address.Should().BeEqualTo("2a06:98c1:3120::3");
        await bracketed.CfDialModeIpv6.Should().BeEqualTo("2a06:98c1:3120::3");

        await On(original, CfDialModePreset.ModeIpv6Oob, "").Address
            .Should().BeEqualTo(CfDialModePreset.DefaultIpv6);
        await On(original, CfDialModePreset.ModeIpv6Oob, "not-an-ip").Address
            .Should().BeEqualTo(CfDialModePreset.DefaultIpv6);
    }

    [Test]
    public async Task Mode1ToMode2ToOff_RestoresTheTrueOriginalSnapshot()
    {
        var original = Profile();
        var mode1 = On(original, CfDialModePreset.ModeIpv4Decoy);
        await mode1.Finalmask.Should().BeEqualTo("");
        await mode1.EchConfigList.Should().BeEqualTo("");
        await mode1.Fingerprint.Should().BeEqualTo("chrome");

        var mode2 = On(mode1, CfDialModePreset.ModeIpv6Oob);
        await mode2.Finalmask.Should().BeEqualTo(original.Finalmask);
        await mode2.EchConfigList.Should().BeEqualTo(original.EchConfigList);
        await mode2.Fingerprint.Should().BeEqualTo(original.Fingerprint);
        await mode2.DialMode.Should().BeEqualTo("oob.0");
        await mode2.Address.Should().BeEqualTo(CfDialModePreset.DefaultIpv6);
        await CfDialModePreset.GetOriginal(mode2)!.Should().BeEqualTo(Five(original));
        await CfDialModePreset.GetOriginal(mode2)!.DialMode.Should().BeEqualTo(original.DialMode);

        var restored = Off(mode2);
        await CfDialModePreset.AreEquivalent(original, restored).Should().BeTrue();
    }

    [Test]
    public async Task SwitchingBackToMode1FromMode2_AppliesTheExactMode1ValuesAgain()
    {
        var original = Profile();
        var mode2 = On(original, CfDialModePreset.ModeIpv6Oob);
        var mode1 = On(mode2, CfDialModePreset.ModeIpv4Decoy);

        await mode1.Address.Should().BeEqualTo("188.114.99.0");
        await mode1.DialMode.Should().BeEqualTo("Decoy222.auto.chatgpt.com");
        await mode1.Finalmask.Should().BeEqualTo("");
        await mode1.EchConfigList.Should().BeEqualTo("");
        await mode1.Fingerprint.Should().BeEqualTo("chrome");
        await CfDialModePreset.GetOriginal(mode1)!.Should().BeEqualTo(Five(original));
        await CfDialModePreset.AreEquivalent(original, Off(mode1)).Should().BeTrue();
    }

    [Test]
    public async Task CustomIPv6Validation_RejectsInvalidStrings()
    {
        string?[] invalid =
        [
            null, "", "   ", "not-an-ip", "1.2.3.4", "2606:4700:::1", "2606:4700:3030::6815:1001::1",
            "gggg::1", "2606:4700:3030:6815:1001", "2606:4700:3030:6815:1001:1:1:1:1",
            "[2606:4700:3030::6815:1001", "2606:4700:3030::6815:1001]", "fe80::1%eth0",
            ":1", "1:", "::ffff:999.1.1.1",
        ];
        foreach (var raw in invalid)
        {
            await CfDialModePreset.IsValidIpv6(raw).Should().BeFalse();
            await (CfDialModePreset.NormalizeIpv6(raw) == null).Should().BeTrue();
        }
    }

    [Test]
    public async Task CustomIPv6Validation_AcceptsValidLiteralsWithOrWithoutBrackets()
    {
        (string Raw, string Expected)[] valid =
        [
            ("2606:4700:3030::6815:1001", "2606:4700:3030::6815:1001"),
            ("[2606:4700:3030::6815:1001]", "2606:4700:3030::6815:1001"),
            (" 2a06:98c1:3120:: ", "2a06:98c1:3120::"),
            ("::1", "::1"),
            ("2606:4700:4700:0:0:0:0:1111", "2606:4700:4700:0:0:0:0:1111"),
            ("::ffff:104.16.1.1", "::ffff:104.16.1.1"),
        ];
        foreach (var (raw, expected) in valid)
        {
            await CfDialModePreset.IsValidIpv6(raw).Should().BeTrue();
            await CfDialModePreset.NormalizeIpv6(raw).Should().BeEqualTo(expected);
        }
        await CfDialModePreset.ResolvedIpv6("[2a06:98c1:3120::]").Should().BeEqualTo("2a06:98c1:3120::");
        await CfDialModePreset.ResolvedIpv6(null).Should().BeEqualTo(CfDialModePreset.DefaultIpv6);
        await CfDialModePreset.ResolvedIpv6("nope").Should().BeEqualTo(CfDialModePreset.DefaultIpv6);
    }

    [Test]
    public async Task CustomIpv4AndDomain_AreEditableAndValidated()
    {
        var original = Profile();
        var custom = On(original, CfDialModePreset.ModeIpv4Decoy, ipv4: " 104.16.1.1 ", domain: " Example.COM ");
        await custom.Address.Should().BeEqualTo("104.16.1.1");
        await custom.DialMode.Should().BeEqualTo("Decoy222.auto.Example.COM");
        await custom.CfDialModeIpv4.Should().BeEqualTo("104.16.1.1");
        await custom.CfDialModeDomain.Should().BeEqualTo("Example.COM");

        // Invalid values fall back to the defaults (the dialog rejects them before saving).
        await CfDialModePreset.NormalizeIpv4("1.2.3").Should().BeNull();
        await CfDialModePreset.NormalizeIpv4("01.2.3.4").Should().BeNull();
        await CfDialModePreset.NormalizeIpv4("256.1.1.1").Should().BeNull();
        await CfDialModePreset.NormalizeDecoyDomain("bad domain").Should().BeNull();
        await CfDialModePreset.NormalizeDecoyDomain("single").Should().BeNull();
        await CfDialModePreset.NormalizeDecoyDomain("-bad.com").Should().BeNull();
        await CfDialModePreset.NormalizeDecoyDomain("123.456").Should().BeNull();
        await On(original, CfDialModePreset.ModeIpv4Decoy, ipv4: "bad", domain: "bad").Address
            .Should().BeEqualTo(CfDialModePreset.Ipv4DecoyServer);
        await On(original, CfDialModePreset.ModeIpv4Decoy, ipv4: "bad", domain: "bad").DialMode
            .Should().BeEqualTo("Decoy222.auto.chatgpt.com");
    }

    [Test]
    public async Task IneligibleProfileTypes_AreSafelySkipped()
    {
        EConfigType[] ineligible =
        [
            EConfigType.Custom, EConfigType.Outbound, EConfigType.PolicyGroup, EConfigType.ProxyChain,
            EConfigType.WireGuard, EConfigType.Hysteria2, EConfigType.MASQUE, EConfigType.Aether,
        ];
        foreach (var type in ineligible)
        {
            var p = Profile(type);
            await CfDialModePreset.IsEligible(p).Should().BeFalse();
            var outcome = CfDialModePreset.SetProfile(p, true, CfDialModePreset.ModeIpv4Decoy);
            await outcome.Skipped.Should().BeTrue();
            await ReferenceEquals(outcome.Profile, p).Should().BeTrue();
            await outcome.SkipReason.Should().BeEqualTo(CfDialModePreset.SkipNotEligible);
        }
        EConfigType[] eligible =
        [
            EConfigType.VLESS, EConfigType.VMess, EConfigType.Trojan,
            EConfigType.Shadowsocks, EConfigType.SOCKS, EConfigType.HTTP,
        ];
        foreach (var type in eligible)
        {
            var p = Profile(type);
            await CfDialModePreset.IsEligible(p).Should().BeTrue();
            await CfDialModePreset.SetProfile(p, true, CfDialModePreset.ModeIpv4Decoy).Skipped.Should().BeFalse();
        }
    }

    [Test]
    public async Task SubscriptionOn_AppliesToEligibleProfilesAndSkipsIneligibleOnes()
    {
        var a = Profile(EConfigType.VLESS, remarks: "a");
        var b = Profile(EConfigType.VMess, remarks: "b");
        var custom = Profile(EConfigType.Custom, remarks: "custom");
        var group = Profile(EConfigType.PolicyGroup, remarks: "group");
        var wg = Profile(EConfigType.WireGuard, remarks: "wg");
        var trojan = Profile(EConfigType.Trojan, remarks: "trojan");
        var before = new Dictionary<string, ProfileItem>
        {
            ["a"] = a, ["b"] = b, ["custom"] = custom, ["group"] = group, ["wg"] = wg, ["trojan"] = trojan,
        };

        var outcome = CfDialModePreset.ApplyToSubscriptionProfiles(before, true, CfDialModePreset.ModeIpv4Decoy);
        await outcome.Applied.Should().BeEqualTo(3);
        await outcome.Skipped.Should().BeEqualTo(3);
        await outcome.Restored.Should().BeEqualTo(0);
        await outcome.ChangedGuids.SetEquals(["a", "b", "trojan"]).Should().BeTrue();

        foreach (var guid in new[] { "a", "b", "trojan" })
        {
            var p = outcome.Profiles[guid];
            await p.Address.Should().BeEqualTo("188.114.99.0");
            await p.DialMode.Should().BeEqualTo("Decoy222.auto.chatgpt.com");
            await p.Finalmask.Should().BeEqualTo("");
            await p.EchConfigList.Should().BeEqualTo("");
            await p.Fingerprint.Should().BeEqualTo("chrome");
            await p.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceSubscription);
            await CfDialModePreset.GetOriginal(p)!.Should().BeEqualTo(Five(before[guid]));
        }
        foreach (var guid in new[] { "custom", "group", "wg" })
        {
            await ReferenceEquals(outcome.Profiles[guid], before[guid]).Should().BeTrue();
        }
    }

    [Test]
    public async Task SubscriptionOn_DoesNotClobberAProfileWithItsOwnOverride()
    {
        var original = Profile();
        var ownMode2 = On(original, CfDialModePreset.ModeIpv6Oob, source: CfDialModePreset.SourceProfile);
        var outcome = CfDialModePreset.ApplyToSubscriptionProfiles(
            new Dictionary<string, ProfileItem> { ["g"] = ownMode2 },
            enabled: true, mode: CfDialModePreset.ModeIpv4Decoy);

        await outcome.Applied.Should().BeEqualTo(0);
        await outcome.Skipped.Should().BeEqualTo(1);
        await ReferenceEquals(outcome.Profiles["g"], ownMode2).Should().BeTrue();
        await CfDialModePreset.GetOriginal(outcome.Profiles["g"])!.Should().BeEqualTo(Five(original));
    }

    [Test]
    public async Task ProfileTurnedOnOverSubscriptionPreset_KeepsTheTrueOriginalSnapshot()
    {
        var original = Profile();
        var viaSub = On(original, CfDialModePreset.ModeIpv4Decoy, source: CfDialModePreset.SourceSubscription);
        var switched = On(viaSub, CfDialModePreset.ModeIpv6Oob, "2a06:98c1:3120::", source: CfDialModePreset.SourceProfile);

        await switched.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceProfile);
        await switched.CfDialModeMode.Should().BeEqualTo(CfDialModePreset.ModeIpv6Oob);
        await switched.Address.Should().BeEqualTo("2a06:98c1:3120::");
        await CfDialModePreset.GetOriginal(switched)!.Should().BeEqualTo(Five(original));
        await CfDialModePreset.AreEquivalent(original, Off(switched)).Should().BeTrue();
    }

    [Test]
    public async Task SubscriptionModeChange_UpdatesSubscriptionSourcedProfilesWithoutClobberingOverrides()
    {
        var original1 = Profile(remarks: "sub-sourced");
        var original2 = Profile(remarks: "profile-sourced");
        var viaSub = On(original1, CfDialModePreset.ModeIpv4Decoy, source: CfDialModePreset.SourceSubscription);
        var viaProfile = On(original2, CfDialModePreset.ModeIpv4Decoy, source: CfDialModePreset.SourceProfile);

        var outcome = CfDialModePreset.ApplyToSubscriptionProfiles(
            new Dictionary<string, ProfileItem> { ["p1"] = viaSub, ["p2"] = viaProfile },
            enabled: true, mode: CfDialModePreset.ModeIpv6Oob, ipv6: "2a06:98c1:3120::");
        await outcome.Applied.Should().BeEqualTo(1);
        await outcome.Skipped.Should().BeEqualTo(1);
        await outcome.ChangedGuids.SetEquals(["p1"]).Should().BeTrue();

        var p1 = outcome.Profiles["p1"];
        await p1.Address.Should().BeEqualTo("2a06:98c1:3120::");
        await p1.DialMode.Should().BeEqualTo("oob.0");
        await p1.Finalmask.Should().BeEqualTo(original1.Finalmask);
        await p1.EchConfigList.Should().BeEqualTo(original1.EchConfigList);
        await p1.Fingerprint.Should().BeEqualTo(original1.Fingerprint);
        await p1.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceSubscription);
        await CfDialModePreset.GetOriginal(p1)!.Should().BeEqualTo(Five(original1));

        await ReferenceEquals(outcome.Profiles["p2"], viaProfile).Should().BeTrue();
        await outcome.Profiles["p2"].CfDialModeMode.Should().BeEqualTo(CfDialModePreset.ModeIpv4Decoy);
        await outcome.Profiles["p2"].CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceProfile);
    }

    [Test]
    public async Task SubscriptionOff_RestoresAllSubscriptionSourcedProfilesAndKeepsOverrides()
    {
        var original1 = Profile(server: "one.example.com", remarks: "one");
        var original2 = Profile(server: "two.example.com", remarks: "two");
        var original3 = Profile(server: "three.example.com", remarks: "three");
        var p1 = On(original1, CfDialModePreset.ModeIpv4Decoy, source: CfDialModePreset.SourceSubscription);
        var p2 = On(original2, CfDialModePreset.ModeIpv6Oob, "2a06:98c1:3120::", source: CfDialModePreset.SourceSubscription);
        var own = On(original3, CfDialModePreset.ModeIpv4Decoy, source: CfDialModePreset.SourceProfile);

        var outcome = CfDialModePreset.ApplyToSubscriptionProfiles(
            new Dictionary<string, ProfileItem> { ["p1"] = p1, ["p2"] = p2, ["own"] = own }, enabled: false);
        await outcome.Applied.Should().BeEqualTo(0);
        await outcome.Restored.Should().BeEqualTo(2);
        await outcome.Skipped.Should().BeEqualTo(1);
        await outcome.ChangedGuids.SetEquals(["p1", "p2"]).Should().BeTrue();
        await CfDialModePreset.AreEquivalent(original1, outcome.Profiles["p1"]).Should().BeTrue();
        await CfDialModePreset.AreEquivalent(original2, outcome.Profiles["p2"]).Should().BeTrue();
        await ReferenceEquals(outcome.Profiles["own"], own).Should().BeTrue();
        await outcome.Profiles["p1"].CfDialModeHasOriginal.Should().BeFalse();
        await outcome.Profiles["p2"].CfDialModeHasOriginal.Should().BeFalse();
    }

    [Test]
    public async Task RefreshWithSubscriptionPresetOn_SavesFreshValuesAsNewSnapshot()
    {
        var oldFetch = Profile(server: "old.example.com", remarks: "node");
        oldFetch.DialMode = "old.dial";
        oldFetch.Finalmask = "OLD_MASK";
        oldFetch.EchConfigList = "OLD_ECH";
        oldFetch.Fingerprint = "firefox";
        var freshFetch = Profile(server: "new.example.com", remarks: "node");
        freshFetch.DialMode = "new.dial";
        freshFetch.Finalmask = "NEW_MASK";
        freshFetch.EchConfigList = "NEW_ECH";
        freshFetch.Fingerprint = "safari";
        var current = On(oldFetch, CfDialModePreset.ModeIpv4Decoy, source: CfDialModePreset.SourceSubscription);

        var refreshed = CfDialModePreset.RefreshProfile(current, freshFetch, true,
            CfDialModePreset.ModeIpv4Decoy);

        await refreshed.Address.Should().BeEqualTo("188.114.99.0");
        await refreshed.DialMode.Should().BeEqualTo("Decoy222.auto.chatgpt.com");
        await refreshed.Finalmask.Should().BeEqualTo("");
        await refreshed.EchConfigList.Should().BeEqualTo("");
        await refreshed.Fingerprint.Should().BeEqualTo("chrome");
        await refreshed.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceSubscription);
        await CfDialModePreset.GetOriginal(refreshed)!.Address.Should().BeEqualTo("new.example.com");
        await CfDialModePreset.GetOriginal(refreshed)!.DialMode.Should().BeEqualTo("new.dial");
        await CfDialModePreset.GetOriginal(refreshed)!.Finalmask.Should().BeEqualTo("NEW_MASK");
        await CfDialModePreset.GetOriginal(refreshed)!.EchConfigList.Should().BeEqualTo("NEW_ECH");
        await CfDialModePreset.GetOriginal(refreshed)!.Fingerprint.Should().BeEqualTo("safari");
        await refreshed.Remarks.Should().BeEqualTo("node");

        var restored = CfDialModePreset.ApplyToSubscriptionProfiles(
            new Dictionary<string, ProfileItem> { ["g"] = refreshed }, enabled: false).Profiles["g"];
        await CfDialModePreset.SnapshotOf(restored).Should().BeEqualTo(CfDialModePreset.SnapshotOf(freshFetch));
        await restored.CfDialModeEnabled.Should().BeFalse();
        await restored.CfDialModeHasOriginal.Should().BeFalse();
    }

    [Test]
    public async Task RefreshWithSubscriptionPresetInMode2_KeepsTheFreshFinalMaskEchAndFingerprint()
    {
        var oldFetch = Profile(server: "old.example.com");
        var freshFetch = Profile(server: "new.example.com");
        freshFetch.DialMode = "new.dial";
        freshFetch.Finalmask = "NEW_MASK";
        freshFetch.EchConfigList = "NEW_ECH";
        freshFetch.Fingerprint = "safari";
        var current = On(oldFetch, CfDialModePreset.ModeIpv6Oob, "2a06:98c1:3120::", source: CfDialModePreset.SourceSubscription);

        var refreshed = CfDialModePreset.RefreshProfile(current, freshFetch, true,
            CfDialModePreset.ModeIpv6Oob, "2a06:98c1:3120::");
        await refreshed.Address.Should().BeEqualTo("2a06:98c1:3120::");
        await refreshed.DialMode.Should().BeEqualTo("oob.0");
        await refreshed.Finalmask.Should().BeEqualTo("NEW_MASK");
        await refreshed.EchConfigList.Should().BeEqualTo("NEW_ECH");
        await refreshed.Fingerprint.Should().BeEqualTo("safari");
        await CfDialModePreset.GetOriginal(refreshed)!.Should().BeEqualTo(CfDialModePreset.SnapshotOf(freshFetch));

        var restored = CfDialModePreset.ApplyToSubscriptionProfiles(
            new Dictionary<string, ProfileItem> { ["g"] = refreshed }, enabled: false).Profiles["g"];
        await CfDialModePreset.SnapshotOf(restored).Should().BeEqualTo(CfDialModePreset.SnapshotOf(freshFetch));
    }

    [Test]
    public async Task Refresh_PreservesExplicitPerConfigOverrideWithTheFreshSnapshot()
    {
        var oldFetch = Profile(server: "old.example.com");
        oldFetch.Finalmask = "OLD_MASK";
        oldFetch.Fingerprint = "firefox";
        var freshFetch = Profile(server: "new.example.com");
        freshFetch.DialMode = "new.dial";
        freshFetch.Finalmask = "NEW_MASK";
        freshFetch.EchConfigList = "NEW_ECH";
        freshFetch.Fingerprint = "safari";
        var current = On(oldFetch, CfDialModePreset.ModeIpv6Oob, "2a06:98c1:3120::", source: CfDialModePreset.SourceProfile);

        var refreshed = CfDialModePreset.RefreshProfile(current, freshFetch, true,
            CfDialModePreset.ModeIpv4Decoy);
        await refreshed.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceProfile);
        await refreshed.CfDialModeMode.Should().BeEqualTo(CfDialModePreset.ModeIpv6Oob);
        await refreshed.Address.Should().BeEqualTo("2a06:98c1:3120::");
        await refreshed.DialMode.Should().BeEqualTo("oob.0");
        await refreshed.Finalmask.Should().BeEqualTo("NEW_MASK");
        await refreshed.EchConfigList.Should().BeEqualTo("NEW_ECH");
        await refreshed.Fingerprint.Should().BeEqualTo("safari");
        await CfDialModePreset.GetOriginal(refreshed)!.Should().BeEqualTo(CfDialModePreset.SnapshotOf(freshFetch));

        var restored = Off(refreshed);
        await CfDialModePreset.SnapshotOf(restored).Should().BeEqualTo(CfDialModePreset.SnapshotOf(freshFetch));
        await restored.CfDialModeEnabled.Should().BeFalse();
        await restored.CfDialModeSource.Should().BeNull();
    }

    [Test]
    public async Task Refresh_LeavesProfilesUntouchedWhenThePresetIsOff()
    {
        var freshFetch = Profile(server: "new.example.com");
        freshFetch.DialMode = "new.dial";
        freshFetch.Finalmask = "NEW_MASK";
        var refreshed = CfDialModePreset.RefreshProfile(new ProfileItem(), freshFetch, false);
        await ReferenceEquals(refreshed, freshFetch).Should().BeTrue();
        await refreshed.Address.Should().BeEqualTo("new.example.com");
        await refreshed.DialMode.Should().BeEqualTo("new.dial");
        await refreshed.Finalmask.Should().BeEqualTo("NEW_MASK");
    }

    [Test]
    public async Task Refresh_AppliesSubscriptionPresetToNewEligibleProfiles()
    {
        var fresh = Profile(server: "fresh.example.com");
        var refreshed = CfDialModePreset.RefreshProfile(new ProfileItem(), fresh, true,
            CfDialModePreset.ModeIpv4Decoy);
        await refreshed.Address.Should().BeEqualTo("188.114.99.0");
        await refreshed.DialMode.Should().BeEqualTo("Decoy222.auto.chatgpt.com");
        await refreshed.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceSubscription);
        await CfDialModePreset.GetOriginal(refreshed)!.Address.Should().BeEqualTo("fresh.example.com");
    }
}
