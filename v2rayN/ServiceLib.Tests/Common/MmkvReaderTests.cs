using System.Buffers.Binary;
using ServiceLib.Common;

namespace ServiceLib.Tests.Common;

/// <summary>
/// SaeidP Sp6: the pure C# MMKV reader (ServiceLib/Common/MmkvReader.cs).
///
/// The synthetic stores are written exactly the way MMKV 1.3.x (SaeidPG's Android library)
/// writes them: [4-byte actualSize LE][ItemSizeHolder varint][entry]* where an entry is
/// varint(keyLen) + key + varint(containerLen) + container; strings are double-wrapped
/// (container = varint(len) + UTF-8), scalars single-wrapped, a zero-length container removes
/// the key. One fixture is a real store written by an independent MMKV implementation
/// (catundercar/mmkv-go, modern format: header 0 + .crc meta at offset 28).
/// </summary>
public class MmkvReaderTests
{
    // Real store bytes from catundercar/mmkv-go (same on-disk format as Tencent/MMKV):
    // strings + bools + int32, a repeated key ("dup" first → second), a removed key ("gone"),
    // an empty string ("empty"), UTF-8 Persian + emoji remarks, and a multi-line Own List string.
    private const string GoStoreData =
        "AAAAAICAgAEVcHJlZl9pcmFuX3ByZXNldF9tb2RlBQRpcmFuHnByZWZfZGlyZWN0X2V4Y2VwdGlvbnNfZW5hYmxlZAEBCmZsYWdfZmFsc2UBAANudW0BKgZyZW1hcmsbGtiz2YTYp9mFIPCfh67wn4e3INm+24zYp9mFA2R1cAYFZmlyc3QDZHVwBwZzZWNvbmQEZ29uZQIBeARnb25lAAVlbXB0eQEAFnByZWZfZGlyZWN0X2V4Y2VwdGlvbnMYF2V4YW1wbGUuY29tCmV4YW1wbGUub3Jn";

    private const string GoStoreMeta = "LNpUpgQAAAABAAAAAAAAAAAAAAAAAAAAAAAAANQAAAA=";

    private static byte[] B64(string text) => Convert.FromBase64String(text);

    // ------------------------------------------------------------------ synthetic writer

    private static void WriteVarint(Stream stream, uint value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }

    private static byte[] Varint(uint value)
    {
        using var ms = new MemoryStream();
        WriteVarint(ms, value);
        return ms.ToArray();
    }

    private static byte[] StringContainer(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        return [.. Varint((uint)bytes.Length), .. bytes];
    }

    private static byte[] BoolContainer(bool value) => [(byte)(value ? 1 : 0)];

    private static byte[] IntContainer(int value) => Varint(unchecked((uint)value));

    /// <summary>Builds an MMKV 1.3.x store file from (key, container) pairs; a null container is a deletion marker.</summary>
    private static byte[] BuildStore(IEnumerable<(string Key, byte[]? Container)> entries, byte[]? itemSizePrefix = null, int trailingPadding = 0)
    {
        using var region = new MemoryStream();
        // ItemSizeHolder: 4-byte varint 0x00ffffff (FF FF FF 07) as MMKV 1.2+ writes; 1–5 bytes allowed by the reader.
        region.Write(itemSizePrefix ?? [0xFF, 0xFF, 0xFF, 0x07]);
        foreach (var (key, container) in entries)
        {
            var keyBytes = Encoding.UTF8.GetBytes(key);
            WriteVarint(region, (uint)keyBytes.Length);
            region.Write(keyBytes);
            WriteVarint(region, (uint)(container?.Length ?? 0));
            if (container != null)
            {
                region.Write(container);
            }
        }
        var payload = region.ToArray();
        var file = new byte[4 + payload.Length + trailingPadding];
        BinaryPrimitives.WriteUInt32LittleEndian(file, (uint)payload.Length);
        payload.CopyTo(file, 4);
        return file;
    }

