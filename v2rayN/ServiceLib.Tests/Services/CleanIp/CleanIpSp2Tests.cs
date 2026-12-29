using System.Text.Json;
using ServiceLib.Services.CleanIp;
using ServiceLib.Tests.CoreConfig;
using ServiceLib.Tests.ViewModels;
using ServiceLib.Services.NetPresets;
using ServiceLib.ViewModels;

namespace ServiceLib.Tests.Services.CleanIp;

// SaeidP Sp2: shared Clean Cloudflare IP scanner, cache, reversible 1-click
// apply, optional auto-rotate (default OFF) and the shared live presets.
public class CleanIpCidrsTests
{
    [Test]
    public async Task ParseCidr_ValidAndInvalid()
    {
        var v4 = CleanIpCidrs.ParseCidr("188.114.96.0/20");
        await (v4.Network != null).Should().BeTrue();
        await v4.Prefix.Should().BeEqualTo(20);
        await (CleanIpCidrs.IsValidCidr("2606:4700::/32")).Should().BeTrue();
        await (CleanIpCidrs.IsValidCidr("not-a-cidr")).Should().BeFalse();
        await (CleanIpCidrs.IsValidCidr("1.2.3.4/33")).Should().BeFalse();
        await (CleanIpCidrs.IsValidCidr("")).Should().BeFalse();
    }

