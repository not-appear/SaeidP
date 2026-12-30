using ServiceLib.Common;
using ServiceLib.Services.SaeidPgImport;
using static ServiceLib.Tests.Services.SaeidPgImport.SaeidPgImportTestData;

namespace ServiceLib.Tests.Services.SaeidPgImport;

/// <summary>
/// SaeidP Sp6: reading a SaeidPG Android backup (SaeidPG_*.zip), mapping its entities to
/// SaeidP's models, and the preview counts — all without touching the database.
/// </summary>
public class SaeidPgImportTests
{
    private static async Task<SaeidPgBackup> OpenOkAsync(byte[] zip, string? password = null)
    {
        var result = SaeidPgBackupReader.Open(zip, "SaeidPG_Backup_test.zip", password);
        await result.Status.Should().BeEqualTo(SaeidPgOpenStatus.Ok);
        return result.Backup!;
    }

    // ------------------------------------------------------------------ backup reader

    [Test]
    public async Task ReadsAPlainBackupZipIntoGroupsProfilesAndSections()
    {
        var rules = new List<SaeidPgRulesetJson>
        {
            new() { Id = "r1", Remarks = "Direct LAN", Ip = ["10.0.0.0/8"], OutboundTag = "direct", Enabled = true },
            new() { Id = "r2", Remarks = "Proxy rest", Port = "0-65535", OutboundTag = "proxy", Enabled = true },
        };
        var zip = BuildBackupZip(
        [
            new GroupSpec("sub-1", Subscription("Sub One", "https://example.com/sub1"), [
                new ProfileSpec("g1", Vless("VLESS One"), DelayMs: 123),
                new ProfileSpec("g2", Custom("Custom One"), CustomRawJson("c1")),
            ]),
            new GroupSpec("sub-2", Subscription("Sub Two", "https://example.com/sub2"), [
                new ProfileSpec("g3", AetherProfile("Aether Two")),
            ]),
            new GroupSpec(null, null, [
                new ProfileSpec("g4", Trojan("Trojan Ungrouped")),
            ]),
        ],
        iranMode: "iran",
        directLines: ["example.com", "regexp:^bad$", "1.2.3.4"],
        directEnabled: false,
        rules: rules);

        var backup = await OpenOkAsync(zip);

        await backup.WasEncrypted.Should().BeFalse();
        await backup.Groups.Count.Should().BeEqualTo(3);
        await backup.Groups[0].Name.Should().BeEqualTo("Sub One");
        await backup.Groups[0].Subscription!.Url.Should().BeEqualTo("https://example.com/sub1");
        await backup.Groups[0].Profiles.Select(t => t.Guid).ToList().Should().BeEquivalentTo(new List<string> { "g1", "g2" });
        // SERVER_RAW + SERVER_AFF
        await backup.Groups[0].Profiles[0].DelayMs.Should().BeEqualTo(123);
        await backup.Groups[0].Profiles[1].RawConfig.Should().BeEqualTo(CustomRawJson("c1"));
        await backup.Groups[1].Profiles.Single().Profile.ConfigType.Should().BeEqualTo("AETHER");
        // Ungrouped bucket
        await backup.Groups[2].IsUngrouped.Should().BeTrue();
        await backup.Groups[2].ScopeKey.Should().BeEqualTo(SaeidPgBackup.UngroupedKey);
        await backup.Groups[2].Profiles.Single().Guid.Should().BeEqualTo("g4");
        await backup.ProfileRowsFound.Should().BeEqualTo(4);

        // SETTING sections
        await backup.HasIranPresetMode.Should().BeTrue();
        await backup.IranPresetMode.Should().BeEqualTo("iran");
        await backup.HasDirectExceptions.Should().BeTrue();
        await backup.DirectExceptionsEnabled.Should().BeFalse();
        await backup.DirectExceptionLines.Should().BeEquivalentTo(new[] { "example.com", "regexp:^bad$", "1.2.3.4" });
        await backup.HasRoutingRules.Should().BeTrue();
        await backup.RoutingRules.Count.Should().BeEqualTo(2);
        await backup.RoutingRules[1].Port.Should().BeEqualTo("0-65535");
    }

