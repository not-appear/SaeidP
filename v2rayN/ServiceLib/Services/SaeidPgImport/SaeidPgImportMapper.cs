using System.Globalization;

namespace ServiceLib.Services.SaeidPgImport;

/// <summary>
/// The result of mapping one Android profile. <see cref="Profile" /> is null when the profile
/// cannot be represented on Windows; <see cref="SkipReason" /> then says why (counted and shown).
/// </summary>
public sealed record SaeidPgMappedProfile(
    ProfileItem? Profile,
    string? RawConfig,
    string ServerKey,
    string? SkipReason,
    long DelayMs)
{
    public bool IsSkipped => Profile == null;
}

/// <summary>The mapped Own List entries and routing rules (with what could not be carried over).</summary>
public sealed record SaeidPgMappedRules(
    List<RulesItem> Rules,
    int SkippedProcessRules,
    int SkippedUnknownOutbound,
    int SkippedEmpty);

/// <summary>The mapped Direct (Own List) entries.</summary>
public sealed record SaeidPgMappedDirectExceptions(List<string> Entries, List<string> Invalid);

/// <summary>
/// SaeidP Sp6: maps SaeidPG (Android, PattNG) entities to SaeidP (Windows, PattN) entities.
/// Pure functions (no I/O, no DB), so every mapping rule is unit-tested with synthetic data.
///
/// Android's ProfileItem is flat; SaeidP's ProfileItem carries ProtoExtra / TransportExtra /
/// MuxExtra JSON columns. The field names come from SaeidPG's ProfileItem.kt and the way its
/// CoreOutboundBuilder.kt reads them (method = VMess security / VLESS encryption / SS method,
/// flow, security/sni/alpn/fingerPrint…, network tcp/kcp/ws/httpupgrade/xhttp/grpc/h2/xdrive).
/// </summary>
public static class SaeidPgImportMapper
{
    /// <summary>Remark of the SaeidP routing set the phone's own routing rules are imported into.</summary>
    public const string PhoneRoutingRemarks = "SaeidPG";

    /// <summary>SaeidP local group that holds the phone's ungrouped profiles.</summary>
    public const string UngroupedGroupId = "saeidpg-ungrouped";

    public const string UngroupedGroupRemarks = "SaeidPG Ungrouped";

    // ------------------------------------------------------------------ config type

    private static EConfigType? MapConfigType(string? androidType) => androidType?.Trim().ToUpperInvariant() switch
    {
        "VLESS" => EConfigType.VLESS,
        "VMESS" => EConfigType.VMess,
        "TROJAN" => EConfigType.Trojan,
        "SHADOWSOCKS" => EConfigType.Shadowsocks,
        "HYSTERIA2" => EConfigType.Hysteria2,
        "WIREGUARD" => EConfigType.WireGuard,
        "SOCKS" => EConfigType.SOCKS,
        "HTTP" => EConfigType.HTTP,
        "CUSTOM" => EConfigType.Custom,
        "AETHER" => EConfigType.Aether,
        _ => null,
    };

    private static string ConfigTypeLabel(string? androidType) => androidType?.Trim().ToUpperInvariant() switch
    {
        "POLICYGROUP" => "Policy group",
        "PROXYCHAIN" => "Proxy chain",
        "CUSTOM_OUTBOUND" => "Custom outbound",
        "MASQUE" => "MASQUE",
        "HYSTERIA" => "Hysteria (v1)",
        "TUIC" => "TUIC",
        null or "" => "(no type)",
        _ => androidType!,
    };

    // ------------------------------------------------------------------ profile

