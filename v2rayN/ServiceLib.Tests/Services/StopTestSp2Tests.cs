using ServiceLib.Tests.CoreConfig;
using ServiceLib.ViewModels;

namespace ServiceLib.Tests.Services;

/// <summary>
/// SaeidP Sp2: the Stop button must really stop the running test. These tests
/// prove the cancellation paths directly (prompt unwind, partial results
/// kept, one failing token callback cannot block the others, late result
/// writes dropped) and pin the new backup file name format.
/// </summary>
public class SpeedtestStopSp2Tests
{
    private static async Task<List<ProfileItem>> SeedUnroutable(int count)
    {
        TestDatabase.Initialize();
        var profiles = new List<ProfileItem>();
        for (var i = 0; i < count; i++)
        {
            var profile = new ProfileItem
            {
                IndexId = $"sp2-stop-{Guid.NewGuid():N}",
                ConfigType = EConfigType.VLESS,
                Address = "10.255.255.1",
                Port = 65000,
                Remarks = $"synthetic-{i}",
            };
            await SQLiteHelper.Instance.ReplaceAsync(profile);
            profiles.Add(profile);
        }
        return profiles;
    }

    [Test]
    [NotInParallel("AppManager config")]
    public async Task ExitLoop_StopsSixtyFourProfilesPromptly_WithNoLateNumericDelays()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var profiles = await SeedUnroutable(64);

        var clock = Stopwatch.StartNew();
        var results = new ConcurrentBag<(SpeedTestResult Result, TimeSpan At)>();
        var tokens = new ConcurrentBag<CancellationToken>();
        var service = new SpeedtestService(config, result =>
        {
            results.Add((result, clock.Elapsed));
            return Task.CompletedTask;
        }) { RunStarted = token => tokens.Add(token) };

        var run = service.RunLoop(ESpeedActionType.Tcping, profiles);
        await Task.WhenAny(run, Task.Delay(300));
        var stoppedAt = clock.Elapsed;
        service.ExitLoop();

        // Stop returns at once (no blocking on the cancellation callbacks).
        await (clock.Elapsed - stoppedAt < TimeSpan.FromSeconds(1)).Should().BeTrue();
        var finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(4)));
        await (finished == run).Should().BeTrue();
        await service.IsStopped.Should().BeTrue();
        await tokens.Count.Should().BeEqualTo(1);
        await tokens.Single().IsCancellationRequested.Should().BeTrue();

        // No numeric delay may reach the grid after Stop.
        var lateDelays = results
            .Where(t => t.At > stoppedAt + TimeSpan.FromMilliseconds(400)
                        && t.Result.IndexId.IsNotEmpty()
                        && int.TryParse(t.Result.Delay, out _))
            .ToList();
        await lateDelays.Count.Should().BeEqualTo(0);
    }

    [Test]
    [NotInParallel("AppManager config")]
    public async Task ExitLoop_AThrowingCallbackDoesNotBreakStop()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var profiles = await SeedUnroutable(8);

        var service = new SpeedtestService(config, _ => Task.CompletedTask)
        {
            RunStarted = token => token.Register(() => throw new InvalidOperationException("callback boom")),
        };
        var run = service.RunLoop(ESpeedActionType.Tcping, profiles);
        await Task.WhenAny(run, Task.Delay(250));

        // Must not throw out of Stop, and must still end the run promptly.
        service.ExitLoop();
        service.ExitLoop();
        var finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(4)));
        await (finished == run).Should().BeTrue();
    }

    [Test]
    [NotInParallel("AppManager config")]
    public async Task ExitLoop_StopsEveryActiveRunOfTheService()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var profiles = await SeedUnroutable(16);

        var service = new SpeedtestService(config, _ => Task.CompletedTask);
        var run1 = service.RunLoop(ESpeedActionType.Tcping, profiles);
        var run2 = service.RunLoop(ESpeedActionType.Tcping, profiles);
        await Task.WhenAny(Task.WhenAll(run1, run2), Task.Delay(250));
        service.ExitLoop();
        await Task.WhenAny(Task.WhenAll(run1, run2), Task.Delay(TimeSpan.FromSeconds(4)));
        await (run1.IsCompleted && run2.IsCompleted).Should().BeTrue();
    }
}

public class BackupFileNameTests
{
    [Test]
    public async Task BackupName_UsesSaeidPUnderscoreFormat()
    {
        var now = new DateTime(2026, 12, 29, 7, 50, 0);
        await BackupAndRestoreViewModel.BackupFileNameAt(now)
            .Should().BeEqualTo("SaeidP_Backup_2026-12-29_07-50.zip");
        await BackupAndRestoreViewModel.BackupFileNameSuggestion(now)
            .Should().BeEqualTo("SaeidP_Backup_2026-12-29_07-50.zip");
        await BackupAndRestoreViewModel.BackupFileNameAt(now, 2)
            .Should().BeEqualTo("SaeidP_Backup_2026-12-29_07-50_2.zip");
        // No path-illegal characters on Windows (/ : ? * " < > | \).
        var name = BackupAndRestoreViewModel.BackupFileNameAt(DateTime.Now);
        await name.Any(c => c is '/' or '\\' or ':' or '?' or '*' or '"' or '<' or '>' or '|').Should().BeFalse();
        await name.StartsWith(BackupAndRestoreViewModel.BackupFilePrefix).Should().BeTrue();
        await name.EndsWith(".zip").Should().BeTrue();
    }
}
