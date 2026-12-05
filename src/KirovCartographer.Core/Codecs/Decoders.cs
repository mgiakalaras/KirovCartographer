using KirovCartographer.Core.Ini;

namespace KirovCartographer.Core.Codecs;

/// <summary>LZO1X decompressor (port of lzo1x_decompress_safe).</summary>
public static class Lzo1xDecoder
{
    public static void Decode(ReadOnlySpan<byte> src, Span<byte> dst)
    {
        int ip = 0, op = 0, t, m;

        if (src[0] > 17)
        {
            t = src[ip++] - 17;
            if (t < 4) goto match_next;
            CopyLiterals(src, ref ip, dst, ref op, t);
            goto first_literal_run;
        }

    loop:
        t = src[ip++];
        if (t >= 16) goto match;
        if (t == 0)
        {
            while (src[ip] == 0) { t += 255; ip++; }
            t += 15 + src[ip++];
        }
        CopyLiterals(src, ref ip, dst, ref op, t + 3);

    first_literal_run:
        t = src[ip++];
        if (t >= 16) goto match;
        m = op - (1 + 0x0800) - (t >> 2) - (src[ip++] << 2);
        CopyMatch(dst, ref op, m, 3);
        goto match_done;

    match:
        if (t >= 64)
        {
            m = op - 1 - ((t >> 2) & 7) - (src[ip++] << 3);
            t = (t >> 5) - 1;
        }
        else if (t >= 32)
        {
            t &= 31;
            if (t == 0)
            {
                while (src[ip] == 0) { t += 255; ip++; }
                t += 31 + src[ip++];
            }
            m = op - 1 - (src[ip] >> 2) - (src[ip + 1] << 6);
            ip += 2;
        }
        else if (t >= 16)
        {
            m = op - ((t & 8) << 11);
            t &= 7;
            if (t == 0)
            {
                while (src[ip] == 0) { t += 255; ip++; }
                t += 7 + src[ip++];
            }
            m -= (src[ip] >> 2) + (src[ip + 1] << 6);
            ip += 2;
            if (m == op) return; // end of stream
            m -= 0x4000;
        }
        else
        {
            m = op - 1 - (t >> 2) - (src[ip++] << 2);
            CopyMatch(dst, ref op, m, 2);
            goto match_done;
        }
        CopyMatch(dst, ref op, m, t + 2);

    match_done:
        t = src[ip - 2] & 3;
        if (t == 0) goto loop;

    match_next:
        CopyLiterals(src, ref ip, dst, ref op, t);
        t = src[ip++];
        goto match;
    }

    private static void CopyLiterals(ReadOnlySpan<byte> src, ref int ip, Span<byte> dst, ref int op, int n)
    {
        src.Slice(ip, n).CopyTo(dst.Slice(op, n));
        ip += n; op += n;
    }

    private static void CopyMatch(Span<byte> dst, ref int op, int from, int n)
    {
        for (int i = 0; i < n; i++) dst[op++] = dst[from + i];
    }
}

/// <summary>Westwood Format80 (LCW) decoder.</summary>
public static class Format80Decoder
{
    public static void Decode(ReadOnlySpan<byte> src, Span<byte> dst)
    {
        int i = 0, o = 0;
        while (i < src.Length)
        {
            byte c = src[i++];
            if (c == 0x80) return;
            if ((c & 0x80) == 0)
            {
                int count = (c >> 4) + 3;
                int rel = ((c & 0x0F) << 8) | src[i++];
                for (int k = 0; k < count; k++, o++) dst[o] = dst[o - rel];
            }
            else if ((c & 0x40) == 0)
            {
                int count = c & 0x3F;
                src.Slice(i, count).CopyTo(dst.Slice(o));
                i += count; o += count;
            }
            else if (c == 0xFE)
            {
                int count = src[i] | (src[i + 1] << 8);
                byte v = src[i + 2];
                i += 3;
                dst.Slice(o, count).Fill(v);
                o += count;
            }
            else if (c == 0xFF)
            {
                int count = src[i] | (src[i + 1] << 8);
                int pos = src[i + 2] | (src[i + 3] << 8);
                i += 4;
                for (int k = 0; k < count; k++) dst[o++] = dst[pos + k];
            }
            else
            {
                int count = (c & 0x3F) + 3;
                int pos = src[i] | (src[i + 1] << 8);
                i += 2;
                for (int k = 0; k < count; k++) dst[o++] = dst[pos + k];
            }
        }
    }
}

public static class PackedSectionReader
{
    /// <summary>Joins the base64 lines of a packed section and decodes its Format5 blocks.</summary>
    public static byte[] Read(IniSection section, BlockCodec codec)
    {
        var b64 = string.Concat(section.Entries
            .Where(e => int.TryParse(e.Key, out _))
            .OrderBy(e => int.Parse(e.Key))
            .Select(e => e.Value));
        var data = Convert.FromBase64String(b64);

        using var ms = new MemoryStream();
        int p = 0;
        while (p + 4 <= data.Length)
        {
            int cin = data[p] | (data[p + 1] << 8);
            int cout = data[p + 2] | (data[p + 3] << 8);
            p += 4;
            if (cin == 0 || p + cin > data.Length) break;
            var outBuf = new byte[cout];
            if (codec == BlockCodec.Lzo) Lzo1xDecoder.Decode(data.AsSpan(p, cin), outBuf);
            else Format80Decoder.Decode(data.AsSpan(p, cin), outBuf);
            ms.Write(outBuf);
            p += cin;
        }
        return ms.ToArray();
    }
}
