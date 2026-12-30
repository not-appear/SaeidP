using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Extensions;
using ServiceLib.Tests.CoreConfig;
using ServiceLib.ViewModels;
using TUnit.Assertions.Enums;

namespace ServiceLib.Tests.ViewModels;

/// <summary>
/// SaeidP Sp3: the config editor view models, built and saved for every
/// config type against a real test database. A save must never throw an
/// unhandled exception (an exception in the WPF save path closes the dialog
/// and loses the edits); invalid input must come back as a snackbar message
/// instead.
/// </summary>
[NotInParallel("AppManager config")]
public class ConfigEditorSafetyTests
{
    private const string Uuid = "5783a3e7-e373-51cd-8642-c83782b807c5";

    private static Config NewConfig()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        config.CoreBasicItem.DefFingerprint = "chrome";
        config.GuiItem.EnableStatistics = false;
        return config;
    }

    private static ProfileItem NewProfile(EConfigType type, string remarks)
    => new()
    {
        ConfigType = type,
        Remarks = remarks,
        Address = "example.com",
        Port = 443,
        Network = Global.DefaultNetwork,
        StreamSecurity = string.Empty,
        Password = Uuid,
        Username = "user",
        ProtoExtra = "{}",
    };

    private static async Task<ConcurrentQueue<string>> Save(AddServerViewModel vm)
    {
        var shown = new ConcurrentQueue<string>();
        var closed = 0;
        vm.RequestClose += (_, _) => closed++;
        using (AppEvents.SendSnackMsgRequested.AsObservable().Subscribe(shown.Enqueue))
        {
            await vm.SaveCmd.Execute().ToTask();
        }
        return shown;
    }

    private static async Task<ConcurrentQueue<string>> Save(AddServer2ViewModel vm)
    {
        var shown = new ConcurrentQueue<string>();
        using (AppEvents.SendSnackMsgRequested.AsObservable().Subscribe(shown.Enqueue))
        {
            await vm.SaveServerCmd.Execute().ToTask();
        }
        return shown;
    }

    [Test]
    public async Task EveryConfigTypeOpensInTheEditorAndSavesWithoutThrowing()
    {
        TestDatabase.Initialize();
        var config = NewConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);

        var types = new[]
        {
            EConfigType.VMess, EConfigType.VLESS, EConfigType.Trojan, EConfigType.Shadowsocks,
            EConfigType.SOCKS, EConfigType.HTTP, EConfigType.Hysteria2, EConfigType.TUIC,
            EConfigType.WireGuard, EConfigType.Anytls, EConfigType.Naive, EConfigType.MASQUE,
        };

        foreach (var type in types)
        {
            var suffix = Guid.NewGuid().ToString("N")[..8];
            var remark = $"sp3-{type}-{suffix}";
            var vm = ViewModelConfig.With(config, () => new AddServerViewModel(NewProfile(type, remark)));
            await vm.FinalmaskPreset.Matched;
            await vm.CipherSuitesPreset.Matched;
            await vm.DialModePreset.Matched;
            switch (type)
            {
                case EConfigType.Shadowsocks:
                    vm.SsMethod = "aes-128-gcm";
                    break;
                case EConfigType.VMess:
                    vm.VmessSecurity = "auto";
                    break;
                case EConfigType.VLESS:
                    vm.VlessEncryption = Global.None;
                    break;
            }

            var shown = await Save(vm);

            await shown.Should().Contain(ResUI.OperationSuccess).Because(type.ToString());
            var stored = await ConfigDbQuery.GetProfileItem(vm.SelectedSource.IndexId);
            await stored.Should().NotBeNull().Because(type.ToString());
            await stored!.Remarks.Should().BeEqualTo(remark).Because(type.ToString());
            await SQLiteHelper.Instance.DeleteAsync(stored);
        }
    }

    [Test]
    public async Task UnknownCoreTypeIsRefusedWithAMessageInsteadOfThrowing()
    {
        TestDatabase.Initialize();
        var config = NewConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);

        // A core name that is not an ECoreType: used to reach Enum.Parse and
        // throw out of the save.
        var vm = ViewModelConfig.With(config, () => new AddServerViewModel(NewProfile(EConfigType.VLESS, "sp3-bad-core")));
        await vm.FinalmaskPreset.Matched;
        await vm.CipherSuitesPreset.Matched;
        await vm.DialModePreset.Matched;
        vm.VlessEncryption = Global.None;
        vm.CoreType = "not-a-core";

        var shown = await Save(vm);

        await shown.Should().Contain(m => m.Contains("Unknown core type"));
        await shown.Should().NotContain(ResUI.OperationSuccess);

        // The custom-config editor refuses it the same way.
        var custom = ViewModelConfig.With(config, () => new AddServer2ViewModel(NewProfile(EConfigType.Custom, "sp3-bad-core-custom")));
        custom.CoreType = "not-a-core";
        var shown2 = await Save(custom);
        await shown2.Should().Contain(m => m.Contains("Unknown core type"));
        await shown2.Should().NotContain(ResUI.OperationSuccess);
    }

    [Test]
    public async Task EditingAnExistingConfigSavesItsChanges()
    {
        TestDatabase.Initialize();
        var config = NewConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);

        var remark = $"sp3-edit-{Guid.NewGuid().ToString("N")[..8]}";
        var created = ViewModelConfig.With(config, () => new AddServerViewModel(NewProfile(EConfigType.VLESS, remark)));
        await created.FinalmaskPreset.Matched;
        await created.CipherSuitesPreset.Matched;
        await created.DialModePreset.Matched;
        created.VlessEncryption = Global.None;
        await (await Save(created)).Should().Contain(ResUI.OperationSuccess);

        // Re-open the stored profile the way EditServerAsync does (a deep copy
        // of the database row) and save it with new values.
        var stored = await ConfigDbQuery.GetProfileItem(created.SelectedSource.IndexId);
        await stored.Should().NotBeNull();
        var editor = ViewModelConfig.With(config, () => new AddServerViewModel(stored!));
        await editor.FinalmaskPreset.Matched;
        await editor.CipherSuitesPreset.Matched;
        await editor.DialModePreset.Matched;
        editor.SelectedSource.Remarks = remark + "-edited";
        editor.SelectedSource.Address = "edited.example.com";
        editor.SelectedSource.Port = 8443;

        var shown = await Save(editor);

        await shown.Should().Contain(ResUI.OperationSuccess);
        var after = await ConfigDbQuery.GetProfileItem(stored!.IndexId);
        await after!.Remarks.Should().BeEqualTo(remark + "-edited");
        await after.Address.Should().BeEqualTo("edited.example.com");
        await after.Port.Should().BeEqualTo(8443);
        await SQLiteHelper.Instance.DeleteAsync(after);
    }

    [Test]
    public async Task SubscriptionEditorSavesANewSubscriptionWithANewCategory()
    {
        TestDatabase.Initialize();
        var config = NewConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var catName = $"sp3-cat-{suffix}";
        var vm = ViewModelConfig.With(config, () => new SubEditViewModel(new SubItem
        {
            SubItemType = ESubItemType.Subscription,
        }));
        vm.SubItemType = ESubItemType.Subscription;
        vm.SelectedSource.Remarks = $"sp3-sub-{suffix}";
        vm.SelectedSource.Url = $"https://example.test/{suffix}";
        vm.CategoryName = catName;

        var shown = new ConcurrentQueue<string>();
        var closed = 0;
        vm.RequestClose += (_, _) => closed++;
        using (AppEvents.SendSnackMsgRequested.AsObservable().Subscribe(shown.Enqueue))
        {
            await vm.SaveCmd.Execute().ToTask();
        }

        await shown.Should().Contain(ResUI.OperationSuccess);
        await closed.Should().BeEqualTo(1);
        var stored = (await ConfigDbQuery.SubItems())!.FirstOrDefault(t => t.Remarks == $"sp3-sub-{suffix}");
        await stored.Should().NotBeNull();
        await stored!.CategoryName.Should().BeEqualTo(catName);
        // Leave the shared test DB as found: the category exists only for this test.
        if (stored.CategoryId.IsNotEmpty())
        {
            await ConfigDbHandler.DeleteSubCategory(stored.CategoryId!);
        }
        await SQLiteHelper.Instance.DeleteAsync(stored);
    }

    [Test]
    public async Task SubscriptionEditorReportsAnInvalidUrlInsteadOfThrowing()
    {
        TestDatabase.Initialize();
        var config = NewConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);

        var vm = ViewModelConfig.With(config, () => new SubEditViewModel(new SubItem
        {
            SubItemType = ESubItemType.Subscription,
        }));
        vm.SubItemType = ESubItemType.Subscription;
        vm.SelectedSource.Remarks = "sp3-bad-url";
        vm.SelectedSource.Url = "not a url";

        var shown = new ConcurrentQueue<string>();
        using (AppEvents.SendSnackMsgRequested.AsObservable().Subscribe(shown.Enqueue))
        {
            await vm.SaveCmd.Execute().ToTask();
        }

        await shown.Should().Contain(ResUI.InvalidUrlTip);
    }

    [Test]
    public async Task CfDialModeEditorSavesAndReportsBadInputInTheDialog()
    {
        TestDatabase.Initialize();
        var config = NewConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var subId = $"sp3-cf-{suffix}";
        await ConfigDbHandler.AddSubItem(new SubItem
        {
            Id = subId,
            Remarks = "sp3-cf",
            SubItemType = ESubItemType.Subscription,
            Url = $"https://example.test/{subId}",
        });
        await ConfigDbHandler.AddBatchServers(
            $"vless://{Uuid}@a.example.com:443?encryption=none&security=tls&type=tcp&fp=firefox#sp3-cf-{suffix}",
            subId, true);
        var profile = (await ConfigDbQuery.ProfileItems(subId)!).Single();

        var vm = new CfDialModeViewModel(profile);
        vm.Enabled = true;
        vm.IsMode1 = true;
        vm.Ipv4 = "not-an-ip";
        await vm.SaveAsync();
        await vm.ErrorText.Should().Contain("IPv4");

        vm.Ipv4 = "188.114.99.0";
        vm.DecoyDomain = "chatgpt.com";
        var closed = 0;
        vm.RequestClose += (_, _) => closed++;
        await vm.SaveAsync();
        await vm.ErrorText.Should().BeEqualTo(string.Empty);
        await vm.IsModified.Should().BeTrue();
        await closed.Should().BeEqualTo(1);
        var after = await ConfigDbQuery.GetProfileItem(profile.IndexId);
        await after!.CfDialModeEnabled.Should().BeTrue();

        // Switching it off restores the original values.
        var off = new CfDialModeViewModel(after);
        off.Enabled = false;
        await off.SaveAsync();
        var restored = await ConfigDbQuery.GetProfileItem(profile.IndexId);
        await restored!.Address.Should().BeEqualTo("a.example.com");
        await restored.CfDialModeEnabled.Should().BeFalse();

        await SQLiteHelper.Instance.DeleteAsync(restored);
        await SQLiteHelper.Instance.DeleteAsync((await ConfigDbQuery.GetSubItem(subId))!);
    }
}