    [Test]
    public async Task EncryptedBackupAsksForPasswordAndDecryptsWithTheRightOne()
    {
        var zip = BuildBackupZip([new GroupSpec("sub-1", Subscription("Sub", "https://example.com/s"), [new ProfileSpec("g1", Vless())])]);
        var encrypted = BackupCrypto.Encrypt(zip, "phone pass", 1000);

        var noPassword = SaeidPgBackupReader.Open(encrypted, "SaeidPG_Backup_x.zip");
        await noPassword.Status.Should().BeEqualTo(SaeidPgOpenStatus.NeedsPassword);
        await noPassword.Backup.Should().BeNull();

        var wrong = SaeidPgBackupReader.Open(encrypted, "SaeidPG_Backup_x.zip", "nope");
        await wrong.Status.Should().BeEqualTo(SaeidPgOpenStatus.WrongPassword);
        await wrong.ErrorMessage!.Contains("Wrong backup password").Should().BeTrue();

        var good = SaeidPgBackupReader.Open(encrypted, "SaeidPG_Backup_x.zip", "phone pass");
        await good.Status.Should().BeEqualTo(SaeidPgOpenStatus.Ok);
        await good.Backup!.WasEncrypted.Should().BeTrue();
        await good.Backup.Groups.Single().Profiles.Single().Guid.Should().BeEqualTo("g1");
    }

    [Test]
    public async Task APlainFileThatIsNotAZipOrNotASaeidPgBackupIsRejectedWithAClearError()
    {
        var notZip = SaeidPgBackupReader.Open("hello world"u8.ToArray(), "x.zip");
        await notZip.Status.Should().BeEqualTo(SaeidPgOpenStatus.Error);
        await notZip.ErrorMessage!.Contains("not a ZIP").Should().BeTrue();

        var notSaeidPg = SaeidPgBackupReader.Open(Zip(("readme.txt", "hi"u8.ToArray())), "x.zip");
        await notSaeidPg.Status.Should().BeEqualTo(SaeidPgOpenStatus.Error);
        await notSaeidPg.ErrorMessage!.Contains("not a SaeidPG backup").Should().BeTrue();
    }

    [Test]
    public async Task ACorruptStoreIsReportedAndNothingIsParsed()
    {
        // MAIN is garbage: must surface a clear error, never an exception out of the reader.
        var zip = Zip(("MAIN", [1, 2, 3]), ("SUB", Store(("s", Str(Json(Subscription("Sub", "https://e.com/s")))))));
        var result = SaeidPgBackupReader.Open(zip, "x.zip");
        await result.Status.Should().BeEqualTo(SaeidPgOpenStatus.Error);
        await result.ErrorMessage!.Contains("MAIN").Should().BeTrue();
        await result.ErrorMessage.Contains("corrupt").Should().BeTrue();

        // A store whose header declares more data than the file holds (truncated MMA store).
        var truncated = Store(("a", Str("b")))[..6];
        var zip2 = Zip(("MAIN", truncated), ("SUB", Store()));
        var result2 = SaeidPgBackupReader.Open(zip2, "x.zip");
        await result2.Status.Should().BeEqualTo(SaeidPgOpenStatus.Error);
        await result2.ErrorMessage!.Contains("corrupt").Should().BeTrue();
    }

    [Test]
    public async Task AcceptsStoresInOneFolderAndIgnoresCrcFiles()
    {
        var main = Store(("SUB_IDS", Str("[\"sub-1\"]")), ("SUB_SERVERS_sub-1", Str("[\"g1\"]")));
        var sub = Store(("sub-1", Str(Json(Subscription("Wrapped", "https://example.com/w")))));
        var profiles = Store(("g1", Str(Json(Vless()))));
        var zip = Zip(
            ("backup/MAIN", main),
            ("backup/SUB", sub),
            ("backup/PROFILE_FULL_CONFIG", profiles),
            ("backup/MAIN.crc", [0, 1, 2, 3]),
            ("backup/SETTING.crc", [0, 1, 2, 3]));

        var backup = await OpenOkAsync(zip);
        await backup.Groups.Single().Name.Should().BeEqualTo("Wrapped");
        await backup.Groups.Single().Profiles.Single().Guid.Should().BeEqualTo("g1");
    }

    [Test]
    public async Task BrokenOptionalSettingsJsonOnlyAddsAWarning()
    {
        var zip = Zip(
            ("MAIN", Store(("SUB_IDS", Str("[\"sub-1\"]")), ("SUB_SERVERS_sub-1", Str("[\"g1\"]")))),
            ("SUB", Store(("sub-1", Str(Json(Subscription("Sub", "https://e.com/s")))))),
            ("PROFILE_FULL_CONFIG", Store(("g1", Str(Json(Vless()))))),
            ("SETTING", Store(("pref_routing_ruleset", Str("not json at all")), ("pref_iran_preset_mode", Str("weird")))));

        var backup = await OpenOkAsync(zip);
        await backup.HasRoutingRules.Should().BeFalse();
        await backup.HasIranPresetMode.Should().BeTrue();
        await backup.IranPresetMode.Should().BeEqualTo(SaeidPgBackup.IranModeOwn);
        await backup.Warnings.Count.Should().BeGreaterThan(0);
    }