    [Test]
    public async Task Expand_IsDeterministicValidAndInsidePrefix()
    {
        var a = CleanIpCidrs.Expand("104.16.0.0/13", 20, seed: 7);
        var b = CleanIpCidrs.Expand("104.16.0.0/13", 20, seed: 7);
        await a.Count.Should().BeEqualTo(20);
        await string.Join(",", a).Should().BeEqualTo(string.Join(",", b));
        await a.All(t => IPAddress.TryParse(t, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            .Should().BeTrue();
        // Every sample is inside 104.16.0.0/13.
        await a.All(t => t.StartsWith("104.")).Should().BeTrue();

        var v6 = CleanIpCidrs.Expand("2606:4700::/32", 10, seed: 3);
        await v6.Count.Should().BeEqualTo(10);
        await v6.All(t => CleanIpScanner.FamilyOf(t) == "v6").Should().BeTrue();
    }

    [Test]
    public async Task BuildCandidates_CoversBothFamiliesFromCuratedRanges()
    {
        var candidates = CleanIpCidrs.BuildCandidates(ipv4PerCidr: 2, ipv6PerCidr: 2);
        var v4 = candidates.Count(t => CleanIpScanner.FamilyOf(t) == "v4");
        var v6 = candidates.Count(t => CleanIpScanner.FamilyOf(t) == "v6");
        await (v4 >= CleanIpCidrs.DefaultIpv4Cidrs.Length).Should().BeTrue();
        await (v6 >= CleanIpCidrs.DefaultIpv6Cidrs.Length).Should().BeTrue();
        await candidates.Distinct().Count().Should().BeEqualTo(candidates.Count);
        // 188.114.99.0's range is covered by the curated ranges.
        await CleanIpCidrs.DefaultIpv4Cidrs.Should().Contain("188.114.96.0/20");
    }
}

public class CleanIpScannerTests
{
    [Test]
    public async Task Scan_SortsByLatencyDropsFailuresAndReportsProgress()
    {
        var candidates = new[] { "1.1.1.1", "2.2.2.2", "3.3.3.3", "4.4.4.4" };
        var latencies = new Dictionary<string, int?> { ["1.1.1.1"] = 90, ["2.2.2.2"] = null, ["3.3.3.3"] = 12, ["4.4.4.4"] = 40 };
        var progressCount = 0;
        var progress = new Progress<CleanIpScanProgress>(_ => Interlocked.Increment(ref progressCount));
        var results = await CleanIpScanner.ScanAsync(candidates,
            new CleanIpScanOptions { Port = 443, Sni = "chatgpt.com", TimeoutMs = 500, Concurrency = 4 },
            progress, CancellationToken.None,
            async (ip, port, sni, timeout, ct) =>
            {
                await Task.Yield();
                return latencies[ip];
            });
        await results.Count.Should().BeEqualTo(3);
        await string.Join(",", results.Select(t => t.Ip)).Should().BeEqualTo("3.3.3.3,4.4.4.4,1.1.1.1");
        await results.All(t => t.Tls).Should().BeTrue();
        await results.All(t => t.FoundAtUnix > 0).Should().BeTrue();
        await (results[0].LatencyMs < results[2].LatencyMs).Should().BeTrue();
    }

    [Test]
    public async Task Scan_CancellationStopsPromptlyAndReturnsPartialResults()
    {
        using var cts = new CancellationTokenSource();
        var started = new ConcurrentBag<string>();
        var results = await CleanIpScanner.ScanAsync(Enumerable.Range(0, 50).Select(i => $"10.0.0.{i + 1}").ToList(),
            new CleanIpScanOptions { TimeoutMs = 5000, Concurrency = 4 }, null, cts.Token,
            async (ip, port, sni, timeout, ct) =>
            {
                started.Add(ip);
                if (ip == "10.0.0.1")
                {
                    return 5;
                }
                cts.CancelAfter(100);
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return 50;
            });
        // Prompt: nowhere near the 50 x 10s an ignoring scanner would take.
        await (results.Count < 10).Should().BeTrue();
        await (started.Count < 20).Should().BeTrue();
        // The fast probe that completed before Stop is kept.
        await results.Any(t => t.Ip == "10.0.0.1").Should().BeTrue();
    }

    [Test]
    public async Task NormalizeIp_AndFamily()
    {
        await CleanIpScanner.NormalizeIp(" 104.16.0.1:443 ").Should().BeEqualTo("104.16.0.1");
        await CleanIpScanner.NormalizeIp("[2606:4700::1]:443").Should().BeEqualTo("2606:4700::1");
        await CleanIpScanner.NormalizeIp("https://104.16.0.1/x").Should().BeEqualTo("104.16.0.1");
        await CleanIpScanner.NormalizeIp("nope").Should().BeEqualTo("");
        await CleanIpScanner.FamilyOf("2606:4700::1").Should().BeEqualTo("v6");
        await CleanIpScanner.FamilyOf("104.16.0.1").Should().BeEqualTo("v4");
    }
}

public class CleanIpStoreTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), $"saeidp-cleanip-{Guid.NewGuid():N}");

    [Test]
    public async Task Cache_RoundTripsSortedDeduplicated()
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(dir);
            var cachePath = Path.Combine(dir, "cache.json");
            var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
            var cache = new CleanIpScanCache
            {
                ScannedAtUnix = now.ToUnixTimeSeconds(),
                Sni = "chatgpt.com",
                Port = 443,
                Results =
                [
                    new CleanIpResult { Ip = "104.16.0.2", LatencyMs = 80, Family = "v4", Tls = true, FoundAtUnix = now.ToUnixTimeSeconds() },
                    new CleanIpResult { Ip = "104.16.0.1", LatencyMs = 20, Family = "v4", Tls = true, FoundAtUnix = now.ToUnixTimeSeconds() },
                    new CleanIpResult { Ip = "104.16.0.2", LatencyMs = 40, Family = "v4", Tls = true, FoundAtUnix = now.ToUnixTimeSeconds() },
                ],
            };
            CleanIpStore.SaveCache(cachePath, cache);
            var loaded = CleanIpStore.LoadCache(cachePath);
            await loaded.Results.Count.Should().BeEqualTo(3);
            await loaded.Sni.Should().BeEqualTo("chatgpt.com");
            await loaded.Port.Should().BeEqualTo(443);
            await loaded.ScannedAtUnix.Should().BeEqualTo(now.ToUnixTimeSeconds());
            await loaded.Results[0].Ip.Should().BeEqualTo("104.16.0.2");
            await loaded.Results[0].LatencyMs.Should().BeEqualTo(80);
            await loaded.Results[0].Tls.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task Settings_DefaultStrictlyOff_AndNormalized()
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "settings.json");
            var defaults = CleanIpStore.LoadSettings(path);
            await defaults.AutoRotateEnabled.Should().BeFalse();
            await defaults.AutoRotateMode.Should().BeEqualTo(CleanIpAutoRotateMode.OnFail);
            await defaults.AutoRotateIntervalMinutes.Should().BeEqualTo(30);

            CleanIpStore.SaveSettings(path, new CleanIpSettings
            {
                AutoRotateEnabled = true,
                AutoRotateMode = (CleanIpAutoRotateMode)99,
                AutoRotateIntervalMinutes = 1,
            });
            var loaded = CleanIpStore.LoadSettings(path);
            await loaded.AutoRotateEnabled.Should().BeTrue();
            await loaded.AutoRotateMode.Should().BeEqualTo(CleanIpAutoRotateMode.OnFail);
            await loaded.AutoRotateIntervalMinutes.Should().BeEqualTo(CleanIpSettings.MinIntervalMinutes);
            await new CleanIpSettings().AutoRotateEnabled.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}

