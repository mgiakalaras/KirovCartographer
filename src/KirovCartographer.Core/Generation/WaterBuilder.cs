using KirovCartographer.Core.Graphics;
using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Generation;

public enum WaterMode
{
    None,
    Lakes,
    Rivers,
    Continent,     // land in the middle, sea around the edges
    Islands,       // every base on its own island
    IslandsLinked, // islands joined by land bridges
}

/// <summary>Seeded smooth noise (value noise with several octaves).</summary>
public sealed class Noise
{
    private readonly int _seed;
    public Noise(int seed) => _seed = seed;

    private double Hash(int x, int y)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + _seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / (double)0xFFFFFF;
        }
    }

    private double Value(double x, double y)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        double fx = x - x0, fy = y - y0;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        double a = Hash(x0, y0), b = Hash(x0 + 1, y0), c = Hash(x0, y0 + 1), d = Hash(x0 + 1, y0 + 1);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    /// <summary>Fractal noise in 0..1.</summary>
    public double Fbm(double x, double y, int octaves = 4)
    {
        double sum = 0, amp = 1, norm = 0, f = 1;
        for (int i = 0; i < octaves; i++) { sum += Value(x * f, y * f) * amp; norm += amp; amp *= 0.5; f *= 2; }
        return sum / norm;
    }
}

/// <summary>
/// Turns a water/land mask into real tiles: water tiles in open water and shore pieces along every coast.
/// Shore pieces are fitted automatically by matching each piece's cells (water / beach / land, read from the
/// game's own tile files) against the mask.
/// </summary>
public sealed class WaterBuilder
{
    private sealed record Piece(int TileIndex, int W, int H, (int X, int Y, byte Type, byte Height)[] Cells);

    private readonly List<Piece> _shores = new();
    private readonly List<Piece> _water1 = new(), _water2 = new();

    public bool Available => _shores.Count > 0 && _water1.Count > 0;

    public WaterBuilder(TheaterGraphics gfx)
    {
        // shore pieces are rows of beach cells (10, the waterline) next to land cells; skip the two big decorative bays
        Load(gfx, gfx.GeneralSet("ShorePieces"), _shores, p => p.Cells.Any(c => c.Type == 10) && p.Cells.All(c => c.Type != 9));
        var water = new List<Piece>();
        Load(gfx, gfx.GeneralSet("WaterSet"), water, p => p.Cells.All(c => c.Type == 9));
        _water1.AddRange(water.Where(p => p.W == 1 && p.H == 1));
        _water2.AddRange(water.Where(p => p.W == 2 && p.H == 2 && p.Cells.Length == 4));
    }

    private static void Load(TheaterGraphics gfx, int setId, List<Piece> into, Func<Piece, bool> keep)
    {
        if (setId < 0) return;
        var (start, count) = gfx.SetRange(setId);
        for (int i = 0; i < count; i++)
        {
            var tmp = gfx.GetTile(start + i, 0);
            if (tmp is null) continue;
            var cells = new List<(int, int, byte, byte)>();
            for (int k = 0; k < tmp.Cells.Length; k++)
                if (tmp.Cells[k] is { } c) cells.Add((k % tmp.CellsX, k / tmp.CellsX, c.TerrainType, c.Height));
            var p = new Piece(start + i, tmp.CellsX, tmp.CellsY, cells.ToArray());
            if (cells.Count > 0 && keep(p)) into.Add(p);
        }
    }

    /// <summary>Applies the mask (true = water) to the map's tiles. Returns the final water cells.</summary>
    public HashSet<CellPos> Apply(YrMap map, HashSet<CellPos> water, Random rng, HashSet<CellPos>? region = null)
    {
        var g = map.Geometry;
        // Cells outside the region are left alone: they count as already covered.
        var covered = region is null ? new HashSet<CellPos>() : new HashSet<CellPos>(g.AllCells().Where(c => !region.Contains(c)));
        bool InRegion(CellPos c) => region is null || region.Contains(c);

        // Shore pieces come in 2-cell steps, so the coastline is snapped to a 2×2 grid first.
        var mask = new HashSet<CellPos>();
        foreach (var c in g.AllCells())
        {
            if (!InRegion(c)) { if (water.Contains(c)) mask.Add(c); continue; }
            int bx = c.X & ~1, by = c.Y & ~1, wn = 0, n = 0;
            for (int x = 0; x < 2; x++)
                for (int y = 0; y < 2; y++)
                {
                    var k = new CellPos(bx + x, by + y);
                    if (!g.IsValid(k)) continue;
                    n++;
                    if (water.Contains(k)) wn++;
                }
            if (n > 0 && wn * 2 > n) mask.Add(c);
        }

        if (region is not null) TidyBlocks(g, mask, region);

        bool IsWater(CellPos c) => mask.Contains(c);
        CellPos[] Four(CellPos c) => new[] { new CellPos(c.X + 1, c.Y), new CellPos(c.X - 1, c.Y), new CellPos(c.X, c.Y + 1), new CellPos(c.X, c.Y - 1) };
        bool Coast(CellPos c)
        {
            if (!IsWater(c)) return false;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    var n = new CellPos(c.X + dx, c.Y + dy);
                    if ((dx != 0 || dy != 0) && g.IsValid(n) && !IsWater(n)) return true;
                }
            return false;
        }

