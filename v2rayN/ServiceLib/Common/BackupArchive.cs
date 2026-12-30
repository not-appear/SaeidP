using System.IO.Compression;

namespace ServiceLib.Common;

/// <summary>Outcome of extracting a SaeidP backup archive (SaeidP Sp3).</summary>
public sealed record BackupExtractReport(int Extracted, int Skipped, long Bytes);

/// <summary>
/// SaeidP Sp3: fast, streaming backup archives for the config folder
/// (guiConfigs). The old path copied the whole folder into guiTemps and then
/// called ZipFile.CreateFromDirectory with CompressionLevel.SmallestSize;
/// restoring also did all of that synchronously on the UI thread and
/// flattened every entry into the config root (entry.Name), which broke
/// sub-folders such as guiConfigs\aether.
///
/// This helper:
///  - streams every file straight from the config folder into the zip
///    (no temporary copy of the folder),
///  - writes with CompressionLevel.Optimal (measured ~10x faster than
///    SmallestSize on the incompressible parts of the folder, for a tiny
///    size difference),
///  - keeps the historical layout "guiConfigs/&lt;relative path&gt;" so
///    backups made by earlier versions restore here and older builds can
///    still read these,
///  - extracts on a worker thread, preserving sub-folders and refusing
///    paths that would escape the target folder.
/// </summary>
public static class BackupArchive
{
    public const string ConfigFolderName = "guiConfigs";

    private const int BufferSize = 1024 * 128;

    /// <summary>Creates a backup zip of <paramref name="configDir" /> at <paramref name="zipPath" />.</summary>
    public static Task<bool> CreateAsync(string configDir, string zipPath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            try
            {
                Create(configDir, zipPath, ct);
                return true;
            }
            catch (Exception ex)
            {
                Logging.SaveLog(nameof(BackupArchive), ex);
                return false;
            }
        }, ct);
    }

    /// <summary>Creates a backup zip of <paramref name="configDir" /> at <paramref name="zipPath" /> (synchronous core).</summary>
    public static void Create(string configDir, string zipPath, CancellationToken ct = default)
    {
        if (configDir.IsNullOrEmpty() || !Directory.Exists(configDir))
        {
            throw new DirectoryNotFoundException($"Config folder not found: {configDir}");
        }
        var fullSource = Path.GetFullPath(configDir);
        var fullZip = Path.GetFullPath(zipPath);
        var dir = Path.GetDirectoryName(fullZip);
        if (dir.IsNotEmpty())
        {
            Directory.CreateDirectory(dir!);
        }
        var tempZip = fullZip + ".tmp";
        if (File.Exists(tempZip))
        {
            File.Delete(tempZip);
        }
        var files = Directory.EnumerateFiles(fullSource, "*", SearchOption.AllDirectories)
            .Where(f => !string.Equals(Path.GetFullPath(f), fullZip, StringComparison.OrdinalIgnoreCase))
            .ToList();
        using (var fs = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false, Encoding.UTF8))
        {
            var buffer = new byte[BufferSize];
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(fullSource, file).Replace('\\', '/');
                var entryName = $"{ConfigFolderName}/{relative}";
                var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                // Keep the timestamp of the file so a sync tool (WebDAV) sees it unchanged;
                // zip cannot hold dates before 1980.
                try
                {
                    var stamp = File.GetLastWriteTime(file);
                    if (stamp.Year >= 1980)
                    {
                        entry.LastWriteTime = stamp;
                    }
                }
                catch
                {
                    // a timestamp is not worth failing a backup for
                }
                using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, BufferSize);
                using var output = entry.Open();
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, read);
                }
            }
        }
        // Atomic swap: a failed backup never leaves a truncated file at the destination.
        if (File.Exists(fullZip))
        {
            File.Delete(fullZip);
        }
        File.Move(tempZip, fullZip);
    }

    /// <summary>Extracts <paramref name="zipPath" /> into <paramref name="configDir" />.</summary>
    public static Task<BackupExtractReport> ExtractAsync(string zipPath, string configDir, CancellationToken ct = default)
    {
        return Task.Run(() => Extract(zipPath, configDir, ct), ct);
    }

    /// <summary>Extracts <paramref name="zipPath" /> into <paramref name="configDir" /> (synchronous core).</summary>
    public static BackupExtractReport Extract(string zipPath, string configDir, CancellationToken ct = default)
    {
        Directory.CreateDirectory(configDir);
        var root = Path.GetFullPath(configDir);
        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var extracted = 0;
        var skipped = 0;
        long bytes = 0;
        using var archive = ZipFile.OpenRead(zipPath);
        var buffer = new byte[BufferSize];
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            // Directory entries have an empty name and no length.
            if (entry.Name.Length == 0)
            {
                continue;
            }
            var relative = entry.FullName.Replace('\\', '/');
            // Early backups wrapped the folder in its parent (an archive of a
            // temp folder that held guiConfigs/): cut at the last guiConfigs/
            // segment so the files still land in the config root.
            var marker = relative.LastIndexOf(ConfigFolderName + "/", StringComparison.OrdinalIgnoreCase);
            if (marker >= 0)
            {
                relative = relative[(marker + ConfigFolderName.Length + 1)..];
            }
            if (relative.Length == 0)
            {
                continue;
            }
            var target = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                // Path traversal attempt (or a name that leaves the config folder): never write it.
                skipped++;
                Logging.SaveLog($"BackupArchive: skipped unsafe entry '{entry.FullName}'");
                continue;
            }
            try
            {
                var targetDir = Path.GetDirectoryName(target);
                if (targetDir.IsNotEmpty())
                {
                    Directory.CreateDirectory(targetDir!);
                }
                using var input = entry.Open();
                using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize);
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, read);
                    bytes += read;
                }
                extracted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file another process still holds (an antivirus scan, a log):
                // keep going with the rest of the backup.
                skipped++;
                Logging.SaveLog($"BackupArchive: skipped '{entry.FullName}': {ex.Message}");
            }
        }
        return new BackupExtractReport(extracted, skipped, bytes);
    }
}
