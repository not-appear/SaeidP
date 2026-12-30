using System.Text.Json;
using System.Xml.Linq;

namespace ServiceLib.Tests.Common;

/// <summary>
/// SaeidP Sp4: the MaterialDesign BundledTheme colours in App.xaml must be real
/// members of the MaterialDesignColors enums. 8.0.6-Sp3 shipped
/// SecondaryColor="Grey" - Grey only exists in PrimaryColor - and SaeidP.exe died
/// inside Application.InitializeComponent() before any log existed. This test
/// reads the real App.xaml and reflects the restored MaterialDesignColors.dll, so
/// an invalid PrimaryColor/SecondaryColor can never ship again.
/// </summary>
public class AppXamlThemeTests
{
    private static readonly string[] BaseThemes = ["Light", "Dark", "Inherit"];

    [Test]
    public async Task AppXaml_BundledThemeColors_ExistInMaterialDesignColorsEnums()
    {
        var repoRoot = FindRepoRoot();
        var appXamlPath = Path.Combine(repoRoot, "v2rayN", "v2rayN.Windows", "App.xaml");

        var doc = XDocument.Load(appXamlPath);
        var bundledTheme = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "BundledTheme");
        await (bundledTheme != null).Should().BeTrue();

        var primaryColor = bundledTheme!.Attribute("PrimaryColor")?.Value;
        var secondaryColor = bundledTheme.Attribute("SecondaryColor")?.Value;
        var baseTheme = bundledTheme.Attribute("BaseTheme")?.Value;
        await string.IsNullOrWhiteSpace(primaryColor).Should().BeFalse();
        await string.IsNullOrWhiteSpace(secondaryColor).Should().BeFalse();
        await BaseThemes.Contains(baseTheme).Should().BeTrue();

        var dllPath = FindMaterialDesignColorsDll(repoRoot);
        await (dllPath != null).Should().BeTrue();
        var enums = ReadMaterialDesignColorEnums(dllPath!);
        var primaryNames = enums["PrimaryColor"];
        var secondaryNames = enums["SecondaryColor"];

        // The exact MaterialDesignColors failure of 8.0.6-Sp3 (Grey in SecondaryColor)
        // and its fix (Cyan) - kept explicit so the reason stays visible.
        await primaryNames.Contains("Grey").Should().BeTrue();
        await secondaryNames.Contains("Grey").Should().BeFalse();
        await secondaryNames.Contains("Cyan").Should().BeTrue();

        await primaryNames.Contains(primaryColor!).Should().BeTrue();
        await secondaryNames.Contains(secondaryColor!).Should().BeTrue();
    }

    private static Dictionary<string, string[]> ReadMaterialDesignColorEnums(string dllPath)
    {
        var assembly = System.Reflection.Assembly.LoadFrom(dllPath);
        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var name in new[] { "PrimaryColor", "SecondaryColor" })
        {
            var type = assembly.GetType($"MaterialDesignColors.{name}", throwOnError: false);
            result[name] = type == null ? [] : Enum.GetNames(type);
        }
        return result;
    }

    private static string FindRepoRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "v2rayN", "v2rayN.Windows", "App.xaml")))
                {
                    return dir.FullName;
                }
            }
        }
        throw new InvalidOperationException(
            $"Repository root (the folder holding v2rayN/v2rayN.Windows/App.xaml) was not found from {AppContext.BaseDirectory}");
    }

    private static string? FindMaterialDesignColorsDll(string repoRoot)
    {
        var packageRoots = new List<string?>();
        void AddRoot(string? root)
        {
            if (!string.IsNullOrWhiteSpace(root) && !packageRoots.Contains(root))
            {
                packageRoots.Add(root);
            }
        }

        AddRoot(Environment.GetEnvironmentVariable("NUGET_PACKAGES"));
        AddRoot(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"));
        // The package folders of every restored project in this checkout (v2rayN.Windows
        // brings MaterialDesignColors in as a dependency of MaterialDesignThemes).
        var projectsDir = Path.Combine(repoRoot, "v2rayN");
        foreach (var project in Directory.EnumerateDirectories(projectsDir))
        {
            var assets = Path.Combine(project, "obj", "project.assets.json");
            if (!File.Exists(assets))
            {
                continue;
            }
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(assets));
                if (json.RootElement.TryGetProperty("packageFolders", out var folders))
                {
                    foreach (var folder in folders.EnumerateObject())
                    {
                        AddRoot(folder.Name);
                    }
                }
            }
            catch (Exception)
            {
                // an unreadable or half-written assets file is not fatal here
            }
        }

        foreach (var root in packageRoots)
        {
            var packageDir = Path.Combine(root!, "materialdesigncolors");
            if (!Directory.Exists(packageDir))
            {
                continue;
            }
            var versionDirs = Directory.EnumerateDirectories(packageDir)
                .OrderByDescending(d => Version.TryParse(Path.GetFileName(d).Split('-')[0], out var v) ? v : new Version(0, 0))
                .ToList();
            foreach (var versionDir in versionDirs)
            {
                var libDir = Path.Combine(versionDir, "lib");
                if (!Directory.Exists(libDir))
                {
                    continue;
                }
                foreach (var candidate in Directory.EnumerateFiles(libDir, "MaterialDesignColors.dll", SearchOption.AllDirectories))
                {
                    return candidate;
                }
            }
        }
        return null;
    }
}
