namespace v2rayN.Views;

/// <summary>SaeidP Sp2: ↻ picker for the shared live Aether SNI and Decoy domain presets.</summary>
public partial class PresetPickerWindow
{
    public PresetPickerWindow()
    {
        InitializeComponent();

        btnRefresh.Click += async (_, _) =>
        {
            if (ViewModel != null)
            {
                await ViewModel.RefreshAsync();
            }
        };
        btnChoose.Click += (_, _) =>
        {
            ViewModel?.ChooseSelected();
            if (ViewModel?.ChosenValue.IsNotEmpty() == true)
            {
                Close();
            }
        };
        btnCancel.Click += (_, _) => Close();

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.PickerTitle, v => v.Title).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.PickerTitle, v => v.txtTitle.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.PickerSubtitle, v => v.txtSubtitle.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.StatusText, v => v.txtStatus.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.IsRefreshing, v => v.btnRefresh.IsEnabled, r => !r).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.Options, v => v.lstOptions.ItemsSource).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedOption, v => v.lstOptions.SelectedItem).DisposeWith(disposables);
        });
        WindowsUtils.SetDarkBorder(this, ConfigTextHandler.Config.UiItem.CurrentTheme);
    }

    private void LstOptions_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ViewModel?.SelectedOption.IsNotEmpty() == true)
        {
            ViewModel.ChooseSelected();
            Close();
        }
    }
}
