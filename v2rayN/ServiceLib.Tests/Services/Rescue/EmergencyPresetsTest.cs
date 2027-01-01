using ServiceLib.Services.Rescue;

namespace ServiceLib.Tests.Services.Rescue;

/// <summary>
/// SaeidP Sp8: the offline survival pack's public preset document (emergency-presets.json) — the bundled fallback,
/// its strict parser and the two public Unbar addresses (labelled Unbar-app-only, not SaeidP / Xray).
/// </summary>
public class EmergencyPresetsTest
{
    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "saeidp-emergency-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Test]
    public async Task Fallback_HasTheLadderSniSixPortsAndDnsTunnels()
    {
        var fallback = EmergencyPresetsCodec.Fallback;
        await fallback.Ladder.Count.Should().BeEqualTo(4);
        await fallback.Sni.Count.Should().BeEqualTo(11);
        await fallback.Sni.Should().Contain("npmjs.com");
        await fallback.ExperimentalPorts.SequenceEqual([27015, 27000, 8443, 2096, 53, 123]).Should().BeTrue();
        await fallback.DohBootstrap.Count.Should().BeEqualTo(3);
        await fallback.DnsTunnels.Should().Contain(t => t.Id == "unbar");
        await fallback.DnsTunnels.Should().Contain(t => t.Id == "whitedns");
        var unbar = fallback.DnsTunnels.First(t => t.Id == "unbar");
        await unbar.Detail.Should().Contain("نه در SaeidP / Xray");
    }

    [Test]
    public async Task UnbarAddresses_AreTheTwoPublicOnes()
    {
        await EmergencyPresetsCodec.UnbarSubscriptions.SequenceEqual(["https://sub.dnsly.cc/unbar", "https://sub.btb.onl/unbar"]).Should().BeTrue();
    }

    [Test]
    public async Task Parse_ReadsValidDocument()
    {
        var json = """
        {"version":1,"updated_at":"2027-01-02","recommended_ladder":[
            {"id":"a","label":"A","description":"d"},{"id":"a","label":"dup"},{"id":"","label":"bad"}
         ],
         "cdn_fronting_hints":{"sni":["ChatGPT.com","bad domain","example.org","chatgpt.com"]},
         "doh_bootstrap":["https://cloudflare-dns.com/dns-query","http://insecure.example/dns-query"],
         "experimental_warp_ports":{"ports":[27015,0,70000,"x",8443,27015]},
         "dns_tunnels":{"items":[{"id":"unbar","name":"Unbar","detail":"note","url":"https://github.com/x"},{"id":"bad","name":"Bad","url":"http://x"},{"id":"","name":"skip"}]}}
        """;
        var parsed = EmergencyPresetsCodec.Parse(json);
        await parsed.Should().NotBeNull();
        await parsed!.UpdatedAt.Should().BeEqualTo("2027-01-02");
        await parsed.Ladder.Count.Should().BeEqualTo(1);
        await parsed.Sni.SequenceEqual(["chatgpt.com", "example.org"]).Should().BeTrue();
        await parsed.DohBootstrap.SequenceEqual(["https://cloudflare-dns.com/dns-query"]).Should().BeTrue();
        await parsed.ExperimentalPorts.SequenceEqual([27015, 8443]).Should().BeTrue();
        await parsed.DnsTunnels.Count.Should().BeEqualTo(2);
        await parsed.DnsTunnels[1].Url.Should().BeEqualTo(string.Empty);
    }

    [Test]
    public async Task Parse_RejectsUnusableDocumentsAndResolveFallsBack()
    {
        await EmergencyPresetsCodec.Parse(null).Should().BeNull();
        await EmergencyPresetsCodec.Parse("not json").Should().BeNull();
        await EmergencyPresetsCodec.Parse("""{"version":1,"recommended_ladder":[],"cdn_fronting_hints":{"sni":[]}}""").Should().BeNull();
        await EmergencyPresetsCodec.Parse("""{"version":0,"recommended_ladder":[{"id":"a","label":"A"}]}""").Should().BeNull();
        await ReferenceEquals(EmergencyPresetsCodec.Resolve("garbage"), EmergencyPresetsCodec.Fallback).Should().BeTrue();
    }

    [Test]
    public async Task Store_SavesOnlyValidJsonAndLoadsTheFallbackOtherwise()
    {
        var dir = NewTempDir();
        var path = Path.Combine(dir, "emergency-presets-cache.json");
        try
        {
            await EmergencyPresetsStore.HasOnlineCopy(path).Should().BeFalse();
            await ReferenceEquals(EmergencyPresetsStore.Load(path), EmergencyPresetsCodec.Fallback).Should().BeTrue();
            await EmergencyPresetsStore.Save("not json", path).Should().BeFalse();
            await EmergencyPresetsStore.HasOnlineCopy(path).Should().BeFalse();

            var good = """{"version":1,"updated_at":"2027-01-03","recommended_ladder":[{"id":"a","label":"A"}],"cdn_fronting_hints":{"sni":["chatgpt.com"]}}""";
            await EmergencyPresetsStore.Save(good, path).Should().BeTrue();
            await EmergencyPresetsStore.HasOnlineCopy(path).Should().BeTrue();
            var loaded = EmergencyPresetsStore.Load(path);
            await loaded.UpdatedAt.Should().BeEqualTo("2027-01-03");
            await loaded.Sni.Should().Contain("chatgpt.com");
            // Missing lists fall back to the bundled ones.
            await loaded.DohBootstrap.Count.Should().BeEqualTo(3);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
