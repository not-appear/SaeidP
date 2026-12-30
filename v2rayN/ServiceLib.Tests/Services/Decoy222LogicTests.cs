namespace ServiceLib.Tests.Services;

// SaeidP S28: Decoy222 detection — DialMode field, Custom config file
// content, and the generated-config scan behind the Reload guard.
// Platform gating is not asserted with fixed values here: the test host may
// be Linux (Decoy222 supported by Xray, and IsUnsupportedPlatform macOS-only
// since Sp5), so the tests compare against the platform predicates.
public class Decoy222LogicTests
{
    [Test]
    public async Task DialModeDetection()
    {
        await Decoy222Logic.IsDecoy222DialMode("Decoy222.auto.chatgpt.com").Should().BeTrue();
        await Decoy222Logic.IsDecoy222DialMode("decoy222.example.com").Should().BeTrue();
        await Decoy222Logic.IsDecoy222DialMode("  Decoy222.auto.chatgpt.com ").Should().BeTrue();
        await Decoy222Logic.IsDecoy222DialMode("oob.0").Should().BeFalse();
        await Decoy222Logic.IsDecoy222DialMode("ttl.10").Should().BeFalse();
        await Decoy222Logic.IsDecoy222DialMode(string.Empty).Should().BeFalse();
        await Decoy222Logic.IsDecoy222DialMode(null).Should().BeFalse();
    }

    [Test]
    public async Task ProfileDetection_FieldAndCustomFile()
    {
        var field = new ProfileItem
        {
            ConfigType = EConfigType.VLESS,
            Address = "188.114.99.0",
            Port = 443,
            DialMode = "Decoy222.auto.chatgpt.com",
        };
        await Decoy222Logic.ProfileUsesDecoy222(field).Should().BeTrue();

        var plain = new ProfileItem
        {
            ConfigType = EConfigType.VLESS,
            Address = "example.com",
            Port = 443,
            DialMode = "oob.0",
        };
        await Decoy222Logic.ProfileUsesDecoy222(plain).Should().BeFalse();
        await Decoy222Logic.ProfileUsesDecoy222(null).Should().BeFalse();

        var path = Path.Combine(Path.GetTempPath(),
            "saeidp-decoy-test-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await File.WriteAllTextAsync(path,
                """{"outbounds":[{"streamSettings":{"sockopt":{"dialMode":"Decoy222.auto.chatgpt.com"}}}]}""");
            var custom = new ProfileItem { ConfigType = EConfigType.Custom, Address = path };
            await Decoy222Logic.ProfileUsesDecoy222(custom).Should().BeTrue();

            await File.WriteAllTextAsync(path, """{"outbounds":[]}""");
            // Same length class but new write time: cache must not stick.
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            await Decoy222Logic.ProfileUsesDecoy222(custom).Should().BeFalse();
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Test]
    public async Task ContextScan_FindsGroupChildOffender()
    {
        if (!Decoy222Logic.IsUnsupportedPlatform())
        {
            // Linux/Windows test host: Decoy222 is supported by Xray, guard stays off.
            await Decoy222Logic.FindUnsupportedInContext(new CoreConfigContext
            {
                Node = new ProfileItem { DialMode = "Decoy222.auto.chatgpt.com" },
                RunCoreType = ECoreType.Xray,
            }).Should().BeNull();
            return;
        }

        var child = new ProfileItem
        {
            IndexId = "child-1",
            Remarks = "decoy-child",
            ConfigType = EConfigType.VLESS,
            DialMode = "Decoy222.auto.chatgpt.com",
        };
        var context = new CoreConfigContext
        {
            Node = new ProfileItem { IndexId = "group-1", Remarks = "group", ConfigType = EConfigType.PolicyGroup },
            RunCoreType = ECoreType.Xray,
            AllProxiesMap = new Dictionary<string, ProfileItem> { [child.IndexId] = child },
        };
        var offender = Decoy222Logic.FindUnsupportedInContext(context);
        await (offender != null).Should().BeTrue();
        await offender!.Remarks.Should().BeEqualTo("decoy-child");

        var clean = new CoreConfigContext
        {
            Node = new ProfileItem { IndexId = "n1", Remarks = "plain", DialMode = "oob.0" },
            RunCoreType = ECoreType.Xray,
        };
        await Decoy222Logic.FindUnsupportedInContext(clean).Should().BeNull();
        await Decoy222Logic.FindUnsupportedInContext(null).Should().BeNull();
    }

    [Test]
    public async Task UnsupportedMessage_IsClearEnglish()
    {
        var message = Decoy222Logic.UnsupportedMessage("my-node");
        await message.Contains("my-node").Should().BeTrue();
        await message.Contains("macOS").Should().BeTrue();
        await message.Contains("running core was left untouched").Should().BeTrue();
    }

    // SaeidP Sp5: Xray v26.12.27 runs dialMode Decoy222 on Linux, Android and
    // Windows; the "unsupported here" guard is macOS-only.
    [Test]
    public async Task UnsupportedPlatform_IsMacOsOnly()
    {
        await Decoy222Logic.IsUnsupportedPlatform().Should().BeEqualTo(OperatingSystem.IsMacOS());
        await Decoy222Logic.IsUnsupportedPlatform().Should().BeFalse();
        var standard = new ProfileItem
        {
            ConfigType = EConfigType.VLESS,
            Address = "188.114.99.0",
            Port = 443,
            Network = "ws",
            StreamSecurity = "tls",
            DialMode = "Decoy222.auto.chatgpt.com",
        };
        await Decoy222Logic.IsUnsupportedHere(standard).Should().BeEqualTo(OperatingSystem.IsMacOS());
    }