    [Test]
    public async Task ReadsStringsBoolsAndInts()
    {
        var store = MmkvReader.Read(BuildStore(
        [
            ("pref_iran_preset_mode", StringContainer("iran")),
            ("pref_direct_exceptions_enabled", BoolContainer(true)),
            ("flag_false", BoolContainer(false)),
            ("num", IntContainer(42)),
            ("settings_empty", StringContainer("")),
        ]));

        await store.Count.Should().BeEqualTo(5);
        await store.GetString("pref_iran_preset_mode").Should().BeEqualTo("iran");
        await store.GetBool("pref_direct_exceptions_enabled").Should().BeEqualTo(true);
        await store.GetBool("flag_false").Should().BeEqualTo(false);
        await store.GetInt32("num").Should().BeEqualTo(42);
        await store.GetString("settings_empty").Should().BeEqualTo("");
        await store.ContainsKey("missing").Should().BeFalse();
        await store.GetString("missing").Should().BeNull();
        // a scalar container is not a string, and a string container is not a bool
        await store.GetString("num").Should().BeNull();
    }

    [Test]
    public async Task LastWriteWinsAndDeletionMarkersRemoveTheKey()
    {
        var store = MmkvReader.Read(BuildStore(
        [
            ("dup", StringContainer("first")),
            ("gone", StringContainer("value")),
            ("dup", StringContainer("second")),   // overwrite: last write wins
            ("gone", null),                        // deletion marker: zero-length value container
            ("readded", StringContainer("a")),
            ("readded", null),
            ("readded", StringContainer("b")),     // set again after a delete
            ("never-there", null),                 // deleting an absent key is harmless
        ]));

        await store.GetString("dup").Should().BeEqualTo("second");
        await store.ContainsKey("gone").Should().BeFalse();
        await store.GetString("readded").Should().BeEqualTo("b");
        await store.ContainsKey("never-there").Should().BeFalse();
        await store.Count.Should().BeEqualTo(2);
    }

    [Test]
    public async Task EmptyStringIsNotADeletion()
    {
        // An empty string is written as a 1-byte container [0x00] (varint length 0), not a 0-length container.
        var store = MmkvReader.Read(BuildStore(
        [
            ("empty-string", StringContainer("")),
            ("deleted", null),
        ]));

        await store.ContainsKey("empty-string").Should().BeTrue();
        await store.GetString("empty-string").Should().BeEqualTo("");
        await store.ContainsKey("deleted").Should().BeFalse();
    }

    [Test]
    public async Task ReadsUtf8PersianAndEmojiValuesAndKeys()
    {
        const string remarks = "سرور آلمان 🇩🇪 — تست";
        var store = MmkvReader.Read(BuildStore(
        [
            ("guid-1", StringContainer($"{{\\\"remarks\\\":\\\"{remarks}\\\"}}")),
            ("کلید-فارسی", StringContainer("مقدار")),
        ]));

        var json = store.GetString("guid-1")!;
        await json.Contains(remarks).Should().BeTrue();
        await store.GetString("کلید-فارسی").Should().BeEqualTo("مقدار");
    }

    [Test]
    public async Task SkipsItemSizeHolderOfAnyWidthAndIgnoresTrailingPadding()
    {
        // Old full rewrites began the region with a 1-byte varint; 1.2+ writes 4 bytes.
        foreach (var prefix in new byte[][] { [0x7F], [0xFF, 0xFF, 0xFF, 0x07], [0x80, 0x80, 0x80, 0x80, 0x01] })
        {
            var store = MmkvReader.Read(BuildStore([("k", StringContainer("v"))], prefix, trailingPadding: 64));
            await store.GetString("k").Should().BeEqualTo("v");
        }
    }

    [Test]
    public async Task EmptyStoreIsValid()
    {
        // MMKV file with actualSize 0 (4 bytes), and one with only the ItemSizeHolder and no entries.
        await MmkvReader.Read(new byte[] { 0, 0, 0, 0 }).Count.Should().BeEqualTo(0);
        var holderOnly = BuildStore([], [0xFF, 0xFF, 0xFF, 0x07], trailingPadding: 16);
        await MmkvReader.Read(holderOnly).Count.Should().BeEqualTo(0);
    }

