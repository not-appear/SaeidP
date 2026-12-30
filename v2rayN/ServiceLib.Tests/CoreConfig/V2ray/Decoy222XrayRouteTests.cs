namespace ServiceLib.Tests.CoreConfig.V2ray;

/// <summary>
/// SaeidP Sp5: on Windows, every Decoy222 profile that is not run through
/// sing-box tls.spoof (TUN on, not administrator, or not translatable) goes
/// straight to Xray with streamSettings.sockopt.dialMode unchanged — like
/// upstream PattN. These tests pin that the Xray config carries the dialMode
/// value and that the sing-box route is left alone where it is not allowed
/// (whether it is allowed is Decoy222Logic.UseSingboxSpoof, tested in
/// Decoy222LogicTests).
/// </summary>
public class Decoy222XrayRouteTests
{
    [Test]
    public async Task XrayOutbound_CarriesDecoy222DialModeUnchanged()
    {
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        node.Network = nameof(ETransport.ws);
        node.StreamSecurity = Global.StreamSecurity;
        node.DialMode = "Decoy222.auto.chatgpt.com";
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray);

        var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();

        await result.Success.Should().BeTrue().Because(result.Msg ?? string.Empty);
        var proxy = JsonNode.Parse(result.Data!.ToString()!)["outbounds"]!.AsArray()
            .First(outbound => outbound!["tag"]!.GetValue<string>() == Global.ProxyTag)!;
        await proxy["streamSettings"]!["sockopt"]!["dialMode"]!.GetValue<string>()
            .Should().BeEqualTo("Decoy222.auto.chatgpt.com");
    }

    [Test]
    public async Task GetCoreChoice_LeavesXray_WhereSingboxSpoofIsNotAllowed()
    {
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        node.ConfigType = EConfigType.VLESS;
        node.Network = nameof(ETransport.ws);
        node.StreamSecurity = Global.StreamSecurity;
        node.DialMode = "Decoy222.auto.chatgpt.com";
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        CoreConfigTestFactory.BindAppManagerConfig(config);

        // Not Windows (or not elevated / TUN on): UseSingboxSpoof is false, so
        // the normal routing stands — Xray for a VLESS profile.
        var choice = AppManager.Instance.GetCoreChoice(node, node.ConfigType);

        await choice.Core.Should().BeEqualTo(ECoreType.Xray);
    }
}
