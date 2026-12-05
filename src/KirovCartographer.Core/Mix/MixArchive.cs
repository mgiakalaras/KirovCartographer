using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace KirovCartographer.Core.Mix;

/// <summary>
/// Read-only access to a Westwood MIX archive (Tiberian Sun / Red Alert 2 format), including
/// encrypted headers. Archives can be nested: a MIX inside a MIX is opened as a sub-range of the parent file.
/// The game files are only ever read, never changed.
/// </summary>
public sealed class MixArchive : IDisposable
{
    private const uint FlagChecksum = 0x00010000;
    private const uint FlagEncrypted = 0x00020000;

    // Westwood's public key, used to unwrap the Blowfish key stored in each encrypted header.
    private const string PublicKey = "AihRvNoIbTn85FZRYNZRcT+i6KpU+maCsEqr3Q5q+LDB5tH7Tz2qQ38V";

    private readonly Stream _stream;
    private readonly long _base;
    private readonly bool _ownsStream;
    private readonly Dictionary<uint, (long Offset, int Size)> _entries = new();

    public string Name { get; }
    public IReadOnlyCollection<uint> Ids => _entries.Keys;
    public int Count => _entries.Count;

    private MixArchive(string name, Stream stream, long baseOffset, bool ownsStream)
    {
        Name = name;
        _stream = stream;
        _base = baseOffset;
        _ownsStream = ownsStream;
        ReadIndex();
    }

    public static MixArchive Open(string path) =>
        new(Path.GetFileName(path), new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), 0, true);

    /// <summary>Opens a MIX stored inside this one.</summary>
    public MixArchive? OpenNested(string fileName)
    {
        if (!_entries.TryGetValue(GetId(fileName), out var e)) return null;
        return new MixArchive(fileName, _stream, _base + e.Offset, false);
    }

    public bool Contains(string fileName) => _entries.ContainsKey(GetId(fileName));

    public byte[]? Read(string fileName) => Read(GetId(fileName));

    public byte[]? Read(uint id)
    {
        if (!_entries.TryGetValue(id, out var e)) return null;
        var buf = new byte[e.Size];
        lock (_stream)
        {
            _stream.Position = _base + e.Offset;
            _stream.ReadExactly(buf);
        }
        return buf;
    }

    private void ReadIndex()
    {
        Span<byte> head = stackalloc byte[4];
        _stream.Position = _base;
        _stream.ReadExactly(head);
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(head);

        byte[] index;
        long bodyStart;

        if ((flags & 0xFFFF) != 0)
        {
            // Old format (no flags): u16 count, u32 size, entries.
            _stream.Position = _base;
            var h = ReadBytes(6);
            int count = BinaryPrimitives.ReadUInt16LittleEndian(h);
            index = ReadBytes(count * 12);
            bodyStart = 6 + count * 12;
            Fill(index, count, bodyStart);
            return;
        }

        if ((flags & FlagEncrypted) != 0)
        {
            var keySource = ReadBytes(80);
            var bf = new Blowfish(DecryptKey(keySource));
            var first = ReadBytes(8);
            bf.DecryptBlocks(first);
            int count = BinaryPrimitives.ReadUInt16LittleEndian(first);
            int headerLen = 6 + count * 12;
            int blockLen = (headerLen + 7) / 8 * 8;
            var rest = ReadBytes(blockLen - 8);
            bf.DecryptBlocks(rest);
            var all = new byte[blockLen];
            first.CopyTo(all, 0);
            rest.CopyTo(all, 8);
            index = all.AsSpan(6, count * 12).ToArray();
            bodyStart = 4 + 80 + blockLen;
            Fill(index, count, bodyStart);
        }
        else
        {
            var h = ReadBytes(6);
            int count = BinaryPrimitives.ReadUInt16LittleEndian(h);
            index = ReadBytes(count * 12);
            bodyStart = 4 + 6 + count * 12;
            Fill(index, count, bodyStart);
        }
    }

    private void Fill(byte[] index, int count, long bodyStart)
    {
        for (int i = 0; i < count; i++)
        {
            var e = index.AsSpan(i * 12, 12);
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(e);
            uint off = BinaryPrimitives.ReadUInt32LittleEndian(e.Slice(4));
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(e.Slice(8));
            _entries.TryAdd(id, (bodyStart + off, (int)size));
        }
    }

    private byte[] ReadBytes(int n)
    {
        var b = new byte[n];
        _stream.ReadExactly(b);
        return b;
    }

    /// <summary>RSA-style unwrap of the 80-byte key source into the 56-byte Blowfish key.</summary>
    internal static byte[] DecryptKey(ReadOnlySpan<byte> keySource)
    {
        var raw = Convert.FromBase64String(PublicKey);
        int len = raw[1];
        var modulus = new BigInteger(raw.AsSpan(2, len), isUnsigned: true, isBigEndian: true);
        int blockOut = (int)((modulus.GetBitLength() - 1) / 8); // 39
        int blockIn = blockOut + 1;                              // 40
        var key = new List<byte>(80);
        for (int i = 0; i + blockIn <= keySource.Length; i += blockIn)
        {
            var c = new BigInteger(keySource.Slice(i, blockIn), isUnsigned: true, isBigEndian: false);
            var m = BigInteger.ModPow(c, 65537, modulus);
            var bytes = m.ToByteArray(isUnsigned: true, isBigEndian: false);
            var block = new byte[blockOut];
            Array.Copy(bytes, block, Math.Min(bytes.Length, blockOut));
            key.AddRange(block);
        }
        return key.Take(56).ToArray();
    }

    /// <summary>File-name ID used by TS/RA2 MIX files: CRC32 of the upper-case name with Westwood padding.</summary>
    public static uint GetId(string fileName)
    {
        var name = Encoding.ASCII.GetBytes(fileName.ToUpperInvariant()).ToList();
        int l = name.Count;
        int a = l >> 2;
        if ((l & 3) != 0)
        {
            name.Add((byte)(l - (a << 2)));
            int pad = 3 - (l & 3);
            byte fill = name[a << 2];
            for (int i = 0; i < pad; i++) name.Add(fill);
        }
        return Crc32(name.ToArray());
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    private static uint Crc32(byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFF;
    }

    public void Dispose()
    {
        if (_ownsStream) _stream.Dispose();
    }
}