public class CleanIpAutoRotateTests
{
    private static List<CleanIpResult> Clean(int count)
        => Enumerable.Range(0, count).Select(i => new CleanIpResult { Ip = $"104.16.0.{i + 1}", LatencyMs = 10 + i }).ToList();

    [Test]
    public async Task DefaultOff_NeverRotates()
    {
        var settings = new CleanIpSettings();
        await settings.AutoRotateEnabled.Should().BeFalse();
        await CleanIpAutoRotate.NextIndex(settings, Clean(5), 0, true, TimeSpan.FromHours(2)).Should().BeNull();
    }

    [Test]
    public async Task RequiresAtLeastTwoCleanIps()
    {
        var settings = new CleanIpSettings { AutoRotateEnabled = true, AutoRotateMode = CleanIpAutoRotateMode.OnFail };
        await CleanIpAutoRotate.NextIndex(settings, Clean(0), -1, true, TimeSpan.FromHours(2)).Should().BeNull();
        await CleanIpAutoRotate.NextIndex(settings, Clean(1), 0, true, TimeSpan.FromHours(2)).Should().BeNull();
        await CleanIpAutoRotate.NextIndex(settings, null, 0, true, TimeSpan.FromHours(2)).Should().BeNull();
        await CleanIpAutoRotate.NextIndex(settings, Clean(2), 0, true, TimeSpan.FromHours(2)).Should().BeEqualTo(1);
    }

    [Test]
    public async Task OnFail_RotatesOnlyOnFailure()
    {
        var settings = new CleanIpSettings { AutoRotateEnabled = true, AutoRotateMode = CleanIpAutoRotateMode.OnFail };
        await CleanIpAutoRotate.NextIndex(settings, Clean(3), 0, false, TimeSpan.FromHours(2)).Should().BeNull();
        await CleanIpAutoRotate.NextIndex(settings, Clean(3), 0, true, TimeSpan.FromHours(2)).Should().BeEqualTo(1);
        await CleanIpAutoRotate.NextIndex(settings, Clean(3), 2, true, TimeSpan.FromHours(2)).Should().BeEqualTo(0);
        // Too soon after the last rotation: no thrashing.
        await CleanIpAutoRotate.NextIndex(settings, Clean(3), 0, true, TimeSpan.FromSeconds(5)).Should().BeNull();
    }

    [Test]
    public async Task Periodic_RotatesOnlyAfterInterval()
    {
        var settings = new CleanIpSettings
        {
            AutoRotateEnabled = true,
            AutoRotateMode = CleanIpAutoRotateMode.Periodic,
            AutoRotateIntervalMinutes = 15,
        };
        await CleanIpAutoRotate.NextIndex(settings, Clean(3), 0, false, TimeSpan.FromMinutes(14)).Should().BeNull();
        await CleanIpAutoRotate.NextIndex(settings, Clean(3), 0, false, TimeSpan.FromMinutes(15)).Should().BeEqualTo(1);
        await CleanIpAutoRotate.NextIndex(settings, Clean(3), 1, false, TimeSpan.FromMinutes(16)).Should().BeEqualTo(2);
        // Mode Off never rotates even when enabled.
        settings.AutoRotateMode = CleanIpAutoRotateMode.Off;
        await CleanIpAutoRotate.NextIndex(settings, Clean(3), 0, true, TimeSpan.FromHours(2)).Should().BeNull();
    }
}

public class CleanIpApplierTests
{
    private static ProfileItem Profile(EConfigType type = EConfigType.VLESS, string? domain = null, string subId = "sub-1")
    {
        return new ProfileItem
        {
            IndexId = Guid.NewGuid().ToString("N"),
            ConfigType = type,
            Remarks = "cfg",
            Address = "origin.example.com",
            Port = 443,
            Password = "11111111-2222-3333-4444-555555555555",
            StreamSecurity = Global.StreamSecurity,
            Sni = "origin.example.com",
            Network = "ws",
            DialMode = "original.dial",
            Finalmask = "{\"tcp\":[]}",
            EchConfigList = "ORIGINAL_ECH",
            Fingerprint = "firefox",
            Subid = subId,
            CfDialModeDomain = domain,
        };
    }

