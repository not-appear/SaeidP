namespace ServiceLib.Services.SaeidPgImport;

/// <summary>The file is not a readable SaeidPG backup (bad ZIP, missing stores, corrupt MMKV store).</summary>
public sealed class SaeidPgBackupFormatException : Exception
{
    public SaeidPgBackupFormatException(string message) : base(message)
    {
    }
}

// ---------------------------------------------------------------------------
// Android JSON shapes (Gson field names of SaeidPG's entities). Only the fields
// the importer reads are declared; Gson omits null fields, so every property is
// nullable and System.Text.Json ignores the fields that are not declared here.
// ---------------------------------------------------------------------------

/// <summary>SaeidPG <c>dto/entities/SubscriptionItem.kt</c>.</summary>
public sealed class SaeidPgSubscriptionJson
{
    public string? Remarks { get; set; }
    public string? Url { get; set; }
    public bool? Enabled { get; set; }
    public long? AddedTime { get; set; }
    public long? LastUpdated { get; set; }
    public bool? AutoUpdate { get; set; }
    public long? UpdateInterval { get; set; }
    public string? PrevProfile { get; set; }
    public string? NextProfile { get; set; }
    public string? Filter { get; set; }
    public bool? AllowInsecureUrl { get; set; }
    public string? UserAgent { get; set; }
    public string? RequestHeaders { get; set; }
    public string? OverrideAddress { get; set; }
    public int? OverridePort { get; set; }
    public string? Category { get; set; }
    public bool? CfDialModeEnabled { get; set; }
    public string? CfDialModeMode { get; set; }
    public string? CfDialModeIpv6 { get; set; }
    public string? CfDialModeIpv4 { get; set; }
    public string? CfDialModeDomain { get; set; }
}

/// <summary>SaeidPG <c>dto/entities/CfDialModeSnapshot.kt</c>.</summary>
public sealed class SaeidPgCfDialModeSnapshotJson
{
    public string? Server { get; set; }
    public string? DialMode { get; set; }
    public string? FinalMask { get; set; }
    public string? EchConfigList { get; set; }
    public string? FingerPrint { get; set; }
}

/// <summary>SaeidPG <c>dto/entities/ProfileItem.kt</c> (the fields that have a Windows counterpart).</summary>
public sealed class SaeidPgProfileJson
{
    public int? ConfigVersion { get; set; }
    public string? ConfigType { get; set; }
    public string? SubscriptionId { get; set; }
    public long? AddedTime { get; set; }

    public string? Remarks { get; set; }
    public string? Description { get; set; }
    public string? Server { get; set; }
    public string? ServerPort { get; set; }

    public string? Password { get; set; }
    public string? Method { get; set; }
    public string? Flow { get; set; }
    public string? Username { get; set; }

    public bool? MuxEnabled { get; set; }
    public int? MuxMaxInnerConns { get; set; }
    public int? MuxXudpMaxInnerConns { get; set; }
    public string? MuxXudpProxyUDP443 { get; set; }
    public int? MuxMaxReuseTimes { get; set; }
    public int? MuxXudpMaxReuseTimes { get; set; }

    public string? Network { get; set; }
    public string? HeaderType { get; set; }
    public string? Host { get; set; }
    public string? Path { get; set; }
    public string? Headers { get; set; }
    public string? Seed { get; set; }
    public int? KcpMtu { get; set; }
    public int? KcpTti { get; set; }

    public string? QuicSecurity { get; set; }
    public string? QuicKey { get; set; }
    public string? Mode { get; set; }
    public string? ServiceName { get; set; }
    public string? Authority { get; set; }
    public string? XhttpMode { get; set; }
    public string? XhttpExtra { get; set; }
    public string? XdriveService { get; set; }
    public string? XdriveSecrets { get; set; }
    public string? XdriveExtra { get; set; }
    public string? FinalMask { get; set; }

    public string? Security { get; set; }
    public string? Sni { get; set; }
    public string? Alpn { get; set; }
    public string? FingerPrint { get; set; }
    public string? CipherSuites { get; set; }
    public string? CurvePreferences { get; set; }
    public bool? EnableSessionResumption { get; set; }
    public bool? Insecure { get; set; }
    public string? EchConfigList { get; set; }
    public string? EchOutbound { get; set; }
    public string? VerifyPeerCertByName { get; set; }
    public string? PinnedCA256 { get; set; }

    public string? PublicKey { get; set; }
    public string? ShortId { get; set; }
    public string? SpiderX { get; set; }
    public string? Mldsa65Verify { get; set; }

    public string? SecretKey { get; set; }
    public string? PreSharedKey { get; set; }
    public string? LocalAddress { get; set; }
    public string? Reserved { get; set; }
    public int? Mtu { get; set; }
    public string? RemoteDNS { get; set; }

