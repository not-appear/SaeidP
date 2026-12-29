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

        //backup first (unique name if one for this minute exists already)
        var now = DateTime.Now;
        var fileBackup = Utils.GetBackupPath(BackupFileNameAt(now));
        for (var collision = 1; File.Exists(fileBackup) && collision < 100; collision++)
        {
            fileBackup = Utils.GetBackupPath(BackupFileNameAt(now, collision));
        }
        var result = await CreateZipFileFromDirectory(fileBackup);
        if (result)
        {
            await AppManager.Instance.AppExitAsync(false);
            await SQLiteHelper.Instance.DisposeDbConnectionAsync();

            var toPath = Utils.GetConfigPath();
            FileUtils.ZipExtractToFile(fileName, toPath, "");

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

        var configDir = Utils.GetConfigPath();
        var configDirZipTemp = Utils.GetTempPath($"v2rayN_{DateTime.Now:yyyyMMddHHmmss}");
        var configDirTemp = Path.Combine(configDirZipTemp, _guiConfigs);

        FileUtils.CopyDirectory(configDir, configDirTemp, false, true, "");
        var ret = FileUtils.CreateFromDirectory(configDirZipTemp, fileName);
        Directory.Delete(configDirZipTemp, true);
        return await Task.FromResult(ret);
    }
}
