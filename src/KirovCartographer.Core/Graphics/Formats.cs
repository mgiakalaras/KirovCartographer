// Westwood graphics formats: palettes (.pal), terrain tiles (.tem/.sno/... TMP) and sprites (.shp, TS/RA2 format).
// TMP and SHP parsing is ported from C# World-Altering Editor (WAE) by Rami "Rampastring" Pasanen and contributors
// (https://github.com/CnCNet/WorldAlteringEditor), GPL-3.0-or-later. See NOTICE.md.

using System.Buffers.Binary;

namespace KirovCartographer.Core.Graphics;

/// <summary>256-colour palette. Files store 6-bit RGB; colour 0 is transparent.</summary>
public sealed class Palette
{
    public readonly uint[] Bgra = new uint[256];

    public Palette(byte[] data)
    {
        for (int i = 0; i < 256 && i * 3 + 2 < data.Length; i++)
        {
            uint r = (uint)(data[i * 3] << 2), g = (uint)(data[i * 3 + 1] << 2), b = (uint)(data[i * 3 + 2] << 2);
            r |= r >> 6; g |= g >> 6; b |= b >> 6;
            Bgra[i] = 0xFF000000 | (r << 16) | (g << 8) | b;
        }
        Bgra[0] = 0;
    }
}

/// <summary>One cell image inside a TMP tile file (RA2: 60×30 diamond, 900 colour bytes).</summary>
public sealed class TmpCell
{
    public const int CellW = 60, CellH = 30, DiamondBytes = 900;

    public int X, Y, XExtra, YExtra, ExtraWidth, ExtraHeight;
    public byte Height;
    /// <summary>Ground type: 9 water, 10 beach, 11/12 road, 13 clear, 14 rough, 15 rock/cliff.</summary>
    public byte TerrainType;
    /// <summary>Slope of the cell: 0 flat, 1-4 sides, 5-8 corners, 9-12 three corners up, 13-16 steep, 17-20 double.</summary>
    public byte RampType;
    public byte[] Diamond = Array.Empty<byte>();     // CellW×CellH rectangle, 0 = transparent
    public byte[]? Extra;                             // ExtraWidth×ExtraHeight, cliffs/buildings sticking up
}

public sealed class TmpFile
{
    public int CellsX { get; private set; }
    public int CellsY { get; private set; }
    public TmpCell?[] Cells { get; private set; } = Array.Empty<TmpCell?>();

    public static TmpFile Parse(byte[] buf)
    {
        var f = new TmpFile
        {
            CellsX = BinaryPrimitives.ReadInt32LittleEndian(buf),
            CellsY = BinaryPrimitives.ReadInt32LittleEndian(buf.AsSpan(4)),
        };
        int count = f.CellsX * f.CellsY;
        if (count <= 0 || count > 4096) return f;
        f.Cells = new TmpCell?[count];
        for (int i = 0; i < count; i++)
        {
            int off = BinaryPrimitives.ReadInt32LittleEndian(buf.AsSpan(16 + i * 4));
            if (off <= 0 || off + 52 + TmpCell.DiamondBytes > buf.Length) continue;
            var s = buf.AsSpan(off);
            var c = new TmpCell
            {
                X = BinaryPrimitives.ReadInt32LittleEndian(s),
                Y = BinaryPrimitives.ReadInt32LittleEndian(s[4..]),
                XExtra = BinaryPrimitives.ReadInt32LittleEndian(s[20..]),
                YExtra = BinaryPrimitives.ReadInt32LittleEndian(s[24..]),
                ExtraWidth = (int)BinaryPrimitives.ReadUInt32LittleEndian(s[28..]),
                ExtraHeight = (int)BinaryPrimitives.ReadUInt32LittleEndian(s[32..]),
            };
            uint flags = BinaryPrimitives.ReadUInt32LittleEndian(s[36..]);
            c.Height = s[40];
            c.TerrainType = s[41];
            c.RampType = s[42];
            uint extraOffset = BinaryPrimitives.ReadUInt32LittleEndian(s[8..]);
            int p = off + 52; // 40-byte header, then height/terrain/ramp, two radar colours and 3 padding bytes
            c.Diamond = DiamondToRect(buf.AsSpan(p, TmpCell.DiamondBytes));
            p += TmpCell.DiamondBytes;
            if ((flags & 2) != 0) p += TmpCell.DiamondBytes; // Z data
            if ((flags & 1) != 0 && c.ExtraWidth > 0 && c.ExtraHeight > 0 && c.ExtraWidth * c.ExtraHeight < 1_000_000)
            {
                int n = c.ExtraWidth * c.ExtraHeight;
                int e = extraOffset > 0 ? off + (int)extraOffset : p;
                if (e + n <= buf.Length) c.Extra = buf.AsSpan(e, n).ToArray();
            }
            f.Cells[i] = c;
        }
        return f;
    }

