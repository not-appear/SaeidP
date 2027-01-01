using System.Windows.Controls;
using ServiceLib.ViewModels;
using v2rayN.Common;

namespace v2rayN.Views;

/// <summary>
/// SaeidP Sp8: the «تاریخچهٔ شبکه» window — a viewer over the network memory (last worked config per network) with
/// kind filters and a confirmed clear. A click on a row only selects that config; nothing connects by itself.
/// </summary>
public partial class NetworkHistoryWindow
{
    public NetworkHistoryWindow()
    {
        InitializeComponent();

        Loaded += async (_, _) => await ReloadAsync();
        cmbFilter.SelectionChanged += async (_, _) => await ReloadAsync();

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.FilterLabels, v => v.cmbFilter.ItemsSource).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedFilterIndex, v => v.cmbFilter.SelectedIndex).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.Rows, v => v.lstRows.ItemsSource).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.CurrentNetworkText, v => v.txtCurrent.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.StatusText, v => v.txtStatus.Text).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.ClearCmd, v => v.btnClear).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CloseCmd, v => v.btnClose).DisposeWith(disposables);

            ViewModel.WhenAnyValue(vm => vm.RecordCount)
                .Subscribe(count =>
                {
                    txtCount.Text = count > 0 ? $"{count} رکورد" : string.Empty;
                    txtEmpty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
                })
                .DisposeWith(disposables);

            ViewModel.ShowYesNoInteraction.RegisterHandler(interaction =>
            {
                var result = UI.ShowYesNo(interaction.Input) != MessageBoxResult.No;
                interaction.SetOutput(result);
            }).DisposeWith(disposables);
        });

        WindowsUtils.SetDarkBorder(this, ConfigTextHandler.Config.UiItem.CurrentTheme);
    }

    private async Task ReloadAsync()
    {
        if (ViewModel == null)
        {
            return;
        }
        try
        {
            await ViewModel.ReloadAsync();
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(NetworkHistoryWindow), ex);
        }
    }

    private async void Rows_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel == null || lstRows.SelectedItem is not NetworkHistoryRowViewModel row)
        {
            return;
        }
        try
        {
            await ViewModel.SelectAsync(row);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(NetworkHistoryWindow), ex);
        }
    }
}