    [Test]
    public async Task ShortOrTruncatedFilesThrowFormatExceptions()
    {
        Action tooShort = () => MmkvReader.Read(new byte[] { 1, 2 });
        await tooShort.Should().Throw<MmkvFormatException>();

        // Header claims 1000 bytes of data, the file has 8.
        var bogus = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(bogus, 1000);
        Action beyondFile = () => MmkvReader.Read(bogus);
        await beyondFile.Should().Throw<MmkvFormatException>();

        // A valid store cut in the middle of the first key: the size header points past the key bytes.
        var full = BuildStore([("pref_iran_preset_mode", StringContainer("iran"))]);
        var cut = full[..10];
        Action cutEntry = () => MmkvReader.Read(cut);
        await cutEntry.Should().Throw<MmkvFormatException>();

        // A header whose declared region ends inside a value.
        var region = new byte[4 + 1 + 2 + 1 + 1]; // prefix + keyLen + "ab" + containerLen + only 1 of 2 value bytes
        region[0] = 0xFF;
        region[1] = 0xFF;
        region[2] = 0xFF;
        region[3] = 0x07;
        region[4] = 2;            // key length
        region[5] = (byte)'a';
        region[6] = (byte)'b';
        region[7] = 2;            // value container length = 2
        region[8] = 3;            // but only 1 byte remains
        var lying = new byte[4 + region.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(lying, (uint)region.Length);
        region.CopyTo(lying, 4);
        Action midValue = () => MmkvReader.Read(lying);
        await midValue.Should().Throw<MmkvFormatException>();
    }

    [Test]
    public async Task ReadsARealStoreWrittenByAnIndependentMmkvImplementation()
    {
        var data = B64(GoStoreData);
        var meta = B64(GoStoreMeta);

        // Modern format: the leading 4 bytes are 0, the size lives in the .crc meta (offset 28).
        await BinaryPrimitives.ReadUInt32LittleEndian(data).Should().BeEqualTo(0u);
        await MmkvReader.ActualSizeFromMeta(meta).Should().BeEqualTo(212u);

        var store = MmkvReader.Read(data, meta);
        await store.Count.Should().BeEqualTo(8); // 9 writes, one of them deleted ("gone")
        await store.GetString("pref_iran_preset_mode").Should().BeEqualTo("iran");
        await store.GetBool("pref_direct_exceptions_enabled").Should().BeEqualTo(true);
        await store.GetBool("flag_false").Should().BeEqualTo(false);
        await store.GetInt32("num").Should().BeEqualTo(42);
        await store.GetString("remark").Should().BeEqualTo("سلام 🇮🇷 پیام");
        await store.GetString("dup").Should().BeEqualTo("second");
        await store.ContainsKey("gone").Should().BeFalse();
        await store.GetString("empty").Should().BeEqualTo("");
        await store.GetString("pref_direct_exceptions").Should().BeEqualTo("example.com\nexample.org");

        // Without the meta file the zero header reads as an empty store (no crash, no garbage).
        await MmkvReader.Read(data).Count.Should().BeEqualTo(0);
    }

    [Test]
    public async Task DecodeHelpersRejectMalformedContainers()
    {
        await MmkvReader.DecodeString([0x05, (byte)'a']).Should().BeNull();      // length runs past the container
        await MmkvReader.DecodeString([0x02, (byte)'a', (byte)'b', (byte)'c']).Should().BeNull(); // extra trailing bytes
        await MmkvReader.DecodeString([0xFF, 0xFF, 0xFF]).Should().BeNull();     // truncated varint
        await MmkvReader.DecodeString([0x02, 0xC3, 0x28]).Should().BeNull();     // invalid UTF-8
        await MmkvReader.DecodeString([0x03, 0xE2, 0x82, 0xAC]).Should().BeEqualTo("€");
        await MmkvReader.DecodeBool([]).Should().BeNull();
    }
}
