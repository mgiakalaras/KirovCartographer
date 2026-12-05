namespace KirovCartographer.Core.Codecs;

/// <summary>
/// Produces a valid LZO1X stream made only of literals followed by the end marker.
/// Every LZO1X decompressor (the game's, VERA20k's, map editors') accepts it: it is exactly
/// what a real LZO compressor emits for data it cannot shrink. It is larger than a real
/// compressor's output, which is fine for now; a matching compressor can replace it later
/// without changing the map format.
/// </summary>
public static class Lzo1xLiteralEncoder
{
    public static byte[] Encode(ReadOnlySpan<byte> input)
    {
        var output = new List<byte>(input.Length + 64);
        int len = input.Length;
        if (len == 0)
        {
            output.AddRange(EndMarker);
            return output.ToArray();
        }

        if (len <= 238)
        {
            // First-byte shortcut: values above 17 mean "copy (value - 17) literals".
            output.Add((byte)(len + 17));
        }
        else
        {
            // Normal literal run: t = len - 3; t > 15 is written as 0, a run of zero bytes (255 each), then the rest.
            int rest = len - 3 - 15;
            output.Add(0);
            while (rest > 255)
            {
                output.Add(0);
                rest -= 255;
            }
            output.Add((byte)rest);
        }

        output.AddRange(input.ToArray());
        output.AddRange(EndMarker);
        return output.ToArray();
    }

    // M4 match with distance 0: the LZO1X end-of-stream marker.
    private static readonly byte[] EndMarker = { 0x11, 0x00, 0x00 };
}