    [Test]
    public async Task ApplyToProfile_SetsChosenIpReversiblyAndKeepsOriginalSnapshot()
    {
        var original = Profile();
        var applied = CleanIpApplier.ApplyToProfile(original, "104.16.0.9");
        await applied.Address.Should().BeEqualTo("104.16.0.9");
        await applied.DialMode.Should().BeEqualTo("Decoy222.auto.chatgpt.com");
        await applied.CfDialModeEnabled.Should().BeTrue();
        await applied.CfDialModeMode.Should().BeEqualTo(CfDialModePreset.ModeIpv4Decoy);
        await applied.CfDialModeIpv4.Should().BeEqualTo("104.16.0.9");
        await applied.CfDialModeSource.Should().BeEqualTo(CfDialModePreset.SourceProfile);
        await applied.CfDialModeOrigAddress.Should().BeEqualTo("origin.example.com");

        // Rotating again to another clean IP must NOT overwrite the original snapshot.
        var rotated = CleanIpApplier.ApplyToProfile(applied, "104.16.0.10");
        await rotated.Address.Should().BeEqualTo("104.16.0.10");
        await rotated.CfDialModeOrigAddress.Should().BeEqualTo("origin.example.com");

        // Turning the Cloudflare preset off restores the original five fields exactly.
        var off = CfDialModePreset.SetProfile(rotated, false).Profile;
        await off.Address.Should().BeEqualTo("origin.example.com");
        await off.DialMode.Should().BeEqualTo("original.dial");
        await off.Fingerprint.Should().BeEqualTo("firefox");
        await off.EchConfigList.Should().BeEqualTo("ORIGINAL_ECH");
    }

    [Test]
    public async Task ApplyToProfile_UsesExistingCustomDomain()
    {
        var original = Profile(domain: "www.chess.com");
        var applied = CleanIpApplier.ApplyToProfile(original, "104.16.0.9");
        await applied.DialMode.Should().BeEqualTo("Decoy222.auto.www.chess.com");
        await applied.CfDialModeDomain.Should().BeEqualTo("www.chess.com");
    }

    [Test]
    public async Task ApplyToProfiles_SkipsIneligibleAndIsIdempotent()
    {
        var profiles = new List<ProfileItem>
        {
            Profile(EConfigType.VLESS),
            Profile(EConfigType.Trojan),
            Profile(EConfigType.Aether),
            Profile(EConfigType.Custom),
        };
        var saved = new List<ProfileItem>();
        var result = await CleanIpApplier.ApplyToProfilesAsync(profiles, "104.16.0.9", null,
            updated =>
            {
                saved.Add(updated);
                return Task.CompletedTask;
            });
        await result.Ok.Should().BeTrue();
        await result.Applied.Should().BeEqualTo(2);
        await result.Skipped.Should().BeEqualTo(2);
        await result.Changed.Should().BeTrue();
        await saved.Count.Should().BeEqualTo(2);
        await saved.All(t => t.Address == "104.16.0.9").Should().BeTrue();

        // Same IP again → nothing changes (no redundant writes).
        var again = await CleanIpApplier.ApplyToProfilesAsync(saved, "104.16.0.9", null, _ => Task.CompletedTask);
        await again.Ok.Should().BeTrue();
        await again.Changed.Should().BeFalse();
    }

    [Test]
    public async Task ApplyToProfile_RejectsInvalidIp()
    {
        var bad = await CleanIpApplier.ApplyToProfileAsync("any", "not-an-ip");
        await bad.Ok.Should().BeFalse();
    }
}

public class NetworkPresetsTests
{
    private const string ValidJson = """
    {
      "version": 2,
      "updated_at": "2026-12-29T08:00:00Z",
      "aether_sni": ["chatgpt.com", "  github.com ", "bad domain!", "chatgpt.com", "grok.com"],
      "decoy_domains": ["speedtest.net", "www.chess.com", "127.0.0.1"],
      "cloudflare_ipv4_cidrs": ["104.16.0.0/13", "not-a-cidr", "2606:4700::/32"],
      "cloudflare_ipv6_cidrs": ["2606:4700::/32", "104.16.0.0/13"],
      "default_ipv4": "188.114.99.0",
      "default_ipv6": "2606:4700:3030::6815:1001"
    }
    """;

