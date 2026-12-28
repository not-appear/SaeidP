namespace v2rayN.Views;

/// <summary>SaeidP (SaeidPG layer): reversible Cloudflare dialMode preset dialog.</summary>
public partial class CfDialModeWindow
{
    public CfDialModeWindow()
    {
        InitializeComponent();

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.TargetTitle, v => v.txtTargetTitle.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.TargetSubtitle, v => v.txtTargetSubtitle.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.EligibilityText, v => v.txtEligibility.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.IsEligible, v => v.chkEnable.IsEnabled).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.Mode1Defaults, v => v.rbMode1.ToolTip).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Enabled, v => v.chkEnable.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.IsMode1, v => v.rbMode1.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.IsMode2, v => v.rbMode2.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Ipv4, v => v.txtIpv4.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.DecoyDomain, v => v.txtDomain.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.Ipv6, v => v.txtIpv6.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.ErrorText, v => v.txtError.Text).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SaveCmd, v => v.btnSave).DisposeWith(disposables);
        });
        WindowsUtils.SetDarkBorder(this, ConfigTextHandler.Config.UiItem.CurrentTheme);
    }
}
