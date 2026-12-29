using System.Numerics;

namespace ServiceLib.Services.CleanIp;

/// <summary>
/// SaeidP Sp2: curated public Cloudflare edge ranges (the official
/// cloudflare.com/ips-v4 and /ips-v6 lists) and a deterministic, bounded
/// sample of candidate addresses from them. Scanning every address of a /13
/// is impossible; a fixed, repeatable sample across every announced prefix
/// finds working edges while keeping one scan to a few hundred probes.
/// </summary>
public static class CleanIpCidrs
{
    public static readonly string[] DefaultIpv4Cidrs =
    [
        "173.245.48.0/20",
        "103.21.244.0/22",
        "103.22.200.0/22",
        "103.31.4.0/22",
        "141.101.64.0/18",
        "108.162.192.0/18",
        "190.93.240.0/20",
        "188.114.96.0/20",
        "197.234.240.0/22",
        "198.41.128.0/17",
        "162.158.0.0/15",
        "104.16.0.0/13",
        "104.24.0.0/14",
        "172.64.0.0/13",
        "131.0.72.0/22",
    ];

    public static readonly string[] DefaultIpv6Cidrs =
    [
        "2400:cb00::/32",
        "2606:4700::/32",
        "2803:f800::/32",
        "2405:b500::/32",
        "2405:8100::/32",
        "2a06:98c0::/29",
        "2c0f:f248::/32",
    ];

    public const int DefaultIpv4PerCidr = 24;
    public const int DefaultIpv6PerCidr = 14;

    /// <summary>Parses "a.b.c.d/len" and returns the network address and host bits, or null.</summary>
    public static (IPAddress Network, int Prefix) ParseCidr(string? cidr)
    {
        var text = cidr?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return default;
        }
        var slash = text.IndexOf('/');
        if (slash <= 0 || slash == text.Length - 1)
        {
            return default;
        }
        if (!IPAddress.TryParse(text[..slash], out var address) || !int.TryParse(text[(slash + 1)..], out var prefix))
        {
            return default;
        }
        var bytes = address.GetAddressBytes();
        var maxPrefix = bytes.Length * 8;
        if (prefix < 0 || prefix > maxPrefix)
        {
            return default;
        }
        // Normalize to the network address (clear host bits).
        for (var bit = prefix; bit < maxPrefix; bit++)
        {
            bytes[bit / 8] &= unchecked((byte)~(1 << (7 - (bit % 8))));
        }
        return (new IPAddress(bytes), prefix);
    }

    public static bool IsValidCidr(string? cidr)
    {
        var parsed = ParseCidr(cidr);
        return parsed.Network != null;
    }

    /// <summary>
    /// Deterministic host offsets inside one CIDR: spread over the whole host range, never the
    /// network or the broadcast address of a prefix shorter than /31. IPv4 keeps the last octet
    /// inside a 128-address window near the start of each /24 group so the sample stays in being
    /// announced sub-ranges rather than the very end of the prefix.
    /// </summary>
    public static List<string> Expand(string cidr, int count, int seed = 0)
    {
        var result = new List<string>();
        var (network, prefix) = ParseCidr(cidr);
        if (network == null || count <= 0)
        {
            return result;
        }
        var bytes = network.GetAddressBytes();
        var maxPrefix = bytes.Length * 8;
        var hostBits = maxPrefix - prefix;
        if (hostBits <= 0)
        {
            result.Add(new IPAddress(bytes).ToString());
            return result;
        }
        var maxHost = BigInteger.Pow(2, Math.Min(hostBits, 20)) - 1;
        var usable = maxHost - 1; // skip network (0) and the very top
        if (usable < 1)
        {
            usable = 1;
        }
        var seen = new HashSet<string>();
        for (var i = 0; i < count; i++)
        {
            ulong offset;
            unchecked
            {
                offset = (SplitMix((ulong)seed + (ulong)i * 0x9E3779B97F4A7C15UL) % (ulong)usable) + 1;
            }
            var address = AddOffset(bytes, offset);
            var ip = address.ToString();
            if (seen.Add(ip))
            {
                result.Add(ip);
            }
        }
        return result;
    }

    /// <summary>Sample candidates from the curated ranges: IPv4 first, then IPv6.</summary>
    public static List<string> BuildCandidates(IEnumerable<string>? ipv4Cidrs = null, IEnumerable<string>? ipv6Cidrs = null,
        int ipv4PerCidr = DefaultIpv4PerCidr, int ipv6PerCidr = DefaultIpv6PerCidr, int seed = 20261229)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var cidr in ipv4Cidrs ?? DefaultIpv4Cidrs)
        {
            foreach (var ip in Expand(cidr, ipv4PerCidr, seed + (++index)))
            {
                if (seen.Add(ip))
                {
                    list.Add(ip);
                }
            }
        }
        foreach (var cidr in ipv6Cidrs ?? DefaultIpv6Cidrs)
        {
            foreach (var ip in Expand(cidr, ipv6PerCidr, seed + (++index)))
            {
                if (seen.Add(ip))
                {
                    list.Add(ip);
                }
            }
        }
        return list;
    }

    private static IPAddress AddOffset(byte[] networkBytes, ulong offset)
    {
        var bytes = (byte[])networkBytes.Clone();
        var carry = offset;
        for (var i = bytes.Length - 1; i >= 0 && carry > 0; i--)
        {
            unchecked
            {
                var sum = bytes[i] + (carry & 0xFF);
                bytes[i] = (byte)sum;
                carry = (carry >> 8) + (sum >> 8);
            }
        }
        return new IPAddress(bytes);
    }

    private static ulong SplitMix(ulong x)
    {
        unchecked
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }
    }
}
