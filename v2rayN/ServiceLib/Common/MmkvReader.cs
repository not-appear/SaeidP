using System.Buffers.Binary;

namespace ServiceLib.Common;

/// <summary>Thrown when a file is not a readable MMKV store (bad header, corrupt or truncated data).</summary>
public sealed class MmkvFormatException : Exception
{
    public MmkvFormatException(string message) : base(message)
    {
    }
}

/// <summary>
/// SaeidP Sp6: one decoded MMKV store file — key to raw value container bytes.
///
/// A value container is the bytes MMKV wrote after the pair's value-length prefix.
/// MMKV stores strings double-wrapped (the container itself is varint(length) + UTF-8),
/// and scalars single-wrapped (the container is the varint/raw scalar itself), so the
/// typed accessors below decode the shape the key is known to hold.
/// </summary>
public sealed class MmkvStore
{
    private readonly Dictionary<string, byte[]> _values;

    internal MmkvStore(Dictionary<string, byte[]> values)
    {
        _values = values;
    }

    public int Count => _values.Count;

    public IEnumerable<string> Keys => _values.Keys;

    public IReadOnlyDictionary<string, byte[]> Values => _values;

    public bool ContainsKey(string key) => _values.ContainsKey(key);

    public byte[]? GetRaw(string key) => _values.TryGetValue(key, out var value) ? value : null;

    /// <summary>The string value of <paramref name="key" />, or null when absent or not a string container.</summary>
    public string? GetString(string key) => _values.TryGetValue(key, out var value) ? MmkvReader.DecodeString(value) : null;

    public bool? GetBool(string key) => _values.TryGetValue(key, out var value) ? MmkvReader.DecodeBool(value) : null;

    public int? GetInt32(string key) => _values.TryGetValue(key, out var value) ? MmkvReader.DecodeInt32(value) : null;
}

/// <summary>
/// SaeidP Sp6: a pure C# reader for the standard MMKV store file format (Tencent/MMKV 1.3.x,
/// the library SaeidPG's Android app uses; no native DLLs).
///
/// File layout (read from Tencent/MMKV's Core/MMKV_IO.cpp, MiniPBCoder.cpp and CodedInputData.cpp):
///   [0:4]   actualSize, uint32 little-endian — the length of the valid data region
///   [4:4+actualSize] data region:
///     one varint (the ItemSizeHolder, 4 bytes on MMKV 1.2+; 1–5 on older full rewrites) — skipped
///     entries laid end to end, each:
///       varint key length, key bytes (UTF-8)
///       varint value container length, value container bytes
///   trailing zero padding out to the mmap page size (ignored)
///
/// Writes are append-only, so a key may appear several times: the last write wins. A pair with a
/// zero-length value container is a deletion marker and removes the key. Strings are written with
/// isDataHolder=true, so their container is varint(string length) + UTF-8 bytes; booleans and
/// numbers are written single-wrapped (the container is the varint/scalar itself).
/// </summary>
public static class MmkvReader
{
    /// <summary>Bytes of the leading actualSize field (MMKV's Fixed32Size).</summary>
    public const int HeaderLength = 4;

    private const int MaxVarintBytes = 5;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>Reads an MMKV store file from disk (its optional sibling .crc meta file is used when present).</summary>
    public static MmkvStore ReadFile(string path)
    {
        var data = File.ReadAllBytes(path);
        var meta = File.Exists(path + ".crc") ? File.ReadAllBytes(path + ".crc") : [];
        return Read(data, meta);
    }

