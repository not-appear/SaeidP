using System.Net.Security;
using System.Net.Sockets;

namespace ServiceLib.Services.CleanIp;

/// <summary>
/// SaeidP Sp2: lightweight async TCP/TLS handshake latency scanner over
/// Cloudflare edge candidates. Nothing heavy: a plain Socket connect (and
/// an SslStream handshake when an SNI is given), bounded concurrency, a
/// real CancellationToken and results sorted by latency. The probe is
/// injectable so the scanner, cancellation and ordering are unit-tested
/// without any network.
/// </summary>
public static class CleanIpScanner
{
    public delegate Task<int?> ProbeDelegate(string ip, int port, string? sni, int timeoutMs, CancellationToken ct);

    public static async Task<List<CleanIpResult>> ScanAsync(
        IReadOnlyList<string> candidates,
        CleanIpScanOptions options,
        IProgress<CleanIpScanProgress>? progress = null,
        CancellationToken ct = default,
        ProbeDelegate? probe = null)
    {
        probe ??= ProbeAsync;
        var results = new ConcurrentBag<CleanIpResult>();
        var total = candidates.Count;
        var done = 0;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var optionsLocal = options;
        var parallel = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(options.Concurrency, 1, 128),
            CancellationToken = ct,
        };

        try
        {
            await Parallel.ForEachAsync(candidates, parallel, async (raw, innerCt) =>
            {
                innerCt.ThrowIfCancellationRequested();
                var ip = NormalizeIp(raw);
                int? latency = null;
                if (ip.IsNotEmpty())
                {
                    try
                    {
                        latency = await probe(ip, optionsLocal.Port, optionsLocal.Sni, optionsLocal.TimeoutMs, innerCt)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch
                    {
                        latency = null;
                    }
                }
                if (innerCt.IsCancellationRequested)
                {
                    throw new OperationCanceledException(innerCt);
                }
                CleanIpResult? found = null;
                if (latency is > 0)
                {
                    found = new CleanIpResult
                    {
                        Ip = ip,
                        LatencyMs = latency.Value,
                        Family = FamilyOf(ip),
                        Tls = optionsLocal.Sni.IsNotEmpty(),
                        FoundAtUnix = now,
                    };
                    results.Add(found);
                }
                var finished = Interlocked.Increment(ref done);
                progress?.Report(new CleanIpScanProgress(finished, total, found));
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stopped by the user: whatever was found so far is returned
            // and kept by the caller (partial scan results are useful).
        }

        return Sort(results);
    }

    public static List<CleanIpResult> Sort(IEnumerable<CleanIpResult> results)
        => results.OrderBy(t => t.LatencyMs).ThenBy(t => t.Ip, StringComparer.Ordinal).ToList();

    public static string NormalizeIp(string? raw)
    {
        var text = raw?.Trim() ?? string.Empty;
        if (text.Contains("://", StringComparison.Ordinal))
        {
            text = text[(text.IndexOf("://", StringComparison.Ordinal) + 3)..];
        }
        text = text.Split('/', 2)[0];
        if (text.StartsWith('['))
        {
            var close = text.IndexOf(']');
            text = close > 0 ? text[1..close] : text.Trim('[', ']');
        }
        else if (text.Count(c => c == ':') == 1)
        {
            text = text.Split(':')[0];
        }
        return IPAddress.TryParse(text, out var address) ? address.ToString() : string.Empty;
    }

    public static string FamilyOf(string ip)
        => IPAddress.TryParse(ip, out var address) && address.AddressFamily == AddressFamily.InterNetworkV6 ? "v6" : "v4";

    /// <summary>Default probe: TCP connect, then a TLS handshake with the SNI when one is set; measured in ms.</summary>
    public static async Task<int?> ProbeAsync(string ip, int port, string? sni, int timeoutMs, CancellationToken ct)
    {
        if (!IPAddress.TryParse(ip, out var address) || port is < 1 or > 65535)
        {
            return null;
        }
        var timeout = TimeSpan.FromMilliseconds(Math.Clamp(timeoutMs, 150, 30000));
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var token = timeoutCts.Token;
        var timer = Stopwatch.StartNew();
        try
        {
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(new IPEndPoint(address, port), token).ConfigureAwait(false);
            if (sni.IsNullOrEmpty())
            {
                return Math.Max(1, (int)timer.ElapsedMilliseconds);
            }
            using var ssl = new SslStream(new NetworkStream(socket, ownsSocket: false), leaveInnerStreamOpen: false);
            var sslOptions = new SslClientAuthenticationOptions
            {
                TargetHost = sni.Trim(),
            };
            await ssl.AuthenticateAsClientAsync(sslOptions, token).ConfigureAwait(false);
            return Math.Max(1, (int)timer.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
        finally
        {
            timer.Stop();
        }
    }
}
