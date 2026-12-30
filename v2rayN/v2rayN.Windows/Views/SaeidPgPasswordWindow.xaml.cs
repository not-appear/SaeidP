namespace v2rayN.Views;

/// <summary>SaeidP Sp6: password prompt for a password-protected SaeidPG (Android) backup.</summary>
public partial class SaeidPgPasswordWindow
{
    public SaeidPgPasswordWindow()
    {
        InitializeComponent();

        btnConfirm.Click += (_, _) => Confirm();
        btnCancel.Click += (_, _) => ViewModel?.Cancel();
        txtPassword.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Confirm();
            }
        };

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.PromptText, v => v.txtPrompt.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.ErrorText, v => v.txtError.Text).DisposeWith(disposables);
        });
        WindowsUtils.SetDarkBorder(this, ConfigTextHandler.Config.UiItem.CurrentTheme);
    }

    private void Confirm()
    {
        if (ViewModel == null)
        {
            return;
        }
        ViewModel.Password = txtPassword.Password;
        ViewModel.Confirm();
    }
}
