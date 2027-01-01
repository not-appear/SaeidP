using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace ServiceLib.Services.Rescue;

/// <summary>
/// SaeidP Sp8: the full offline Windows guide that travels inside the app (the Sp8 edition of tutorial 05:
/// linked table of contents, live search, the Sp8 chapter). It is an embedded resource, written next to the app's
/// config files when opened and shown in the system's default browser — no network, no WebView host needed, the
/// fonts and every diagram are inside the one HTML file.
/// </summary>
public static class RescueGuide
{
    public const string ResourceName = "ServiceLib.Assets.docs.guide-saeidp-windows.html";
    public const string FileName = "guide-saeidp-windows.html";
    public const string DirName = "docs";
    private const string StampName = "guide-saeidp-windows.sha256";

    /// <summary>The guide HTML as it ships in the app (empty string only if the resource was stripped).</summary>
    public static string Html()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream == null)
            {
                return string.Empty;
            }
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch
        {
            return string.Empty;
        }
    }

    public static string DefaultDir => Path.Combine(Utils.GetConfigPath(), DirName);

    /// <summary>
    /// Writes the guide to <paramref name="dir" /> when it is missing or differs from what ships (a small stamp file
    /// avoids rewriting a 600 KB file on every open). Returns the file path, or empty when the resource is missing.
    /// </summary>
    public static string EnsureFile(string dir)
    {
        var html = Html();
        if (html.Length == 0)
        {
            return string.Empty;
        }
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, FileName);
            var stamp = Path.Combine(dir, StampName);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(html)));
            var stamped = File.Exists(stamp) ? (File.ReadAllText(stamp) ?? string.Empty).Trim() : string.Empty;
            if (!File.Exists(path) || stamped != hash)
            {
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, html, new UTF8Encoding(false));
                File.Move(tmp, path, overwrite: true);
                File.WriteAllText(stamp, hash);
            }
            return path;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>Opens the offline guide in the system's default browser; false when the file could not be prepared.</summary>
    public static bool OpenInBrowser(string? dir = null)
    {
        var path = EnsureFile(dir ?? DefaultDir);
        if (path.Length == 0)
        {
            return false;
        }
        ProcUtils.ProcessStart(path);
        return true;
    }
}
