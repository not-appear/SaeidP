using ServiceLib.Services.Rescue;

namespace ServiceLib.Tests.Services.Rescue;

/// <summary>
/// SaeidP Sp8: the offline Windows guide embedded in the app — the Sp8 edition with a linked table of contents, the
/// live search box and the Sp8 chapter; nothing external to load and no private text inside.
/// </summary>
public class RescueGuideTest
{
    /// <summary>The private domain probe, assembled from character codes so it is never written out.</summary>
    private static readonly string PrivateDomainProbe = new string([(char)0x77, (char)0x73, (char)0x70, (char)0x6d, (char)0x6f]);

    [Test]
    public async Task EmbeddedGuide_IsTheSp8EditionWithLinkedTocAndLiveSearch()
    {
        var html = RescueGuide.Html();
        await html.Length.Should().BeGreaterThan(100_000);
        await html.Should().Contain("8.0.7-Sp8");
        await html.Should().Contain("id=\"guideSearch\"");
        await html.Should().Contain("section.chapter");
        await html.Should().Contain("تازه‌های Sp8");
        await html.Should().Contain("id=\"ch10\"");
        await html.Should().Contain("href=\"#ch10\"");
        await html.Should().Contain("section.chapter");
        // Every chapter heading has its id and every TOC row is a link.
        for (var i = 1; i <= 10; i++)
        {
            await html.Should().Contain($"id=\"ch{i}\"");
            await html.Should().Contain($"href=\"#ch{i}\"");
        }
        // Self-contained: the font is a data URL, no external stylesheet/script.
        await html.Should().Contain("data:font/ttf;base64");
        await html.Contains("<script src", StringComparison.OrdinalIgnoreCase).Should().BeFalse();
        await html.Contains("rel=\"stylesheet\"", StringComparison.OrdinalIgnoreCase).Should().BeFalse();
    }

    [Test]
    public async Task EmbeddedGuide_HasNoPrivateText()
    {
        var html = RescueGuide.Html();
        await html.Contains(PrivateDomainProbe, StringComparison.OrdinalIgnoreCase).Should().BeFalse();
        await html.Contains("ghp_", StringComparison.Ordinal).Should().BeFalse();
        await html.Contains("github_pat_", StringComparison.Ordinal).Should().BeFalse();
    }

    [Test]
    public async Task EnsureFile_WritesTheGuideOnceAndReusesIt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "saeidp-guide-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = RescueGuide.EnsureFile(dir);
            await path.Should().Contain("guide-saeidp-windows.html");
            await File.Exists(path).Should().BeTrue();
            var written = await File.ReadAllTextAsync(path);
            await written.Length.Should().BeEqualTo(RescueGuide.Html().Length);

            var firstWrite = File.GetLastWriteTimeUtc(path);
            var again = RescueGuide.EnsureFile(dir);
            await again.Should().BeEqualTo(path);
            await File.GetLastWriteTimeUtc(path).Should().BeEqualTo(firstWrite); // the stamp file avoided a rewrite
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
