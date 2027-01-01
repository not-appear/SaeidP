using ServiceLib.Services.Smart;
using ServiceLib.ViewModels;

namespace ServiceLib.Tests.Services.Smart;

/// <summary>
/// SaeidP Sp8: the network history (last worked) — the 50-record cap, the adapter kind added to each record (legacy
/// records without one read as «other»), the kind filter, newest-first order and the Persian relative time text.
/// </summary>
public class NetworkMemorySp8Test
{
    private static readonly DateTime Now = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task RememberNetwork_CapsAtFiftyAndKeepsTheNewest()
    {
        var smart = new SmartItem();
        for (var i = 0; i < 60; i++)
        {
            SmartLogic.RememberNetwork(smart, $"net-{i:00}", $"cfg-{i:00}", EConfigType.VLESS, Now.AddMinutes(-i), SmartLogic.NetworkKindWifi);
        }
        await smart.Networks.Count.Should().BeEqualTo(SmartLogic.MaxNetworkRecords);
        await SmartLogic.MaxNetworkRecords.Should().BeEqualTo(50);
        await smart.Networks.Should().Contain(t => t.Fingerprint == "net-00");
        await smart.Networks.Any(t => t.Fingerprint == "net-59").Should().BeFalse();
        await smart.Networks.All(t => t.Kind == SmartLogic.NetworkKindWifi).Should().BeTrue();
    }

    [Test]
    public async Task RememberNetwork_UpdatesKindAndKeepsOldKindWhenNotGiven()
    {
        var smart = new SmartItem();
        SmartLogic.RememberNetwork(smart, "net-a", "cfg-1", EConfigType.VLESS, Now, SmartLogic.NetworkKindWifi);
        await smart.Networks[0].Kind.Should().BeEqualTo(SmartLogic.NetworkKindWifi);

        // A later update without a kind keeps the known one.
        SmartLogic.RememberNetwork(smart, "net-a", "cfg-2", EConfigType.Hysteria2, Now.AddMinutes(5));
        await smart.Networks.Count.Should().BeEqualTo(1);
        await smart.Networks[0].Kind.Should().BeEqualTo(SmartLogic.NetworkKindWifi);
        await smart.Networks[0].Protocol.Should().BeEqualTo("Hysteria2");

        SmartLogic.RememberNetwork(smart, "net-a", "cfg-2", EConfigType.Hysteria2, Now.AddMinutes(6), "Ethernet");
        await smart.Networks[0].Kind.Should().BeEqualTo(SmartLogic.NetworkKindEthernet);
    }

    [Test]
    [Arguments(NetworkInterfaceType.Wireless80211, "wifi")]
    [Arguments(NetworkInterfaceType.Ethernet, "ethernet")]
    [Arguments(NetworkInterfaceType.GigabitEthernet, "ethernet")]
    [Arguments(NetworkInterfaceType.Ppp, "other")]
    [Arguments(NetworkInterfaceType.Tunnel, "other")]
    public async Task NetworkKindFrom_MapsWindowsAdapterTypes(NetworkInterfaceType type, string expected)
    {
        await SmartLogic.NetworkKindFrom(type).Should().BeEqualTo(expected);
    }

    [Test]
    public async Task NetworkHistory_FiltersByKindNewestFirstAndLegacyReadsOther()
    {
        var smart = new SmartItem();
        smart.Networks.Add(new NetworkMemoryItem { Fingerprint = "net-legacy", IndexId = "legacy", Protocol = "VLESS", UpdatedUtc = Now.AddHours(-3) });
        SmartLogic.RememberNetwork(smart, "net-wifi", "w", EConfigType.VLESS, Now.AddMinutes(-10), SmartLogic.NetworkKindWifi);
        SmartLogic.RememberNetwork(smart, "net-eth", "e", EConfigType.Trojan, Now.AddMinutes(-5), SmartLogic.NetworkKindEthernet);

        var all = SmartLogic.NetworkHistory(smart, SmartLogic.NetworkFilterAll);
        await all.Count.Should().BeEqualTo(3);
        await all[0].Fingerprint.Should().BeEqualTo("net-eth");
        await all[1].Fingerprint.Should().BeEqualTo("net-wifi");
        await all[2].Fingerprint.Should().BeEqualTo("net-legacy");

        await SmartLogic.NetworkHistory(smart, SmartLogic.NetworkKindWifi).Select(t => t.Fingerprint).SequenceEqual(["net-wifi"]).Should().BeTrue();
        await SmartLogic.NetworkHistory(smart, SmartLogic.NetworkKindEthernet).Select(t => t.Fingerprint).SequenceEqual(["net-eth"]).Should().BeTrue();
        await SmartLogic.NetworkHistory(smart, SmartLogic.NetworkKindOther).Select(t => t.Fingerprint).SequenceEqual(["net-legacy"]).Should().BeTrue();

        await SmartLogic.NetworkKindLabel(null).Should().BeEqualTo("سایر");
        await SmartLogic.NetworkKindLabel("wifi").Should().BeEqualTo("وای‌فای");
        await SmartLogic.NetworkKindLabel("ethernet").Should().BeEqualTo("اترنت");
        await SmartLogic.NetworkKindLabel("ethernet ").Should().BeEqualTo("اترنت");
    }

    [Test]
    public async Task NetworkForFingerprint_FindsTheCurrentNetworkRecord()
    {
        var smart = new SmartItem();
        SmartLogic.RememberNetwork(smart, "net-home", "home-best", EConfigType.VLESS, Now, SmartLogic.NetworkKindWifi);
        await (SmartLogic.NetworkForFingerprint(smart, "net-home")?.IndexId ?? string.Empty).Should().BeEqualTo("home-best");
        await SmartLogic.NetworkForFingerprint(smart, "net-elsewhere").Should().BeNull();
        await SmartLogic.NetworkForFingerprint(smart, null).Should().BeNull();
    }

    [Test]
    public async Task FilterKey_MapsTheFourChips()
    {
        await NetworkHistoryViewModel.FilterKey(0).Should().BeEqualTo(SmartLogic.NetworkFilterAll);
        await NetworkHistoryViewModel.FilterKey(1).Should().BeEqualTo(SmartLogic.NetworkKindWifi);
        await NetworkHistoryViewModel.FilterKey(2).Should().BeEqualTo(SmartLogic.NetworkKindEthernet);
        await NetworkHistoryViewModel.FilterKey(3).Should().BeEqualTo(SmartLogic.NetworkKindOther);
        await NetworkHistoryViewModel.FilterKey(99).Should().BeEqualTo(SmartLogic.NetworkFilterAll);
    }

    [Test]
    public async Task RelativeFa_ReadsLikePersian()
    {
        await NetworkHistoryViewModel.RelativeFa(Now, Now.AddSeconds(-20)).Should().BeEqualTo("همین حالا");
        await NetworkHistoryViewModel.RelativeFa(Now, Now.AddMinutes(-5)).Should().BeEqualTo("۵ دقیقه پیش");
        await NetworkHistoryViewModel.RelativeFa(Now, Now.AddHours(-3)).Should().BeEqualTo("۳ ساعت پیش");
        await NetworkHistoryViewModel.RelativeFa(Now, Now.AddDays(-4)).Should().BeEqualTo("۴ روز پیش");
        await NetworkHistoryViewModel.RelativeFa(Now, default).Should().BeEqualTo("—");
        // Older than a month falls back to a plain date.
        await NetworkHistoryViewModel.RelativeFa(Now, Now.AddDays(-90)).Should().Contain("2026-");
    }
}