    /// <summary>TMP stores the diamond as rows of 4, 8, ... 60, ... 8, 4 pixels.</summary>
    private static byte[] DiamondToRect(ReadOnlySpan<byte> src)
    {
        var rect = new byte[TmpCell.CellW * TmpCell.CellH];
        int i = 0, w = 4;
        for (int y = 0; y < TmpCell.CellH; y++)
        {
            int x0 = TmpCell.CellH - w / 2;
            for (int x = 0; x < w && i < src.Length; x++, i++) rect[y * TmpCell.CellW + x0 + x] = src[i];
            if (y < TmpCell.CellH / 2 - 1) w += 4; else w -= 4;
        }
        return rect;
    }
}

public sealed class ShpFrame
{
    public int X, Y, Width, Height;
    public byte[]? Pixels; // Width×Height, 0 = transparent
}

/// <summary>TS/RA2 SHP sprite (buildings, trees, overlays, infantry, animations).</summary>
public sealed class ShpFile
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public ShpFrame[] Frames { get; private set; } = Array.Empty<ShpFrame>();

    public static ShpFile? TryParse(byte[] buf)
    {
        try { return Parse(buf); } catch { return null; }
    }

    public static ShpFile Parse(byte[] buf)
    {
        if (BinaryPrimitives.ReadUInt16LittleEndian(buf) != 0) throw new InvalidDataException("Not a TS/RA2 SHP file.");
        var f = new ShpFile
        {
            Width = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(2)),
            Height = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(4)),
        };
        int count = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(6));
        f.Frames = new ShpFrame[count];
        for (int i = 0; i < count; i++)
        {
            var h = buf.AsSpan(8 + i * 24, 24);
            var fr = new ShpFrame
            {
                X = BinaryPrimitives.ReadUInt16LittleEndian(h),
                Y = BinaryPrimitives.ReadUInt16LittleEndian(h[2..]),
                Width = BinaryPrimitives.ReadUInt16LittleEndian(h[4..]),
                Height = BinaryPrimitives.ReadUInt16LittleEndian(h[6..]),
            };
            uint flags = BinaryPrimitives.ReadUInt32LittleEndian(h[8..]);
            uint dataOffset = BinaryPrimitives.ReadUInt32LittleEndian(h[20..]);
            if (dataOffset != 0 && fr.Width > 0 && fr.Height > 0)
                fr.Pixels = (flags & 2) != 0 ? DecodeRleZero(buf, (int)dataOffset, fr.Width, fr.Height)
                                             : buf.AsSpan((int)dataOffset, fr.Width * fr.Height).ToArray();
            f.Frames[i] = fr;
        }
        return f;
    }

    /// <summary>Westwood RLE-Zero: each line starts with its byte length; 0,n = n transparent pixels.</summary>
    private static byte[] DecodeRleZero(byte[] buf, int offset, int w, int h)
    {
        var px = new byte[w * h];
        int p = offset;
        for (int y = 0; y < h; y++)
        {
            int lineLen = buf[p] | (buf[p + 1] << 8);
            int end = p + lineLen;
            int i = p + 2, x = 0;
            while (i < end && x < w)
            {
                byte v = buf[i];
                if (v == 0) { x += buf[i + 1]; i += 2; }
                else { px[y * w + x] = v; x++; i++; }
            }
            p = end;
        }
        return px;
    }
}