    // ------------------------------------------------------------------ profile mapping

    [Test]
    public async Task MapsVlessWithTransportTlsAndDialMode()
    {
        var p = Vless();
        p.Flow = "xtls-rprx-vision";
        p.Network = "ws";
        p.Host = "cdn.example.com";
        p.Path = "/ws-path";
        p.Security = "tls";
        p.Sni = "sni.example.com";
        p.Alpn = "h2,http/1.1";
        p.FingerPrint = "chrome";
        p.Insecure = true;
        p.PublicKey = "pub-key";
        p.ShortId = "abcd";
        p.DialMode = "Decoy222.auto.chatgpt.com";
        p.TcpUserTimeout = 30000;
        p.TargetStrategy = "ForceIPv4";
        p.FinalMask = "{\"udp\":[{\"type\":\"salamander\"}]}";

        var mapped = SaeidPgImportMapper.MapProfile(Entry(p), "sub-1");
        await mapped.IsSkipped.Should().BeFalse();
        var item = mapped.Profile!;

        await item.ConfigType.Should().BeEqualTo(EConfigType.VLESS);
        await item.Remarks.Should().BeEqualTo("VLESS DE");
        await item.Address.Should().BeEqualTo("de.example.com");
        await item.Port.Should().BeEqualTo(443);
        await item.Password.Should().BeEqualTo("11111111-2222-3333-4444-555555555555");
        await item.Subid.Should().BeEqualTo("sub-1");
        await item.Network.Should().BeEqualTo("ws");
        await item.StreamSecurity.Should().BeEqualTo("tls");
        await item.Sni.Should().BeEqualTo("sni.example.com");
        await item.Alpn.Should().BeEqualTo("h2,http/1.1");
        await item.Fingerprint.Should().BeEqualTo("chrome");
        await item.AllowInsecure.Should().BeEqualTo("true");
        await item.PublicKey.Should().BeEqualTo("pub-key");
        await item.ShortId.Should().BeEqualTo("abcd");
        await item.DialMode.Should().BeEqualTo("Decoy222.auto.chatgpt.com");
        await item.TcpUserTimeout.Should().BeEqualTo(30000);
        await item.TargetStrategy.Should().BeEqualTo("ForceIPv4");
        await item.Finalmask.Contains("\"salamander\"").Should().BeTrue();

        await item.GetProtocolExtra().Flow.Should().BeEqualTo("xtls-rprx-vision");
        await item.GetProtocolExtra().VlessEncryption.Should().BeEqualTo("none");
        var transport = item.GetTransportExtra();
        await transport.Host.Should().BeEqualTo("cdn.example.com");
        await transport.Path.Should().BeEqualTo("/ws-path");
        await item.IsValid().Should().BeTrue();
    }

