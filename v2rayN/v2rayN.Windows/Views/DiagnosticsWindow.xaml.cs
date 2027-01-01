namespace v2rayN.Views;

// SaeidP S7: network diagnostics window (starts on open, cancellable).
public partial class DiagnosticsWindow
{
    public DiagnosticsWindow()
    {
        InitializeComponent();

        Loaded += (_, _) => ViewModel?.StartOnOpen();
        Closed += (_, _) => ViewModel?.Cancel();

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.Rows, v => v.lstResults.ItemsSource).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.SummaryText, v => v.txtSummary.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.StatusLineText, v => v.txtStatusLine.Text).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RunCmd, v => v.btnRun).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CancelCmd, v => v.btnCancel).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CopyCmd, v => v.btnCopy).DisposeWith(disposables);
            // SaeidP Sp8: the live network radar card and its offline survival pack button.
            this.OneWayBind(ViewModel, vm => vm.RadarSignalsText, v => v.txtRadarSignals.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.RadarVerdictText, v => v.txtRadarVerdict.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.RadarStatusText, v => v.txtRadarStatus.Text).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RunRadarCmd, v => v.btnRadarRun).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CopyRadarCmd, v => v.btnRadarCopy).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.OpenSurvivalPackCmd, v => v.btnSurvivalPack).DisposeWith(disposables);

            ViewModel.SetClipboardDataInteraction.RegisterHandler(interaction =>
            {
                WindowsUtils.SetClipboardData(interaction.Input);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);
        });
        WindowsUtils.SetDarkBorder(this, ConfigTextHandler.Config.UiItem.CurrentTheme);
    }
}
