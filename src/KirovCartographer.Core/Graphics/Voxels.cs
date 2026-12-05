// Voxel models (.vxl + .hva + voxels.vpl) and a CPU renderer for them.
// File parsing and the camera/lighting model are ported from World-Altering Editor
// (https://github.com/CnCNet/WorldAlteringEditor; VxlFile/HvaFile/VplFile are based on the CNCMaps Renderer by zzattack),
// by Rami "Rampastring" Pasanen and contributors, GPL-3.0-or-later. See NOTICE.md.

using System.Buffers.Binary;
using System.Numerics;

namespace KirovCartographer.Core.Graphics;

public sealed class VxlFile
{
    public sealed record Voxel(byte X, byte Y, byte Z, byte Color, byte Normal);

    public sealed class Section
    {
        public int Index;
        public float HvaMatrixScale;
        public Vector3 MinBounds, MaxBounds;
        public byte SizeX, SizeY, SizeZ, NormalsMode;
        public uint StartOffset, EndOffset, DataOffset;
        public List<Voxel> Voxels = new();
        public Vector3 Scale => new((MaxBounds.X - MinBounds.X) / Math.Max(1, (int)SizeX),
                                    (MaxBounds.Y - MinBounds.Y) / Math.Max(1, (int)SizeY),
                                    (MaxBounds.Z - MinBounds.Z) / Math.Max(1, (int)SizeZ));
        public Vector3[] Normals => NormalsMode switch
        {
            1 => VoxelNormals.N1, 2 => VoxelNormals.N2, 3 => VoxelNormals.N3, _ => VoxelNormals.N4,
        };
    }

    public List<Section> Sections { get; } = new();

    public static VxlFile? TryParse(byte[] b)
    {
        try { return Parse(b); } catch { return null; }
    }

    public static VxlFile Parse(byte[] b)
    {
        var f = new VxlFile();
        int headerCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(20));
        int tailerCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(24));
        int bodySize = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(28));
        if (headerCount == 0 || headerCount != tailerCount || headerCount > 64) throw new InvalidDataException("Bad VXL header.");
        int p = 34 + 768;                     // 32-byte header + 2 remap bytes + palette
        for (int i = 0; i < headerCount; i++) { f.Sections.Add(new Section { Index = i }); p += 28; }
        int bodyStart = p;
        p += bodySize;
        float F(int o) => BitConverter.ToSingle(b, o);
        foreach (var s in f.Sections)
        {
            s.StartOffset = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p));
            s.EndOffset = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p + 4));
            s.DataOffset = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p + 8));
            s.HvaMatrixScale = F(p + 12);
            // 48 bytes of transform matrix (unused: the .hva gives the real transform)
            s.MinBounds = new Vector3(F(p + 64), F(p + 68), F(p + 72));
            s.MaxBounds = new Vector3(F(p + 76), F(p + 80), F(p + 84));
            s.SizeX = b[p + 88]; s.SizeY = b[p + 89]; s.SizeZ = b[p + 90]; s.NormalsMode = b[p + 91];
            p += 92;
        }
        foreach (var s in f.Sections)
        {
            int cols = s.SizeX * s.SizeY;
            int starts = bodyStart + (int)s.StartOffset, ends = bodyStart + (int)s.EndOffset, data = bodyStart + (int)s.DataOffset;
            for (int i = 0; i < cols; i++)
            {
                int start = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(starts + i * 4));
                int end = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(ends + i * 4));
                if (start == -1 || end == -1) continue;
                byte x = (byte)(i % s.SizeX), y = (byte)(i / s.SizeX);
                int q = data + start;
                for (int z = 0; z < s.SizeZ;)
                {
                    z += b[q++];                  // skip
                    int count = b[q++];
                    for (int k = 0; k < count; k++, z++) { s.Voxels.Add(new Voxel(x, y, (byte)z, b[q], b[q + 1])); q += 2; }
                    q++;                          // count repeated
                }
            }
        }
        return f;
    }
}

public sealed class HvaFile
{
    public List<float[]> Frame0 { get; } = new(); // one 3×4 matrix per section (first frame)

    public static HvaFile? TryParse(byte[] b)
    {
        try
        {
            var h = new HvaFile();
            int frames = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(16));
            int sections = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(20));
            int p = 24 + sections * 16;
            for (int s = 0; s < sections; s++)
            {
                var m = new float[12];
                for (int i = 0; i < 12; i++) m[i] = BitConverter.ToSingle(b, p + (s * 12 + i) * 4); // frame 0 comes first
                h.Frame0.Add(m);
            }
            return frames > 0 ? h : null;
        }
        catch { return null; }
    }

    public Matrix4x4 Matrix(int section)
    {
        var m = Frame0[Math.Min(section, Frame0.Count - 1)];
        return new Matrix4x4(m[0], m[4], m[8], 0, m[1], m[5], m[9], 0, m[2], m[6], m[10], 0, m[3], m[7], m[11], 1);
    }
}