    [Test]
    public async Task MapsRawKcpXhttpGrpcAndXdriveTransports()
    {
        // raw + http header
        var raw = Vless();
        raw.Network = "tcp";
        raw.HeaderType = "http";
        raw.Host = "h.example.com";
        raw.Path = "/p";
        var rawMapped = SaeidPgImportMapper.MapProfile(Entry(raw), "s").Profile!;
        await rawMapped.Network.Should().BeEqualTo("raw");
        await rawMapped.GetTransportExtra().RawHeaderType.Should().BeEqualTo("http");
        await rawMapped.GetTransportExtra().Host.Should().BeEqualTo("h.example.com");

        // kcp
        var kcp = Vless();
        kcp.Network = "kcp";
        kcp.HeaderType = "wechat-video";
        kcp.Seed = "seed-1";
        kcp.KcpMtu = 1350;
        var kcpMapped = SaeidPgImportMapper.MapProfile(Entry(kcp), "s").Profile!;
        await kcpMapped.Network.Should().BeEqualTo("kcp");
        await kcpMapped.GetTransportExtra().KcpHeaderType.Should().BeEqualTo("wechat-video");
        await kcpMapped.GetTransportExtra().KcpSeed.Should().BeEqualTo("seed-1");
        await kcpMapped.GetTransportExtra().KcpMtu.Should().BeEqualTo(1350);

        // xhttp
        var xhttp = Vless();
        xhttp.Network = "xhttp";
        xhttp.Host = "x.example.com";
        xhttp.Path = "/x";
        xhttp.XhttpMode = "auto";
        xhttp.XhttpExtra = "{\"xmux\":{\"maxConcurrency\":\"16\"}}";
        var xhttpMapped = SaeidPgImportMapper.MapProfile(Entry(xhttp), "s").Profile!;
        await xhttpMapped.Network.Should().BeEqualTo("xhttp");
        await xhttpMapped.GetTransportExtra().XhttpMode.Should().BeEqualTo("auto");
        await xhttpMapped.GetTransportExtra().XhttpExtra!.Contains("maxConcurrency").Should().BeTrue();

        // grpc
        var grpc = Vless();
        grpc.Network = "grpc";
        grpc.ServiceName = "svc";
        grpc.Authority = "auth.example.com";
        grpc.Mode = "multi";
        var grpcMapped = SaeidPgImportMapper.MapProfile(Entry(grpc), "s").Profile!;
        await grpcMapped.Network.Should().BeEqualTo("grpc");
        await grpcMapped.GetTransportExtra().GrpcServiceName.Should().BeEqualTo("svc");
        await grpcMapped.GetTransportExtra().GrpcAuthority.Should().BeEqualTo("auth.example.com");
        await grpcMapped.GetTransportExtra().GrpcMode.Should().BeEqualTo("multi");

        // xdrive
        var xdrive = Vless();
        xdrive.Network = "xdrive";
        xdrive.XdriveService = "google-drive";
        xdrive.XdriveSecrets = "{\"token\":\"x\"}";
        var xdriveMapped = SaeidPgImportMapper.MapProfile(Entry(xdrive), "s").Profile!;
        await xdriveMapped.Network.Should().BeEqualTo("xdrive");
        await xdriveMapped.GetTransportExtra().XdriveService.Should().BeEqualTo("google-drive");
    }

    [Test]
    public async Task MapsEachProtocolsOwnFields()
    {
        var vmess = SaeidPgImportMapper.MapProfile(Entry(Vmess()), "s").Profile!;
        await vmess.ConfigType.Should().BeEqualTo(EConfigType.VMess);
        await vmess.GetProtocolExtra().VmessSecurity.Should().BeEqualTo("aes-128-gcm");
        await vmess.GetProtocolExtra().AlterId.Should().BeEqualTo("0");

        var ss = SaeidPgImportMapper.MapProfile(Entry(Shadowsocks()), "s").Profile!;
        await ss.ConfigType.Should().BeEqualTo(EConfigType.Shadowsocks);
        await ss.GetProtocolExtra().SsMethod.Should().BeEqualTo("aes-256-gcm");
        await ss.Port.Should().BeEqualTo(8388);

        var trojan = Trojan();
        trojan.Flow = "xtls-rprx-vision";
        var trojanMapped = SaeidPgImportMapper.MapProfile(Entry(trojan), "s").Profile!;
        await trojanMapped.ConfigType.Should().BeEqualTo(EConfigType.Trojan);
        await trojanMapped.StreamSecurity.Should().BeEqualTo("tls"); // AddTrojanServer default
        await trojanMapped.GetProtocolExtra().Flow.Should().BeEqualTo("xtls-rprx-vision");

        var socks = SaeidPgImportMapper.MapProfile(Entry(Socks()), "s").Profile!;
        await socks.ConfigType.Should().BeEqualTo(EConfigType.SOCKS);
        await socks.Username.Should().BeEqualTo("user");
        await socks.Password.Should().BeEqualTo("pass");

        var http = SaeidPgImportMapper.MapProfile(Entry(Http()), "s").Profile!;
        await http.ConfigType.Should().BeEqualTo(EConfigType.HTTP);
        await http.Username.Should().BeEqualTo("u");
    }

