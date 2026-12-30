using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using ServiceLib.Common;

namespace ServiceLib.Tests.Common;

/// <summary>
/// SaeidP Sp3: the streaming backup archive that backs up and restores the
/// config folder (guiConfigs). The old restore copied the folder to
/// guiTemps, zipped it with CompressionLevel.SmallestSize on the UI thread
/// and extracted entries by entry.Name (flattening sub-folders).
/// </summary>
[NotInParallel]
public class BackupArchiveTests
{
    private static string NewTempDir()
    {
        // The sandbox /tmp is small; the workspace has room for a real backup.
        var root = Path.Combine("/workspace/.scratch", "backup-tests", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(root);
        return root;
    }

    private static void SafeDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
        catch
        {
            // best effort
        }
    }

    [Test]
    public async Task CreateAndExtractRoundTripKeepsFilesAndSubFolders()
    {
        var root = NewTempDir();
        try
        {
            var configDir = Path.Combine(root, "guiConfigs");
            Directory.CreateDirectory(Path.Combine(configDir, "aether"));
            Directory.CreateDirectory(Path.Combine(configDir, "custom"));
            await File.WriteAllTextAsync(Path.Combine(configDir, "guiNConfig.json"), "{\"x\":1}");
            await File.WriteAllBytesAsync(Path.Combine(configDir, "guiNDB.db"), new byte[] { 1, 2, 3, 4, 5 });
            await File.WriteAllTextAsync(Path.Combine(configDir, "aether", "aether-masque.toml"), "key=value");
            await File.WriteAllTextAsync(Path.Combine(configDir, "custom", "my.json"), "{}");

            var zip = Path.Combine(root, "SaeidP_Backup_2026-12-30_10-00.zip");
            await (await BackupArchive.CreateAsync(configDir, zip)).Should().BeTrue();

            using (var archive = ZipFile.OpenRead(zip))
            {
                var names = archive.Entries.Select(e => e.FullName).ToList();
                await names.Should().Contain("guiConfigs/guiNConfig.json");
                await names.Should().Contain("guiConfigs/aether/aether-masque.toml");
            }

            var target = Path.Combine(root, "restored");
            var report = await BackupArchive.ExtractAsync(zip, target);
            await report.Extracted.Should().BeEqualTo(4);
            await report.Skipped.Should().BeEqualTo(0);
            await (await File.ReadAllTextAsync(Path.Combine(target, "guiNConfig.json"))).Should().BeEqualTo("{\"x\":1}");
            // The sub-folder survives (the old entry.Name extraction flattened it away).
            await (await File.ReadAllTextAsync(Path.Combine(target, "aether", "aether-masque.toml"))).Should().BeEqualTo("key=value");
            await (await File.ReadAllBytesAsync(Path.Combine(target, "guiNDB.db"))).Should().BeEquivalentTo(new byte[] { 1, 2, 3, 4, 5 });
        }
        finally
        {
            SafeDelete(root);
        }
    }

    [Test]
    public async Task ExtractsAnOlderBackupMadeFromAParentFolder()
    {
        // Backups made by earlier builds: the config folder was copied to a
        // temp folder and zipped with CreateFromDirectory(..., true), so the
        // entries are "guiConfigs/<file>" (and a wrapped parent is handled too).
        var root = NewTempDir();
        try
        {
            var parent = Path.Combine(root, "v2rayN_tmp");
            Directory.CreateDirectory(Path.Combine(parent, "guiConfigs"));
            await File.WriteAllTextAsync(Path.Combine(parent, "guiConfigs", "guiNConfig.json"), "{}");
            var zip = Path.Combine(root, "backup_2026-12-29_08-00.zip");
            ZipFile.CreateFromDirectory(Path.Combine(parent, "guiConfigs"), zip, CompressionLevel.SmallestSize, true);

            var target = Path.Combine(root, "guiConfigs");
            var report = await BackupArchive.ExtractAsync(zip, target);
            await report.Extracted.Should().BeEqualTo(1);
            await File.Exists(Path.Combine(target, "guiNConfig.json")).Should().BeTrue();

            // Wrapped in a parent folder as well: still lands in the config root.
            var wrapped = Path.Combine(root, "wrapped.zip");
            ZipFile.CreateFromDirectory(parent, wrapped, CompressionLevel.Optimal, true);
            var target2 = Path.Combine(root, "guiConfigs2");
            var report2 = await BackupArchive.ExtractAsync(wrapped, target2);
            await report2.Extracted.Should().BeEqualTo(1);
            await File.Exists(Path.Combine(target2, "guiNConfig.json")).Should().BeTrue();
        }
        finally
        {
            SafeDelete(root);
        }
    }

    [Test]
    public async Task ExtractRefusesEntriesThatEscapeTheConfigFolder()
    {
        var root = NewTempDir();
        try
        {
            var zip = Path.Combine(root, "evil.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                var good = archive.CreateEntry("guiConfigs/guiNConfig.json");
                await using (var w = new StreamWriter(good.Open()))
                {
                    await w.WriteAsync("{}");
                }
                var evil = archive.CreateEntry("guiConfigs/../outside.txt");
                await using (var w = new StreamWriter(evil.Open()))
                {
                    await w.WriteAsync("nope");
                }
            }
            var target = Path.Combine(root, "config", "guiConfigs");
            var report = await BackupArchive.ExtractAsync(zip, target);
            await report.Extracted.Should().BeEqualTo(1);
            await report.Skipped.Should().BeEqualTo(1);
            await File.Exists(Path.Combine(target, "guiNConfig.json")).Should().BeTrue();
            await File.Exists(Path.Combine(root, "config", "outside.txt")).Should().BeFalse();
        }
        finally
        {
            SafeDelete(root);
        }
    }

