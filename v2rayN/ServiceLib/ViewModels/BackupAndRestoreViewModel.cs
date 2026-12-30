namespace ServiceLib.ViewModels;

public partial class BackupAndRestoreViewModel : MyReactiveObject
{
    private readonly string _guiConfigs = "guiConfigs";
    // SaeidP Sp2: SaeidP's backup name — SaeidP_Backup_YYYY-MM-DD_HH-mm.zip
    // (no '/' because Windows file names forbid it). Restoring reads any zip
    // the user picks, so older backup_*.zip files stay restorable.
    public const string BackupFilePrefix = "SaeidP_Backup_";

    public static string BackupFileNameAt(DateTime now, int collision = 0)
        => $"{BackupFilePrefix}{now:yyyy-MM-dd_HH-mm}{(collision > 0 ? $"_{collision}" : string.Empty)}.zip";

    /// <summary>The suggested file name for the Save dialog (the new format).</summary>
    public static string BackupFileNameSuggestion(DateTime? now = null)
        => BackupFileNameAt(now ?? DateTime.Now);

    private static string BackupFileName => BackupFileNameSuggestion();

    public ReactiveCommand<RxVoid, RxVoid> RemoteBackupCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> RemoteRestoreCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> WebDavCheckCmd { get; }

    [Reactive]
    public partial WebDavItem SelectedSource { get; set; }

    [Reactive]
    public partial string OperationMsg { get; set; } = string.Empty;

    public BackupAndRestoreViewModel()
    {
        _config = ConfigTextHandler.Config;

        WebDavCheckCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await WebDavCheck();
        });
        RemoteBackupCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await RemoteBackup();
        });
        RemoteRestoreCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            await RemoteRestore();
        });

        SelectedSource = JsonUtils.DeepCopy(_config.WebDavItem);
    }

    private void DisplayOperationMsg(string msg = "")
    {
        OperationMsg = msg;
    }

    private async Task WebDavCheck()
    {
        DisplayOperationMsg();
        _config.WebDavItem = SelectedSource;
        _ = await ConfigTextHandler.SaveConfig();

        var result = await WebDavManager.Instance.CheckConnection();
        if (result)
        {
            DisplayOperationMsg(ResUI.OperationSuccess);
        }
        else
        {
            DisplayOperationMsg(WebDavManager.Instance.GetLastError());
        }
    }

    private async Task RemoteBackup()
    {
        DisplayOperationMsg();
        var fileName = Utils.GetBackupPath(BackupFileName);
        var result = await CreateZipFileFromDirectory(fileName);
        if (result)
        {
            var result2 = await WebDavManager.Instance.PutFile(fileName);
            if (result2)
            {
                DisplayOperationMsg(ResUI.OperationSuccess);
                return;
            }
        }

        DisplayOperationMsg(WebDavManager.Instance.GetLastError());
    }

    private async Task RemoteRestore()
    {
        DisplayOperationMsg();
        var fileName = Utils.GetTempPath(Utils.GetGuid());
        var result = await WebDavManager.Instance.GetRawFile(fileName);
        if (result)
        {
            await LocalRestore(fileName);
            return;
        }

        DisplayOperationMsg(WebDavManager.Instance.GetLastError());
    }

    public async Task<bool> LocalBackup(string fileName)
    {
        DisplayOperationMsg();
        var result = await CreateZipFileFromDirectory(fileName);
        if (result)
        {
            DisplayOperationMsg(ResUI.OperationSuccess);
        }
        else
        {
            DisplayOperationMsg(WebDavManager.Instance.GetLastError());
        }

        return result;
    }

    public async Task LocalRestore(string fileName)
    {
        DisplayOperationMsg();
        if (fileName.IsNullOrEmpty())
        {
            return;
        }
        //exist
        if (!File.Exists(fileName))
        {
            return;
        }
        //check
        var lstFiles = FileUtils.GetFilesFromZip(fileName);
        if (lstFiles is null || !lstFiles.Any(t => t.Contains(_guiConfigs)))
        {
            DisplayOperationMsg(ResUI.LocalRestoreInvalidZipTips);
            return;
        }

        // SaeidP Sp3: the restore runs off the UI thread with progress text
        // and timing logs. The old path copied the whole config folder into
        // guiTemps, zipped it with CompressionLevel.SmallestSize and
        // extracted synchronously, freezing the window for the whole restore.
        var total = Stopwatch.StartNew();
        var backupMs = 0L;
        var exitMs = 0L;
        var extractMs = 0L;

        //backup first (unique name if one for this minute exists already)
        var now = DateTime.Now;
        var fileBackup = Utils.GetBackupPath(BackupFileNameAt(now));
        for (var collision = 1; File.Exists(fileBackup) && collision < 100; collision++)
        {
            fileBackup = Utils.GetBackupPath(BackupFileNameAt(now, collision));
        }
        DisplayOperationMsg("Backing up the current settings first…");
        var backupWatch = Stopwatch.StartNew();
        var result = await CreateZipFileFromDirectory(fileBackup);
        backupMs = backupWatch.ElapsedMilliseconds;
        if (result)
        {
            DisplayOperationMsg("Stopping the core and saving state…");
            var exitWatch = Stopwatch.StartNew();
            await AppManager.Instance.AppExitAsync(false);
            await SQLiteHelper.Instance.DisposeDbConnectionAsync();
            exitMs = exitWatch.ElapsedMilliseconds;

            DisplayOperationMsg("Restoring the backup…");
            var extractWatch = Stopwatch.StartNew();
            var toPath = Utils.GetConfigPath();
            var report = await BackupArchive.ExtractAsync(fileName, toPath);
            extractMs = extractWatch.ElapsedMilliseconds;
            Logging.SaveLog(
                $"LocalRestore: files={report.Extracted} skipped={report.Skipped} bytes={report.Bytes} " +
                $"backupMs={backupMs} exitMs={exitMs} extractMs={extractMs} totalMs={total.ElapsedMilliseconds}");

            if (Utils.IsWindows())
            {
                ProcUtils.RebootAsAdmin(false);
            }
            else
            {
                if (Utils.UpgradeAppExists(out var upgradeFileName))
                {
                    _ = ProcUtils.ProcessStart(upgradeFileName, Global.RebootAs, Utils.StartupPath());
                }
            }
            AppManager.Instance.Shutdown(true);
        }
        else
        {
            DisplayOperationMsg(WebDavManager.Instance.GetLastError());
        }
    }

    private async Task<bool> CreateZipFileFromDirectory(string fileName)
    {
        if (fileName.IsNullOrEmpty())
        {
            return false;
        }

        // SaeidP Sp3: stream guiConfigs straight into the zip (BackupArchive);
        // no temporary copy, CompressionLevel.Optimal, keeps the
        // "guiConfigs/<file>" layout every SaeidP/PattN backup has.
        return await BackupArchive.CreateAsync(Utils.GetConfigPath(), fileName);
    }
}