    /// <summary>
    /// Whether <paramref name="data" /> starts like an MMKV store: a 4-byte size header that fits the file.
    /// A zero-sized store is valid (empty).
    /// </summary>
    public static bool LooksLikeMmkv(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderLength)
        {
            return false;
        }
        var actualSize = BinaryPrimitives.ReadUInt32LittleEndian(data);
        return actualSize <= (uint)(data.Length - HeaderLength);
    }

    /// <summary>The actual data-region length recorded in an MMKV .crc meta file (MMKVMetaInfo.actualSize, version ≥ 3).</summary>
    public static uint? ActualSizeFromMeta(ReadOnlySpan<byte> meta)
    {
        if (meta.Length < 32)
        {
            return null;
        }
        var version = BinaryPrimitives.ReadUInt32LittleEndian(meta.Slice(4, 4));
        if (version < 3)
        {
            return null;
        }
        var actualSize = BinaryPrimitives.ReadUInt32LittleEndian(meta.Slice(28, 4));
        return actualSize > 0 ? actualSize : null;
    }

    /// <summary>
    /// Decodes an MMKV store from its file bytes. Throws <see cref="MmkvFormatException" /> for a
    /// file that is too short, whose size header does not fit the file (truncated), or whose data
    /// region ends in the middle of an entry — never a raw <see cref="IndexOutOfRangeException" />.
    ///
    /// MMKV 1.3.x (the library SaeidPG's Android app uses) writes the data length into the first
    /// four bytes of the store on every write. Newer MMKV (2.4+) keeps it only in the sibling
    /// <c>.crc</c> meta file at offset 28 and leaves the leading field zero; when that meta file is
    /// passed as <paramref name="meta" /> this reader takes its value, as MMKV::readActualSize does.
    /// </summary>
    public static MmkvStore Read(ReadOnlySpan<byte> data, ReadOnlySpan<byte> meta = default)
    {
        if (data.Length < HeaderLength)
        {
            throw new MmkvFormatException(
                $"MMKV store is too short ({data.Length} bytes): the 4-byte size header is missing.");
        }

        var available = (uint)(data.Length - HeaderLength);
        var actualSize = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (actualSize == 0 || actualSize > available)
        {
            // MMKV 2.4+ (or a store whose header was lost): the size lives in the .crc meta file.
            var fromMeta = ActualSizeFromMeta(meta);
            if (fromMeta is uint metaSize && metaSize <= available)
            {
                actualSize = metaSize;
            }
        }
        if (actualSize == 0)
        {
            return new MmkvStore(new Dictionary<string, byte[]>(StringComparer.Ordinal));
        }
        if (actualSize > available)
        {
            throw new MmkvFormatException(
                $"MMKV store is truncated or corrupt: the size header says {actualSize} bytes of data, but the file holds only {available}.");
        }

        var region = data.Slice(HeaderLength, (int)actualSize);
        var pos = 0;
        // The data region opens with MMKV's ItemSizeHolder varint (4 bytes on MMKV 1.2+): skip it.
        if (!TryReadVarint(region, ref pos, out _))
        {
            throw new MmkvFormatException("MMKV store is corrupt: the item-size prefix is missing or malformed.");
        }

        var values = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        while (pos < region.Length)
        {
            var entryStart = pos;
            if (!TryReadVarint(region, ref pos, out var keyLength))
            {
                throw new MmkvFormatException(
                    $"MMKV store is truncated or corrupt: malformed key length at offset {entryStart} of {region.Length}.");
            }
            if (keyLength == 0)
            {
                throw new MmkvFormatException(
                    $"MMKV store is corrupt: empty key at offset {entryStart} of {region.Length}.");
            }
            if (keyLength > (uint)(region.Length - pos))
            {
                throw new MmkvFormatException(
                    $"MMKV store is truncated or corrupt: key of {keyLength} bytes at offset {entryStart} runs past the data region.");
            }
            var key = Encoding.UTF8.GetString(region.Slice(pos, (int)keyLength));
            pos += (int)keyLength;

            if (!TryReadVarint(region, ref pos, out var valueLength))
            {
                throw new MmkvFormatException(
                    $"MMKV store is truncated or corrupt: malformed value length for key '{key}' at offset {pos} of {region.Length}.");
            }
            if (valueLength > (uint)(region.Length - pos))
            {
                throw new MmkvFormatException(
                    $"MMKV store is truncated or corrupt: value of {valueLength} bytes for key '{key}' runs past the data region.");
            }

            if (valueLength == 0)
            {
                // Deletion marker: MMKV appends an empty value for a removed key.
                values.Remove(key);
            }
            else
            {
                // Last write wins: an overwrite is appended after the earlier value.
                values[key] = region.Slice(pos, (int)valueLength).ToArray();
            }
            pos += (int)valueLength;
        }

        return new MmkvStore(values);
    }

    /// <summary>Reads a base-128 varint (uint32) at <paramref name="pos" />; false when malformed or truncated.</summary>
    public static bool TryReadVarint(ReadOnlySpan<byte> data, ref int pos, out uint value)
    {
        value = 0;
        var shift = 0;
        for (var i = 0; i < MaxVarintBytes; i++)
        {
            if (pos >= data.Length)
            {
                return false;
            }
            var b = data[pos++];
            value |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return true;
            }
            shift += 7;
        }
        // A 5th byte continues: malformed for the lengths MMKV writes in this format.
        return false;
    }

    /// <summary>
    /// Decodes a string value container: varint(byte length) followed by exactly that many UTF-8
    /// bytes. Returns null when the container is not a well-formed string (e.g. a scalar value).
    /// </summary>
    public static string? DecodeString(ReadOnlySpan<byte> container)
    {
        if (container.Length == 0)
        {
            return null;
        }
        var pos = 0;
        if (!TryReadVarint(container, ref pos, out var length))
        {
            return null;
        }
        if (length != (uint)(container.Length - pos))
        {
            return null;
        }
        try
        {
            return StrictUtf8.GetString(container.Slice(pos, (int)length));
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>Decodes a boolean value container (a single varint: 0 or 1 on Android).</summary>
    public static bool? DecodeBool(ReadOnlySpan<byte> container)
    {
        var pos = 0;
        if (container.Length == 0 || !TryReadVarint(container, ref pos, out var value))
        {
            return null;
        }
        return value != 0;
    }

    /// <summary>Decodes a 32-bit integer value container (a single varint, signed two's complement bits).</summary>
    public static int? DecodeInt32(ReadOnlySpan<byte> container)
    {
        var pos = 0;
        if (container.Length == 0 || !TryReadVarint(container, ref pos, out var value))
        {
            return null;
        }
        return unchecked((int)value);
    }
}