/// <summary>Voxel lighting table: (light level page, colour) → palette index.</summary>
public sealed class VplFile
{
    private readonly List<byte[]> _pages = new();

    public static VplFile? TryParse(byte[] b)
    {
        try
        {
            var v = new VplFile();
            int sections = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(8));
            int p = 16 + 768;
            for (int i = 0; i < sections; i++, p += 256) v._pages.Add(b.AsSpan(p, 256).ToArray());
            return v;
        }
        catch { return null; }
    }

    public byte Map(byte page, byte color) => _pages.Count == 0 ? color : _pages[Math.Min(page, (byte)(_pages.Count - 1))][color];
}

/// <summary>A rendered voxel model: BGRA pixels (0 = transparent) and where the model's origin lands.</summary>
public sealed record VoxelImage(uint[] Pixels, int Width, int Height, int OriginX, int OriginY);

public static class VoxelRenderer
{
    private static readonly Vector3 YRLight = Vector3.Transform(-Vector3.UnitX, Matrix4x4.CreateRotationZ(MathF.PI / 4));

    /// <summary>Renders the given parts (body, turret, barrel) facing <paramref name="facing"/> (0-255, game units).</summary>
    public static VoxelImage? Render(IEnumerable<(VxlFile Vxl, HvaFile Hva)> parts, Palette palette, VplFile? vpl, int facing)
    {
        float rot = 2 * MathF.PI * facing / 256f;
        // same camera as the game / WAE: turn to the game's north, then tilt 60°
        var world = Matrix4x4.CreateRotationZ(MathF.PI / 4 - rot) * Matrix4x4.CreateRotationX(-MathF.PI / 3);

        var pts = new List<(float X, float Y, float Z, uint C)>();
        foreach (var (vxl, hva) in parts)
            foreach (var s in vxl.Sections)
            {
                var pages = LightPages(s.Normals, rot);
                var hm = hva.Matrix(s.Index);
                hm.M41 *= s.HvaMatrixScale; hm.M42 *= s.HvaMatrixScale; hm.M43 *= s.HvaMatrixScale;
                var full = Matrix4x4.CreateScale(s.Scale) * hm * Matrix4x4.CreateTranslation(s.MinBounds) * world;
                foreach (var v in s.Voxels)
                {
                    byte ci = vpl?.Map(pages[v.Normal], v.Color) ?? v.Color;
                    if (ci == 0) continue;
                    var p = Vector3.Transform(new Vector3(v.X, v.Y, v.Z), full);
                    pts.Add((p.X, -p.Y, p.Z, palette.Bgra[ci]));
                }
            }
        if (pts.Count == 0) return null;

        int minX = (int)Math.Floor(pts.Min(p => p.X)) - 2, maxX = (int)Math.Ceiling(pts.Max(p => p.X)) + 2;
        int minY = (int)Math.Floor(pts.Min(p => p.Y)) - 2, maxY = (int)Math.Ceiling(pts.Max(p => p.Y)) + 2;
        int w = maxX - minX + 1, h = maxY - minY + 1;
        if (w > 1024 || h > 1024) return null;
        var px = new uint[w * h];
        var depth = new float[w * h];
        Array.Fill(depth, float.MinValue);
        foreach (var (x, y, z, c) in pts)
        {
            int ix = (int)MathF.Round(x) - minX, iy = (int)MathF.Round(y) - minY;
            // each voxel is a small cube: splat it as 2×2 pixels so the model has no holes
            for (int dy = 0; dy < 2; dy++)
                for (int dx = 0; dx < 2; dx++)
                {
                    int i = (iy + dy) * w + ix + dx;
                    if ((uint)(ix + dx) >= w || (uint)(iy + dy) >= h || z < depth[i]) continue;
                    depth[i] = z;
                    px[i] = c;
                }
        }
        return new VoxelImage(px, w, h, -minX, -minY);
    }

    /// <summary>Blinn-Phong lighting per normal, as YR does it (from WAE).</summary>
    private static byte[] LightPages(Vector3[] normals, float rotation)
    {
        var light = Vector3.Transform(YRLight, Matrix4x4.CreateRotationZ(rotation - MathF.PI / 4));
        var halfway = Vector3.Normalize(light + Vector3.UnitZ);
        const float spec = 3.0f;
        var pages = new byte[256];
        for (int i = 0; i < normals.Length && i < 256; i++)
        {
            float diffuse = Math.Max(0, Vector3.Dot(normals[i], light));
            float hd = Vector3.Dot(normals[i], halfway);
            float specular = Math.Max(0, hd / (spec - hd * spec + hd));
            pages[i] = (byte)Math.Clamp((diffuse + specular) * 16.0, 0, 255);
        }
        pages[253] = pages[254] = pages[255] = 16;
        return pages;
    }
}
