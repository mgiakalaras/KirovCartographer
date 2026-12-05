using KirovCartographer.Core.Graphics;
using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Generation;

/// <summary>
/// Smooth ground height with the game's slope tiles. Every cell has four corner heights (NW, NE, SE, SW);
/// neighbouring corners may differ by one level, and each cell's slope tile follows from its corners.
/// The corner table and the idea come from World-Altering Editor's CornerHeightField (GPL-3.0, see NOTICE.md).
/// </summary>
public sealed class HeightField
{
    // corner offsets in order NW, NE, SE, SW (cell coordinates)
    private static readonly (int X, int Y)[] Corners = { (0, 0), (1, 0), (1, 1), (0, 1) };

    // corner heights of each RampType (TMP cell byte 42), NW/NE/SE/SW, from WAE
    private static readonly int[][] RampCorners =
    {
        new[] { 0, 0, 0, 0 }, new[] { 0, 1, 1, 0 }, new[] { 0, 0, 1, 1 }, new[] { 1, 0, 0, 1 }, new[] { 1, 1, 0, 0 },
        new[] { 0, 0, 1, 0 }, new[] { 0, 0, 0, 1 }, new[] { 1, 0, 0, 0 }, new[] { 0, 1, 0, 0 },
        new[] { 0, 1, 1, 1 }, new[] { 1, 0, 1, 1 }, new[] { 1, 1, 0, 1 }, new[] { 1, 1, 1, 0 },
        new[] { 0, 1, 2, 1 }, new[] { 1, 0, 1, 2 }, new[] { 2, 1, 0, 1 }, new[] { 1, 2, 1, 0 },
        new[] { 0, 1, 0, 1 }, new[] { 1, 0, 1, 0 }, new[] { 0, 1, 0, 1 }, new[] { 1, 0, 1, 0 },
    };
    private const int LastEmittedRamp = 18; // steep pieces (13-16) never fit a one-level spread; 19/20 duplicate 17/18
    private static readonly Dictionary<int, int> RampByPattern = BuildLookup();

    private readonly TheaterGraphics _gfx;
    private readonly int _rampStart;

    public HeightField(TheaterGraphics gfx)
    {
        _gfx = gfx;
        int set = gfx.GeneralSet("RampBase");
        _rampStart = set >= 0 ? gfx.SetRange(set).Start : -1;
    }

    public bool Available => _rampStart >= 0;

    private static Dictionary<int, int> BuildLookup()
    {
        var d = new Dictionary<int, int>();
        for (int r = 0; r <= LastEmittedRamp; r++)
            d.TryAdd(Key(RampCorners[r][0], RampCorners[r][1], RampCorners[r][2], RampCorners[r][3]), r);
        return d;
    }

    private static int Key(int a, int b, int c, int d) => a + b * 3 + c * 9 + d * 27;

    /// <summary>The four corner heights (NW, NE, SE, SW) of a cell, from its level and slope.</summary>
    public int[] CornersOf(YrMap map, CellPos c)
    {
        int ramp = CellOf(map, c)?.RampType ?? 0;
        if (ramp < 0 || ramp >= RampCorners.Length) ramp = 0;
        int l = map.Tiles[c].Level;
        return RampCorners[ramp].Select(v => v + l).ToArray();
    }

    /// <summary>
    /// Number of places where two neighbouring ground cells disagree about the height of a shared corner (a visible gap).
    /// Cliff rock and water are skipped: their edges are meant to be sharp.
    /// </summary>
    public int Mismatches(YrMap map, IEnumerable<CellPos> cells)
    {
        var g = map.Geometry;
        bool Ground(CellPos c) => g.IsValid(c) && CellOf(map, c) is { } t && t.TerrainType is not (15 or 9 or 10);
        int bad = 0;
        foreach (var c in cells)
        {
            if (!Ground(c)) continue;
            var a = CornersOf(map, c);
            var r = new CellPos(c.X + 1, c.Y);
            if (Ground(r)) { var b = CornersOf(map, r); if (a[1] != b[0] || a[2] != b[3]) bad++; }
            var d = new CellPos(c.X, c.Y + 1);
            if (Ground(d)) { var b = CornersOf(map, d); if (a[3] != b[0] || a[2] != b[1]) bad++; }
        }
        return bad;
    }

    /// <summary>The cell's TMP data (slope and ground type), or null.</summary>
    public TmpCell? CellOf(YrMap map, CellPos c)
    {
        if (!map.Tiles.TryGetValue(c, out var t)) return null;
        var tmp = _gfx.GetTile(t.TileIndex == 0xFFFF ? 0 : t.TileIndex, 0);
        return tmp is not null && t.SubTile < tmp.Cells.Length ? tmp.Cells[t.SubTile] : null;
    }

