using System.Windows.Controls;
using System.Windows.Media;
using ServiceLib.ViewModels;
using v2rayN.Common;

namespace v2rayN.Views;

/// <summary>
/// SaeidP Sp8: the Rescue Tools window (data-first offline + dynamic). The view model owns the survival bundle,
/// the passphrase / custom mirror settings and the export; this code-behind owns the clipboard feedback and the
/// two dialogs (the save-file picker of the offline HTML, the confirm of the cache reset).
/// </summary>
public partial class RescueToolsWindow
{
    private static readonly Brush EmeraldLight = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99));
    private static readonly Brush Amber = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));

    public RescueToolsWindow()
    {
        InitializeComponent();

        btnSettings.Click += (_, _) => pnlSettings.Visibility = pnlSettings.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        btnSavePassphrase.Click += (_, _) =>
        {
            ViewModel?.SavePassphrase(txtPassphrase.Password);
            txtPassphrase.Clear();
        };
        btnClearPassphrase.Click += (_, _) =>
        {
            ViewModel?.ClearPassphrase();
            txtPassphrase.Clear();
        };
        btnSaveMirror.Click += (_, _) =>
        {
            if (ViewModel == null)
            {
                return;
            }
            var result = ViewModel.SaveMirror(txtMirror.Text);
            if (result != MirrorSaveResult.Invalid)
            {
                txtMirror.Clear();
            }
        };
        btnClearMirror.Click += (_, _) =>
        {
            ViewModel?.ClearMirror();
            txtMirror.Clear();
        };
        btnResetCache.Click += (_, _) =>
        {
            if (ViewModel == null)
            {
                return;
            }
            if (UI.ShowYesNo("بستهٔ کش‌شده و شمارهٔ نسخهٔ آن پاک شود؟ رمز و آینهٔ سفارشی دست‌نخورده می‌مانند.") == MessageBoxResult.Yes)
            {
                ViewModel.ResetCache();
            }
        };
        btnExport.Click += (_, _) => ExportOfflineHtml();

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.Sections, v => v.lstSections.ItemsSource).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.BadgeText, v => v.txtBadge.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.StatusText, v => v.txtStatus.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.PassphraseStateText, v => v.txtPassphraseState.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.MirrorStateText, v => v.txtMirrorState.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.SettingsNote, v => v.txtSettingsNote.Text).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RefreshCmd, v => v.btnRefresh).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.OpenGuideCmd, v => v.btnGuide).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CloseCmd, v => v.btnClose).DisposeWith(disposables);

            ViewModel.WhenAnyValue(vm => vm.BadgeWarn)
                .Subscribe(warn => txtBadge.Foreground = warn ? Amber : EmeraldLight)
                .DisposeWith(disposables);

            ViewModel.SetClipboardDataInteraction.RegisterHandler(interaction =>
            {
                WindowsUtils.SetClipboardData(interaction.Input);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);
        });

        WindowsUtils.SetDarkBorder(this, ConfigTextHandler.Config.UiItem.CurrentTheme);
    }

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string value || ViewModel == null)
        {
            return;
        }
        var old = button.Content;
        await ViewModel.CopyValueAsync(value);
        button.Content = "کپی شد ✓";
        await Task.Delay(1300);
        if (button.IsLoaded)
        {
            button.Content = old;
        }
    }

    private void ExportOfflineHtml()
    {
        if (ViewModel == null)
        {
            return;
        }
        if (UI.SaveFileDialog(out var fileName, "HTML|*.html", "SaeidP-Rescue-Offline.html") != true)
        {
            return;
        }
        ViewModel.SaveOfflineHtml(fileName, out _);
    }
}
