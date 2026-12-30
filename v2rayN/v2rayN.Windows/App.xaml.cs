using v2rayN.Manager;
using v2rayN.Views;

namespace v2rayN;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App
{
    public static EventWaitHandle ProgramStarted;

    // SaeidP Sp4: NLog (guiLogs) is configured inside AppManager.InitApp(), which
    // runs in OnStartup - AFTER the generated Main() has called
    // InitializeComponent(). Until then Logging.SaveLog() is a silent no-op, so
    // when App.xaml failed to load in 8.0.6-Sp3 (SecondaryColor="Grey" is not a
    // MaterialDesignColors.SecondaryColor) nothing reached the disk and SaeidP.exe
    // just vanished. While the normal log is not ready, unhandled exceptions are
    // appended to startup-error.log next to the exe instead.
    private static bool _loggingReady;

    public App()
    {
        DispatcherUnhandledException += App_DispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
    }

    /// <summary>
    /// Open only one process
    /// </summary>
    /// <param name="e"></param>
    protected override void OnStartup(StartupEventArgs e)
    {
        var exePathKey = Utils.GetMd5(Utils.GetExePath());

        var rebootas = e.Args.Any(t => t == Global.RebootAs);
        ProgramStarted = new EventWaitHandle(false, EventResetMode.AutoReset, exePathKey, out var bCreatedNew);
        if (!rebootas && !bCreatedNew)
        {
            ProgramStarted.Set();
            Environment.Exit(0);
            return;
        }

        if (!AppManager.Instance.InitApp())
        {
            UI.Show($"Loading GUI configuration file is abnormal,please restart the application{Environment.NewLine}加载GUI配置文件异常,请重启应用");
            Environment.Exit(0);
            return;
        }
        // From here on Logging writes to guiLogs (NLog was set up by InitApp).
        _loggingReady = true;

        AppManager.Instance.WindowDialog = new WindowDialog();

        AppManager.Instance.InitComponents();

        RxAppBuilder.CreateReactiveUIBuilder()
            .WithWpf()
            .BuildApp();

        base.OnStartup(e);

        var mainWindowViewModel = new MainWindowViewModel();
        var viewFor = SimpleViewLocator.Instance.ResolveView(mainWindowViewModel);
        viewFor!.ViewModel = mainWindowViewModel;

        var mainWindow = (MainWindow)viewFor;
        mainWindow.Show();
        MainWindow = mainWindow;
    }

    private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogUnhandledException("App_DispatcherUnhandledException", e.Exception);
        e.Handled = true;
    }

    private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            LogUnhandledException("CurrentDomain_UnhandledException", ex);
        }
        else if (e.ExceptionObject != null)
        {
            LogUnhandledException("CurrentDomain_UnhandledException", new Exception(e.ExceptionObject.ToString()));
        }
    }

    private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogUnhandledException("TaskScheduler_UnobservedTaskException", e.Exception);
    }

    /// <summary>
    /// Sends an unhandled exception to the normal log (guiLogs) and, until
    /// InitApp() has set NLog up, also to startup-error.log next to the exe -
    /// so a crash during startup (App.xaml, MainWindow, first view) can never
    /// stay silent.
    /// </summary>
    internal static void LogUnhandledException(string source, Exception? ex)
    {
        if (ex != null)
        {
            try
            {
                Logging.SaveLog(source, ex);
            }
            catch
            {
                // the normal log is not ready yet - startup-error.log below is the fallback
            }
        }
        if (_loggingReady)
        {
            return;
        }
        WriteStartupErrorLog(source, ex);
    }

    /// <summary>
    /// Appends one readable block (time, source, every exception in the chain
    /// with its stack trace) to startup-error.log: next to the exe when that
    /// folder is writable, otherwise in %LOCALAPPDATA%\v2rayN. Never throws.
    /// </summary>
    internal static void WriteStartupErrorLog(string source, Exception? ex)
    {
        try
        {
            var text = new StringBuilder()
                .Append("==== ")
                .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
                .Append(" [")
                .Append(source)
                .AppendLine("] ====");
            if (ex == null)
            {
                text.AppendLine("(no exception object)");
            }
            for (var e = ex; e != null; e = e.InnerException)
            {
                text.AppendLine($"{e.GetType().FullName}: {e.Message}");
                text.AppendLine(e.StackTrace);
            }
            text.AppendLine();

            try
            {
                File.AppendAllText(StartupErrorLogPath(), text.ToString(), Encoding.UTF8);
            }
            catch
            {
                // e.g. the exe sits in a read-only folder: keep the trace in LocalAppData
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "v2rayN");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "startup-error.log"), text.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // a crash logger must never throw
        }
    }

    private static string StartupErrorLogPath()
    {
        var exePath = Utils.GetExePath();
        var dir = string.IsNullOrEmpty(exePath) ? null : Path.GetDirectoryName(exePath);
        if (string.IsNullOrEmpty(dir))
        {
            dir = AppContext.BaseDirectory;
        }
        return Path.Combine(dir, "startup-error.log");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Logging.SaveLog("OnExit");
        base.OnExit(e);
        Process.GetCurrentProcess().Kill();
    }
}