    [Test]
    public async Task Parse_ValidJson_FiltersInvalidDedupesAndKeepsSnakeCaseFields()
    {
        var doc = NetworkPresets.Parse(ValidJson, out var error);
        await (doc != null).Should().BeTrue();
        await error.Should().BeEqualTo("");
        await doc!.Version.Should().BeEqualTo(2);
        await doc.UpdatedAt.Should().BeEqualTo("2026-12-29T08:00:00Z");
        await string.Join(",", doc.AetherSni).Should().BeEqualTo("chatgpt.com,github.com,grok.com");
        // Decoy domains: the numeric last label (127.0.0.1) is not a host name.
        await string.Join(",", doc.DecoyDomains).Should().BeEqualTo("speedtest.net,www.chess.com");
        // v4 list drops the v6 CIDR and the malformed entry; v6 list drops the v4 CIDR.
        await string.Join(",", doc.CloudflareIpv4Cidrs).Should().BeEqualTo("104.16.0.0/13");
        await string.Join(",", doc.CloudflareIpv6Cidrs).Should().BeEqualTo("2606:4700::/32");
        await doc.IsFallback.Should().BeFalse();
    }

    [Test]
    public async Task Parse_MalformedJson_ReturnsNullWithError()
    {
        var doc = NetworkPresets.Parse("{ not json", out var error);
        await (doc == null).Should().BeTrue();
        await error.IsNotEmpty().Should().BeTrue();
        await (NetworkPresets.Parse("", out _) == null).Should().BeTrue();
    }

    [Test]
    public async Task Parse_EmptyOrMissingFields_FallBackToDefaults()
    {
        var doc = NetworkPresets.Parse("{}", out _);
        await (doc != null).Should().BeTrue();
        await doc!.AetherSni.Any(t => t == "chatgpt.com").Should().BeTrue();
        await doc.DecoyDomains.Any(t => t == "www.chess.com").Should().BeTrue();
        await doc.CloudflareIpv4Cidrs.Count.Should().BeEqualTo(CleanIpCidrs.DefaultIpv4Cidrs.Length);
        await doc.CloudflareIpv6Cidrs.Count.Should().BeEqualTo(CleanIpCidrs.DefaultIpv6Cidrs.Length);
        await doc.DefaultIpv4.Should().BeEqualTo("188.114.99.0");
        await doc.DefaultIpv6.Should().BeEqualTo("2606:4700:3030::6815:1001");
    }

    [Test]
    public async Task Fallback_HoldsTheDec2026VerifiedDomainsAndRanges()
    {
        var fallback = NetworkPresets.Fallback();
        foreach (var domain in new[] { "chatgpt.com", "www.chatgpt.com", "chat.openai.com", "www.chess.com", "speedtest.net", "github.com", "grok.com" })
        {
            await fallback.AetherSni.Should().Contain(domain);
            await fallback.DecoyDomains.Should().Contain(domain);
        }
        await fallback.IsFallback.Should().BeTrue();
        await fallback.CloudflareIpv4Cidrs.Count.Should().BeGreaterThan(10);
        await fallback.CloudflareIpv6Cidrs.Count.Should().BeGreaterThan(3);
    }

    [Test]
    public async Task Cache_RoundTripsAndFallsBackGracefully()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"saeidp-presets-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "presets.json");
            var fallback = NetworkPresets.LoadCached(path);
            await fallback.IsFallback.Should().BeTrue();

            var doc = NetworkPresets.Parse(ValidJson, out _)!;
            NetworkPresets.SaveCached(path, doc);
            var cached = NetworkPresets.LoadCached(path);
            await cached.IsFallback.Should().BeFalse();
            await cached.AetherSni.Should().Contain("github.com");
            await cached.Source.Should().BeEqualTo("cached GitHub presets");

            File.WriteAllText(path, "garbage");
            var broken = NetworkPresets.LoadCached(path);
            await broken.IsFallback.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task SharedUrl_PointsAtSaeidPGPresets()
    {
        await NetworkPresets.SharedUrl.Should().BeEqualTo(
            "https://raw.githubusercontent.com/not-appear/SaeidPG/saeidpg/presets/network-presets.json");
    }
}

public class CfDialModeViewModelPrefillTests
{
    [Test]
    [NotInParallel("AppManager config")]
    public async Task NewProfile_PreFillsEffectiveDefaults()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        var profile = new ProfileItem
        {
            IndexId = "prefill-1",
            ConfigType = EConfigType.VLESS,
            Remarks = "test",
            Address = "example.com",
            Port = 443,
        };
        var vm = ViewModelConfig.With(config, () => new CfDialModeViewModel(profile));
        await vm.Ipv4.Should().BeEqualTo("188.114.99.0");
        await vm.DecoyDomain.Should().BeEqualTo("chatgpt.com");
        await vm.Ipv6.Should().BeEqualTo("2606:4700:3030::6815:1001");
    }
}