    /// <summary>
    /// Maps one Android profile entry to a SaeidP <see cref="ProfileItem" />.
    /// <paramref name="subId" /> is the SaeidP subscription id the profile belongs to.
    /// </summary>
    public static SaeidPgMappedProfile MapProfile(SaeidPgProfileEntry entry, string subId)
    {
        var a = entry.Profile;
        var androidType = a.ConfigType?.Trim().ToUpperInvariant();
        var configType = MapConfigType(androidType);
        if (configType == null)
        {
            return Skipped(entry, $"unsupported profile type '{ConfigTypeLabel(androidType)}'");
        }

        var type = configType.Value;
        if (type == EConfigType.Custom && string.IsNullOrWhiteSpace(entry.RawConfig))
        {
            return Skipped(entry, "Custom profile without a raw configuration (SERVER_RAW)");
        }

        // Network: Android names that SaeidP does not have are reported instead of being
        // silently rewritten into a different transport.
        var network = NormalizeNetwork(a.Network, out var networkSkipReason, type);
        if (networkSkipReason != null)
        {
            return Skipped(entry, networkSkipReason);
        }

        var address = (a.Server ?? string.Empty).Trim();
        var port = ParsePort(a.ServerPort);

        if (type is not (EConfigType.Aether or EConfigType.Custom))
        {
            if (address.Length == 0)
            {
                return Skipped(entry, "missing server address");
            }
            if (port <= 0 || port > 65535)
            {
                return Skipped(entry, "missing or invalid server port");
            }
        }

        var remarks = (a.Remarks ?? string.Empty).Trim();
        if (remarks.Length == 0)
        {
            remarks = type switch
            {
                EConfigType.Custom => "custom (SaeidPG)",
                EConfigType.Aether => "Aether",
                _ => $"{type} {address}:{port}",
            };
        }

        var profile = new ProfileItem
        {
            IndexId = Utils.GetGuid(false),
            ConfigType = type,
            Subid = subId,
            IsSub = true,
            Remarks = remarks,
            Address = address,
            Port = port,
            Username = a.Username ?? string.Empty,
            Password = a.Password ?? string.Empty,
            AllowInsecure = a.Insecure == true && string.IsNullOrEmpty(a.PinnedCA256) ? Global.StringTrue : string.Empty,
            StreamSecurity = NormalizeStreamSecurity(a.Security),
            Sni = a.Sni ?? string.Empty,
            Alpn = a.Alpn ?? string.Empty,
            Fingerprint = a.FingerPrint ?? string.Empty,
            CipherSuites = a.CipherSuites ?? string.Empty,
            CurvePreferences = a.CurvePreferences ?? string.Empty,
            EnableSessionResumption = a.EnableSessionResumption == true,
            EchConfigList = a.EchConfigList ?? string.Empty,
            EchOutbound = a.EchOutbound ?? string.Empty,
            VerifyPeerCertByName = a.VerifyPeerCertByName ?? string.Empty,
            CertSha = a.PinnedCA256 ?? string.Empty,
            PublicKey = a.PublicKey ?? string.Empty,
            ShortId = a.ShortId ?? string.Empty,
            SpiderX = a.SpiderX ?? string.Empty,
            Mldsa65Verify = a.Mldsa65Verify ?? string.Empty,
            DialMode = a.DialMode?.Trim() ?? string.Empty,
            TcpUserTimeout = a.TcpUserTimeout is > 0 ? a.TcpUserTimeout : null,
            TargetStrategy = a.TargetStrategy?.Trim() ?? string.Empty,
            Finalmask = NormalizeJsonText(a.FinalMask) ?? string.Empty,
            Network = network,
        };

        // SaeidPG's reversible Cloudflare dialMode preset state carries over 1:1 to SaeidP's
        // CfDialMode* columns (same names, same IPV4_DECOY / IPV6_OOB mode strings).
        profile.CfDialModeEnabled = a.CfDialModeEnabled == true;
        profile.CfDialModeMode = a.CfDialModeMode;
        profile.CfDialModeIpv6 = a.CfDialModeIpv6;
        profile.CfDialModeIpv4 = a.CfDialModeIpv4;
        profile.CfDialModeDomain = a.CfDialModeDomain;
        profile.CfDialModeSource = a.CfDialModeSource;
        if (a.CfDialModeOriginal != null)
        {
            profile.CfDialModeHasOriginal = true;
            profile.CfDialModeOrigAddress = a.CfDialModeOriginal.Server;
            profile.CfDialModeOrigDialMode = a.CfDialModeOriginal.DialMode;
            profile.CfDialModeOrigFinalmask = a.CfDialModeOriginal.FinalMask;
            profile.CfDialModeOrigEchConfigList = a.CfDialModeOriginal.EchConfigList;
            profile.CfDialModeOrigFingerprint = a.CfDialModeOriginal.FingerPrint;
        }

        // Transport extras
        var transport = new TransportExtraItem();
        switch (network)
        {
            case nameof(ETransport.raw):
                transport = transport with
                {
                    RawHeaderType = a.HeaderType.NullIfEmpty(),
                    Host = a.Host.NullIfEmpty(),
                    Path = a.Path.NullIfEmpty(),
                };
                break;
            case nameof(ETransport.kcp):
                transport = transport with
                {
                    KcpHeaderType = a.HeaderType.NullIfEmpty(),
                    KcpSeed = a.Seed.NullIfEmpty(),
                    KcpMtu = a.KcpMtu,
                };
                break;
            case nameof(ETransport.ws):
            case nameof(ETransport.httpupgrade):
                transport = transport with
                {
                    Host = a.Host.NullIfEmpty(),
                    Path = a.Path.NullIfEmpty(),
                };
                break;
            case nameof(ETransport.xhttp):
                transport = transport with
                {
                    Host = a.Host.NullIfEmpty(),
                    Path = a.Path.NullIfEmpty(),
                    XhttpMode = (a.XhttpMode ?? a.Mode).NullIfEmpty(),
                    XhttpExtra = NormalizeJsonText(a.XhttpExtra),
                };
                break;
            case nameof(ETransport.grpc):
                transport = transport with
                {
                    GrpcAuthority = a.Authority.NullIfEmpty(),
                    GrpcServiceName = a.ServiceName.NullIfEmpty(),
                    GrpcMode = string.Equals(a.Mode, "multi", StringComparison.OrdinalIgnoreCase) ? "multi" : Global.GrpcGunMode,
                };
                break;
            case nameof(ETransport.xdrive):
                transport = transport with
                {
                    XdriveService = a.XdriveService.NullIfEmpty(),
                    XdriveSecrets = a.XdriveSecrets.NullIfEmpty(),
                    XdriveExtra = NormalizeJsonText(a.XdriveExtra),
                };
                break;
        }
        profile.SetTransportExtra(transport);

        // Mux extras (only when the phone actually set something)
        if (a.MuxEnabled != null || a.MuxMaxInnerConns != null || a.MuxXudpMaxInnerConns != null
            || a.MuxXudpProxyUDP443 != null || a.MuxMaxReuseTimes != null || a.MuxXudpMaxReuseTimes != null)
        {
            profile.SetMuxExtra(new MuxExtraItem
            {
                Xray = new MuxExtraItem.XrayMuxItem
                {
                    Enabled = a.MuxEnabled,
                    MaxInnerConns = a.MuxMaxInnerConns,
                    XudpMaxInnerConns = a.MuxXudpMaxInnerConns,
                    XudpProxyUDP443 = a.MuxXudpProxyUDP443,
                    MaxReuseTimes = a.MuxMaxReuseTimes,
                    XudpMaxReuseTimes = a.MuxXudpMaxReuseTimes,
                },
            });
        }

        // Protocol extras, per type (mirroring each ConfigDbHandler.AddXxxServer normalization)
        var extra = new ProtocolExtraItem
        {
            Flow = string.Equals(a.Flow, "xtls-rprx-vision", StringComparison.Ordinal) ||
                   string.Equals(a.Flow, "xtls-rprx-vision-udp443", StringComparison.Ordinal)
                ? a.Flow
                : null,
        };
        switch (type)
        {
            case EConfigType.VMess:
                extra = extra with
                {
                    AlterId = "0",
                    VmessSecurity = NormalizeVmessSecurity(a.Method),
                };
                break;
            case EConfigType.VLESS:
                extra = extra with
                {
                    VlessEncryption = string.IsNullOrWhiteSpace(a.Method) ? Global.None : a.Method.Trim(),
                    Flow = NormalizeFlow(a.Flow),
                };
                break;
            case EConfigType.Trojan:
                if (string.IsNullOrEmpty(profile.StreamSecurity))
                {
                    profile.StreamSecurity = Global.StreamSecurity;
                }
                break;
            case EConfigType.Shadowsocks:
                extra = extra with { SsMethod = a.Method?.Trim() };
                break;
            case EConfigType.WireGuard:
                extra = extra with
                {
                    WgPublicKey = a.PublicKey?.Trim(),
                    WgPresharedKey = a.PreSharedKey?.Trim(),
                    WgInterfaceAddress = a.LocalAddress?.Trim(),
                    WgReserved = a.Reserved?.Trim(),
                    WgMtu = a.Mtu is > 0 ? a.Mtu : Global.TunMtus.First(),
                    WgDns = a.RemoteDNS?.Trim(),
                };
                // WireGuard: the private key lives in Password on SaeidP.
                profile.Password = (a.SecretKey ?? string.Empty).Trim();
                profile.Network = Global.DefaultNetwork;
                break;
            case EConfigType.Hysteria2:
                if (string.IsNullOrEmpty(profile.StreamSecurity))
                {
                    profile.StreamSecurity = Global.StreamSecurity;
                }
                // AddHysteria2Server clears these: Hysteria2 carries no TLS fingerprint / ALPN / network choice.
                profile.Fingerprint = string.Empty;
                profile.Alpn = string.Empty;
                profile.CipherSuites = string.Empty;
                profile.CurvePreferences = string.Empty;
                profile.EnableSessionResumption = false;
                profile.Network = string.Empty;
                var hasObfs = !string.IsNullOrWhiteSpace(a.ObfsPassword)
                              && !string.Equals(a.Obfs, "none", StringComparison.OrdinalIgnoreCase);
                extra = extra with
                {
                    Flow = null,
                    SalamanderPass = hasObfs ? a.ObfsPassword : null,
                    GeckoMinPacketSize = hasObfs ? a.MinPacketSize.NullIfEmpty() : null,
                    GeckoMaxPacketSize = hasObfs ? a.MaxPacketSize.NullIfEmpty() : null,
                    Ports = a.PortHopping.NullIfEmpty(),
                    HopInterval = a.PortHoppingInterval.NullIfEmpty(),
                    UpMbps = ParseBandwidthMbps(a.BandwidthUp),
                    DownMbps = ParseBandwidthMbps(a.BandwidthDown),
                };
                break;
            case EConfigType.Aether:
                // AddAetherServer's cleanup: an Aether profile keeps only its endpoint and its
                // aether* settings; the generic TLS/transport fields are cleared.
                profile.CoreType = ECoreType.Xray;
                profile.Password = string.Empty;
                profile.Username = string.Empty;
                profile.Network = Global.DefaultNetwork;
                profile.StreamSecurity = string.Empty;
                profile.Sni = string.Empty;
                profile.Alpn = string.Empty;
                profile.Fingerprint = string.Empty;
                profile.CipherSuites = string.Empty;
                profile.CurvePreferences = string.Empty;
                profile.EnableSessionResumption = false;
                profile.AllowInsecure = string.Empty;
                profile.PublicKey = string.Empty;
                profile.ShortId = string.Empty;
                profile.SpiderX = string.Empty;
                profile.Mldsa65Verify = string.Empty;
                profile.Cert = string.Empty;
                profile.CertSha = string.Empty;
                profile.EchConfigList = string.Empty;
                profile.EchOutbound = string.Empty;
                profile.VerifyPeerCertByName = string.Empty;
                profile.SetTransportExtra(new TransportExtraItem());
                profile.SetMuxExtra(new MuxExtraItem());
                extra = new ProtocolExtraItem
                {
                    AetherProtocol = a.AetherProtocol,
                    AetherTransport = a.AetherTransport,
                    AetherMasqueSni = a.AetherMasqueSni,
                    AetherScanMode = a.AetherScanMode,
                    AetherObfuscation = a.AetherObfuscation,
                    AetherFingerprint = a.AetherFingerprint,
                    AetherOpener = a.AetherOpener,
                    AetherHandshakeVia = a.AetherHandshakeVia,
                    AetherIpVersion = a.AetherIpVersion,
                    AetherWiwOuter = a.AetherWiwOuter,
                    AetherWiwInner = a.AetherWiwInner,
                    AetherNat64 = a.AetherNat64,
                    AetherFragment = a.AetherFragment,
                    AetherFragmentSize = a.AetherFragmentSize,
                    AetherFragmentDelay = a.AetherFragmentDelay,
                    AetherEch = a.AetherEch,
                    AetherEchDns = a.AetherEchDns,
                    AetherEchDomain = a.AetherEchDomain,
                    AetherDns = a.AetherDns,
                    AetherExitLoc = a.AetherExitLoc,
                    AetherExitNode = a.AetherExitNode,
                    AetherPsiphon = a.AetherPsiphon,
                    AetherPsiphonMode = a.AetherPsiphonMode,
                    AetherPsiphonTactics = a.AetherPsiphonTactics,
                    AetherPsiphonCdnIps = a.AetherPsiphonCdnIps,
                    AetherPsiphonCdnSni = a.AetherPsiphonCdnSni,
                    AetherPsiphonCdnSets = a.AetherPsiphonCdnSets,
                    AetherPsiphonRegion = a.AetherPsiphonRegion,
                    AetherPsiphonBundledList = a.AetherPsiphonBundledList,
                    AetherTor = a.AetherTor,
                    AetherTorBridges = a.AetherTorBridges,
                    AetherTorBridgeLines = a.AetherTorBridgeLines,
                    AetherTorRelays = a.AetherTorRelays,
                    AetherCommand = a.AetherCommand,
                };
                break;
            case EConfigType.Custom:
                // The raw JSON is written to guiConfigs/<guid>.json by the import service.
                profile.Network = string.Empty;
                profile.StreamSecurity = string.Empty;
                profile.Sni = string.Empty;
                profile.Alpn = string.Empty;
                profile.PublicKey = string.Empty;
                profile.ShortId = string.Empty;
                profile.SpiderX = string.Empty;
                profile.Mldsa65Verify = string.Empty;
                profile.EchConfigList = string.Empty;
                profile.EchOutbound = string.Empty;
                profile.VerifyPeerCertByName = string.Empty;
                profile.CertSha = string.Empty;
                profile.Finalmask = string.Empty;
                profile.DialMode = string.Empty;
                profile.SetTransportExtra(new TransportExtraItem());
                profile.SetMuxExtra(new MuxExtraItem());
                extra = new ProtocolExtraItem();
                break;
        }
        profile.SetProtocolExtra(extra);

        var rawConfig = type == EConfigType.Custom ? entry.RawConfig : null;
        return new SaeidPgMappedProfile(profile, rawConfig, BuildServerKey(profile, rawConfig), null, entry.DelayMs);
    }

