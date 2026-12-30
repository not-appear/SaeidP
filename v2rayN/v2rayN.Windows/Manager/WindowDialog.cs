using v2rayN.Base;

namespace v2rayN.Manager;

public class WindowDialog : IWindowDialog
{
    public Task<bool> ShowDialogAsync<TViewModel>(TViewModel vm)
        where TViewModel : class
    {
        var owner = Application.Current.MainWindow;

        var viewFor = SimpleViewLocator.Instance.ResolveView(vm);
        //var viewFor = SimpleViewLocator.Instance.ResolveView<TViewModel>();

        if (viewFor is not WindowBase<TViewModel> window)
        {
            return Task.FromResult(false);
        }

        window.Owner = owner;
        window.ViewModel = vm;

        if (vm is ServiceLib.Base.ICloseable closeable)
        {
            closeable.RequestClose += (_, _) => Dispatch(() => CloseSafely(window));
        }

        var result = window.ShowDialog();

        return Task.FromResult(result ?? false);
    }

    // SaeidP Sp3: the view model raises RequestClose from an await
    // continuation; setting DialogResult on a window that is not shown as a
    // dialog any more (a second click on Save, a Cancel right after) throws
    // InvalidOperationException, which crashed the app out of the dialog.
    private static void CloseSafely(Window window)
    {
        try
        {
            if (!window.IsLoaded)
            {
                return;
            }
            if (window.IsVisible && window.DialogResult == null)
            {
                window.DialogResult = true;
                return;
            }
        }
        catch (InvalidOperationException)
        {
            // not shown as a dialog (or already closed): fall through to Close
        }
        try
        {
            window.Close();
        }
        catch (InvalidOperationException)
        {
            // already closing
        }
    }

    private static void Dispatch(Action action)
    {
        try
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.HasShutdownStarted)
            {
                return;
            }
            if (dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                dispatcher.Invoke(action);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(WindowDialog), ex);
        }
    }
}
