namespace KirovCartographer.Core.Codecs;

/// <summary>
/// Westwood Format80 (LCW) encoder using fill and literal commands only.
/// Overlay layers are mostly long runs of one value, so fills compress them very well.
/// </summary>
public static class Format80Encoder
{
    private const int MinFill = 4;
    private const int MaxLiteral = 63;

    public static byte[] Encode(ReadOnlySpan<byte> input)
    {
        var output = new List<byte>(input.Length / 8 + 16);
        int i = 0;
        int litStart = 0;

        while (i < input.Length)
        {
            int run = 1;
            while (i + run < input.Length && input[i + run] == input[i] && run < 0xFFFF) run++;

            if (run >= MinFill)
            {
                FlushLiterals(output, input, litStart, i);
                output.Add(0xFE); // fill: count (u16), value
                output.Add((byte)(run & 0xFF));
                output.Add((byte)(run >> 8));
                output.Add(input[i]);
                i += run;
                litStart = i;
            }
            else
            {
                i += run;
            }
        }

        FlushLiterals(output, input, litStart, input.Length);
        output.Add(0x80); // end
        return output.ToArray();
    }

    private static void FlushLiterals(List<byte> output, ReadOnlySpan<byte> input, int from, int to)
    {
        while (from < to)
        {
            int n = Math.Min(MaxLiteral, to - from);
            output.Add((byte)(0x80 | n));
            for (int k = 0; k < n; k++) output.Add(input[from + k]);
            from += n;
        }
    }
}