    [Test]
    public async Task MapsHysteria2ObfsBandwidthPortHoppingAndClearsTlsFingerprint()
    {
        var hy = Hysteria2();
        hy.Obfs = "gecko";
        hy.ObfsPassword = "obfs-secret";
        hy.MinPacketSize = "512";
        hy.MaxPacketSize = "1200";
        hy.BandwidthUp = "100Mbps";
        hy.BandwidthDown = "50Mbps";
        hy.PortHopping = "20000-30000";
        hy.PortHoppingInterval = "30";
        hy.FingerPrint = "chrome";
        hy.Alpn = "h3";
        hy.Security = "tls";

        var item = SaeidPgImportMapper.MapProfile(Entry(hy), "s").Profile!;
        await item.ConfigType.Should().BeEqualTo(EConfigType.Hysteria2);
        await item.Password.Should().BeEqualTo("hy2-auth");
        await item.StreamSecurity.Should().BeEqualTo("tls");
        await item.Fingerprint.Should().BeEqualTo(string.Empty);
        await item.Alpn.Should().BeEqualTo(string.Empty);
        await item.Network.Should().BeEqualTo(string.Empty);
        var extra = item.GetProtocolExtra();
        await extra.SalamanderPass.Should().BeEqualTo("obfs-secret");
        await extra.GeckoMinPacketSize.Should().BeEqualTo("512");
        await extra.GeckoMaxPacketSize.Should().BeEqualTo("1200");
        await extra.UpMbps.Should().BeEqualTo(100);
        await extra.DownMbps.Should().BeEqualTo(50);
        await extra.Ports.Should().BeEqualTo("20000-30000");
        await extra.HopInterval.Should().BeEqualTo("30");

        // obfs "none" keeps no Salamander password
        var plain = Hysteria2();
        plain.Obfs = "none";
        plain.ObfsPassword = "x";
        var plainExtra = SaeidPgImportMapper.MapProfile(Entry(plain), "s").Profile!.GetProtocolExtra();
        await plainExtra.SalamanderPass.Should().BeNull();
    }

    [Test]
    public async Task MapsWireGuardPrivateAndPeerKeys()
    {
        var item = SaeidPgImportMapper.MapProfile(Entry(WireGuard()), "s").Profile!;
        await item.ConfigType.Should().BeEqualTo(EConfigType.WireGuard);
        await item.Address.Should().BeEqualTo("wg.example.com");
        await item.Port.Should().BeEqualTo(51820);
        await item.Password.Should().BeEqualTo("wg-private"); // secretKey → Password on SaeidP
        var extra = item.GetProtocolExtra();
        await extra.WgPublicKey.Should().BeEqualTo("wg-public");
        await extra.WgPresharedKey.Should().BeEqualTo("wg-psk");
        await extra.WgInterfaceAddress.Should().BeEqualTo("172.16.0.2/32,2606:4700:110::2/128");
        await extra.WgReserved.Should().BeEqualTo("1, 2, 3");
        await extra.WgMtu.Should().BeEqualTo(1420);
        await extra.WgDns.Should().BeEqualTo("1.1.1.1,8.8.8.8");
    }

    [Test]
    public async Task MapsCustomRawConfigAndAetherProfile()
    {
        var custom = SaeidPgImportMapper.MapProfile(Entry(Custom("My custom"), raw: CustomRawJson("x")), "s");
        await custom.IsSkipped.Should().BeFalse();
        await custom.Profile!.ConfigType.Should().BeEqualTo(EConfigType.Custom);
        await custom.Profile.Remarks.Should().BeEqualTo("My custom");
        await custom.RawConfig.Should().BeEqualTo(CustomRawJson("x"));

        // Custom without the raw configuration is skipped, not imported half-broken.
        var missingRaw = SaeidPgImportMapper.MapProfile(Entry(Custom("No raw"), raw: null), "s");
        await missingRaw.IsSkipped.Should().BeTrue();
        await missingRaw.SkipReason!.Contains("raw configuration").Should().BeTrue();

        var aether = AetherProfile();
        aether.Security = "tls"; // must be ignored: AddAetherServer clears the generic TLS fields
        aether.Sni = "sni";
        aether.FingerPrint = "chrome";
        aether.PublicKey = "pub";
        var mapped = SaeidPgImportMapper.MapProfile(Entry(aether), "s");
        var item = mapped.Profile!;
        await item.ConfigType.Should().BeEqualTo(EConfigType.Aether);
        await item.CoreType.Should().BeEqualTo(ECoreType.Xray);
        await item.StreamSecurity.Should().BeEqualTo(string.Empty);
        await item.Sni.Should().BeEqualTo(string.Empty);
        await item.Fingerprint.Should().BeEqualTo(string.Empty);
        await item.PublicKey.Should().BeEqualTo(string.Empty);
        var extra = item.GetProtocolExtra();
        await extra.AetherProtocol.Should().BeEqualTo("MASQUE");
        await extra.AetherTransport.Should().BeEqualTo("H3");
        await extra.AetherPsiphon.Should().BeEqualTo("CHAIN");
        await extra.AetherPsiphonRegion.Should().BeEqualTo("DE");
        await extra.AetherExitLoc.Should().BeEqualTo("!IR");
    }

