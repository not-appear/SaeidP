namespace ServiceLib.Common;

/// <summary>
/// SaeidP Sp5: turns a core's startup output into one concise line for the
/// snackbar. A core that refuses the generated configuration on Windows —
/// e.g. Xray with <c>Failed to start: main: failed to load config files:
/// [config.json] infra/conf: dialMode "Decoy222" works only on Linux and
/// Android</c> — exits at once and prints its reason on stdout/stderr; the
/// whole output goes to the message view, and this picks the one line the
/// user needs to see in the snackbar.
/// </summary>
public static class CoreFailureText
{
    /// <summary>Longest text kept for the snackbar (wrapped there, not cut).</summary>
    public const int MaxLength = 240;

    private static readonly string[] FailureMarkers =
    [
        "Failed to start",
        "failed to",
        "invalid",
        "unsupported",
        "unknown",
        "cannot",
        "can't",
        "error",
    ];

    /// <summary>
    /// The most telling failure line of a core's output, or null when there is
    /// no output. The last line carrying a failure marker wins (Xray prints
    /// its banner before the error); without one, the last non-empty line.
    /// The line is collapsed to single spaces and shortened to
    /// <see cref="MaxLength"/>.
    /// </summary>
    public static string? Pick(IEnumerable<string?>? lines)
    {
        if (lines == null)
        {
            return null;
        }
        string? marked = null;
        string? last = null;
        foreach (var raw in lines)
        {
            var line = Normalize(raw);
            if (line.Length == 0)
            {
                continue;
            }
            if (HasFailureMarker(line))
            {
                marked = line;
            }
            last = line;
        }
        var picked = marked ?? last;
        return picked == null ? null : Shorten(picked);
    }

    public static bool HasFailureMarker(string line)
    {
        foreach (var marker in FailureMarkers)
        {
            if (line.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static string Normalize(string? raw)
        => raw == null
            ? string.Empty
            : string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();

    private static string Shorten(string line)
        => line.Length <= MaxLength ? line : line[..(MaxLength - 1)].TrimEnd() + "…";
}