    // SaeidP Sp5: sing-box tls.spoof (WinDivert) is used strictly in proxy mode
    // as administrator on Windows; every other case leaves the profile to Xray
    // (streamSettings.sockopt.dialMode unchanged, like upstream PattN).
    [Test]
    public async Task SingboxSpoof_OnlyWindowsProxyModeAdministrator()
    {
        await Decoy222Logic.UseSingboxSpoof(isWindows: true, tunEnabled: false, isAdministrator: true)
            .Should().BeTrue();
        await Decoy222Logic.UseSingboxSpoof(isWindows: true, tunEnabled: true, isAdministrator: true)
            .Should().BeFalse();
        await Decoy222Logic.UseSingboxSpoof(isWindows: true, tunEnabled: false, isAdministrator: false)
            .Should().BeFalse();
        await Decoy222Logic.UseSingboxSpoof(isWindows: true, tunEnabled: true, isAdministrator: false)
            .Should().BeFalse();
        await Decoy222Logic.UseSingboxSpoof(isWindows: false, tunEnabled: false, isAdministrator: true)
            .Should().BeFalse();
        await Decoy222Logic.UseSingboxSpoof(isWindows: false, tunEnabled: true, isAdministrator: true)
            .Should().BeFalse();
    }

    // The safety rule: WinDivert (sing-box tls.spoof) and TUN must never be
    // emitted together — whenever the sing-box route is chosen, TUN is off;
    // with TUN on the route is Xray (which handles Decoy222 itself) or refused.
    [Test]
    public async Task SingboxSpoof_IsNeverChosenWithTunOn()
    {
        foreach (var isWindows in new[] { false, true })
        {
            foreach (var isAdministrator in new[] { false, true })
            {
                var chosen = Decoy222Logic.UseSingboxSpoof(isWindows, tunEnabled: true, isAdministrator);
                await chosen.Should().BeFalse();
            }
        }
    }

    [Test]
    public async Task UseSingboxSpoof_ConfigOverload_ReadsTunSwitch()
    {
        var config = new Config { TunModeItem = new TunModeItem() };
        await Decoy222Logic.UseSingboxSpoof(config, isAdministrator: true)
            .Should().BeEqualTo(OperatingSystem.IsWindows());
        config.TunModeItem.EnableTun = true;
        await Decoy222Logic.UseSingboxSpoof(config, isAdministrator: true).Should().BeFalse();
    }

    // SaeidP S31: Windows SNI spoofing via sing-box tls.spoof.
    [Test]
    public async Task DecoySniParsing()
    {
        await Decoy222Logic.TryGetDecoySni("Decoy222.auto.chatgpt.com").Should().BeEqualTo("auto.chatgpt.com");
        await Decoy222Logic.TryGetDecoySni("decoy222.example.com").Should().BeEqualTo("example.com");
        await Decoy222Logic.TryGetDecoySni("Decoy222").Should().BeNull();
        await Decoy222Logic.TryGetDecoySni("Decoy222.not a host").Should().BeNull();
        await Decoy222Logic.TryGetDecoySni("oob.0").Should().BeNull();
        await Decoy222Logic.TryGetDecoySni(null).Should().BeNull();
    }

    [Test]
    public async Task Translatable_StandardOnly()
    {
        ProfileItem Make(EConfigType type, string network, string security) => new()
        {
            ConfigType = type, Address = "188.114.99.0", Port = 443,
            Network = network, StreamSecurity = security,
            DialMode = "Decoy222.auto.chatgpt.com",
        };
        await Decoy222Logic.IsTranslatable(Make(EConfigType.VLESS, "ws", "tls")).Should().BeTrue();
        await Decoy222Logic.IsTranslatable(Make(EConfigType.Trojan, "ws", "tls")).Should().BeTrue();
        await Decoy222Logic.IsTranslatable(Make(EConfigType.VLESS, "httpupgrade", "tls")).Should().BeTrue();
        await Decoy222Logic.IsTranslatable(Make(EConfigType.Custom, "ws", "tls")).Should().BeFalse();
        await Decoy222Logic.IsTranslatable(Make(EConfigType.VLESS, "xhttp", "tls")).Should().BeFalse();
        await Decoy222Logic.IsTranslatable(Make(EConfigType.VLESS, "ws", "reality")).Should().BeFalse();
        await Decoy222Logic.IsTranslatable(Make(EConfigType.VLESS, "ws", "")).Should().BeFalse();
        await Decoy222Logic.IsTranslatable(null).Should().BeFalse();
    }

    [Test]
    public async Task SpoofMessages_AreClearEnglish()
    {
        await Decoy222Logic.TunMessage("n").Contains("proxy mode only").Should().BeTrue();
        await Decoy222Logic.TunMessage("n").Contains("Turn TUN off").Should().BeTrue();
        await Decoy222Logic.AdminMessage("n").Contains("administrator").Should().BeTrue();
        await Decoy222Logic.SpoofMethod.Should().BeEqualTo("wrong-ack");
    }
}