    [Test]
    public async Task CarriesTheReversibleCloudflareDialModePresetState()
    {
        var p = Vless();
        p.CfDialModeEnabled = true;
        p.CfDialModeMode = "IPV4_DECOY";
        p.CfDialModeIpv4 = "188.114.99.0";
        p.CfDialModeDomain = "chatgpt.com";
        p.CfDialModeSource = "PROFILE";
        p.CfDialModeOriginal = new SaeidPgCfDialModeSnapshotJson
        {
            Server = "orig.example.com",
            DialMode = "orig-dial",
            FinalMask = "",
            EchConfigList = "ech-orig",
            FingerPrint = "firefox",
        };

        var item = SaeidPgImportMapper.MapProfile(Entry(p), "s").Profile!;
        await item.CfDialModeEnabled.Should().BeTrue();
        await item.CfDialModeMode.Should().BeEqualTo("IPV4_DECOY");
        await item.CfDialModeIpv4.Should().BeEqualTo("188.114.99.0");
        await item.CfDialModeDomain.Should().BeEqualTo("chatgpt.com");
        await item.CfDialModeSource.Should().BeEqualTo("PROFILE");
        await item.CfDialModeHasOriginal.Should().BeTrue();
        await item.CfDialModeOrigAddress.Should().BeEqualTo("orig.example.com");
        await item.CfDialModeOrigDialMode.Should().BeEqualTo("orig-dial");
        await item.CfDialModeOrigEchConfigList.Should().BeEqualTo("ech-orig");
        await item.CfDialModeOrigFingerprint.Should().BeEqualTo("firefox");

        // insecure is ignored when a pinned CA hash is set (Android's allowInsecure rule)
        var pinned = Vless();
        pinned.Insecure = true;
        pinned.PinnedCA256 = "sha256-hex";
        var pinnedItem = SaeidPgImportMapper.MapProfile(Entry(pinned), "s").Profile!;
        await pinnedItem.AllowInsecure.Should().BeEqualTo(string.Empty);
        await pinnedItem.CertSha.Should().BeEqualTo("sha256-hex");
    }

    [Test]
    public async Task SkipsUnsupportedProfileTypesAndTransportsWithClearReasons()
    {
        var policy = new SaeidPgProfileJson { ConfigType = "POLICYGROUP", Remarks = "group" };
        var policyMapped = SaeidPgImportMapper.MapProfile(Entry(policy), "s");
        await policyMapped.IsSkipped.Should().BeTrue();
        await policyMapped.SkipReason!.Contains("Policy group").Should().BeTrue();

        var chain = new SaeidPgProfileJson { ConfigType = "PROXYCHAIN", Remarks = "chain" };
        await SaeidPgImportMapper.MapProfile(Entry(chain), "s").IsSkipped.Should().BeTrue();

        var masque = new SaeidPgProfileJson { ConfigType = "MASQUE", Remarks = "m", Server = "1.2.3.4", ServerPort = "443" };
        await SaeidPgImportMapper.MapProfile(Entry(masque), "s").IsSkipped.Should().BeTrue();

        var h2 = Vless();
        h2.Network = "h2";
        var h2Mapped = SaeidPgImportMapper.MapProfile(Entry(h2), "s");
        await h2Mapped.IsSkipped.Should().BeTrue();
        await h2Mapped.SkipReason!.Contains("HTTP/2").Should().BeTrue();

        var httpNet = Vless();
        httpNet.Network = "http";
        await SaeidPgImportMapper.MapProfile(Entry(httpNet), "s").IsSkipped.Should().BeTrue();

        var badPort = Vless();
        badPort.ServerPort = "not-a-port";
        var badPortMapped = SaeidPgImportMapper.MapProfile(Entry(badPort), "s");
        await badPortMapped.IsSkipped.Should().BeTrue();
        await badPortMapped.SkipReason!.Contains("port").Should().BeTrue();

        var noServer = Vless();
        noServer.Server = "";
        await SaeidPgImportMapper.MapProfile(Entry(noServer), "s").IsSkipped.Should().BeTrue();
    }

