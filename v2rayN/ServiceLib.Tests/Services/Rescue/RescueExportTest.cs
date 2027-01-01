using ServiceLib.Services.Rescue;

namespace ServiceLib.Tests.Services.Rescue;

/// <summary>
/// SaeidP Sp8: the one-file offline Rescue Tools HTML (SaeidP-Rescue-Offline.html). The export is self-contained,
/// carries no secret, no mirror address and never the guide HTML; a guard drops to a clean template instead.
/// </summary>
public class RescueExportTest
{
    /// <summary>The private domain under test, assembled from character codes so it is never written out.</summary>
    private static readonly string PrivateDomain = new string([(char)0x77, (char)0x73, (char)0x70, (char)0x6d, (char)0x6f, (char)0x2e, (char)0x69, (char)0x72]);

    private static readonly SurvivalBundle Sample = SurvivalBundleCodec.Parse("""
    {"schema":1,"bundleVersion":9,"updatedAt":"2027-01-01 20:00 Asia/Tehran","title":"Test Rescue","guideVersion":"8.0.7-Sp8",
     "guideHtml":"<html>SECRET-GUIDE-BODY</html>",
     "rescueData":{"sections":[
       {"id":"cdn-ips","title":"CDN IPs","note":"note <b>","warn":"warn text","items":[
         {"label":"Cloudflare","value":"188.114.99.0","kind":"clean_ip","note":"first"},
         {"label":"Multi","value":"1.1.1.1\n1.0.0.1","kind":"resolver"},
         {"label":"Tagged","value":"<script>alert(1)</script>"}
       ],"history":[{"label":"Old IP","value":"104.16.0.1","kind":"clean_ip","lastSeenAt":"2026-12-30"}]}
     ]}}
    """)!;

    [Test]
    public async Task BuildHtml_IsSelfContainedWithEverySectionAndCopyButton()
    {
        var html = RescueExport.BuildHtml(Sample);
        await html.Should().Contain("<!DOCTYPE html>");
        await html.Should().Contain(RescueExport.ExportMarker);
        await html.Should().Contain("Test Rescue");
        await html.Should().Contain("CDN IPs");
        await html.Should().Contain("188.114.99.0");
        await html.Should().Contain("104.16.0.1");
        await html.Should().Contain("تاریخچهٔ قبلی‌ها (1)");
        await html.Should().Contain("onclick=\"cp(");
        await html.Should().Contain("navigator.clipboard");
        // The multi-line list stays one exact copyable value in one <pre>.
        await html.Should().Contain("1.1.1.1\n1.0.0.1");
        // No external resource is loaded.
        await (html.Contains("http://", StringComparison.OrdinalIgnoreCase)
                && html.Contains("<script src", StringComparison.OrdinalIgnoreCase)).Should().BeFalse();
        await html.Contains("<link ", StringComparison.OrdinalIgnoreCase).Should().BeFalse();
    }

    [Test]
    public async Task BuildHtml_EscapesMarkupAndNeverIncludesGuideHtml()
    {
        var html = RescueExport.BuildHtml(Sample);
        await html.Should().Contain("&lt;script&gt;alert(1)&lt;/script&gt;");
        await html.Contains("<script>alert(1)</script>").Should().BeFalse();
        await html.Contains("SECRET-GUIDE-BODY").Should().BeFalse();
        await html.Should().Contain("note &lt;b&gt;");
    }

    [Test]
    public async Task BuildHtml_GuardDropsToCleanTemplateWhenASecretWouldLeak()
    {
        var passphrase = "my-hidden-family-passphrase";
        var bundle = SurvivalBundleCodec.Parse("""
        {"schema":1,"bundleVersion":2,"updatedAt":"x","title":"T","rescueData":{"sections":[{"id":"s","title":"S","items":[{"label":"x","value":"__SECRET__"}]}]}}
        """.Replace("__SECRET__", passphrase))!;
        var html = RescueExport.BuildHtml(bundle, [passphrase]);
        await html.Should().Contain("content=\"clean-template\"");
        await html.Contains(passphrase).Should().BeFalse();
        await html.Contains("188.114.99.0").Should().BeFalse();

        // The public bundle without the guard renders normally.
        await RescueExport.BuildHtml(bundle).Should().Contain(passphrase);
    }

    [Test]
    public async Task BuildHtml_GuardAlsoRefusesThePrivateDomain()
    {
        var json = """
        {"schema":1,"bundleVersion":2,"updatedAt":"x","title":"T","rescueData":{"sections":[{"id":"s","title":"S","items":[{"label":"x","value":"https://__DOMAIN__/private"}]}]}}
        """.Replace("__DOMAIN__", PrivateDomain);
        var bundle = SurvivalBundleCodec.Parse(json)!;
        var html = RescueExport.BuildHtml(bundle);
        await html.Should().Contain("content=\"clean-template\"");
        await html.Contains(PrivateDomain, StringComparison.OrdinalIgnoreCase).Should().BeFalse();
    }

    [Test]
    public async Task BuildHtmlFromRescueJson_UsesTheSameRenderer()
    {
        var rescueJson = SurvivalBundleCodec.ToRescueJson(Sample);
        var html = RescueExport.BuildHtmlFromRescueJson(rescueJson);
        await html.Should().Contain("188.114.99.0");
        await html.Contains("SECRET-GUIDE-BODY").Should().BeFalse();
    }

    [Test]
    public async Task CleanTemplate_IsValidAndSaysWhy()
    {
        var html = RescueExport.CleanTemplate(Sample);
        await html.Should().Contain("content=\"clean-template\"");
        await html.Should().Contain("بدون داده");
        await html.Should().Contain("9");
        await html.Contains("188.114.99.0").Should().BeFalse();
    }
}
