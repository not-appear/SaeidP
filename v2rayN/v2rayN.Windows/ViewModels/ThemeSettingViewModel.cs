using MaterialDesignColors;
using MaterialDesignColors.ColorManipulation;
using MaterialDesignThemes.Wpf;
using Microsoft.Win32;

namespace v2rayN.ViewModels;

public partial class ThemeSettingViewModel : MyReactiveObject
{
    private readonly PaletteHelper _paletteHelper = new();

    public BulkObservableCollection<Swatch> Swatches { get; } = [];

    [Reactive]
    public partial Swatch SelectedSwatch { get; set; }

    [Reactive] public partial string CurrentTheme { get; set; }

    [Reactive] public partial int CurrentFontSize { get; set; }

    [Reactive] public partial string CurrentLanguage { get; set; }

    public ThemeSettingViewModel()
    {
        _config = ConfigTextHandler.Config;
        // SaeidP SaeidPG layer: the calm AMOLED dark theme is the default for a
        // fresh install; the settings still offer Follow system and Light.
        if (_config.UiItem.CurrentTheme.IsNullOrEmpty())
        {
            _config.UiItem.CurrentTheme = nameof(ETheme.Dark);
        }

        RegisterSystemColorSet(_config, ModifyTheme);

        BindingUI();
        RestoreUI();
    }

    private void RestoreUI()
    {
        ModifyTheme();
        ModifyFontSize();
        if (!_config.UiItem.ColorPrimaryName.IsNullOrEmpty())
        {
            var swatch = new SwatchesProvider().Swatches.FirstOrDefault(t => t.Name == _config.UiItem.ColorPrimaryName);
            if (swatch?.ExemplarHue?.Color is not null)
            {
                ChangePrimaryColor(swatch.ExemplarHue.Color);
            }
        }
    }

    /// <summary>
    /// SaeidP: override the MaterialDesign surface brushes with the calm AMOLED
    /// palette (#0B0F14 background, #131922 surface, #1E2A38 hairline) while the
    /// dark theme is active. Removing the overrides restores the stock theme
    /// for light mode.
    /// </summary>
    private static readonly string[] _amoledKeys =
    [
        "MaterialDesign.Brush.Background",
        "MaterialDesign.Brush.Foreground",
        "MaterialDesign.Brush.Card.Background",
        "MaterialDesignPaper",
        "MaterialDesignCardBackground",
        "MaterialDesignBody",
        "MaterialDesignDivider",
        "MaterialDesignSeparator",
        "MaterialDesignTextBoxBorder",
    ];

    private void ApplyAmoledPalette()
    {
        var resources = Application.Current?.Resources;
        if (resources == null)
        {
            return;
        }
        if (CurrentTheme != nameof(ETheme.Dark))
        {
            foreach (var key in _amoledKeys)
            {
                resources.Remove(key);
            }
            return;
        }
        resources["MaterialDesign.Brush.Background"] = BrushOf(SaeidPTheme.BackgroundHex);
        resources["MaterialDesign.Brush.Foreground"] = BrushOf(SaeidPTheme.TextPrimaryHex);
        resources["MaterialDesign.Brush.Card.Background"] = BrushOf(SaeidPTheme.SurfaceHex);
        resources["MaterialDesignPaper"] = BrushOf(SaeidPTheme.BackgroundHex);
        resources["MaterialDesignCardBackground"] = BrushOf(SaeidPTheme.SurfaceHex);
        resources["MaterialDesignBody"] = BrushOf(SaeidPTheme.TextPrimaryHex);
        resources["MaterialDesignDivider"] = BrushOf(SaeidPTheme.DividerHex);
        resources["MaterialDesignSeparator"] = BrushOf(SaeidPTheme.SurfaceBorderHex);
        resources["MaterialDesignTextBoxBorder"] = BrushOf(SaeidPTheme.SurfaceBorderHex);
    }