    public string? Obfs { get; set; }
    public string? ObfsPassword { get; set; }
    public string? MinPacketSize { get; set; }
    public string? MaxPacketSize { get; set; }
    public string? PortHopping { get; set; }
    public string? PortHoppingInterval { get; set; }
    public string? PinSHA256 { get; set; }
    public string? BandwidthDown { get; set; }
    public string? BandwidthUp { get; set; }

    public string? PolicyGroupType { get; set; }
    public string? PolicyGroupSubscriptionId { get; set; }
    public string? PolicyGroupFilter { get; set; }
    public bool? PolicyGroupTestOutbounds { get; set; }
    public string? PolicyGroupFallbackTag { get; set; }
    public string? ProxyChainProfiles { get; set; }
    public List<string>? ProxyChainProfileList { get; set; }

    public string? BrowserDialerMode { get; set; }
    public string? DialMode { get; set; }
    public int? TcpUserTimeout { get; set; }
    public string? TargetStrategy { get; set; }

    // Aether (PattNG's aether* fields)
    public string? AetherProtocol { get; set; }
    public string? AetherTransport { get; set; }
    public string? AetherMasqueSni { get; set; }
    public string? AetherScanMode { get; set; }
    public string? AetherObfuscation { get; set; }
    public string? AetherFingerprint { get; set; }
    public string? AetherOpener { get; set; }
    public string? AetherHandshakeVia { get; set; }
    public string? AetherIpVersion { get; set; }
    public string? AetherWiwOuter { get; set; }
    public string? AetherWiwInner { get; set; }
    public string? AetherNat64 { get; set; }
    public bool? AetherFragment { get; set; }
    public string? AetherFragmentSize { get; set; }
    public string? AetherFragmentDelay { get; set; }
    public bool? AetherEch { get; set; }
    public string? AetherEchDns { get; set; }
    public string? AetherEchDomain { get; set; }
    public string? AetherDns { get; set; }
    public string? AetherExitLoc { get; set; }
    public string? AetherExitNode { get; set; }
    public string? AetherPsiphon { get; set; }
    public string? AetherPsiphonMode { get; set; }
    public string? AetherPsiphonTactics { get; set; }
    public string? AetherPsiphonCdnIps { get; set; }
    public string? AetherPsiphonCdnSni { get; set; }
    public string? AetherPsiphonCdnSets { get; set; }
    public string? AetherPsiphonRegion { get; set; }
    public bool? AetherPsiphonBundledList { get; set; }
    public string? AetherTor { get; set; }
    public string? AetherTorBridges { get; set; }
    public string? AetherTorBridgeLines { get; set; }
    public string? AetherTorRelays { get; set; }
    public string? AetherCommand { get; set; }

    // SaeidPG reversible Cloudflare dialMode preset (mapped to SaeidP's CfDialMode* columns)
    public bool? CfDialModeEnabled { get; set; }
    public string? CfDialModeMode { get; set; }
    public string? CfDialModeIpv6 { get; set; }
    public string? CfDialModeIpv4 { get; set; }
    public string? CfDialModeDomain { get; set; }
    public string? CfDialModeSource { get; set; }
    public SaeidPgCfDialModeSnapshotJson? CfDialModeOriginal { get; set; }

    // SaeidPG-only per-profile extras with no Windows counterpart (dropped, reported once)
    public bool? CfAutoRotateEnabled { get; set; }
    public string? CfAutoRotateMode { get; set; }
    public int? CfAutoRotateIntervalMin { get; set; }
    public bool? PsiphonChainEnabled { get; set; }
    public string? PsiphonChainMode { get; set; }
    public string? PsiphonChainRegion { get; set; }
    public bool? PsiphonChainBundledList { get; set; }
}

/// <summary>SaeidPG <c>dto/entities/RulesetItem.kt</c> (the user's own routing rules, SETTING pref_routing_ruleset).</summary>
public sealed class SaeidPgRulesetJson
{
    public string? Id { get; set; }
    public string? Remarks { get; set; }
    public List<string>? Ip { get; set; }
    public List<string>? Domain { get; set; }
    public List<string>? Process { get; set; }
    public string? OutboundTag { get; set; }
    public string? Port { get; set; }
    public string? Network { get; set; }
    public List<string>? Protocol { get; set; }
    public bool? Enabled { get; set; }
    public bool? Locked { get; set; }
}

/// <summary>SaeidPG <c>dto/entities/ServerAffiliationInfo.kt</c> (SERVER_AFF: last test delay).</summary>
public sealed class SaeidPgServerAffiliationJson
{
    public long? TestDelayMillis { get; set; }
}

