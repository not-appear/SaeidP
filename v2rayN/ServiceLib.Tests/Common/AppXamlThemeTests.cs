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

    /// <summary>
    /// SaeidP Sp5: tooltips rendered dark-on-dark (MaterialDesignTheme.ToolTip
    /// paints Foreground with MaterialDesign.Brush.Background, #0B0F14 here).
    /// App.xaml now carries its own bright implicit ToolTip style — pin it.
    /// </summary>
    [Test]
    public async Task AppXaml_ToolTipStyle_IsBrightOnDark()
    {
        var doc = XDocument.Load(AppXamlPath());
        var toolTipStyle = doc.Descendants()
            .Where(e => e.Name.LocalName == "Style")
            .FirstOrDefault(e => e.Attribute("TargetType")?.Value.Contains("ToolTip", StringComparison.Ordinal) == true);
        await (toolTipStyle != null).Should().BeTrue();

        var setters = toolTipStyle!.Elements()
            .Where(e => e.Name.LocalName == "Setter")
            .ToDictionary(e => e.Attribute("Property")!.Value, e => e.Attribute("Value")?.Value);
        await setters["Background"].Should().BeEqualTo("#16202B");
        await setters["Foreground"].Should().BeEqualTo("#E6EDF3");
        await setters["BorderBrush"].Should().BeEqualTo("#334155");
        await setters["BorderThickness"].Should().BeEqualTo("1");
        await setters["Padding"].Should().BeEqualTo("10,6");
        await setters["TextElement.Foreground"].Should().BeEqualTo("#E6EDF3");

        var template = toolTipStyle.Descendants().FirstOrDefault(e => e.Name.LocalName == "ControlTemplate");
        await (template != null).Should().BeTrue();
        var border = template!.Descendants().First(e => e.Name.LocalName == "Border");
        await border.Attribute("CornerRadius")!.Value.Should().BeEqualTo("8");
        var presenter = template.Descendants().FirstOrDefault(e => e.Name.LocalName == "ContentPresenter");
        await (presenter != null).Should().BeTrue();
        await presenter!.Attributes().Any(a => a.Name.LocalName == "TextElement.Foreground" && a.Value == "#E6EDF3")
            .Should().BeTrue();
    }

    /// <summary>
    /// SaeidP Sp5: the theme's Snackbar style paints text with
    /// MaterialDesign.Brush.Background (#0B0F14) and caps messages at 568 wide
    /// and 36 high (SnackbarMessage.ContentMaxHeight). MainWindow's MainSnackbar
    /// overrides them so long warnings wrap in full on a #18232F surface.
    /// </summary>
    [Test]
    public async Task MainWindow_Snackbar_IsBrightAndWrapsInFull()
    {
        var repoRoot = FindRepoRoot();
        var doc = XDocument.Load(Path.Combine(repoRoot, "v2rayN", "v2rayN.Windows", "Views", "MainWindow.xaml"));
        var snackbar = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Snackbar");
        await (snackbar != null).Should().BeTrue();

        string? Attr(string localName) => snackbar!.Attributes()
            .FirstOrDefault(a => a.Name.LocalName == localName)?.Value;

        await (Attr("Name")).Should().BeEqualTo("MainSnackbar");
        await Attr("Background").Should().BeEqualTo("#18232F");
        await Attr("Foreground").Should().BeEqualTo("#E6EDF3");
        await Attr("BorderBrush").Should().BeEqualTo("#334155");
        await Attr("BorderThickness").Should().BeEqualTo("1");
        await Attr("CornerRadius").Should().BeEqualTo("8");
        await Attr("Padding").Should().BeEqualTo("14,10");
        await Attr("MaxWidth").Should().BeEqualTo("820");
        await (snackbar!.Attributes().Any(a => a.Name.LocalName == "SnackbarMessage.ContentMaxHeight"
                                             && a.Name.NamespaceName.Contains("materialdesign", StringComparison.OrdinalIgnoreCase)))
            .Should().BeTrue();
    }

    /// <summary>
    /// SaeidP Sp5: the active/selected row is one seamless band — data cells
    /// paint no border box of their own, the grid draws no vertical lines and
    /// the row carries the emerald tint with only top/bottom hairlines.
    /// </summary>
    [Test]
    public async Task ProfilesView_GridRow_IsOneSeamlessBand()
    {
        var repoRoot = FindRepoRoot();
        var doc = XDocument.Load(Path.Combine(repoRoot, "v2rayN", "v2rayN.Windows", "Views", "ProfilesView.xaml"));
        var grid = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "DataGrid"
            && e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "lstProfiles"));
        await (grid != null).Should().BeTrue();
        await grid!.Attribute("GridLinesVisibility")?.Value.Should().BeEqualTo("None");

        XElement? StyleOf(string targetType) => grid.Elements()
            .Where(e => e.Name.LocalName == "DataGrid.Resources")
            .Elements()
            .Where(e => e.Name.LocalName == "Style")
            .FirstOrDefault(e => e.Attribute("TargetType")?.Value == targetType);

        var cell = StyleOf("DataGridCell");
        await (cell != null).Should().BeTrue();
        var cellSetters = cell!.Elements().Where(e => e.Name.LocalName == "Setter")
            .ToDictionary(e => e.Attribute("Property")!.Value, e => e.Attribute("Value")?.Value);
        await cellSetters["BorderThickness"].Should().BeEqualTo("0");
        await cellSetters["BorderBrush"].Should().BeEqualTo("Transparent");
        // no per-cell green border / fill trigger survives
        await cell.Descendants().Any(e => e.Name.LocalName == "Setter"
                                         && e.Attribute("Property")?.Value == "BorderBrush"
                                         && e.Attribute("Value")?.Value != "Transparent")
            .Should().BeFalse();
        await cell.Descendants().Any(e => e.Name.LocalName == "Setter"
                                         && e.Attribute("Property")?.Value == "Background"
                                         && e.Attribute("Value")?.Value != "Transparent")
            .Should().BeFalse();

        var row = StyleOf("DataGridRow");
        await (row != null).Should().BeTrue();
        var rowXml = row!.ToString();
        await rowXml.Contains("#1F10B981").Should().BeTrue();   // active band
        await rowXml.Contains("#2A10B981").Should().BeTrue();   // active + selected
        await rowXml.Contains("#16232D").Should().BeTrue();     // selected only: calm slate tint (Sp6)
        await rowXml.Contains("#2D4A5E").Should().BeTrue();     // selected only: quiet steel hairline (Sp6)
        await rowXml.Contains("#131D27").Should().BeTrue();     // calm plain-row hover (Sp6)
        await rowXml.Contains("#1B3A31").Should().BeFalse();    // the old bright green selected band is gone
        await rowXml.Contains("0,1,0,1").Should().BeTrue();     // top & bottom hairline only
        await rowXml.Contains("#4010B981").Should().BeTrue();   // subtle emerald hairline on active

        var header = StyleOf("DataGridRowHeader");
        await (header != null).Should().BeTrue();
        var headerXml = header!.ToString();
        await headerXml.Contains("4,0,0,0").Should().BeTrue(); // 4px left accent bar
        await headerXml.Contains("#10B981").Should().BeTrue();
        await headerXml.Contains("Transparent").Should().BeTrue(); // sits on the row band

        // Sp6: the column header keeps a crisp right divider plus the bottom hairline
        var columnHeader = StyleOf("DataGridColumnHeader");
        await (columnHeader != null).Should().BeTrue();
        var columnHeaderSetters = columnHeader!.Elements().Where(e => e.Name.LocalName == "Setter")
            .ToDictionary(e => e.Attribute("Property")!.Value, e => e.Attribute("Value")?.Value);
        await columnHeaderSetters["BorderThickness"].Should().BeEqualTo("0,0,1,1");
        await columnHeaderSetters["BorderBrush"].Should().BeEqualTo("#2A3A4E");
    }

    private static string AppXamlPath()
        => Path.Combine(FindRepoRoot(), "v2rayN", "v2rayN.Windows", "App.xaml");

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