    [Test]
    public async Task ServerKeyIgnoresRemarksButSeparatesDifferentServers()
    {
        var a = SaeidPgImportMapper.MapProfile(Entry(Vless("Name A")), "s");
        var b = SaeidPgImportMapper.MapProfile(Entry(Vless("Name B")), "s");
        await a.ServerKey.Should().BeEqualTo(b.ServerKey);

        var other = Vless("Name A", port: "8443");
        var c = SaeidPgImportMapper.MapProfile(Entry(other), "s");
        await (a.ServerKey != c.ServerKey).Should().BeTrue();

        var custom1 = SaeidPgImportMapper.MapProfile(Entry(Custom("c"), raw: CustomRawJson("one")), "s");
        var custom2 = SaeidPgImportMapper.MapProfile(Entry(Custom("c"), raw: CustomRawJson("two")), "s");
        await (custom1.ServerKey != custom2.ServerKey).Should().BeTrue();
    }

    [Test]
    public async Task MapsSubscriptionWithCategoriesAndCloudflarePreset()
    {
        var s = Subscription("My Sub", "https://example.com/sub");
        s.Category = "Cloudflare Subs";
        s.CfDialModeEnabled = true;
        s.CfDialModeMode = "IPV6_OOB";
        s.CfDialModeIpv6 = "2606:4700::1";
        s.UpdateInterval = 720;
        s.Filter = "DE|NL";
        s.UserAgent = "v2rayNG/1.9";

        var item = SaeidPgImportMapper.MapSubscription("sub-guid", s, 30, "cat-id");
        await item.Id.Should().BeEqualTo("sub-guid");
        await item.Remarks.Should().BeEqualTo("My Sub");
        await item.Url.Should().BeEqualTo("https://example.com/sub");
        await item.SubItemType.Should().BeEqualTo(ESubItemType.Subscription);
        await item.AutoUpdateInterval.Should().BeEqualTo(720);
        await item.Filter.Should().BeEqualTo("DE|NL");
        await item.UserAgent.Should().BeEqualTo("v2rayNG/1.9");
        await item.Sort.Should().BeEqualTo(30);
        await item.CategoryId.Should().BeEqualTo("cat-id");
        await item.CfDialModeEnabled.Should().BeTrue();
        await item.CfDialModeMode.Should().BeEqualTo("IPV6_OOB");
        await item.CfDialModeIpv6.Should().BeEqualTo("2606:4700::1");
    }

    // ------------------------------------------------------------------ Direct (Own List) & routing rules

    [Test]
    public async Task MapsDirectExceptionsThroughSaeidPNormalization()
    {
        var mapped = SaeidPgImportMapper.MapDirectExceptions(
        [
            "example.com",
            "*.wild.example",
            "https://url.example/path",
            "1.2.3.4",
            "10.0.0.0/8",
            "geoip:ir",
            "regexp:^android-only$",
        ]);

        await mapped.Entries.Should().BeEquivalentTo(new[] { "example.com", "wild.example", "url.example", "1.2.3.4/32", "10.0.0.0/8", "geoip:ir" });
        await mapped.Invalid.Should().BeEquivalentTo(new[] { "regexp:^android-only$" });
    }

    [Test]
    public async Task MapsRoutingRulesAndSkipsAndroidPackageNameRules()
    {
        var rules = new List<SaeidPgRulesetJson>
        {
            new() { Id = "a", Remarks = "LAN direct", Ip = ["geoip:private", "10.0.0.0/8"], OutboundTag = "direct" },
            new() { Id = "b", Remarks = "Block ads", Domain = ["domain:ads.example.com"], OutboundTag = "block", Enabled = false },
            new() { Id = "c", Remarks = "Proxy rest", Port = "0-65535", OutboundTag = "proxy" },
            new() { Id = "d", Remarks = "ChatGPT app only", Process = ["com.openai.chatgpt"], OutboundTag = "proxy" },
            new() { Id = "e", Remarks = "Weird outbound", Domain = ["a.com"], OutboundTag = "blackhole-x" },
            new() { Id = "f", Remarks = "Empty rule", OutboundTag = "direct" },
        };

        var mapped = SaeidPgImportMapper.MapRules(rules);
        await mapped.Rules.Count.Should().BeEqualTo(3);
        await mapped.SkippedProcessRules.Should().BeEqualTo(1);
        await mapped.SkippedUnknownOutbound.Should().BeEqualTo(1);
        await mapped.SkippedEmpty.Should().BeEqualTo(1);

        await mapped.Rules[0].Remarks.Should().BeEqualTo("LAN direct");
        await mapped.Rules[0].OutboundTag.Should().BeEqualTo(Global.DirectTag);
        await mapped.Rules[0].Ip.Should().BeEquivalentTo(new[] { "geoip:private", "10.0.0.0/8" });
        await mapped.Rules[1].OutboundTag.Should().BeEqualTo(Global.BlockTag);
        await mapped.Rules[1].Enabled.Should().BeFalse();
        await mapped.Rules[2].Port.Should().BeEqualTo("0-65535");
        await mapped.Rules[2].OutboundTag.Should().BeEqualTo(Global.ProxyTag);
        await mapped.Rules.All(t => t.Id.IsNotEmpty() && t.RuleType == ERuleType.Routing).Should().BeTrue();
    }

