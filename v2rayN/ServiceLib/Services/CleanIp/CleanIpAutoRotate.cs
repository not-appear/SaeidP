using ServiceLib.ViewModels;

namespace ServiceLib.Services.CleanIp;

/// <summary>
/// SaeidP Sp2: the pure rules of the optional clean-IP auto-rotate. Strictly
/// OFF by default; needs at least two clean IPs; never rotates when the
/// switch is off or when there is nothing else to go to.
/// </summary>
public static class CleanIpAutoRotate
{
    public const int MinGapSeconds = 45;

    /// <summary>
    /// The next clean IP index to move to, or null when no rotation should
    /// happen now.
    /// </summary>
    public static int? NextIndex(CleanIpSettings? settings, IReadOnlyList<CleanIpResult>? cleanIps,
        int currentIndex, bool failureDetected, TimeSpan sinceLastRotation)
    {
        if (settings == null || !settings.AutoRotateEnabled || cleanIps == null || cleanIps.Count < 2)
        {
            return null;
        }
        var normalized = settings.Normalized();
        if (normalized.AutoRotateMode == CleanIpAutoRotateMode.Off)
        {
            return null;
        }
        if (sinceLastRotation < TimeSpan.FromSeconds(MinGapSeconds))
        {
            return null;
        }
        switch (normalized.AutoRotateMode)
        {
            case CleanIpAutoRotateMode.OnFail:
                if (!failureDetected)
                {
                    return null;
                }
                break;

            case CleanIpAutoRotateMode.Periodic:
                if (sinceLastRotation < TimeSpan.FromMinutes(normalized.AutoRotateIntervalMinutes))
                {
                    return null;
                }
                break;

            default:
                return null;
        }
        var index = currentIndex;
        if (index < 0 || index >= cleanIps.Count)
        {
            index = -1;
        }
        return (index + 1) % cleanIps.Count;
    }

    public static TimeSpan IntervalOf(CleanIpSettings settings)
        => TimeSpan.FromMinutes(settings.Normalized().AutoRotateIntervalMinutes);

    public static string ModeLabel(CleanIpAutoRotateMode mode) => mode switch
    {
        CleanIpAutoRotateMode.OnFail => "On fail (recommended)",
        CleanIpAutoRotateMode.Periodic => "Periodic",
        _ => "Off",
    };
}

/// <summary>
/// SaeidP Sp2: the runtime side of auto-rotate — holds the current clean IP
/// index, runs the periodic timer, reacts to connection failures, applies
/// the next clean IP to the active config and asks for a reload. Everything
/// is cancellable: disconnecting (CoreStop) or leaving the app stops the loop
/// and leaves no background test or rotation running.
/// </summary>
public sealed class CleanIpAutoRotateService
{
    private static readonly Lazy<CleanIpAutoRotateService> _instance = new(() => new CleanIpAutoRotateService());
    public static CleanIpAutoRotateService Instance => _instance.Value;

    private static readonly string _tag = "CleanIpAutoRotate";

    private readonly Lock _lock = new();
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private int _currentIndex = -1;
    private DateTime _lastRotationUtc = DateTime.MinValue;
    private string? _lastAppliedIp;

    /// <summary>Raised (with the IP) after a rotation was written to the config; the shell reloads the core.</summary>
    public event Action<string>? Rotated;

    public string? LastAppliedIp
    {
        get
        {
            lock (_lock)
            {
                return _lastAppliedIp;
            }
        }
    }

    /// <summary>Called when the connection is up: starts the periodic loop when enabled and possible.</summary>
    public void OnConnected()
    {
        var settings = CleanIpStore.GetSettings();
        var clean = CleanIpStore.GetCachedResults();
        if (!settings.AutoRotateEnabled || clean.Count < 2 || settings.AutoRotateMode != CleanIpAutoRotateMode.Periodic)
        {
            return;
        }
        lock (_lock)
        {
            if (_loopTask is { IsCompleted: false })
            {
                return;
            }
            _loopCts?.Dispose();
            _loopCts = new CancellationTokenSource();
            var token = _loopCts.Token;
            _loopTask = Task.Run(() => PeriodicLoopAsync(token), token);
        }
    }

    public void OnDisconnected() => Stop();

    /// <summary>Stops the timer/loop at once (power off, app exit, settings changed).</summary>
    public void Stop()
    {
        lock (_lock)
        {
            try
            {
                _loopCts?.Cancel();
            }
            catch
            {
                // Ignored.
            }
            _loopCts?.Dispose();
            _loopCts = null;
            _loopTask = null;
        }
    }

    /// <summary>Called when the connection failed (availability check failed / core did not come up).</summary>
    public async Task<bool> NotifyFailureAsync()
    {
        var settings = CleanIpStore.GetSettings();
        var clean = CleanIpStore.GetCachedResults();
        if (settings.AutoRotateMode != CleanIpAutoRotateMode.OnFail)
        {
            return false;
        }
        var next = DecideAndAdvance(settings, clean, failureDetected: true);
        if (next == null)
        {
            return false;
        }
        return await RotateToAsync(clean, next.Value).ConfigureAwait(false);
    }

    private async Task PeriodicLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var settings = CleanIpStore.GetSettings();
                if (!settings.AutoRotateEnabled || settings.AutoRotateMode != CleanIpAutoRotateMode.Periodic)
                {
                    return;
                }
                var delay = CleanIpAutoRotate.IntervalOf(settings);
                try
                {
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                ct.ThrowIfCancellationRequested();
                var clean = CleanIpStore.GetCachedResults();
                var next = DecideAndAdvance(settings, clean, failureDetected: true);
                if (next != null)
                {
                    await RotateToAsync(clean, next.Value).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }

    private int? DecideAndAdvance(CleanIpSettings settings, List<CleanIpResult> clean, bool failureDetected)
    {
        lock (_lock)
        {
            var since = _lastRotationUtc == DateTime.MinValue
                ? TimeSpan.MaxValue
                : DateTime.UtcNow - _lastRotationUtc;
            var next = CleanIpAutoRotate.NextIndex(settings, clean, _currentIndex, failureDetected, since);
            if (next != null)
            {
                _currentIndex = next.Value;
            }
            return next;
        }
    }

    private async Task<bool> RotateToAsync(List<CleanIpResult> clean, int index)
    {
        if (index < 0 || index >= clean.Count)
        {
            return false;
        }
        var ip = clean[index].Ip;
        var config = ConfigTextHandler.Config;
        var indexId = config?.IndexId;
        if (indexId.IsNullOrEmpty())
        {
            return false;
        }
        try
        {
            var result = await CleanIpApplier.ApplyToProfileAsync(indexId, ip).ConfigureAwait(false);
            if (!result.Ok)
            {
                Logging.SaveLog($"{_tag}: rotate to {ip} failed: {result.Message}");
                return false;
            }
            lock (_lock)
            {
                _lastRotationUtc = DateTime.UtcNow;
                _lastAppliedIp = ip;
            }
            if (result.Changed)
            {
                Logging.SaveLog($"{_tag}: rotated to clean IP {ip}");
                Rotated?.Invoke(ip);
                NoticeManager.Instance.Enqueue($"Clean IP rotated to {ip}");
                // Reload the core so the new clean IP takes effect now.
                StatusBarViewModel.Instance.ReloadRequested.Publish();
            }
            return true;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            return false;
        }
    }
}
