using System.Windows.Controls;
using System.Windows.Media;
using ServiceLib.Services.Diagnostics;
using ServiceLib.Services.Rescue;

namespace v2rayN.Views;

/// <summary>
/// SaeidP Sp8: the «بستهٔ بقای آفلاین» dialog opened from the Diagnostics radar card. Its body is built in code from
/// the view model's snapshot (the cached/bundled emergency presets): the ladder of all three radar branches, the SNI
/// chips, DoH, the six experimental WARP ports, the DNS-tunnel apps and Unbar's two public addresses — every value
/// with a copy button. It works with no network and never connects or disconnects by itself.
/// </summary>
public partial class SurvivalPackWindow
{
    private static readonly Brush CardBg = Freeze(0x11, 0x18, 0x20);
    private static readonly Brush ItemBg = Freeze(0x0E, 0x14, 0x1B);
    private static readonly Brush Hairline = Freeze(0x1E, 0x29, 0x3B);
    private static readonly Brush TitleInk = Freeze(0xF1, 0xF5, 0xF9);
    private static readonly Brush BodyInk = Freeze(0xCB, 0xD5, 0xE1);
    private static readonly Brush MutedInk = Freeze(0x94, 0xA3, 0xB8);
    private static readonly Brush EmeraldInk = Freeze(0x34, 0xD3, 0x99);
    private static readonly Brush MintInk = Freeze(0xA7, 0xF3, 0xD0);
    private static readonly Brush WarnBg = Freeze(0x3A, 0x2A, 0x12);
    private static readonly Brush WarnBorder = Freeze(0xF5, 0x9E, 0x0B);
    private static readonly Brush WarnInk = Freeze(0xFD, 0xE6, 0x8A);