    private static SaeidPgMappedProfile Skipped(SaeidPgProfileEntry entry, string reason)
        => new(null, null, string.Empty, reason, entry.DelayMs);

    /// <summary>
    /// Android network name → SaeidP network name. Returns null when the transport has no
    /// SaeidP counterpart (HTTP/2: Android's "h2"/"http" both configure Xray's h2 network, which
    /// PattN's transport list does not offer); <paramref name="skipReason" /> then says so.
    /// </summary>
    private static string? NormalizeNetwork(string? androidNetwork, out string? skipReason, EConfigType type)
    {
        skipReason = null;
        if (type is EConfigType.Hysteria2 or EConfigType.Custom or EConfigType.Aether or EConfigType.WireGuard)
        {
            return Global.DefaultNetwork;
        }
        var net = (androidNetwork ?? string.Empty).Trim().ToLowerInvariant();
        switch (net)
        {
            case "":
            case "tcp":
                return nameof(ETransport.raw);
            case "kcp":
            case "ws":
            case "httpupgrade":
            case "xhttp":
            case "grpc":
            case "xdrive":
                return net;
            case "h2":
            case "http":
                skipReason = "HTTP/2 (h2) transport is not supported on Windows";
                return null;
            default:
                return nameof(ETransport.raw);
        }
    }