    // ------------------------------------------------------------------ preview

    [Test]
    public async Task PreviewShowsCountsSkippedReasonsAndScopeOptions()
    {
        var h2 = Vless("H2 config");
        h2.Network = "h2";
        var zip = BuildBackupZip(
        [
            new GroupSpec("sub-1", Subscription("Sub Alpha", "https://example.com/a"), [
                new ProfileSpec("g1", Vless()),
                new ProfileSpec("g2", AetherProfile()),
                new ProfileSpec("g3", Custom("Custom"), CustomRawJson("p")),
            ]),
            new GroupSpec(null, null, [
                new ProfileSpec("g4", h2),
                new ProfileSpec("g5", new SaeidPgProfileJson { ConfigType = "POLICYGROUP", Remarks = "grp" }),
            ]),
        ],
        iranMode: "global",
        directLines: ["example.com", "regexp:^nope$"],
        directEnabled: true,
        rules: [
            new SaeidPgRulesetJson { Id = "r", Remarks = "LAN", Ip = ["geoip:private"], OutboundTag = "direct" },
            new SaeidPgRulesetJson { Id = "p", Remarks = "App", Process = ["com.x"], OutboundTag = "proxy" },
        ]);

        var backup = await OpenOkAsync(zip);
        var preview = SaeidPgImportPreview.Build(backup);

        await preview.GroupCount.Should().BeEqualTo(2);
        await preview.SubscriptionCount.Should().BeEqualTo(1);
        await preview.ProfilesTotal.Should().BeEqualTo(5);
        await preview.ImportableProfiles.Should().BeEqualTo(3);
        await preview.StandardProfiles.Should().BeEqualTo(1);
        await preview.AetherProfiles.Should().BeEqualTo(1);
        await preview.CustomProfiles.Should().BeEqualTo(1);
        await preview.SkippedProfiles.Should().BeEqualTo(2);
        await preview.SkippedReasons.Keys.Any(t => t.Contains("HTTP/2")).Should().BeTrue();
        await preview.SkippedReasons.Keys.Any(t => t.Contains("Policy group")).Should().BeTrue();

        await preview.HasDirectExceptions.Should().BeTrue();
        await preview.OwnListEntries.Should().BeEqualTo(1);
        await preview.OwnListInvalid.Should().BeEqualTo(1);
        await preview.HasRoutingRules.Should().BeTrue();
        await preview.RoutingRules.Should().BeEqualTo(1);
        await preview.RoutingRulesSkippedProcessOnly.Should().BeEqualTo(1);
        await preview.HasIranPresetMode.Should().BeTrue();
        await preview.IranPresetMode.Should().BeEqualTo("global");

        // Scope selector: "All groups" first, then each group (subscription + Ungrouped).
        await preview.GroupOptions.Count.Should().BeEqualTo(3);
        await preview.GroupOptions[0].ScopeKey.Should().BeEqualTo(SaeidPgImportOptions.AllScope);
        await preview.GroupOptions[0].Label.Contains("2 group(s), 5 profile(s)").Should().BeTrue();
        await preview.GroupOptions[1].ScopeKey.Should().BeEqualTo("sub:sub-1");
        await preview.GroupOptions[1].Label.Contains("Sub Alpha").Should().BeTrue();
        await preview.GroupOptions[2].ScopeKey.Should().BeEqualTo(SaeidPgBackup.UngroupedKey);
        await preview.GroupOptions[2].IsUngrouped.Should().BeTrue();

        await preview.SummaryText.Contains("Groups: 2").Should().BeTrue();
        await preview.SummaryText.Contains("Aether").Should().BeTrue();
        await preview.SummaryText.Contains("Own List: 1 entry").Should().BeTrue();
        await preview.SummaryText.Contains("Iran preset mode on the phone: global").Should().BeTrue();
    }
}
