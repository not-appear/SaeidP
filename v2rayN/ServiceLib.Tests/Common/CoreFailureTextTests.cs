namespace ServiceLib.Tests.Common;

/// <summary>
/// SaeidP Sp5: when a core exits at once on a bad configuration (e.g. Xray
/// refusing dialMode Decoy222), the snackbar shows the core's own concise
/// failure line instead of only "Failed to run Core". These tests pin how
/// that one line is picked out of the core's output.
/// </summary>
public class CoreFailureTextTests
{
    [Test]
    public async Task Pick_XrayDecoy222Refusal_GivesTheConciseErrorLine()
    {
        var output = new[]
        {
            "Xray 26.12.27 (Xray, Penetrates Everything.) Custom (go1.24.5 windows/amd64)",
            "A unified platform for anti-censorship.",
            "Failed to start: main: failed to load config files: [config.json] infra/conf: dialMode \"Decoy222\" works only on Linux, Android and Windows, except embed",
        };

        var picked = CoreFailureText.Pick(output);

        await picked.Should().StartWith("Failed to start:");
        await picked!.Contains("dialMode").Should().BeTrue();
        await picked.Contains("Decoy222").Should().BeTrue();
        await picked.Contains("works only on").Should().BeTrue();
    }

    [Test]
    public async Task Pick_NoMarker_FallsBackToLastNonEmptyLine()
    {
        await CoreFailureText.Pick(["line one", "", "   ", null, "last line"])
            .Should().BeEqualTo("last line");
        await CoreFailureText.Pick([]).Should().BeNull();
        await CoreFailureText.Pick(null).Should().BeNull();
        await CoreFailureText.Pick([null, " ", string.Empty]).Should().BeNull();
    }

    [Test]
    public async Task Pick_CollapsesWhitespaceAndShortensVeryLongLines()
    {
        var picked = CoreFailureText.Pick(["  Failed to start:   bad\tconfig\r\n"]);
        await picked.Should().BeEqualTo("Failed to start: bad config");

        var huge = "Failed to start: " + new string('x', CoreFailureText.MaxLength * 2);
        var shortened = CoreFailureText.Pick([huge]);
        await shortened!.Length.Should().BeEqualTo(CoreFailureText.MaxLength);
        await shortened.EndsWith("…").Should().BeTrue();
    }

    [Test]
    public async Task Pick_LastFailureLineWins()
    {
        var picked = CoreFailureText.Pick(
        [
            "Failed to start: first attempt failed",
            "retrying",
            "Failed to start: invalid dialMode: Decoy222.",
        ]);

        await picked.Should().BeEqualTo("Failed to start: invalid dialMode: Decoy222.");
    }
}
