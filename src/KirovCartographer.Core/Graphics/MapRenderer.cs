// Renders a map with the game's own graphics into a BGRA buffer.
// Draw positions and offsets follow World-Altering Editor (https://github.com/CnCNet/WorldAlteringEditor),
// by Rami "Rampastring" Pasanen and contributors, GPL-3.0-or-later. See NOTICE.md.

using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Graphics;

public sealed class RenderedMap
{
    public required uint[] Pixels { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    /// <summary>1 = full resolution (60×30 per cell), 2 = half.</summary>
    public required int Scale { get; init; }
    /// <summary>Full-resolution pixels of empty space above row 0 (room for raised ground and tall buildings).</summary>
    public required int TopMargin { get; init; }
    public int MissingTiles { get; init; }
    /// <summary>Vehicles that could not be drawn (no SHP or voxel art found), so the view can mark them.</summary>
    public HashSet<CellPos> UndrawnVehicles { get; init; } = new();
}

public static class MapRenderer
{
    public const int CellW = 60, CellH = 30, LevelH = 15, MaxLevel = 14;
    public const int TopMargin = MaxLevel * LevelH + 120;

    /// <summary>Maps above this many full-resolution pixels are rendered at half resolution to save memory.</summary>
    public const long FullResPixelLimit = 40_000_000;