    /// <summary>
    /// Sets the given corner heights and raises the ground around them just enough to keep every slope gentle.
    /// Only cells for which <paramref name="editable"/> is true change. Returns the changed cells.
    /// </summary>
    public HashSet<CellPos> Raise(YrMap map, IReadOnlyDictionary<(int X, int Y), int> fixedCorners, Func<CellPos, bool> editable) =>
        Set(map, fixedCorners, editable, up: true, down: false);

    /// <summary>Like <see cref="Raise"/>, but lowers the ground around the corners (up=false, down=true) or both (flatten).</summary>
    public HashSet<CellPos> Set(YrMap map, IReadOnlyDictionary<(int X, int Y), int> fixedCorners, Func<CellPos, bool> editable, bool up, bool down)
    {
        var g = map.Geometry;
        var h = new Dictionary<(int, int), int>();
        int CornerOfCell(CellPos c, int k)
        {
            var t = map.Tiles[c];
            int ramp = CellOf(map, c)?.RampType ?? 0;
            if (ramp < 0 || ramp >= RampCorners.Length) ramp = 0;
            return t.Level + RampCorners[ramp][k];
        }
        int H((int X, int Y) p)
        {
            if (h.TryGetValue(p, out int v)) return v;
            int best = -1;
            for (int k = 0; k < 4; k++)
            {
                var c = new CellPos(p.X - Corners[k].X, p.Y - Corners[k].Y);
                if (g.IsValid(c) && editable(c)) best = Math.Max(best, CornerOfCell(c, k));
            }
            if (best < 0) best = 0;
            h[p] = best;
            return best;
        }

        var original = new Dictionary<(int, int), int>();
        var work = new Queue<(int, int)>();
        foreach (var (p, v) in fixedCorners)
        {
            original[p] = H(p);
            h[p] = Math.Clamp(v, 0, 14);
            work.Enqueue(p);
        }

        // flood along the corners of editable cells: neighbours are pulled up (or down) to stay within one level
        void Flood(bool raise)
        {
            int guard = 0;
            while (work.Count > 0 && guard++ < 400_000)
            {
                var p = work.Dequeue();
                int hp = H(p);
                for (int k = 0; k < 4; k++)
                {
                    var c = new CellPos(p.Item1 - Corners[k].X, p.Item2 - Corners[k].Y);
                    if (!g.IsValid(c) || !editable(c)) continue;
                    for (int j = 0; j < 4; j++)
                    {
                        var q = (c.X + Corners[j].X, c.Y + Corners[j].Y);
                        if (q == p || fixedCorners.ContainsKey(q)) continue;
                        int hq = H(q);
                        int target = raise ? (hq < hp - 1 ? hp - 1 : hq) : (hq > hp + 1 ? hp + 1 : hq);
                        if (target == hq) continue;
                        if (!original.ContainsKey(q)) original[q] = hq;
                        h[q] = target;
                        work.Enqueue(q);
                    }
                }
            }
        }
        if (down) Flood(raise: false);
        if (up)
        {
            if (down) foreach (var p in original.Keys.Concat(fixedCorners.Keys).Distinct()) work.Enqueue(p);
            Flood(raise: true);
        }

        // write back every editable cell with a changed corner
        var changed = new HashSet<CellPos>();
        var cells = original.Keys.SelectMany(p => Corners.Select(o => new CellPos(p.Item1 - o.X, p.Item2 - o.Y))).Distinct();
        foreach (var c in cells)
        {
            if (!g.IsValid(c) || !editable(c)) continue;
            var cs = Corners.Select(o => H((c.X + o.X, c.Y + o.Y))).ToArray();
            int min = cs.Min();
            if (cs.Max() - min > 1) continue;
            if (!RampByPattern.TryGetValue(Key(cs[0] - min, cs[1] - min, cs[2] - min, cs[3] - min), out int ramp)) continue;
            var old = map.Tiles[c];
            var oldCell = CellOf(map, c);
            if (ramp == 0)
            {
                bool keepTile = oldCell is not null && oldCell.RampType == 0 && oldCell.TerrainType != 15;
                map.Tiles[c] = new IsoTile { TileIndex = keepTile ? old.TileIndex : 0, SubTile = keepTile ? old.SubTile : (byte)0, Level = (byte)min };
            }
            else
                map.Tiles[c] = new IsoTile { TileIndex = _rampStart + ramp - 1, SubTile = 0, Level = (byte)min };
            if (map.Tiles[c].TileIndex != old.TileIndex || map.Tiles[c].Level != old.Level) changed.Add(c);
        }
        return changed;
    }
}