    private static System.Windows.Media.SolidColorBrush BrushOf(string hex)
    {
        var brush = new System.Windows.Media.SolidColorBrush(
            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void BindingUI()
    {
        Swatches.AddRange(new SwatchesProvider().Swatches);
        if (!_config.UiItem.ColorPrimaryName.IsNullOrEmpty())
        {
            SelectedSwatch = Swatches.FirstOrDefault(t => t.Name == _config.UiItem.ColorPrimaryName);
        }
        CurrentTheme = _config.UiItem.CurrentTheme;
        CurrentFontSize = _config.UiItem.CurrentFontSize;
        CurrentLanguage = _config.UiItem.CurrentLanguage;

        this.WhenAnyValue(x => x.CurrentTheme)
            .Where(y => y != null && !y.IsNullOrEmpty())
            .SubscribeAsync(async _ =>
             {
                 if (_config.UiItem.CurrentTheme != CurrentTheme)
                 {
                     _config.UiItem.CurrentTheme = CurrentTheme;
                     ModifyTheme();
                     await ConfigTextHandler.SaveConfig();
                 }
             });

        this.WhenAnyValue(x => x.SelectedSwatch)
             .Where(y => y != null && !y.Name.IsNullOrEmpty())
             .SubscribeAsync(async _ =>
             {
                 if (SelectedSwatch == null
                 || SelectedSwatch.Name.IsNullOrEmpty()
                 || SelectedSwatch.ExemplarHue == null
                 || SelectedSwatch.ExemplarHue?.Color == null)
                 {
                     return;
                 }
                 if (_config.UiItem.ColorPrimaryName != SelectedSwatch?.Name)
                 {
                     _config.UiItem.ColorPrimaryName = SelectedSwatch?.Name;
                     ChangePrimaryColor(SelectedSwatch.ExemplarHue.Color);
                     await ConfigTextHandler.SaveConfig();
                 }
             });

        this.WhenAnyValue(x => x.CurrentFontSize)
              .Where(y => y > 0)
              .SubscribeAsync(async _ =>
              {
                  if (_config.UiItem.CurrentFontSize != CurrentFontSize)
                  {
                      _config.UiItem.CurrentFontSize = CurrentFontSize;
                      ModifyFontSize();
                      await ConfigTextHandler.SaveConfig();
                  }
              });

        this.WhenAnyValue(x => x.CurrentLanguage)
            .Where(y => y != null && !y.IsNullOrEmpty())
            .SubscribeAsync(async _ =>
            {
                if (CurrentLanguage.IsNotEmpty() && _config.UiItem.CurrentLanguage != CurrentLanguage)
                {
                    _config.UiItem.CurrentLanguage = CurrentLanguage;
                    Thread.CurrentThread.CurrentUICulture = new(CurrentLanguage);
                    await ConfigTextHandler.SaveConfig();
                    NoticeManager.Instance.Enqueue(ResUI.NeedRebootTips);
                }
            });
    }

    public void ModifyTheme()
    {
        var baseTheme = CurrentTheme switch
        {
            nameof(ETheme.Dark) => BaseTheme.Dark,
            nameof(ETheme.Light) => BaseTheme.Light,
            _ => BaseTheme.Inherit,
        };

        var theme = _paletteHelper.GetTheme();
        theme.SetBaseTheme(baseTheme);
        // SaeidP: calm neutral slate is the dark theme's UI accent when the user
        // did not pick a swatch — emerald stays reserved for live/connected.
        if (CurrentTheme == nameof(ETheme.Dark) && _config.UiItem.ColorPrimaryName.IsNullOrEmpty())
        {
            var slate = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(SaeidPTheme.SlatePrimaryHex);
            theme.PrimaryLight = new ColorPair(slate.Lighten());
            theme.PrimaryMid = new ColorPair(slate);
            theme.PrimaryDark = new ColorPair(slate.Darken());
        }
        _paletteHelper.SetTheme(theme);
        ApplyAmoledPalette();

        WindowsUtils.SetDarkBorder(Application.Current.MainWindow, CurrentTheme);
    }

    private void ModifyFontSize()
    {
        double size = CurrentFontSize;
        if (size < Global.MinFontSize)
        {
            return;
        }

        Application.Current.Resources["StdFontSize"] = size;
        Application.Current.Resources["StdFontSize1"] = size + 1;
        Application.Current.Resources["StdFontSize-1"] = size - 1;
    }

    public void ChangePrimaryColor(System.Windows.Media.Color color)
    {
        var theme = _paletteHelper.GetTheme();

        theme.PrimaryLight = new ColorPair(color.Lighten());
        theme.PrimaryMid = new ColorPair(color);
        theme.PrimaryDark = new ColorPair(color.Darken());

        _paletteHelper.SetTheme(theme);
        ApplyAmoledPalette();
    }

    public static void RegisterSystemColorSet(Config config, Action updateFunc)
    {
        SystemEvents.UserPreferenceChanged += (s, e) =>
        {
            if ((e.Category == UserPreferenceCategory.Color || e.Category == UserPreferenceCategory.General)
                && config.UiItem.CurrentTheme == nameof(ETheme.FollowSystem))
            {
                updateFunc?.Invoke();
            }
        };
    }
}