    public static RenderedMap Render(YrMap map, TheaterGraphics gfx, Func<byte, string?> overlayName, int? forceScale = null,
        (double A, double R, double G, double B)? lighting = null)
    {
        var g = map.Geometry;
        int fullW = (2 * g.Width) * (CellW / 2) + CellW;
        int fullH = TopMargin + (2 * g.Height) * (CellH / 2) + CellH * 2;
        int scale = forceScale ?? ((long)fullW * fullH > FullResPixelLimit ? 2 : 1);
        var t = new Target(fullW / scale + 1, fullH / scale + 1, scale);
        t.Clear(0xFF0B0D12);
        int missing = 0;

        (int X, int Y) TopLeft(CellPos c, int level)
        {
            var (dx, dy) = g.ToScreen(c);
            return (dx * (CellW / 2), TopMargin + dy * (CellH / 2) - level * LevelH);
        }

        var cells = g.AllCells().ToList(); // screen order: row by row, top to bottom

        // ---- ground ----
        var extras = new List<(TmpCell Cell, int X, int Y)>();
        foreach (var c in cells)
        {
            var tile = map.Tiles[c];
            int idx = tile.TileIndex;
            if (idx == 0xFFFF || idx < 0) idx = 0;
            int variants = gfx.VariantCount(idx);
            if (variants == 0) { idx = 0; variants = gfx.VariantCount(0); missing++; }
            var tmp = variants > 0 ? gfx.GetTile(idx, VariantFor(c, variants)) : null;
            var cell = tmp is not null && tile.SubTile < tmp.Cells.Length ? tmp.Cells[tile.SubTile] : null;
            if (cell is null) { missing++; continue; }
            var (x, y) = TopLeft(c, tile.Level);
            t.Blit(cell.Diamond, TmpCell.CellW, TmpCell.CellH, x, y, gfx.IsoPalette);
            if (cell.Extra is not null) extras.Add((cell, x + cell.XExtra - cell.X, y + cell.YExtra - cell.Y));
        }
        foreach (var (cell, x, y) in extras)
            t.Blit(cell.Extra!, cell.ExtraWidth, cell.ExtraHeight, x, y, gfx.IsoPalette);

        // ---- overlays and objects, back to front ----
        var draws = new List<(int Depth, int Order, Action<bool> Draw)>();
        var undrawn = new HashSet<CellPos>();

        int LevelAt(CellPos c) => map.Tiles.TryGetValue(c, out var tt) ? tt.Level : 0;
        int DepthOf(CellPos c) => g.ToScreen(c).Dy;

        foreach (var c in cells)
        {
            byte ov = map.Overlay[c.OverlayIndex];
            if (ov == YrMap.NoOverlay) continue;
            var id = overlayName(ov);
            if (id is null) continue;
            bool tib = gfx.IsTiberium(id), wall = gfx.IsWall(id), crate = gfx.IsCrate(id);
            var spr = gfx.Overlay(id, tib, wall);
            if (spr is null) continue;
            int frame = map.OverlayData[c.OverlayIndex];
            var (x, y) = TopLeft(c, LevelAt(c));
            int yOff = tib || wall || crate ? -12 : 0;
            draws.Add((DepthOf(c), 0, shadow => DrawSprite(t, spr, frame, x, y, 0, yOff, shadow)));
        }

        foreach (var o in map.Objects)
        {
            var (x, y) = TopLeft(o.Cell, LevelAt(o.Cell));
            switch (o.Kind)
            {
                case ObjectKind.Terrain:
                {
                    var spr = gfx.Terrain(o.Type);
                    if (spr is null) break;
                    draws.Add((DepthOf(o.Cell), 1, shadow => DrawSprite(t, spr, 0, x, y, 0, 0, shadow)));
                    break;
                }
                case ObjectKind.Structure:
                {
                    var spr = gfx.Building(o.Type);
                    var south = new CellPos(o.Cell.X + o.FootprintW - 1, o.Cell.Y + o.FootprintH - 1);
                    int hp = int.TryParse(o.Fields.ElementAtOrDefault(2), out int h) ? h : 256;
                    int frame = spr is not null && spr.Shp.Frames.Length > 2 && hp < 128 ? 1 : 0;
                    var parts = gfx.BuildingParts(o.Type);
                    draws.Add((DepthOf(south), 2, shadow =>
                    {
                        foreach (var p in parts.Where(p => p.Behind)) DrawSprite(t, p.Sprite, 0, x, y, p.X, -CellH / 2 + p.Y, shadow);
                        if (spr is not null) DrawSprite(t, spr, frame, x, y, 0, -CellH / 2, shadow);
                        if (!shadow)
                            foreach (var p in parts.Where(p => !p.Behind)) DrawSprite(t, p.Sprite, 0, x, y, p.X, -CellH / 2 + p.Y, false, noShadowFrames: true);
                    }));
                    break;
                }
                case ObjectKind.Infantry:
                case ObjectKind.Vehicle:
                {
                    var spr = gfx.Unit(o.Type);
                    if (spr is not null)
                    {
                        draws.Add((DepthOf(o.Cell), 3, shadow => DrawSprite(t, spr, 0, x, y, 0, 0, shadow)));
                        break;
                    }
                    if (o.Kind != ObjectKind.Vehicle) break;
                    int facing = int.TryParse(o.Fields.ElementAtOrDefault(5), out int fc) ? fc : 64;
                    var vox = gfx.Voxel(o.Type, facing);
                    if (vox is null) { undrawn.Add(o.Cell); break; }
                    // the model's origin sits on the centre of its cell
                    draws.Add((DepthOf(o.Cell), 3, shadow =>
                    {
                        if (!shadow) t.BlitBgra(vox.Pixels, vox.Width, vox.Height, x + CellW / 2 - vox.OriginX, y + CellH / 2 - vox.OriginY);
                    }));
                    break;
                }
            }
        }

        draws.Sort((a, b) => a.Depth != b.Depth ? a.Depth.CompareTo(b.Depth) : a.Order.CompareTo(b.Order));
        foreach (var d in draws) d.Draw(true);   // shadows first, so objects are never darkened by a neighbour's shadow
        foreach (var d in draws) d.Draw(false);

        if (lighting is { } l && (Math.Abs(l.A - 1) > 0.01 || Math.Abs(l.R - 1) > 0.01 || Math.Abs(l.G - 1) > 0.01 || Math.Abs(l.B - 1) > 0.01))
        {
            // the game multiplies every colour by ambient × channel; the same here gives a faithful preview of night/sunset maps
            double kr = Math.Clamp(l.A * l.R, 0, 2), kg = Math.Clamp(l.A * l.G, 0, 2), kb = Math.Clamp(l.A * l.B, 0, 2);
            var lutR = new uint[256]; var lutG = new uint[256]; var lutB = new uint[256];
            for (int i = 0; i < 256; i++)
            {
                lutR[i] = (uint)Math.Min(255, i * kr) << 16;
                lutG[i] = (uint)Math.Min(255, i * kg) << 8;
                lutB[i] = (uint)Math.Min(255, i * kb);
            }
            var px = t.Px;
            for (int i = 0; i < px.Length; i++)
            {
                uint p = px[i];
                px[i] = 0xFF000000 | lutR[(p >> 16) & 0xFF] | lutG[(p >> 8) & 0xFF] | lutB[p & 0xFF];
            }
        }

        return new RenderedMap { Pixels = t.Px, Width = t.W, Height = t.H, Scale = scale, TopMargin = TopMargin, MissingTiles = missing, UndrawnVehicles = undrawn };
    }

