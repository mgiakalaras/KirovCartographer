using System.Buffers.Binary;

namespace KirovCartographer.Core.Mix;

/// <summary>Standard Blowfish (ECB, big-endian blocks), as used for encrypted RA2 MIX headers.</summary>
public sealed class Blowfish
{
    private readonly uint[] _p = new uint[18];
    private readonly uint[] _s = new uint[1024];

    public Blowfish(ReadOnlySpan<byte> key)
    {
        if (key.Length is < 1 or > 72) throw new ArgumentException("Blowfish key must be 1-72 bytes.", nameof(key));
        Array.Copy(BlowfishTables.P, _p, 18);
        Array.Copy(BlowfishTables.S, _s, 1024);

        int k = 0;
        for (int i = 0; i < 18; i++)
        {
            uint d = 0;
            for (int j = 0; j < 4; j++)
            {
                d = (d << 8) | key[k];
                k = (k + 1) % key.Length;
            }
            _p[i] ^= d;
        }

        uint l = 0, r = 0;
        for (int i = 0; i < 18; i += 2)
        {
            Encrypt(ref l, ref r);
            _p[i] = l; _p[i + 1] = r;
        }
        for (int i = 0; i < 1024; i += 2)
        {
            Encrypt(ref l, ref r);
            _s[i] = l; _s[i + 1] = r;
        }
    }

    private uint F(uint x) =>
        ((_s[x >> 24] + _s[256 + ((x >> 16) & 0xFF)]) ^ _s[512 + ((x >> 8) & 0xFF)]) + _s[768 + (x & 0xFF)];

    public void Encrypt(ref uint l, ref uint r)
    {
        for (int i = 0; i < 16; i += 2)
        {
            l ^= _p[i]; r ^= F(l);
            r ^= _p[i + 1]; l ^= F(r);
        }
        l ^= _p[16]; r ^= _p[17];
        (l, r) = (r, l);
    }

    public void Decrypt(ref uint l, ref uint r)
    {
        for (int i = 16; i > 0; i -= 2)
        {
            l ^= _p[i + 1]; r ^= F(l);
            r ^= _p[i]; l ^= F(r);
        }
        l ^= _p[1]; r ^= _p[0];
        (l, r) = (r, l);
    }

    /// <summary>Decrypts whole 8-byte blocks in place.</summary>
    public void DecryptBlocks(Span<byte> data)
    {
        for (int i = 0; i + 8 <= data.Length; i += 8)
        {
            uint l = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(i));
            uint r = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(i + 4));
            Decrypt(ref l, ref r);
            BinaryPrimitives.WriteUInt32BigEndian(data.Slice(i), l);
            BinaryPrimitives.WriteUInt32BigEndian(data.Slice(i + 4), r);
        }
    }

    public void EncryptBlocks(Span<byte> data)
    {
        for (int i = 0; i + 8 <= data.Length; i += 8)
        {
            uint l = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(i));
            uint r = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(i + 4));
            Encrypt(ref l, ref r);
            BinaryPrimitives.WriteUInt32BigEndian(data.Slice(i), l);
            BinaryPrimitives.WriteUInt32BigEndian(data.Slice(i + 4), r);
        }
    }
}