// ---------------------------------------------------------------------------
// The parsed backup model the preview dialog and the importer work with.
// ---------------------------------------------------------------------------

/// <summary>One server profile in the backup: its Android GUID, JSON and (for Custom) raw config.</summary>
public sealed class SaeidPgProfileEntry
{
    public SaeidPgProfileEntry(string guid, SaeidPgProfileJson profile, string? rawConfig, long delayMs)
    {
        Guid = guid;
        Profile = profile;
        RawConfig = rawConfig;
        DelayMs = delayMs;
    }

    /// <summary>The profile's key in the Android MMKV stores (PROFILE_FULL_CONFIG / SERVER_RAW / SERVER_AFF).</summary>
    public string Guid { get; }

    public SaeidPgProfileJson Profile { get; }

    /// <summary>The raw configuration text of a Custom profile (SERVER_RAW), null when absent.</summary>
    public string? RawConfig { get; }

    /// <summary>The last delay test result in milliseconds (SERVER_AFF), 0 when none.</summary>
    public long DelayMs { get; }
}

/// <summary>One subscription (or the Ungrouped bucket) with the profiles the backup lists under it.</summary>
public sealed class SaeidPgGroup
{
    public SaeidPgGroup(string androidId, bool isUngrouped, string name, SaeidPgSubscriptionJson? subscription,
        IReadOnlyList<SaeidPgProfileEntry> profiles)
    {
        AndroidId = androidId;
        IsUngrouped = isUngrouped;
        Name = name;
        Subscription = subscription;
        Profiles = profiles;
    }

    /// <summary>The Android subscription key (SUB store key), empty for the Ungrouped bucket.</summary>
    public string AndroidId { get; }

    public bool IsUngrouped { get; }

    /// <summary>Display name: the subscription's remarks, "(Unnamed subscription)" or "Ungrouped".</summary>
    public string Name { get; }

    /// <summary>The subscription row (null for Ungrouped).</summary>
    public SaeidPgSubscriptionJson? Subscription { get; }

    public IReadOnlyList<SaeidPgProfileEntry> Profiles { get; }

    /// <summary>A stable key for the scope selector: "sub:&lt;guid&gt;" or "ungrouped".</summary>
    public string ScopeKey => IsUngrouped ? SaeidPgBackup.UngroupedKey : "sub:" + AndroidId;
}

/// <summary>The parsed content of one SaeidPG_*.zip backup (after decryption when it was encrypted).</summary>
public sealed class SaeidPgBackup
{
    /// <summary>The key of the Ungrouped scope in the scope selector.</summary>
    public const string UngroupedKey = "ungrouped";

    /// <summary>SaeidPG's DEFAULT_SUBSCRIPTION_ID: the servers without a subscription on the phone.</summary>
    public const string AndroidDefaultSubscriptionId = "__default_subscription__";

    /// <summary>Android MODE constants (SaeidPG IranPreset).</summary>
    public const string IranModeOwn = "own";
    public const string IranModeIran = "iran";
    public const string IranModeGlobal = "global";

    public string FileName { get; init; } = string.Empty;

    public bool WasEncrypted { get; init; }

    /// <summary>Subscriptions first in the phone's SUB_IDS order, then the Ungrouped bucket when it has profiles.</summary>
    public IReadOnlyList<SaeidPgGroup> Groups { get; init; } = [];

    /// <summary>Every profile row found in PROFILE_FULL_CONFIG (before mapping / scope filtering).</summary>
    public int ProfileRowsFound { get; init; }

    /// <summary>SETTING pref_direct_exceptions lines (raw, one per line as the phone stored them).</summary>
    public IReadOnlyList<string> DirectExceptionLines { get; init; } = [];

    public bool DirectExceptionsEnabled { get; init; } = true;

    /// <summary>Whether SETTING held the Own List at all (the key pref_direct_exceptions or its enabled flag).</summary>
    public bool HasDirectExceptions { get; init; }

    /// <summary>SETTING pref_routing_ruleset decoded (the user's own routing rules).</summary>
    public IReadOnlyList<SaeidPgRulesetJson> RoutingRules { get; init; } = [];

    public bool HasRoutingRules { get; init; }

    /// <summary>SETTING pref_iran_preset_mode: "own", "iran" or "global"; null when not present.</summary>
    public string? IranPresetMode { get; init; }

    public bool HasIranPresetMode { get; init; }

    /// <summary>Non-fatal observations collected while reading (missing rows, unparseable optional JSON…).</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public IEnumerable<SaeidPgProfileEntry> AllProfiles => Groups.SelectMany(t => t.Profiles);
}