    /// <summary>Picks one of a tile's graphic variants the same way for the same cell every time.</summary>
    private static int VariantFor(CellPos c, int variants) =>
        variants <= 1 ? 0 : (int)((uint)(c.X * 73856093 ^ c.Y * 19349663) % (uint)variants);

    /// <summary>SHP frames are positioned relative to the centre of the object's cell.</summary>
    private static void DrawSprite(Target t, Sprite spr, int frameIndex, int cellX, int cellY, int xOff, int yOff, bool shadow, bool noShadowFrames = false)
    {
        var shp = spr.Shp;
        if (shp.Frames.Length == 0) return;
        if (shadow)
        {
            if (noShadowFrames) return;
            int si = shp.Frames.Length / 2 + frameIndex;
            if (shp.Frames.Length < 2 || si >= shp.Frames.Length) return;
            frameIndex = si;
        }
        if (frameIndex >= shp.Frames.Length) frameIndex = 0;
        var f = shp.Frames[frameIndex];
        if (f.Pixels is null) return;
        int x = cellX - shp.Width / 2 + f.X + CellW / 2 + xOff;
        int y = cellY - shp.Height / 2 + f.Y + CellH / 2 + yOff;
        if (shadow) t.Shade(f.Pixels, f.Width, f.Height, x, y);
        else t.Blit(f.Pixels, f.Width, f.Height, x, y, spr.Palette);
    }

    /// <summary>BGRA canvas addressed in full-resolution coordinates, stored at 1/Scale size.</summary>
    private sealed class Target
    {
        public readonly uint[] Px;
        public readonly int W, H, S;

        public Target(int w, int h, int s) { W = w; H = h; S = s; Px = new uint[w * h]; }

        public void Clear(uint c) => Array.Fill(Px, c);

        public void Blit(byte[] src, int sw, int sh, int x, int y, Palette pal)
        {
            var p = pal.Bgra;
            for (int row = 0; row < sh; row++)
            {
                int fy = y + row;
                if (fy < 0 || fy % S != 0) continue;
                int ty = fy / S;
                if (ty >= H) break;
                int rowBase = row * sw, dstBase = ty * W;
                for (int col = 0; col < sw; col++)
                {
                    byte v = src[rowBase + col];
                    if (v == 0) continue;
                    int fx = x + col;
                    if (fx < 0 || fx % S != 0) continue;
                    int tx = fx / S;
                    if (tx >= W) break;
                    Px[dstBase + tx] = p[v];
                }
            }
        }

        public void BlitBgra(uint[] src, int sw, int sh, int x, int y)
        {
            for (int row = 0; row < sh; row++)
            {
                int fy = y + row;
                if (fy < 0 || fy % S != 0) continue;
                int ty = fy / S;
                if (ty >= H) break;
                for (int col = 0; col < sw; col++)
                {
                    uint v = src[row * sw + col];
                    if (v == 0) continue;
                    int fx = x + col;
                    if (fx < 0 || fx % S != 0) continue;
                    int tx = fx / S;
                    if (tx >= W) break;
                    Px[ty * W + tx] = v;
                }
            }
        }

        public void Shade(byte[] src, int sw, int sh, int x, int y)
        {
            for (int row = 0; row < sh; row++)
            {
                int fy = y + row;
                if (fy < 0 || fy % S != 0) continue;
                int ty = fy / S;
                if (ty >= H) break;
                for (int col = 0; col < sw; col++)
                {
                    if (src[row * sw + col] == 0) continue;
                    int fx = x + col;
                    if (fx < 0 || fx % S != 0) continue;
                    int tx = fx / S;
                    if (tx >= W) break;
                    ref uint d = ref Px[ty * W + tx];
                    d = 0xFF000000 | ((d >> 1) & 0x7F7F7F);
                }
            }
        }
    }
}
