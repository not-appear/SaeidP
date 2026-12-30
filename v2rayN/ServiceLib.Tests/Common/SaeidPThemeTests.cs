namespace ServiceLib.Tests.Common;

// SaeidP (SaeidPG layer): calm AMOLED palette & 3-state connection visual.
public class SaeidPThemeTests
{
    [Test]
    public async Task ConnectionState_IsThreeState_WithEmeraldOnlyWhenConnected()
    {
        var connected = SaeidPTheme.ResolveConnectionState(isCoreRunning: true, isPowerBusy: false);
        await connected.Should().BeEqualTo(SaeidPTheme.ConnectionVisualState.Connected);
        await SaeidPTheme.ConnectionBorderHex(connected).Should().BeEqualTo(SaeidPTheme.EmeraldHex);
        await SaeidPTheme.PowerCaptionHex(connected).Should().BeEqualTo(SaeidPTheme.EmeraldHex);
        await SaeidPTheme.PowerCircleHex(connected).Should().BeEqualTo(SaeidPTheme.EmeraldHex);

        var connecting = SaeidPTheme.ResolveConnectionState(isCoreRunning: false, isPowerBusy: true);
        await connecting.Should().BeEqualTo(SaeidPTheme.ConnectionVisualState.Connecting);
        await SaeidPTheme.ConnectionBorderHex(connecting).Should().BeEqualTo(SaeidPTheme.ConnectAmberHex);
        await SaeidPTheme.PowerCaptionHex(connecting).Should().BeEqualTo(SaeidPTheme.ConnectAmberTextHex);
        await (SaeidPTheme.PowerCircleHex(connecting) != SaeidPTheme.EmeraldHex).Should().BeTrue();

        var disconnected = SaeidPTheme.ResolveConnectionState(isCoreRunning: false, isPowerBusy: false);
        await disconnected.Should().BeEqualTo(SaeidPTheme.ConnectionVisualState.Disconnected);
        await SaeidPTheme.ConnectionBorderHex(disconnected).Should().BeEqualTo(SaeidPTheme.SurfaceBorderHex);
        await SaeidPTheme.PowerCaptionHex(disconnected).Should().BeEqualTo(SaeidPTheme.MutedGrayHex);
        await (SaeidPTheme.PowerCircleHex(disconnected) != SaeidPTheme.EmeraldHex).Should().BeTrue();
    }

    [Test]
    public async Task RunningCoreStaysConnectedWhileBusyReloading()
    {
        var state = SaeidPTheme.ResolveConnectionState(isCoreRunning: true, isPowerBusy: true);
        await state.Should().BeEqualTo(SaeidPTheme.ConnectionVisualState.Connected);
    }

    [Test]
    public async Task Palette_MatchesSaeidPGConstantValues()
    {
        await SaeidPTheme.BackgroundHex.Should().BeEqualTo("#0B0F14");
        await SaeidPTheme.SurfaceHex.Should().BeEqualTo("#111820");
        await SaeidPTheme.SurfaceBorderHex.Should().BeEqualTo("#1E293B");
        await SaeidPTheme.EmeraldHex.Should().BeEqualTo("#10B981");
        await SaeidPTheme.ConnectAmberHex.Should().BeEqualTo("#F59E0B");
        await SaeidPTheme.ConnectAmberTextHex.Should().BeEqualTo("#FBBF24");
        await SaeidPTheme.MutedGrayHex.Should().BeEqualTo("#94A3B8");
        await SaeidPTheme.OobCyanHex.Should().BeEqualTo("#38BDF8");
    }
}
