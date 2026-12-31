using System.IO.Compression;
using ServiceLib.Services.SaeidPgImport;
using ServiceLib.Tests.CoreConfig;
using static ServiceLib.Tests.Services.SaeidPgImport.SaeidPgImportTestData;

namespace ServiceLib.Tests.Services.SaeidPgImport;

/// <summary>
/// SaeidP Sp6: the import engine against the real SQLite test database and config object —
/// Merge vs Replace (single group / all groups), single-group filtering, Custom raw config
/// files, Own List + routing rules, the Iran preset mode, skipped counts and the safety backup.
/// </summary>
// Same constraint as the other tests that swap the global AppManager config (ConfigState.Instance.Current)
// and touch guiNDB.db: never run alongside the others. SaeidP Sp7: exclusive — plain [NotInParallel], since a keyed
// group still overlaps tests that carry no key and swap the config or the test database.
[NotInParallel]
public class SaeidPgImportServiceTests
{
    private static Config Setup()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        config.DirectExceptionsItem = new DirectExceptionsItem();
        config.SmartItem = new SmartItem();
        CoreConfigTestFactory.BindAppManagerConfig(config);
        TestDatabase.Initialize();
        return config;
    }

    private static async Task<SaeidPgBackup> OpenBackupAsync(byte[] zip)
    {
        var result = SaeidPgBackupReader.Open(zip, "SaeidPG_Backup_test.zip");
        await result.Status.Should().BeEqualTo(SaeidPgOpenStatus.Ok);
        return result.Backup!;
    }

    private static async Task CleanupSubsAndProfiles(IEnumerable<string> subIds, string? safetyBackupPath = null)
    {
        foreach (var subId in subIds)
        {
            await ConfigDbHandler.RemoveServersViaSubid(subId, false);
            await SQLiteHelper.Instance.ExecuteAsync("delete from SubItem where Id = ?", subId);
        }
        if (safetyBackupPath.IsNotEmpty() && File.Exists(safetyBackupPath))
        {
            try
            {
                File.Delete(safetyBackupPath);
            }
            catch
            {
                // best effort
            }
        }
    }

    private static SaeidPgImportOptions ImportOptions(string scopeKey = SaeidPgImportOptions.AllScope, bool replace = false) => new()
    {
        ScopeKey = scopeKey,
        Replace = replace,
        ImportSubscriptions = true,
        ImportRules = false,
        ImportIranPreset = false,
        CreateSafetyBackup = false,
    };

    [Test]
    public async Task MergeUpdatesMatchingSubscriptionAndProfilesKeepsUnrelatedGroupsAndMakesASafetyBackup()
    {
        var config = Setup();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var url = $"https://example.com/sub-{suffix}";
        var existingSubId = $"exist-sub-{suffix}";
        var otherSubId = $"other-sub-{suffix}";
        var androidSubId = Guid.NewGuid().ToString(); // "sub-<guid>" ids are the phone's own UUIDs
        var safetyPath = (string?)null;

        try
        {
            // Existing subscription on Windows with the same URL, one profile matching the phone's
            // VLESS server and one older profile the phone does not have.
            await SQLiteHelper.Instance.ReplaceAsync(new SubItem
            {
                Id = existingSubId, Remarks = "Old Windows name", Url = url, SubItemType = ESubItemType.Subscription, Sort = 10,
            });
            var mappedVless = SaeidPgImportMapper.MapProfile(Entry(Vless()), existingSubId).Profile!;
            mappedVless.IndexId = $"keep-{suffix}";
            mappedVless.Remarks = "Old remarks";
            mappedVless.IsFavorite = true;
            await SQLiteHelper.Instance.ReplaceAsync(mappedVless);
            var oldOnly = new ProfileItem
            {
                IndexId = $"oldonly-{suffix}", ConfigType = EConfigType.VLESS, Subid = existingSubId, Remarks = "Old only",
                Address = "old.example.com", Port = 443, Password = "old-pass", Network = "raw",
            };
            await SQLiteHelper.Instance.ReplaceAsync(oldOnly);

            // An unrelated group that the import must never touch.
            await SQLiteHelper.Instance.ReplaceAsync(new SubItem
            {
                Id = otherSubId, Remarks = "Unrelated", Url = $"https://other.example/{suffix}", SubItemType = ESubItemType.Subscription, Sort = 5,
            });
            var otherProfile = new ProfileItem
            {
                IndexId = $"other-{suffix}", ConfigType = EConfigType.Trojan, Subid = otherSubId, Remarks = "Other",
                Address = "other.example.com", Port = 443, Password = "p", StreamSecurity = "tls", Network = "raw",
            };
            await SQLiteHelper.Instance.ReplaceAsync(otherProfile);

            // The phone backup: same subscription URL under its own Android id, the same VLESS server
            // (different remarks) plus a new Shadowsocks config.
            var backup = await OpenBackupAsync(BuildBackupZip(
            [
                new GroupSpec(androidSubId, Subscription("Phone Sub", url), [
                    new ProfileSpec("android-g1", Vless("Phone remarks")),
                    new ProfileSpec("android-g2", Shadowsocks("Phone SS")),
                ]),
            ]));

            var options = ImportOptions();
            options.CreateSafetyBackup = true;
            var result = await SaeidPgImportService.ImportAsync(backup, options);
            safetyPath = result.SafetyBackupPath;

            await result.Error.Should().BeNull();
            await result.Success.Should().BeTrue();
            await result.SubscriptionsAdded.Should().BeEqualTo(0);
            await result.SubscriptionsUpdated.Should().BeEqualTo(1);
            await result.ProfilesAdded.Should().BeEqualTo(1);
            await result.ProfilesUpdated.Should().BeEqualTo(1);
            await result.ProfilesRemoved.Should().BeEqualTo(0);

            // Safety backup to guiBackups/SaeidP_Backup_YYYY-MM-DD_HH-mm.zip, holding the config folder.
            await safetyPath!.Contains("guiBackups").Should().BeTrue();
            await Path.GetFileName(safetyPath).StartsWith("SaeidP_Backup_").Should().BeTrue();
            await File.Exists(safetyPath).Should().BeTrue();
            using (var archive = ZipFile.OpenRead(safetyPath))
            {
                await archive.Entries.Any(e => e.FullName == "guiConfigs/guiNDB.db").Should().BeTrue();
            }

            // The existing subscription was updated in place (no duplicate by URL).
            var subs = await SQLiteHelper.Instance.TableAsync<SubItem>().ToListAsync();
            await subs.Count(t => t.Url == url).Should().BeEqualTo(1);
            await subs.Single(t => t.Url == url).Id.Should().BeEqualTo(existingSubId);
            await subs.Single(t => t.Url == url).Remarks.Should().BeEqualTo("Phone Sub");

            // The matching VLESS profile was updated in place: same IndexId, kept the star, new remarks.
            var kept = await ConfigDbQuery.GetProfileItem($"keep-{suffix}");
            await kept.Should().NotBeNull();
            await kept!.Remarks.Should().BeEqualTo("Phone remarks");
            await kept.IsFavorite.Should().BeTrue();
            await kept.Subid.Should().BeEqualTo(existingSubId);

            // New profile added under the existing sub; the older profile the phone lacks is kept.
            var profiles = await ConfigDbQuery.ProfileItems(existingSubId) ?? [];
            await profiles.Count.Should().BeEqualTo(3);
            await profiles.Any(t => t.Remarks == "Phone SS" && t.ConfigType == EConfigType.Shadowsocks).Should().BeTrue();
            await profiles.Any(t => t.IndexId == $"oldonly-{suffix}").Should().BeTrue();

            // The unrelated group is untouched.
            var otherProfiles = await ConfigDbQuery.ProfileItems(otherSubId) ?? [];
            await otherProfiles.Count.Should().BeEqualTo(1);
            await otherProfiles[0].Remarks.Should().BeEqualTo("Other");
            await config.IndexId.Should().BeEqualTo(string.Empty); // Merge does not change the selected config
        }
        finally
        {
            await CleanupSubsAndProfiles([existingSubId, otherSubId, androidSubId], safetyPath);
        }
    }

    [Test]
    public async Task SingleGroupScopeImportsOnlyThatGroupAndSkipsGlobalSections()
    {
        var config = Setup();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var subA = Guid.NewGuid().ToString();
        var subB = Guid.NewGuid().ToString();
        try
        {
            var backup = await OpenBackupAsync(BuildBackupZip(
            [
                new GroupSpec(subA, Subscription($"Group A {suffix}", $"https://example.com/a-{suffix}"), [
                    new ProfileSpec("a1", Vless("A1", "a1.example.com")),
                ]),
                new GroupSpec(subB, Subscription($"Group B {suffix}", $"https://example.com/b-{suffix}"), [
                    new ProfileSpec("b1", Vless("B1", "b1.example.com")),
                ]),
            ],
            iranMode: "iran",
            directLines: ["example.com"],
            directEnabled: true,
            rules: [new SaeidPgRulesetJson { Id = "r", Remarks = "LAN", Ip = ["geoip:private"], OutboundTag = "direct" }]));

            var options = new SaeidPgImportOptions
            {
                ScopeKey = "sub:" + subA,
                Replace = false,
                ImportSubscriptions = true,
                ImportRules = true,
                ImportIranPreset = true,
                CreateSafetyBackup = false,
            };
            var result = await SaeidPgImportService.ImportAsync(backup, options);

            await result.Success.Should().BeTrue();
            await result.GroupsImported.Should().BeEqualTo(1);
            await result.SubscriptionsAdded.Should().BeEqualTo(1);
            await result.ProfilesAdded.Should().BeEqualTo(1);

            var subs = await SQLiteHelper.Instance.TableAsync<SubItem>().ToListAsync();
            await subs.Any(t => t.Id == subA).Should().BeTrue();
            await subs.Any(t => t.Id == subB).Should().BeFalse();

            var profiles = await ConfigDbQuery.ProfileItems(subA) ?? [];
            await profiles.Count.Should().BeEqualTo(1);
            await profiles[0].Remarks.Should().BeEqualTo("A1");

            // Global sections are not applied with a single-group scope.
            await result.OwnListApplied.Should().BeFalse();
            await config.DirectExceptionsItem!.Entries.Count.Should().BeEqualTo(0);
            await result.RoutingSetUpdated.Should().BeFalse();
            await result.IranPresetApplied.Should().BeFalse();
            await config.SmartItem!.IranPresetEnabled.Should().BeFalse();
            var routings = await ConfigDbQuery.RoutingItems() ?? [];
            await routings.Any(t => t.Remarks == SaeidPgImportMapper.PhoneRoutingRemarks).Should().BeFalse();
        }
        finally
        {
            await CleanupSubsAndProfiles([subA, subB]);
        }
    }

    [Test]
    public async Task ReplaceSingleGroupReplacesItsProfilesAndDeletesOldCustomFiles()
    {
        var config = Setup();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var url = $"https://example.com/replace-{suffix}";
        var existingSubId = $"replace-sub-{suffix}";
        var androidSubId = Guid.NewGuid().ToString();
        var customFile = $"oldcustom-{suffix}.json";
        try
        {
            await SQLiteHelper.Instance.ReplaceAsync(new SubItem
            {
                Id = existingSubId, Remarks = "Before", Url = url, SubItemType = ESubItemType.Subscription, Sort = 20,
            });
            await SQLiteHelper.Instance.ReplaceAsync(new ProfileItem
            {
                IndexId = $"r1-{suffix}", ConfigType = EConfigType.VLESS, Subid = existingSubId, Remarks = "Old 1",
                Address = "old1.example.com", Port = 443, Password = "p1", Network = "raw",
            });
            await File.WriteAllTextAsync(Utils.GetConfigPath(customFile), "{}");
            await SQLiteHelper.Instance.ReplaceAsync(new ProfileItem
            {
                IndexId = $"r2-{suffix}", ConfigType = EConfigType.Custom, Subid = existingSubId, Remarks = "Old custom",
                Address = customFile,
            });

            var backup = await OpenBackupAsync(BuildBackupZip(
            [
                new GroupSpec(androidSubId, Subscription("After", url), [
                    new ProfileSpec("n1", Vless("New 1", "new1.example.com")),
                ]),
            ]));

            var result = await SaeidPgImportService.ImportAsync(backup, ImportOptions("sub:" + androidSubId, replace: true));

            await result.Success.Should().BeTrue();
            await result.ProfilesRemoved.Should().BeEqualTo(2);
            await result.SubscriptionsUpdated.Should().BeEqualTo(1);
            await result.ProfilesAdded.Should().BeEqualTo(1);

            var profiles = await ConfigDbQuery.ProfileItems(existingSubId) ?? [];
            await profiles.Count.Should().BeEqualTo(1);
            await profiles[0].Remarks.Should().BeEqualTo("New 1");
            // The old Custom profile's raw file is gone (RemoveServersViaSubid deletes it).
            await File.Exists(Utils.GetConfigPath(customFile)).Should().BeFalse();
            var sub = await ConfigDbQuery.GetSubItem(existingSubId);
            await sub!.Remarks.Should().BeEqualTo("After");
        }
        finally
        {
            await CleanupSubsAndProfiles([existingSubId, androidSubId]);
        }
    }

    [Test]
    public async Task ReplaceAllWipesSubscriptionsProfilesAndWritesCustomRawConfigFiles()
    {
        var config = Setup();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var oldSubId = $"wipe-sub-{suffix}";
        var oldCustomFile = $"wipecustom-{suffix}.json";
        var newSubId = Guid.NewGuid().ToString();
        var customProfileIds = new List<string>();
        try
        {
            await SQLiteHelper.Instance.ReplaceAsync(new SubItem
            {
                Id = oldSubId, Remarks = "Old to be wiped", Url = $"https://old.example/{suffix}", SubItemType = ESubItemType.Subscription, Sort = 1,
            });
            await File.WriteAllTextAsync(Utils.GetConfigPath(oldCustomFile), "{}");
            await SQLiteHelper.Instance.ReplaceAsync(new ProfileItem
            {
                IndexId = $"wipe-p-{suffix}", ConfigType = EConfigType.Custom, Subid = oldSubId, Remarks = "Old custom", Address = oldCustomFile,
            });

            var backup = await OpenBackupAsync(BuildBackupZip(
            [
                new GroupSpec(newSubId, Subscription("Phone group", $"https://new.example/{suffix}"), [
                    new ProfileSpec("n1", Vless("New VLESS", "new-vless.example.com")),
                    new ProfileSpec("n2", Custom("New custom"), CustomRawJson("new-raw")),
                ]),
            ]));

            var result = await SaeidPgImportService.ImportAsync(backup, ImportOptions(replace: true));

            await result.Success.Should().BeTrue();
            await result.ProfilesRemoved.Should().BeGreaterThan(0);
            await result.SubscriptionsRemoved.Should().BeGreaterThan(0);
            await result.ProfilesAdded.Should().BeEqualTo(2);
            await result.CustomConfigsWritten.Should().BeEqualTo(1);

            // Only the imported subscription and its two profiles are left.
            var subs = await SQLiteHelper.Instance.TableAsync<SubItem>().ToListAsync();
            await subs.Count.Should().BeEqualTo(1);
            await subs[0].Id.Should().BeEqualTo(newSubId);
            var profiles = await ConfigDbQuery.ProfileItems(newSubId) ?? [];
            await profiles.Count.Should().BeEqualTo(2);
            await profiles.Any(t => t.Remarks == "Old custom").Should().BeFalse();
            await File.Exists(Utils.GetConfigPath(oldCustomFile)).Should().BeFalse();

            // Custom raw config written to guiConfigs/<guid>.json and Address points at it.
            var custom = profiles.Single(t => t.ConfigType == EConfigType.Custom);
            customProfileIds.Add(custom.IndexId);
            await custom.Address.Should().BeEqualTo($"{custom.IndexId}.json");
            var onDisk = await File.ReadAllTextAsync(Utils.GetConfigPath(custom.Address));
            await onDisk.Should().BeEqualTo(CustomRawJson("new-raw"));

            // The app now points at the imported set: an existing profile is selected and the group filter reset.
            await profiles.Any(t => t.IndexId == config.IndexId).Should().BeTrue();
            await config.SubIndexId.Should().BeEqualTo(string.Empty);

            foreach (var c in customProfileIds)
            {
                var path = Utils.GetConfigPath($"{c}.json");
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
        finally
        {
            await CleanupSubsAndProfiles([oldSubId, newSubId]);
        }
    }

    [Test]
    public async Task SkippedProfilesAreCountedWithTheirReasons()
    {
        var config = Setup();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var subId = Guid.NewGuid().ToString();
        var h2 = Vless("HTTP2 config");
        h2.Network = "h2";
        try
        {
            var backup = await OpenBackupAsync(BuildBackupZip(
            [
                new GroupSpec(subId, Subscription($"Skipped test {suffix}", $"https://example.com/skip-{suffix}"), [
                    new ProfileSpec("ok", Vless("Good", "good.example.com")),
                    new ProfileSpec("h2", h2),
                    new ProfileSpec("grp", new SaeidPgProfileJson { ConfigType = "POLICYGROUP", Remarks = "Group" }),
                ]),
            ]));

            var result = await SaeidPgImportService.ImportAsync(backup, ImportOptions());

            await result.Success.Should().BeTrue();
            await result.ProfilesAdded.Should().BeEqualTo(1);
            await result.ProfilesSkipped.Should().BeEqualTo(2);
            await result.SkippedReasons.Values.Sum().Should().BeEqualTo(2);
            await result.SkippedReasons.Keys.Any(t => t.Contains("HTTP/2")).Should().BeTrue();
            await result.SkippedReasons.Keys.Any(t => t.Contains("Policy group")).Should().BeTrue();
            await (await ConfigDbQuery.ProfileItems(subId) ?? []).Count.Should().BeEqualTo(1);
        }
        finally
        {
            await CleanupSubsAndProfiles([subId]);
        }
    }

    [Test]
    public async Task ImportsOwnListRoutingRulesAndTheIranPresetMode()
    {
        var config = Setup();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var subId = Guid.NewGuid().ToString();
        try
        {
            config.DirectExceptionsItem = new DirectExceptionsItem { Enabled = true, Entries = ["old.example"] };
            config.SimpleDNSItem!.DirectDNS = "old-dns";

            SaeidPgImportOptions RulesOnly(string iranMode) => new()
            {
                ScopeKey = SaeidPgImportOptions.AllScope,
                Replace = false,
                ImportSubscriptions = false,
                ImportRules = true,
                ImportIranPreset = true,
                CreateSafetyBackup = false,
            };

            var zipFor = (string mode) => BuildBackupZip(
            [
                new GroupSpec(subId, Subscription($"Rules {suffix}", $"https://example.com/rules-{suffix}"), [
                    new ProfileSpec("g1", Vless("V", "v.example.com")),
                ]),
            ],
            iranMode: mode,
            directLines: ["example.com", "regexp:^nope$"],
            directEnabled: false,
            rules: [
                new SaeidPgRulesetJson { Id = "r1", Remarks = "LAN direct", Ip = ["geoip:private"], OutboundTag = "direct" },
                new SaeidPgRulesetJson { Id = "r2", Remarks = "App rule", Process = ["com.android.app"], OutboundTag = "proxy" },
            ]);

            // --- iran mode (Merge of Own List + routing rules + preset)
            var r1 = await SaeidPgImportService.ImportAsync(await OpenBackupAsync(zipFor("iran")), RulesOnly("iran"));
            await r1.Success.Should().BeTrue();
            await r1.OwnListApplied.Should().BeTrue();
            await r1.OwnListEntriesAdded.Should().BeEqualTo(1); // old.example kept, example.com added
            await r1.OwnListInvalidSkipped.Should().BeEqualTo(1);
            await config.DirectExceptionsItem.Entries.Should().BeEquivalentTo(new[] { "old.example", "example.com" });
            await config.DirectExceptionsItem.Enabled.Should().BeFalse();

            await r1.RoutingSetUpdated.Should().BeTrue();
            await r1.RoutingRulesImported.Should().BeEqualTo(1);
            await r1.RoutingRulesSkipped.Should().BeEqualTo(1);
            var phoneSet = (await ConfigDbQuery.RoutingItems() ?? []).Single(t => t.Remarks == SaeidPgImportMapper.PhoneRoutingRemarks);
            await phoneSet.RuleNum.Should().BeEqualTo(1);
            var ruleSet = JsonUtils.Deserialize<List<RulesItem>>(phoneSet.RuleSet)!;
            await ruleSet.Single().OutboundTag.Should().BeEqualTo(Global.DirectTag);
            await ruleSet.Single().Remarks.Should().BeEqualTo("LAN direct");

            await r1.IranPresetApplied.Should().BeTrue();
            await r1.IranModeApplied.Should().BeEqualTo("iran");
            await config.SmartItem!.IranPresetEnabled.Should().BeTrue();
            await config.SimpleDNSItem.DirectDNS.Should().BeEqualTo(SmartLogic.IranDirectDns);
            var afterIran = await ConfigDbQuery.RoutingItems() ?? [];
            var active = afterIran.Single(t => t.IsActive);
            await active.Remarks.Should().BeEqualTo(SmartLogic.IranPresetRoutingRemarks);
            // The preset set also has its 5 rules.
            await active.RuleNum.Should().BeEqualTo(SmartLogic.BuildIranPresetRules().Count);

            // --- global mode: preset OFF → Global routing set active, DNS restored
            var r2 = await SaeidPgImportService.ImportAsync(await OpenBackupAsync(zipFor("global")), RulesOnly("global"));
            await r2.Success.Should().BeTrue();
            await config.SmartItem.IranPresetEnabled.Should().BeFalse();
            await config.SimpleDNSItem.DirectDNS.Should().BeEqualTo("old-dns");
            var afterGlobal = await ConfigDbQuery.RoutingItems() ?? [];
            await afterGlobal.Single(t => t.IsActive).Remarks.Should().BeEqualTo(SmartLogic.GlobalRoutingRemarks);
            // Own List in Merge again: no duplicates
            await config.DirectExceptionsItem.Entries.Should().BeEquivalentTo(new[] { "old.example", "example.com" });

            // --- own mode: the SaeidPG routing set becomes active, preset stays off
            var r3 = await SaeidPgImportService.ImportAsync(await OpenBackupAsync(zipFor("own")), RulesOnly("own"));
            await r3.Success.Should().BeTrue();
            await config.SmartItem.IranPresetEnabled.Should().BeFalse();
            var afterOwn = await ConfigDbQuery.RoutingItems() ?? [];
            await afterOwn.Single(t => t.IsActive).Remarks.Should().BeEqualTo(SaeidPgImportMapper.PhoneRoutingRemarks);
        }
        finally
        {
            await CleanupSubsAndProfiles([subId]);
            foreach (var remarks in new[]
                     {
                         SaeidPgImportMapper.PhoneRoutingRemarks, SmartLogic.IranPresetRoutingRemarks, SmartLogic.GlobalRoutingRemarks,
                     })
            {
                await SQLiteHelper.Instance.ExecuteAsync("delete from RoutingItem where Remarks = ?", remarks);
            }
        }
    }

    [Test]
    public async Task ReplaceModeReplacesTheOwnListEntries()
    {
        var config = Setup();
        try
        {
            config.DirectExceptionsItem = new DirectExceptionsItem { Enabled = true, Entries = ["old.example", "keep-or-drop.com"] };
            var backup = await OpenBackupAsync(BuildBackupZip([], directLines: ["fresh.example"], directEnabled: true));
            var options = new SaeidPgImportOptions
            {
                ScopeKey = SaeidPgImportOptions.AllScope,
                Replace = true,
                ImportSubscriptions = false,
                ImportRules = true,
                ImportIranPreset = false,
                CreateSafetyBackup = false,
            };
            var result = await SaeidPgImportService.ImportAsync(backup, options);
            await result.Success.Should().BeTrue();
            await result.OwnListApplied.Should().BeTrue();
            await config.DirectExceptionsItem.Entries.Should().BeEquivalentTo(new[] { "fresh.example" });
            await config.DirectExceptionsItem.Enabled.Should().BeTrue();
        }
        finally
        {
            config.DirectExceptionsItem = new DirectExceptionsItem();
        }
    }
}