    [Test]
    public async Task NewPathIsFasterThanTheOldCopyAndSmallestSizePath()
    {
        // The exact old path (BackupAndRestoreViewModel before Sp3):
        // CopyDirectory to guiTemps + CreateZipFileFromDirectory(SmallestSize)
        // + ZipExtractToFile (synchronous, entry.Name).
        var root = NewTempDir();
        try
        {
            var configDir = Path.Combine(root, "guiConfigs");
            Directory.CreateDirectory(configDir);
            var sb = new StringBuilder();
            for (var i = 0; i < 40000; i++)
            {
                sb.Append($"{{\"IndexId\":\"{Guid.NewGuid()}\",\"Remarks\":\"config-{i}\",\"Address\":\"www.{i}.example.com\",\"Port\":443,\"ProtoExtra\":\"{{\\\"Flow\\\":\\\"\\\",\\\"SsMethod\\\":\\\"aes-128-gcm\\\"}}\"}}\n");
            }
            await File.WriteAllTextAsync(Path.Combine(configDir, "guiNDB.db"), sb.ToString());
            var blob = new byte[6_000_000];
            new Random(9).NextBytes(blob);
            await File.WriteAllBytesAsync(Path.Combine(configDir, "psiphon-state.dat"), blob);

            // old path
            var oldZip = Path.Combine(root, "old.zip");
            var swOld = Stopwatch.StartNew();
            var tempRoot = Path.Combine(root, "v2rayN_tmp");
            FileUtils.CopyDirectory(configDir, Path.Combine(tempRoot, "guiConfigs"), false, true, "");
            FileUtils.CreateFromDirectory(tempRoot, oldZip);
            var oldExtract = Path.Combine(root, "old-out");
            Directory.CreateDirectory(oldExtract);
            FileUtils.ZipExtractToFile(oldZip, oldExtract, "");
            var oldMs = swOld.ElapsedMilliseconds;

            // new path
            var newZip = Path.Combine(root, "new.zip");
            var swNew = Stopwatch.StartNew();
            await (await BackupArchive.CreateAsync(configDir, newZip)).Should().BeTrue();
            var report = await BackupArchive.ExtractAsync(newZip, Path.Combine(root, "new-out"));
            var newMs = swNew.ElapsedMilliseconds;
            await report.Extracted.Should().BeEqualTo(2);

            await newMs.Should().BeLessThanOrEqualTo(Math.Max(oldMs, 50));
        }
        finally
        {
            SafeDelete(root);
        }
    }

    [Test]
    public async Task AFullBackupWithManyFilesAndALargeDbCreatesAndRestoresInSeconds()
    {
        // The complaint: a full backup restore took 3–4 minutes. A folder of
        // ~20 MB (a large guiNDB.db, a Psiphon datastore-like blob and a
        // few hundred small files) must back up and restore in seconds.
        var root = NewTempDir();
        try
        {
            var configDir = Path.Combine(root, "guiConfigs");
            Directory.CreateDirectory(configDir);
            var sb = new StringBuilder();
            for (var i = 0; i < 40000; i++)
            {
                sb.Append($"{{\"IndexId\":\"{Guid.NewGuid()}\",\"Remarks\":\"config-{i}\",\"Address\":\"www.{i}.example.com\",\"Port\":443,\"ProtoExtra\":\"{{\\\"Flow\\\":\\\"\\\",\\\"SsMethod\\\":\\\"aes-128-gcm\\\"}}\"}}\n");
            }
            await File.WriteAllTextAsync(Path.Combine(configDir, "guiNDB.db"), sb.ToString());
            var blob = new byte[6_000_000];
            new Random(7).NextBytes(blob);
            await File.WriteAllBytesAsync(Path.Combine(configDir, "psiphon-state.dat"), blob);
            var sub = Path.Combine(configDir, "custom");
            Directory.CreateDirectory(sub);
            for (var i = 0; i < 300; i++)
            {
                await File.WriteAllTextAsync(Path.Combine(sub, $"cfg-{i}.json"), $"{{\"outbounds\":[{{\"id\":{i}}}]}}");
            }

            var zip = Path.Combine(root, "SaeidP_Backup_full.zip");
            var sw = Stopwatch.StartNew();
            await (await BackupArchive.CreateAsync(configDir, zip)).Should().BeTrue();
            var createMs = sw.ElapsedMilliseconds;

            var target = Path.Combine(root, "restored");
            sw.Restart();
            var report = await BackupArchive.ExtractAsync(zip, target);
            var extractMs = sw.ElapsedMilliseconds;

            await report.Extracted.Should().BeEqualTo(302);
            await report.Skipped.Should().BeEqualTo(0);
            await (new FileInfo(Path.Combine(target, "guiNDB.db")).Length)
                .Should().BeEqualTo(new FileInfo(Path.Combine(configDir, "guiNDB.db")).Length);
            await File.Exists(Path.Combine(target, "custom", "cfg-299.json")).Should().BeTrue();
            // Generous ceiling for slow CI disks; the old synchronous path and
            // SmallestSize took minutes on a folder of this size in real use.
            await (createMs + extractMs).Should().BeLessThan(15000L);
        }
        finally
        {
            SafeDelete(root);
        }
    }
}