    private static string NormalizeStreamSecurity(string? security)
    {
        var value = (security ?? string.Empty).Trim().ToLowerInvariant();
        return value switch
        {
            Global.StreamSecurity => Global.StreamSecurity,
            Global.StreamSecurityReality => Global.StreamSecurityReality,
            _ => string.Empty,
        };
    }

    private static string? NormalizeFlow(string? flow)
    {
        var value = (flow ?? string.Empty).Trim();
        return Global.Flows.Contains(value) ? value : null;
    }

    private static string NormalizeVmessSecurity(string? method)
    {
        var value = (method ?? string.Empty).Trim().ToLowerInvariant();
        return Global.VmessSecurities.Contains(value) ? value : "auto";
    }

    private static int ParsePort(string? text)
        => int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) ? port : 0;

    /// <summary>Android stores Hysteria2 bandwidth as text like "100Mbps" (or "100"); SaeidP keeps Mbps as int.</summary>
    private static int? ParseBandwidthMbps(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        var match = Regex.Match(text, @"\d+");
        if (!match.Success || !int.TryParse(match.Value, out var value) || value <= 0)
        {
            return null;
        }
        return value;
    }

    /// <summary>Pretty-prints a JSON text field when it parses; otherwise keeps the original text.</summary>
    private static string? NormalizeJsonText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        try
        {
            var node = JsonNode.Parse(text);
            return node == null ? text : node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException)
        {
            return text;
        }
    }

    /// <summary>
    /// The identity of a server profile, independent of remarks and ordering: two profiles with
    /// the same key are the same server (used by Merge to update instead of duplicating).
    /// </summary>
    public static string BuildServerKey(ProfileItem profile, string? rawConfig = null)
    {
        if (profile.ConfigType == EConfigType.Custom)
        {
            var hash = rawConfig == null
                ? string.Empty
                : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawConfig)))[..16];
            return string.Join("|", "custom", (int)profile.ConfigType, hash, profile.Remarks ?? string.Empty).ToLowerInvariant();
        }
        var extra = profile.GetProtocolExtra();
        var transport = profile.GetTransportExtra();
        var parts = new List<string>
        {
            ((int)profile.ConfigType).ToString(),
            Lower(profile.Address),
            profile.Port.ToString(),
            profile.Password ?? string.Empty,
            profile.Username ?? string.Empty,
            Lower(profile.Network),
            Lower(profile.StreamSecurity),
            Lower(profile.Sni),
            profile.PublicKey ?? string.Empty,
            profile.ShortId ?? string.Empty,
            transport.Host ?? string.Empty,
            transport.Path ?? string.Empty,
            transport.GrpcServiceName ?? string.Empty,
            transport.GrpcAuthority ?? string.Empty,
            transport.XhttpMode ?? string.Empty,
            extra.Flow ?? string.Empty,
            extra.SsMethod ?? string.Empty,
            extra.VmessSecurity ?? string.Empty,
            extra.AetherProtocol ?? string.Empty,
            extra.AetherTransport ?? string.Empty,
            extra.AetherPsiphon ?? string.Empty,
            extra.AetherPsiphonRegion ?? string.Empty,
        };
        if (profile.ConfigType == EConfigType.Aether)
        {
            // An Aether profile has usually no endpoint (it scans); its name is what tells two apart.
            parts.Add(profile.Remarks ?? string.Empty);
        }
        return string.Join("|", parts).ToLowerInvariant();
    }

    private static string Lower(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant();

    // ------------------------------------------------------------------ subscription

    /// <summary>Maps an Android SubscriptionItem to a SaeidP <see cref="SubItem" />.</summary>
    public static SubItem MapSubscription(string id, SaeidPgSubscriptionJson subscription, int sort, string? categoryId = null)
    {
        var remarks = (subscription.Remarks ?? string.Empty).Trim();
        return new SubItem
        {
            Id = id,
            Remarks = remarks.Length > 0 ? remarks : "SaeidPG subscription",
            SubItemType = ESubItemType.Subscription,
            Url = subscription.Url?.Trim() ?? string.Empty,
            Enabled = subscription.Enabled ?? true,
            UserAgent = subscription.UserAgent ?? string.Empty,
            RequestHeaders = subscription.RequestHeaders,
            Filter = subscription.Filter,
            AutoUpdateInterval = (int)Math.Clamp(subscription.UpdateInterval ?? 1440, 15, int.MaxValue),
            UpdateTime = subscription.LastUpdated ?? 0,
            PrevProfile = subscription.PrevProfile,
            NextProfile = subscription.NextProfile,
            OverrideAddress = subscription.OverrideAddress,
            OverridePort = subscription.OverridePort,
            Sort = sort,
            CategoryId = categoryId,
            CfDialModeEnabled = subscription.CfDialModeEnabled == true,
            CfDialModeMode = subscription.CfDialModeMode,
            CfDialModeIpv6 = subscription.CfDialModeIpv6,
            CfDialModeIpv4 = subscription.CfDialModeIpv4,
            CfDialModeDomain = subscription.CfDialModeDomain,
        };
    }

    // ------------------------------------------------------------------ Direct (Own List)

    /// <summary>
    /// Maps the phone's Own List lines (SETTING pref_direct_exceptions) through SaeidP's own
    /// DirectExceptionsLogic so entries are stored in SaeidP's normalized form. Entries SaeidP
    /// cannot express (e.g. regexp:) are returned in <see cref="SaeidPgMappedDirectExceptions.Invalid" />.
    /// </summary>
    public static SaeidPgMappedDirectExceptions MapDirectExceptions(IEnumerable<string> lines)
    {
        var result = DirectExceptionsLogic.Parse(lines);
        return new SaeidPgMappedDirectExceptions(result.Texts, result.Invalid);
    }

    // ------------------------------------------------------------------ routing rules

    /// <summary>
    /// Maps the phone's own routing rulesets (SETTING pref_routing_ruleset) to SaeidP RulesItems.
    /// A rule with an Android package-name matcher (process) is skipped: package names do not exist
    /// on Windows, and dropping that matcher would widen the rule to every connection.
    /// </summary>
    public static SaeidPgMappedRules MapRules(IEnumerable<SaeidPgRulesetJson> rulesets)
    {
        var rules = new List<RulesItem>();
        var skippedProcess = 0;
        var skippedOutbound = 0;
        var skippedEmpty = 0;
        foreach (var android in rulesets)
        {
            if (android == null)
            {
                continue;
            }
            if (android.Process is { Count: > 0 })
            {
                skippedProcess++;
                continue;
            }
            var outbound = (android.OutboundTag ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "proxy" => Global.ProxyTag,
                "direct" => Global.DirectTag,
                "block" => Global.BlockTag,
                _ => null,
            };
            if (outbound == null)
            {
                skippedOutbound++;
                continue;
            }
            var rule = new RulesItem
            {
                Id = Utils.GetGuid(false),
                Remarks = android.Remarks,
                OutboundTag = outbound,
                Port = android.Port.NullIfEmpty(),
                Network = android.Network.NullIfEmpty(),
                Domain = Clean(android.Domain),
                Ip = Clean(android.Ip),
                Protocol = Clean(android.Protocol),
                Enabled = android.Enabled ?? true,
                RuleType = ERuleType.Routing,
            };
            if (rule.Domain is not { Count: > 0 } && rule.Ip is not { Count: > 0 }
                && rule.Protocol is not { Count: > 0 } && rule.Port.IsNullOrEmpty() && rule.Network.IsNullOrEmpty())
            {
                skippedEmpty++;
                continue;
            }
            rules.Add(rule);
        }
        return new SaeidPgMappedRules(rules, skippedProcess, skippedOutbound, skippedEmpty);
    }

    private static List<string>? Clean(List<string>? values)
    {
        if (values == null)
        {
            return null;
        }
        var cleaned = values.Select(t => t?.Trim() ?? string.Empty).Where(t => t.Length > 0).ToList();
        return cleaned.Count > 0 ? cleaned : null;
    }
}
