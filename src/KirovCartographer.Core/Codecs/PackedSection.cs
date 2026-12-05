using KirovCartographer.Core.Ini;

namespace KirovCartographer.Core.Codecs;

public enum BlockCodec
{
    /// <summary>LZO1X — used by IsoMapPack5 and PreviewPack.</summary>
    Lzo,

    /// <summary>Format80 — used by OverlayPack and OverlayDataPack.</summary>
    Format80,
}

/// <summary>
/// Writes binary data the way RA2 map sections store it ("Format5" blocks):
/// split into chunks of at most 8192 bytes, each written as
/// [u16 compressed size][u16 uncompressed size][compressed data],
/// then base64-encoded and split into 70-character lines keyed 1, 2, 3...
/// </summary>
public static class PackedSection
{
    public const int ChunkSize = 8192;
    public const int LineLength = 70;

    public static byte[] Pack(ReadOnlySpan<byte> data, BlockCodec codec)
    {
        using var ms = new MemoryStream();
        for (int offset = 0; offset < data.Length; offset += ChunkSize)
        {
            var chunk = data.Slice(offset, Math.Min(ChunkSize, data.Length - offset));
            var packed = codec == BlockCodec.Lzo ? Lzo1xLiteralEncoder.Encode(chunk) : Format80Encoder.Encode(chunk);
            if (packed.Length > 0xFFFF) throw new InvalidOperationException("Packed chunk too large.");
            ms.WriteByte((byte)(packed.Length & 0xFF));
            ms.WriteByte((byte)(packed.Length >> 8));
            ms.WriteByte((byte)(chunk.Length & 0xFF));
            ms.WriteByte((byte)(chunk.Length >> 8));
            ms.Write(packed);
        }
        return ms.ToArray();
    }

    public static void WriteTo(IniSection section, ReadOnlySpan<byte> data, BlockCodec codec)
    {
        section.Clear();
        var b64 = Convert.ToBase64String(Pack(data, codec));
        int key = 1;
        for (int i = 0; i < b64.Length; i += LineLength)
            section.Set(key++.ToString(), b64.Substring(i, Math.Min(LineLength, b64.Length - i)));
    }
}