        bool Fits(Piece p, CellPos origin)
        {
            var mine = new HashSet<CellPos>(p.Cells.Select(k => new CellPos(origin.X + k.X, origin.Y + k.Y)));
            foreach (var (x, y, type, _) in p.Cells)
            {
                var c = new CellPos(origin.X + x, origin.Y + y);
                if (!g.IsValid(c) || covered.Contains(c)) return false;
                bool w = IsWater(c);
                if (type == 10)
                {
                    // waterline cell: on water, and every land cell beside it must be part of this piece
                    if (!w) return false;
                    foreach (var nb in Four(c))
                        if (g.IsValid(nb) && !IsWater(nb) && !mine.Contains(nb)) return false;
                }
                else
                {
                    // land cell: on land, and water beside it must be this piece's waterline (or one already placed)
                    if (w) return false;
                    foreach (var nb in Four(c))
                        if (g.IsValid(nb) && IsWater(nb) && !mine.Contains(nb) && !covered.Contains(nb)) return false;
                }
            }
            return true;
        }

        var shoreCells = new HashSet<CellPos>();
        var placed = new List<CellPos>();
        void ResetCovered()
        {
            foreach (var c in placed) { covered.Remove(c); map.Tiles[c] = new IsoTile { Level = map.Tiles[c].Level }; }
            placed.Clear();
            shoreCells.Clear();
        }

        void Place(Piece p, CellPos origin)
        {
            foreach (var (x, y, _, h) in p.Cells)
            {
                var c = new CellPos(origin.X + x, origin.Y + y);
                map.Tiles[c] = new IsoTile { TileIndex = p.TileIndex, SubTile = (byte)(y * p.W + x), Level = h };
                covered.Add(c);
                placed.Add(c);
            }
        }

        // Fit shore pieces along the coast. Coast cells that nothing fits become land, then we try again.
        for (int pass = 0; pass < 9; pass++)
        {
            var coast = mask.Where(c => !covered.Contains(c) && Coast(c)).OrderBy(c => c.Y).ThenBy(c => c.X).ToList();
            foreach (var c in coast)
            {
                if (covered.Contains(c)) continue;
                bool done = false;
                foreach (var p in _shores.OrderBy(_ => rng.Next()))
                {
                    foreach (var (x, y, type, _) in p.Cells)
                    {
                        if (type != 10) continue;
                        var origin = new CellPos(c.X - x, c.Y - y);
                        if (Fits(p, origin))
                        {
                            Place(p, origin);
                            foreach (var k in p.Cells.Where(k => k.Type == 10)) shoreCells.Add(new CellPos(origin.X + k.X, origin.Y + k.Y));
                            done = true;
                            break;
                        }
                    }
                    if (done) break;
                }
            }
            var leftovers = mask.Where(c => InRegion(c) && !covered.Contains(c) && Coast(c)).ToList();
            if (leftovers.Count == 0) break;
            if (region is not null && pass < 3)
            {
                // painted water: grow the water by a block where nothing fits (keeps the painted shape), cut only as a last resort
                bool grew = false;
                foreach (var c in leftovers)
                    foreach (var (ox, oy) in new[] { (2, 0), (-2, 0), (0, 2), (0, -2) })
                    {
                        int bx = (c.X & ~1) + ox, by = (c.Y & ~1) + oy;
                        var blk = new[] { new CellPos(bx, by), new CellPos(bx + 1, by), new CellPos(bx, by + 1), new CellPos(bx + 1, by + 1) };
                        if (blk.All(k => g.IsValid(k) && region.Contains(k) && !covered.Contains(k)) && blk.Any(k => !mask.Contains(k)))
                        {
                            foreach (var k in blk) mask.Add(k);
                            grew = true;
                        }
                    }
                if (grew) { TidyBlocks(g, mask, region); ResetCovered(); continue; }
            }
            foreach (var c in leftovers) mask.Remove(c);
        }