    public SurvivalPackWindow()
    {
        InitializeComponent();

        Loaded += (_, _) => Rebuild();
        // The refresh button rebuilds the page right after the new presets land (the Spg16 lesson: no stale page).
        btnRefresh.Click += async (_, _) =>
        {
            if (ViewModel == null)
            {
                return;
            }
            await ViewModel.RefreshAsync();
            Rebuild();
        };
        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.SourceText, v => v.txtSource.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.StatusText, v => v.txtStatus.Text).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CloseCmd, v => v.btnClose).DisposeWith(disposables);

            ViewModel.SetClipboardDataInteraction.RegisterHandler(interaction =>
            {
                WindowsUtils.SetClipboardData(interaction.Input);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);
        });

        WindowsUtils.SetDarkBorder(this, ConfigTextHandler.Config.UiItem.CurrentTheme);
    }

    private void Rebuild()
    {
        if (ViewModel == null)
        {
            return;
        }
        pnlContent.Children.Clear();
        var snapshot = ViewModel.Snapshot;

        // 1) the ladder: every branch of the radar.
        var ladder = AddCard("نردبان پیشنهادی — همهٔ شاخه‌ها");
        foreach (var branch in NetworkRadarEvaluator.AllBranches)
        {
            var line = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            line.Children.Add(Text(NetworkRadarText.BranchFa(branch), 13.5, EmeraldInk, bold: true));
            line.Children.Add(Text(NetworkRadarText.SummaryLineFa(branch), 12.5, MutedInk));
            line.Children.Add(Text(NetworkRadarText.LadderFa(branch), 13, MintInk));
            ladder.Children.Add(line);
        }

        // 2) the SNI chips — one click copies the name.
        var sni = AddCard($"لیست SNI ({FaNumber(snapshot.Sni.Count)} دامنه)");
        sni.Children.Add(Text("روی هر نام بزن تا کپی شود؛ برای MASQUE SNI، Decoy222 و CDN fronting.", 12.5, MutedInk));
        var wrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var domain in snapshot.Sni)
        {
            wrap.Children.Add(CopyChip(domain));
        }
        sni.Children.Add(wrap);

        // 3) DoH bootstrap.
        var doh = AddCard("DoH bootstrap");
        foreach (var url in snapshot.Emergency.DohBootstrap)
        {
            doh.Children.Add(ValueRow(url, url, monospace: true));
        }

        // 4) the six experimental WARP ports.
        var ports = AddCard("پورت‌های آزمایشی باز");
        ports.Children.Add(Text("آزمایشی — فقط برای تست روی Aether/WARP؛ پیش‌فرض همان خودکار / خاموش می‌ماند.", 12.5, MutedInk));
        foreach (var port in snapshot.ExperimentalPorts)
        {
            var value = AetherPresetCatalog.ExperimentalEndpointValue(port);
            ports.Children.Add(ValueRow($"{value} — پورت {FaNumber(port)} (آزمایشی)", value));
        }

        // 5) DNS tunnel apps (separate free apps, not part of SaeidP).
        var tunnels = AddCard("تونل‌های DNS برای روز قطعی بین‌الملل");
        tunnels.Children.Add(Text("برنامه‌های جداگانه و رایگان، نه بخشی از SaeidP. قبل از قطعی نصبشان کن؛ هیچ چیز خصوصی اینجا ذخیره نمی‌شود.", 12.5, MutedInk));
        foreach (var entry in snapshot.DnsTunnels)
        {
            var box = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            box.Children.Add(Text(entry.Name, 13.5, TitleInk, bold: true));
            if (entry.Detail.Length > 0)
            {
                box.Children.Add(Text(entry.Detail, 12.5, MutedInk));
            }
            if (entry.Url.Length > 0)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
                row.Children.Add(CopyButton(entry.Url));
                row.Children.Add(OpenButton(entry.Url));
                box.Children.Add(row);
            }
            tunnels.Children.Add(box);
        }

        // 6) Unbar's two official public addresses — Unbar-app-only, honestly labelled.
        var unbar = AddCard("آدرس‌های رسمی ساب‌اسکریپشن Unbar — مخصوص اپ Unbar (نه SaeidP / Xray)");
        var unbarWarn = new Border
        {
            Background = WarnBg,
            BorderBrush = WarnBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 6, 9, 6),
            Margin = new Thickness(0, 6, 0, 4),
            Child = Text("این دو لینک خروجی JSON اختصاصی اپ Unbar (zone / pubkey / resolverMode) هستند و در SaeidP و Xray اجرا نمی‌شوند؛ فقط داخل خود اپ Unbar واردشان کن.", 12.5, WarnInk),
        };
        unbar.Children.Add(unbarWarn);
        foreach (var address in snapshot.UnbarSubscriptions)
        {
            unbar.Children.Add(ValueRow(address, address, monospace: true));
        }
    }

    /// <summary>Adds one AMOLED card to the page and returns the panel its rows go into.</summary>
    private StackPanel AddCard(string title)
    {
        var panel = new StackPanel();
        panel.Children.Add(Text(title, 15.5, TitleInk, bold: true));
        pnlContent.Children.Add(new Border
        {
            Background = CardBg,
            BorderBrush = Hairline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 14, 10),
            Margin = new Thickness(0, 0, 0, 12),
            Child = panel,
        });
        return panel;
    }

    private StackPanel ValueRow(string label, string value, bool monospace = false)
    {
        var grid = new Grid { Margin = new Thickness(0, 5, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = Text(label, 12.5, monospace ? MintInk : BodyInk);
        if (monospace)
        {
            text.FontFamily = new FontFamily("Consolas");
        }
        text.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(text);
        var copy = CopyButton(value);
        Grid.SetColumn(copy, 1);
        copy.Margin = new Thickness(8, 0, 0, 0);
        copy.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(copy);
        var host = new Border
        {
            Background = ItemBg,
            BorderBrush = Hairline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 5, 0, 0),
            Child = grid,
        };
        return new StackPanel { Children = { host } };
    }

    private Button CopyButton(string value)
    {
        var button = new Button
        {
            Content = "کپی",
            Tag = value,
            Style = (Style)FindResource("SpCopyButton"),
        };
        button.Click += async (_, _) =>
        {
            var old = button.Content;
            await ViewModel.CopyAsync(value);
            button.Content = "کپی شد ✓";
            await Task.Delay(1200);
            if (button.IsLoaded)
            {
                button.Content = old;
            }
        };
        return button;
    }

    private Button CopyChip(string value)
    {
        var button = new Button
        {
            Content = value,
            Tag = value,
            Style = (Style)FindResource("SpChipButton"),
            ToolTip = "کپی: " + value,
        };
        button.Click += async (_, _) =>
        {
            var old = button.Content;
            await ViewModel.CopyAsync(value);
            button.Content = "کپی شد ✓";
            await Task.Delay(1100);
            if (button.IsLoaded)
            {
                button.Content = old;
            }
        };
        return button;
    }

    private Button OpenButton(string url)
    {
        var button = new Button
        {
            Content = "باز کردن",
            Tag = url,
            MinWidth = 76,
            Padding = new Thickness(10, 2, 10, 2),
            Margin = new Thickness(6, 0, 0, 0),
            Style = (Style)FindResource("SpCopyButton"),
            Background = Freeze(0x11, 0x18, 0x20),
            Foreground = BodyInk,
            BorderBrush = Freeze(0x33, 0x41, 0x55),
        };
        button.Click += (_, _) => ProcUtils.ProcessStart(url);
        return button;
    }

    private static TextBlock Text(string text, double size, Brush ink, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = ink,
        TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Margin = new Thickness(0, 2, 0, 0),
    };

    private static string FaNumber(int number)
    {
        const string digits = "۰۱۲۳۴۵۶۷۸۹";
        return string.Concat(number.ToString(System.Globalization.CultureInfo.InvariantCulture).Select(c => char.IsDigit(c) ? digits[c - '0'] : c));
    }

    private static Brush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
