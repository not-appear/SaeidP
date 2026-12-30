using System.Buffers.Binary;
using System.IO.Compression;
using ServiceLib.Common;
using ServiceLib.Services.SaeidPgImport;

namespace ServiceLib.Tests.Services.SaeidPgImport;

/// <summary>Builders for synthetic SaeidPG_*.zip backups (MMKV stores written the way Android MMKV 1.3.x writes them).</summary>
internal static class SaeidPgImportTestData
{
    public static string Json<T>(T value) => SaeidPgJson.Serialize(value);

    // ------------------------------------------------------------------ MMKV values

    private static void WriteVarint(Stream stream, uint value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }

    /// <summary>A string container: varint(byte length) + UTF-8 (MMKV's isDataHolder=true double wrapping).</summary>
    public static byte[] Str(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        using var ms = new MemoryStream();
        WriteVarint(ms, (uint)bytes.Length);
        ms.Write(bytes);
        return ms.ToArray();
    }

    /// <summary>A bool container (single varint 0/1).</summary>
    public static byte[] Bool(bool value) => [(byte)(value ? 1 : 0)];

    /// <summary>An int32 container (single varint).</summary>
    public static byte[] Int(int value)
    {
        using var ms = new MemoryStream();
        WriteVarint(ms, unchecked((uint)value));
        return ms.ToArray();
    }

