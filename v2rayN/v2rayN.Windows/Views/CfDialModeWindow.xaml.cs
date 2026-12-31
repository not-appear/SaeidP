namespace v2rayN.Views;

/// <summary>SaeidP (SaeidPG layer): reversible Cloudflare dialMode preset dialog.</summary>
public partial class CfDialModeWindow
{
    public CfDialModeWindow()
    {
        InitializeComponent();

        // SaeidP Sp2: wired straight to the view model methods (no
        // CanExecute-gated command in the way of Confirm/Cancel).
        btnSave.Click += async (_, _) =>
        {
            if (ViewModel != null)
            {
                // On success the view model raises RequestClose (the dialog
                // host closes the window); on error it fills ErrorText.
                await ViewModel.SaveAsync();
            }
        };
        btnCancel.Click += (_, _) => Close();
        btnPickDomain.Click += async (_, _) => await PickDecoyDomainAsync();
        btnScanIps.Click += async (_, _) => await ScanCleanIpsAsync();

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.TargetTitle, v => v.txtTargetTitle.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.TargetSubtitle, v => v.txtTargetSubtitle.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.EligibilityText, v => v.txtEligibility.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.IsEligible, v => v.chkEnable.IsEnabled).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.Mode1Defaults, v => v.txtMode1Defaults.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.Mode1Defaults, v => v.rbMode1.ToolTip).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.Mode2Defaults, v => v.txtMode2Defaults.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.Mode2Defaults, v => v.rbMode2.ToolTip).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.Ipv4Hint, v => v.txtIpv4.ToolTip).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.DecoyHint, v => v.txtDomain.ToolTip).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.Ipv6Hint, v => v.txtIpv6.ToolTip).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Enabled, v => v.chkEnable.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.IsMode1, v => v.rbMode1.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.IsMode2, v => v.rbMode2.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Ipv4, v => v.txtIpv4.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.DecoyDomain, v => v.txtDomain.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Ipv6, v => v.txtIpv6.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.ErrorText, v => v.txtError.Text).DisposeWith(disposables);
        });
        WindowsUtils.SetDarkBorder(this, ConfigTextHandler.Config.UiItem.CurrentTheme);
    }

    // SaeidP Sp7: ▾ beside Decoy domain — ready-made decoy domains (bundled + live presets), Auto / Off first.
    private async Task PickDecoyDomainAsync()
    {
        var vm = ViewModel;
        if (vm == null)
        {
            return;
        }
        PresetDropDown.Show(
            btnPickDomain,
            AetherPresetCatalog.PicksFor(AetherPresetCatalog.Decoy),
            vm.DecoyDomain,
            value => vm.DecoyDomain = value,
            async () =>
            {
                var picker = new PresetPickerViewModel("decoy", vm.DecoyDomain);
                await AppManager.Instance.WindowDialog.ShowDialogAsync(picker);
                if (picker.ChosenValue.IsNotEmpty())
                {
                    vm.DecoyDomain = picker.ChosenValue!;
                }
            });
    }

    // SaeidP Sp2: run the shared clean IP scanner and put the chosen IP in the IPv4 box.
    private async Task ScanCleanIpsAsync()
    {
        if (ViewModel == null)
        {
            return;
        }
        var cleanVm = new CleanIpViewModel(null, null, ViewModel.DecoyDomain,
            ip =>
            {
                ViewModel.Ipv4 = ip;
                ViewModel.Enabled = true;
            });
        await AppManager.Instance.WindowDialog.ShowDialogAsync(cleanVm);
    }
}