        // Open water: 2×2 pieces where they fit, single water tiles elsewhere.
        foreach (var c in mask.OrderBy(c => c.Y).ThenBy(c => c.X))
        {
            if (covered.Contains(c)) continue;
            if (_water2.Count > 0 && rng.NextDouble() < 0.6)
            {
                var p = _water2[rng.Next(_water2.Count)];
                if (p.Cells.All(k => { var q = new CellPos(c.X + k.X, c.Y + k.Y); return g.IsValid(q) && IsWater(q) && !covered.Contains(q); }))
                { Place(p, c); continue; }
            }
            Place(_water1[rng.Next(_water1.Count)], c);
        }

        // Water cells for object placement: open water (the waterline cells are shallow beach).
        var result = new HashSet<CellPos>(mask.Where(c => InRegion(c) && !shoreCells.Contains(c)));
        return result;
    }

    /// <summary>
    /// Cleans a painted water shape at the 2×2-block level, so shore pieces can follow it:
    /// fills notches (land blocks with water on 3 sides), joins blocks that only touch at a corner,
    /// and turns lone single blocks into 2×2-block ponds. Only cells inside <paramref name="region"/> change.
    /// </summary>
    private static void TidyBlocks(MapGeometry g, HashSet<CellPos> mask, HashSet<CellPos> region)
    {
        (int, int) B(CellPos c) => (c.X >> 1, c.Y >> 1);
        CellPos[] Cells((int X, int Y) b) => new[] { new CellPos(b.X * 2, b.Y * 2), new CellPos(b.X * 2 + 1, b.Y * 2), new CellPos(b.X * 2, b.Y * 2 + 1), new CellPos(b.X * 2 + 1, b.Y * 2 + 1) };
        bool Editable((int, int) b) => Cells(b).All(k => g.IsValid(k) && region.Contains(k));
        bool W((int, int) b) => Cells(b).Count(mask.Contains) >= 2;
        void Set((int, int) b, bool water) { foreach (var k in Cells(b)) if (water) mask.Add(k); else mask.Remove(k); }
        bool Diagonal((int X, int Y) b) => W((b.X + 1, b.Y + 1)) || W((b.X - 1, b.Y - 1)) || W((b.X + 1, b.Y - 1)) || W((b.X - 1, b.Y + 1));

        var blocks = region.Select(B).ToHashSet();
        for (int it = 0; it < 8; it++)
        {
            bool changed = false;
            foreach (var b in blocks.OrderBy(b => b.Item2).ThenBy(b => b.Item1))
            {
                if (!Editable(b)) continue;
                var (x, y) = b;
                bool e = W((x + 1, y)), wv = W((x - 1, y)), s = W((x, y + 1)), n = W((x, y - 1));
                int four = (e ? 1 : 0) + (wv ? 1 : 0) + (s ? 1 : 0) + (n ? 1 : 0);
                if (!W(b))
                {
                    // a notch: land with water on three or four sides
                    if (four >= 3) { Set(b, true); changed = true; }
                    continue;
                }
                if (four == 0 && !Diagonal(b))
                {
                    // a lone block: make it a 2×2-block pond if there is room, otherwise drop it
                    var grow = new[] { (x + 1, y), (x, y + 1), (x + 1, y + 1) };
                    if (grow.All(Editable)) foreach (var gb in grow) Set(gb, true);
                    else Set(b, false);
                    changed = true;
                    continue;
                }
                // water touching another water block only at a corner: join them through one side
                foreach (var (dx, dy) in new[] { (1, 1), (1, -1), (-1, 1), (-1, -1) })
                {
                    if (!W((x + dx, y + dy)) || W((x + dx, y)) || W((x, y + dy))) continue;
                    if (Editable((x + dx, y))) Set((x + dx, y), true);
                    else if (Editable((x, y + dy))) Set((x, y + dy), true);
                    else continue;
                    changed = true;
                }
            }
            if (!changed) break;
        }

    }
}