    /// <summary>An MMKV 1.3.x store file: [actualSize LE][ItemSizeHolder FF FF FF 07][entries: key, container].</summary>
    public static byte[] Store(params (string Key, byte[]? Value)[] entries)
    {
        using var region = new MemoryStream();
        region.Write([0xFF, 0xFF, 0xFF, 0x07]);
        foreach (var (key, value) in entries)
        {
            var keyBytes = Encoding.UTF8.GetBytes(key);
            WriteVarint(region, (uint)keyBytes.Length);
            region.Write(keyBytes);
            WriteVarint(region, (uint)(value?.Length ?? 0));
            if (value != null)
            {
                region.Write(value);
            }
        }
        var payload = region.ToArray();
        var file = new byte[4 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(file, (uint)payload.Length);
        payload.CopyTo(file, 4);
        return file;
    }

    /// <summary>A ZIP with the given root-level files.</summary>
    public static byte[] Zip(params (string Name, byte[] Bytes)[] files)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in files)
            {
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                using var output = entry.Open();
                output.Write(bytes);
            }
        }
        return ms.ToArray();
    }

    // ------------------------------------------------------------------ backup specs

    public sealed record ProfileSpec(
        string Guid,
        SaeidPgProfileJson Profile,
        string? RawConfig = null,
        long DelayMs = 0);

    public sealed record GroupSpec(
        string? SubId,
        SaeidPgSubscriptionJson? Subscription,
        List<ProfileSpec> Profiles);

    /// <summary>Builds a plain SaeidPG backup ZIP with SUB / MAIN / PROFILE_FULL_CONFIG / SERVER_RAW / SERVER_AFF / SETTING.</summary>
    public static byte[] BuildBackupZip(
        IEnumerable<GroupSpec> groups,
        string? iranMode = null,
        string[]? directLines = null,
        bool? directEnabled = null,
        List<SaeidPgRulesetJson>? rules = null)
    {
        var groupList = groups.ToList();
        var subEntries = new List<(string, byte[]?)>();
        var mainEntries = new List<(string, byte[]?)>();
        var profileEntries = new List<(string, byte[]?)>();
        var rawEntries = new List<(string, byte[]?)>();
        var affEntries = new List<(string, byte[]?)>();
        var settingEntries = new List<(string, byte[]?)>();

        var subIds = new List<string>();
        var ungroupedGuids = new List<string>();
        foreach (var group in groupList)
        {
            if (group.SubId == null)
            {
                ungroupedGuids.AddRange(group.Profiles.Select(t => t.Guid));
                continue;
            }
            subIds.Add(group.SubId);
            if (group.Subscription != null)
            {
                subEntries.Add((group.SubId, Str(Json(group.Subscription))));
            }
            mainEntries.Add(($"SUB_SERVERS_{group.SubId}", Str(Json(group.Profiles.Select(t => t.Guid).ToList()))));
            foreach (var p in group.Profiles)
            {
                profileEntries.Add((p.Guid, Str(Json(p.Profile))));
                if (p.RawConfig != null)
                {
                    rawEntries.Add((p.Guid, Str(p.RawConfig)));
                }
                if (p.DelayMs > 0)
                {
                    affEntries.Add((p.Guid, Str(Json(new SaeidPgServerAffiliationJson { TestDelayMillis = p.DelayMs }))));
                }
            }
        }
        if (ungroupedGuids.Count > 0)
        {
            mainEntries.Add(($"SUB_SERVERS_{SaeidPgBackup.AndroidDefaultSubscriptionId}", Str(Json(ungroupedGuids))));
            foreach (var p in groupList.Where(t => t.SubId == null).SelectMany(t => t.Profiles))
            {
                profileEntries.Add((p.Guid, Str(Json(p.Profile))));
                if (p.RawConfig != null)
                {
                    rawEntries.Add((p.Guid, Str(p.RawConfig)));
                }
                if (p.DelayMs > 0)
                {
                    affEntries.Add((p.Guid, Str(Json(new SaeidPgServerAffiliationJson { TestDelayMillis = p.DelayMs }))));
                }
            }
        }
        mainEntries.Add(("SUB_IDS", Str(Json(subIds))));

        if (iranMode != null)
        {
            settingEntries.Add(("pref_iran_preset_mode", Str(iranMode)));
        }
        if (directLines != null)
        {
            settingEntries.Add(("pref_direct_exceptions", Str(string.Join("\n", directLines))));
        }
        if (directEnabled != null)
        {
            settingEntries.Add(("pref_direct_exceptions_enabled", Bool(directEnabled.Value)));
        }
        if (rules != null)
        {
            settingEntries.Add(("pref_routing_ruleset", Str(Json(rules))));
        }

        var files = new List<(string, byte[])>
        {
            ("SUB", Store([.. subEntries])),
            ("MAIN", Store([.. mainEntries])),
            ("PROFILE_FULL_CONFIG", Store([.. profileEntries])),
            ("SERVER_RAW", Store([.. rawEntries])),
            ("SERVER_AFF", Store([.. affEntries])),
            ("SETTING", Store([.. settingEntries])),
        };
        return Zip([.. files]);
    }

    // ------------------------------------------------------------------ profile constructors

    public static SaeidPgProfileJson Vless(string remarks = "VLESS DE", string server = "de.example.com", string port = "443") => new()
    {
        ConfigType = "VLESS",
        Remarks = remarks,
        Server = server,
        ServerPort = port,
        Password = "11111111-2222-3333-4444-555555555555",
        Method = "none",
    };

    public static SaeidPgProfileJson Vmess(string remarks = "VMess NL", string server = "nl.example.com", string port = "443") => new()
    {
        ConfigType = "VMESS",
        Remarks = remarks,
        Server = server,
        ServerPort = port,
        Password = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
        Method = "aes-128-gcm",
    };

    public static SaeidPgProfileJson Trojan(string remarks = "Trojan FR", string server = "fr.example.com", string port = "443") => new()
    {
        ConfigType = "TROJAN",
        Remarks = remarks,
        Server = server,
        ServerPort = port,
        Password = "trojan-pass",
    };

    public static SaeidPgProfileJson Shadowsocks(string remarks = "SS US", string server = "us.example.com", string port = "8388") => new()
    {
        ConfigType = "SHADOWSOCKS",
        Remarks = remarks,
        Server = server,
        ServerPort = port,
        Password = "ss-pass",
        Method = "aes-256-gcm",
    };

    public static SaeidPgProfileJson Hysteria2(string remarks = "Hy2 FI", string server = "fi.example.com", string port = "443") => new()
    {
        ConfigType = "HYSTERIA2",
        Remarks = remarks,
        Server = server,
        ServerPort = port,
        Password = "hy2-auth",
    };

    public static SaeidPgProfileJson WireGuard(string remarks = "WG DE", string server = "wg.example.com", string port = "51820") => new()
    {
        ConfigType = "WIREGUARD",
        Remarks = remarks,
        Server = server,
        ServerPort = port,
        SecretKey = "wg-private",
        PublicKey = "wg-public",
        PreSharedKey = "wg-psk",
        LocalAddress = "172.16.0.2/32,2606:4700:110::2/128",
        Reserved = "1, 2, 3",
        Mtu = 1420,
        RemoteDNS = "1.1.1.1,8.8.8.8",
    };

    public static SaeidPgProfileJson Socks(string remarks = "SOCKS", string server = "socks.example.com", string port = "1080") => new()
    {
        ConfigType = "SOCKS",
        Remarks = remarks,
        Server = server,
        ServerPort = port,
        Username = "user",
        Password = "pass",
    };

    public static SaeidPgProfileJson Http(string remarks = "HTTP", string server = "http.example.com", string port = "8080") => new()
    {
        ConfigType = "HTTP",
        Remarks = remarks,
        Server = server,
        ServerPort = port,
        Username = "u",
        Password = "p",
    };

    public static SaeidPgProfileJson Custom(string remarks = "My custom", string? raw = null) => new()
    {
        ConfigType = "CUSTOM",
        Remarks = remarks,
    };

    public static SaeidPgProfileJson AetherProfile(string remarks = "Aether DE") => new()
    {
        ConfigType = "AETHER",
        Remarks = remarks,
        AetherProtocol = "MASQUE",
        AetherTransport = "H3",
        AetherPsiphon = "CHAIN",
        AetherPsiphonRegion = "DE",
        AetherExitLoc = "!IR",
    };

    /// <summary>A parsed backup entry for mapper tests.</summary>
    public static SaeidPgProfileEntry Entry(SaeidPgProfileJson profile, string guid = "g", string? raw = null)
        => new(guid, profile, raw, 0);

    public static string CustomRawJson(string tag = "demo") =>
        $"{{\"outbounds\":[{{\"protocol\":\"freedom\",\"tag\":\"{tag}\"}}],\"remarks\":\"{tag}\"}}";

    public static SaeidPgSubscriptionJson Subscription(string remarks, string url) => new()
    {
        Remarks = remarks,
        Url = url,
        Enabled = true,
        AutoUpdate = true,
        UpdateInterval = 1440,
        LastUpdated = 1766000000,
    };
}
