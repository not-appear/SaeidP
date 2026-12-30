namespace ServiceLib.Services;

public class ProcessService : IDisposable
{
    private readonly Process _process;
    private readonly Func<bool, string, Task>? _updateFunc;
    private bool _isDisposed;

    // SaeidP Sp5: the last output lines of the process (bounded), so a core
    // that exits at once on a bad configuration can be reported with its
    // own concise error line in the snackbar (CoreFailureText.Pick).
    private readonly List<string> _recentOutput = [];
    private const int RecentOutputLimit = 64;
    private int _streamsEnded;

    public int Id => _process.Id;
    public IntPtr Handle => _process.Handle;
    public bool HasExited => _process.HasExited;

    public ProcessService(
        string fileName,
        string arguments,
        string workingDirectory,
        bool displayLog,
        bool redirectInput,
        Dictionary<string, string>? environmentVars,
        Func<bool, string, Task>? updateFunc)
    {
        _updateFunc = updateFunc;

        _process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardInput = redirectInput,
                RedirectStandardOutput = displayLog,
                RedirectStandardError = displayLog,
                CreateNoWindow = true,
                StandardOutputEncoding = displayLog ? Encoding.UTF8 : null,
                StandardErrorEncoding = displayLog ? Encoding.UTF8 : null,
            },
            EnableRaisingEvents = true
        };

        if (environmentVars != null)
        {
            foreach (var kv in environmentVars)
            {
                _process.StartInfo.Environment[kv.Key] = kv.Value;
            }
        }

        if (displayLog)
        {
            RegisterEventHandlers();
        }
    }

    public async Task StartAsync(string pwd = null)
    {
        _process.Start();

        if (_process.StartInfo.RedirectStandardOutput)
        {
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }

        if (_process.StartInfo.RedirectStandardInput)
        {
            await Task.Delay(10);
            await _process.StandardInput.WriteLineAsync(pwd);
        }
    }

    public async Task StopAsync()
    {
        if (_process.HasExited)
        {
            return;
        }

        try
        {
            if (_process.StartInfo.RedirectStandardOutput)
            {
                try
                {
                    _process.CancelOutputRead();
                }
                catch { }
                try
                {
                    _process.CancelErrorRead();
                }
                catch { }
            }

            // SaeidP: whole tree on every platform; a surviving child
            // core keeps holding the local port for the next start.
            try
            {
                _process.Kill(true);
            }
            catch
            {
                try
                {
                    _process.Kill();
                }
                catch { }
            }

            // SaeidP: wait until the core is really gone; starting the
            // next core while this one still holds the local port made
            // TUN-mode restarts die on bind ("Only one usage of each
            // socket address...").
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _process.WaitForExitAsync(cts.Token);
            }
            catch { }
        }
        catch (Exception ex)
        {
            await _updateFunc?.Invoke(true, ex.Message);
        }
    }

    private void RegisterEventHandlers()
    {
        void dataHandler(object sender, DataReceivedEventArgs e)
        {
            // e.Data is null at the end of a redirected stream.
            if (e.Data == null)
            {
                Interlocked.Increment(ref _streamsEnded);
                return;
            }
            if (e.Data.IsNotEmpty())
            {
                lock (_recentOutput)
                {
                    if (_recentOutput.Count >= RecentOutputLimit)
                    {
                        _recentOutput.RemoveAt(0);
                    }
                    _recentOutput.Add(e.Data);
                }
                _ = _updateFunc?.Invoke(false, e.Data + Environment.NewLine);
            }
        }

        _process.OutputDataReceived += dataHandler;
        _process.ErrorDataReceived += dataHandler;

        _process.Exited += (s, e) =>
        {
            try
            {
                _process.OutputDataReceived -= dataHandler;
                _process.ErrorDataReceived -= dataHandler;
            }
            catch
            {
            }
        };
    }

    /// <summary>
    /// SaeidP Sp5: after a core exited at once, waits a moment for its
    /// redirected stdout/stderr to drain (the lines arrive asynchronously) and
    /// returns the concise failure line for the snackbar, or null without
    /// output. Never throws.
    /// </summary>
    public async Task<string?> ReadFailureLineAsync(int waitMs = 400)
    {
        try
        {
            var deadline = Environment.TickCount64 + waitMs;
            while (Volatile.Read(ref _streamsEnded) < 2 && Environment.TickCount64 < deadline)
            {
                await Task.Delay(20);
            }
            lock (_recentOutput)
            {
                return CoreFailureText.Pick(_recentOutput);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(ReadFailureLineAsync), ex);
            return null;
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                try
                {
                    _process.CancelOutputRead();
                }
                catch { }
                try
                {
                    _process.CancelErrorRead();
                }
                catch { }

                try
                {
                    _process.Kill(true);
                }
                catch
                {
                    _process.Kill();
                }
            }

            _process.Dispose();
        }
        catch (Exception ex)
        {
            _updateFunc?.Invoke(true, ex.Message);
        }

        _isDisposed = true;
        GC.SuppressFinalize(this);
    }
}
