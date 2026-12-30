namespace v2rayN.Views;

/// <summary>
/// SaeidP Sp6: the preview dialog of "Import from SaeidPG (Android)" — counts found, scope
/// selector, Merge/Replace and the section checkboxes, before anything is written.
/// </summary>
public partial class SaeidPgImportWindow
{
    public SaeidPgImportWindow()
    {
        InitializeComponent();

        btnImport.Click += async (_, _) =>
        {
            if (ViewModel != null)
            {
                await ViewModel.ConfirmAsync();
            }
        };
        btnCancel.Click += (_, _) => ViewModel?.Cancel();

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.WindowTitle, v => v.Title).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.WindowTitle, v => v.txtTitle.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.SubtitleText, v => v.txtSubtitle.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.SummaryText, v => v.txtSummary.Text).DisposeWith(disposables);

            this.OneWayBind(ViewModel, vm => vm.GroupOptions, v => v.cmbScope.ItemsSource).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedGroup, v => v.cmbScope.SelectedItem).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.ScopeHintText, v => v.txtScopeHint.Text).DisposeWith(disposables);

            this.Bind(ViewModel, vm => vm.IsMerge, v => v.rbMerge.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.IsReplace, v => v.rbReplace.IsChecked).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.MergeText, v => v.txtMerge.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.ReplaceText, v => v.txtReplace.Text).DisposeWith(disposables);

            this.OneWayBind(ViewModel, vm => vm.SectionsTitle, v => v.txtSectionsTitle.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ImportSubscriptions, v => v.chkProfiles.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ImportRules, v => v.chkRules.IsChecked).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ImportIranPreset, v => v.chkIran.IsChecked).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.CanImportRules, v => v.chkRules.IsEnabled).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.CanImportIran, v => v.chkIran.IsEnabled).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.SectionProfilesLabel, v => v.txtProfilesLabel.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.SectionRulesLabel, v => v.txtRulesLabel.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.SectionIranLabel, v => v.txtIranLabel.Text).DisposeWith(disposables);

            this.OneWayBind(ViewModel, vm => vm.SafetyNote, v => v.txtSafetyNote.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.ErrorText, v => v.txtError.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.StatusText, v => v.txtStatus.Text).DisposeWith(disposables);

            this.OneWayBind(ViewModel, vm => vm.IsBusy, v => v.btnImport.IsEnabled, busy => !busy).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.IsBusy, v => v.btnCancel.IsEnabled, busy => !busy).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.IsBusy, v => v.cmbScope.IsEnabled, busy => !busy).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.IsBusy, v => v.rbMerge.IsEnabled, busy => !busy).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.IsBusy, v => v.rbReplace.IsEnabled, busy => !busy).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.IsBusy, v => v.chkProfiles.IsEnabled, busy => !busy).DisposeWith(disposables);
        });
        WindowsUtils.SetDarkBorder(this, ConfigTextHandler.Config.UiItem.CurrentTheme);
    }
}
