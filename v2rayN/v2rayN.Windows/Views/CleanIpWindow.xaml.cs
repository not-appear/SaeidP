using System.Windows.Controls;

namespace v2rayN.Views;

/// <summary>SaeidP Sp2: Clean Cloudflare IP scanner window (shared cache, 1-click apply, optional auto-rotate).</summary>
public partial class CleanIpWindow
{
    public CleanIpWindow()
    {
        InitializeComponent();

        btnScan.Click += async (_, _) => await OnScanAsync();
        btnStopScan.Click += (_, _) => ViewModel?.StopScan();
        btnApplyConfig.Click += async (_, _) => await OnApplyConfigAsync();
        btnApplySub.Click += async (_, _) => await OnApplySubAsync();
        btnRefreshCache.Click += (_, _) => ViewModel?.LoadCachedResults();
        btnClose.Click += (_, _) => Close();

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.WindowTitle, v => v.Title).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.TargetTitle, v => v.txtTitle.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.TargetSubtitle, v => v.txtSubtitle.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.CacheInfoText, v => v.txtCacheInfo.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.StatusText, v => v.txtStatus.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.ProgressValue, v => v.progress.Value).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.ProgressMax, v => v.progress.Maximum).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.AutoRotateNote, v => v.txtAutoNote.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.ApplyConfigText, v => v.btnApplyConfig.Content).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.CanApplyConfig, v => v.btnApplyConfig.Visibility,
                show => show ? Visibility.Visible : Visibility.Collapsed).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.CanApplySubscription, v => v.btnApplySub.Visibility,
                show => show ? Visibility.Visible : Visibility.Collapsed).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Sni, v => v.txtSni.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Port, v => v.txtPort.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.IsScanning, v => v.btnScan.IsEnabled, scanning => !scanning).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.IsScanning, v => v.btnStopScan.IsEnabled, scanning => scanning).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.AutoRotateModeOptions, v => v.cmbAutoMode.ItemsSource).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.AutoRotateIntervalOptions, v => v.cmbAutoInterval.ItemsSource).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.AutoRotateEnabled, v => v.chkAutoRotate.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.AutoRotateModeIndex, v => v.cmbAutoMode.SelectedIndex).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.AutoRotateIntervalIndex, v => v.cmbAutoInterval.SelectedIndex).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedResult, v => v.gridResults.SelectedItem).DisposeWith(disposables);
            gridResults.ItemsSource = ViewModel.Results;
        });
        WindowsUtils.SetDarkBorder(this, ConfigTextHandler.Config.UiItem.CurrentTheme);
    }

    private async Task OnScanAsync()
    {
        if (ViewModel != null)
        {
            await ViewModel.StartScanAsync();
        }
    }

    private async Task OnApplyConfigAsync()
    {
        if (ViewModel == null)
        {
            return;
        }
        await ViewModel.ApplyConfigAsync();
        if (ViewModel.IsPickMode && ViewModel.ResultMessage.IsNotEmpty() && IsVisible)
        {
            Close();
        }
    }

    private async Task OnApplySubAsync()
    {
        if (ViewModel != null)
        {
            await ViewModel.ApplySubAsync();
        }
    }
}
