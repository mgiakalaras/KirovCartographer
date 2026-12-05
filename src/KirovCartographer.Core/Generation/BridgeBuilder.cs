using KirovCartographer.Core.Graphics;
using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Generation;

/// <summary>A low bridge type: overlay pieces for both directions (from WAE's Yuri's Revenge Bridges.ini).</summary>
public sealed record LowBridgeType(string Name, string StartEW, string EndEW, string[] PiecesEW, string StartNS, string EndNS, string[] PiecesNS)
{
    public static readonly LowBridgeType Concrete = new("Concrete", "LOBRDB21", "LOBRDB19", new[] { "LOBRDB01", "LOBRDB02", "LOBRDB03", "LOBRDB04" },
        "LOBRDB23", "LOBRDB25", new[] { "LOBRDB10", "LOBRDB11", "LOBRDB12", "LOBRDB13" });
    public static readonly LowBridgeType Wooden = new("Wooden", "LOBRDG21", "LOBRDG19", new[] { "LOBRDG01", "LOBRDG02", "LOBRDG03", "LOBRDG04" },
        "LOBRDG23", "LOBRDG25", new[] { "LOBRDG10", "LOBRDG11", "LOBRDG12", "LOBRDG13" });
    public static readonly LowBridgeType[] All = { Concrete, Wooden };
}

/// <summary>A straight crossing: start and end are the land cells on each bank (centre line of the 3-cell-wide bridge).</summary>
public sealed record Crossing(CellPos Start, CellPos End, bool EastWest)
{
    public int Length => EastWest ? End.X - Start.X : End.Y - Start.Y;
}

/// <summary>
/// Low bridges (destroyable, repairable by engineers via the Bridge Repair Hut): a start cap on one bank, random middle
/// pieces over the water and an end cap on the other bank, three cells wide, straight east-west (cell X) or
/// north-south (cell Y). The piece layout follows World-Altering Editor's PlaceBridgeMutation (GPL-3.0).
/// </summary>
public sealed class BridgeBuilder
{
    private readonly HeightField _hf;
    private readonly Func<string, int> _overlayIndex;

    public BridgeBuilder(TheaterGraphics gfx, Func<string, int> overlayIndex)
    {
        _hf = new HeightField(gfx);
        _overlayIndex = overlayIndex;
    }

    public const int MinLength = 3, MaxLength = 28;

    private bool IsWaterish(YrMap map, CellPos c) => map.Geometry.IsValid(c) && _hf.CellOf(map, c) is { TerrainType: 9 or 10 };

    /// <summary>Flat, open land at sea level: where a bridge end can sit.</summary>
    private bool IsBank(YrMap map, CellPos c) =>
        map.Geometry.IsPlayable(c, 1) && _hf.CellOf(map, c) is { RampType: 0 } t && t.TerrainType is not (9 or 10 or 15) &&
        map.Tiles[c].Level == 0 && (map.Overlay[c.OverlayIndex] == YrMap.NoOverlay || IsResource(map.Overlay[c.OverlayIndex]));

    // ore and gems may be paved over by a bridge end
    private static bool IsResource(byte ov) => ov is >= FlatMapGenerator.OreFirst and <= FlatMapGenerator.OreLast or >= FlatMapGenerator.GemFirst and <= FlatMapGenerator.GemLast;

    private static CellPos Side(CellPos c, bool ew, int j) => ew ? new CellPos(c.X, c.Y + j) : new CellPos(c.X + j, c.Y);
    private static CellPos Along(CellPos c, bool ew, int k) => ew ? new CellPos(c.X + k, c.Y) : new CellPos(c.X, c.Y + k);

    /// <summary>Why a bridge can't go between these two cells, or null if it can (cells are snapped to a straight line).</summary>
    public string? Check(YrMap map, CellPos a, CellPos b, out Crossing crossing)
    {
        bool ew = Math.Abs(b.X - a.X) >= Math.Abs(b.Y - a.Y);
        if (ew) b = new CellPos(b.X, a.Y); else b = new CellPos(a.X, b.Y);
        if ((ew ? a.X > b.X : a.Y > b.Y)) (a, b) = (b, a);
        // clicks a little inland are fine: slide each end to the last land cell before the water
        int span = ew ? b.X - a.X : b.Y - a.Y;
        while (span > 1 && !IsWaterish(map, Along(a, ew, 1)) && map.Geometry.IsValid(Along(a, ew, 1))) { a = Along(a, ew, 1); span--; }
        while (span > 1 && !IsWaterish(map, Along(b, ew, -1)) && map.Geometry.IsValid(Along(b, ew, -1))) { b = Along(b, ew, -1); span--; }
        crossing = new Crossing(a, b, ew);
        int len = crossing.Length;
        if (len < 2) return "There is no water between those two points.";
        for (int j = -1; j <= 1; j++)
        {
            if (!IsBank(map, Side(a, ew, j)) || !IsBank(map, Side(b, ew, j)))
                return "Both ends must be on flat open land at the water's edge (3 cells wide).";
            for (int k = 1; k < len; k++)
                if (!IsWaterish(map, Side(Along(a, ew, k), ew, j)))
                    return "Everything between the two ends must be water (a straight, 3-cell-wide crossing).";
        }
        return null;
    }

    /// <summary>Places a checked crossing. Returns the cells it covers.</summary>
    public List<CellPos> Build(YrMap map, Crossing x, LowBridgeType type, Random rng)
    {
        int start = _overlayIndex(x.EastWest ? type.StartEW : type.StartNS);
        int end = _overlayIndex(x.EastWest ? type.EndEW : type.EndNS);
        var pieces = (x.EastWest ? type.PiecesEW : type.PiecesNS).Select(_overlayIndex).Where(i => i >= 0).ToArray();
        var cells = new List<CellPos>();
        if (start < 0 || end < 0 || pieces.Length == 0) return cells;
        for (int k = 0; k <= x.Length; k++)
        {
            int ov = k == 0 ? start : k == x.Length ? end : pieces[rng.Next(pieces.Length)];
            for (int j = -1; j <= 1; j++)
            {
                var c = Side(Along(x.Start, x.EastWest, k), x.EastWest, j);
                map.SetOverlay(c, (byte)ov, (byte)(j + 1));
                cells.Add(c);
            }
        }
        return cells;
    }

    /// <summary>Every valid straight crossing on the map (shortest per start cell and direction).</summary>
    public List<Crossing> FindCrossings(YrMap map)
    {
        var list = new List<Crossing>();
        var g = map.Geometry;
        foreach (var a in g.AllCells())
        {
            if (!IsBank(map, a)) continue;
            foreach (bool ew in new[] { true, false })
            {
                var first = Along(a, ew, 1);
                if (!IsWaterish(map, first)) continue;
                int k = 1;
                while (k <= MaxLength && IsWaterish(map, Along(a, ew, k))) k++;
                if (k > MaxLength || k - 1 < MinLength) continue;
                var b = Along(a, ew, k);
                if (Check(map, a, b, out var x) is null) list.Add(x);
            }
        }
        return list;
    }

    /// <summary>Land areas (4-connected, not water) with their size; -1 for water.</summary>
    public int[,] LandRegions(YrMap map, out Dictionary<int, int> sizes)
    {
        var g = map.Geometry;
        int maxX = g.AllCells().Max(c => c.X) + 2, maxY = g.AllCells().Max(c => c.Y) + 2;
        var id = new int[maxX, maxY];
        for (int x = 0; x < maxX; x++) for (int y = 0; y < maxY; y++) id[x, y] = -1;
        sizes = new Dictionary<int, int>();
        int next = 0;
        // land = not water, or water with a bridge on it
        bool Land(CellPos c) => !IsWaterish(map, c) || map.Overlay[c.OverlayIndex] != YrMap.NoOverlay && !IsResource(map.Overlay[c.OverlayIndex]);
        foreach (var s in g.AllCells())
        {
            if (id[s.X, s.Y] >= 0 || !Land(s) || !g.IsPlayable(s, 0)) continue;
            var q = new Queue<CellPos>(); q.Enqueue(s); id[s.X, s.Y] = next; int n = 0;
            while (q.Count > 0)
            {
                var c = q.Dequeue(); n++;
                foreach (var nb in new[] { new CellPos(c.X + 1, c.Y), new CellPos(c.X - 1, c.Y), new CellPos(c.X, c.Y + 1), new CellPos(c.X, c.Y - 1) })
                    if (g.IsValid(nb) && g.IsPlayable(nb, 0) && id[nb.X, nb.Y] < 0 && Land(nb)) { id[nb.X, nb.Y] = next; q.Enqueue(nb); }
            }
            sizes[next++] = n;
        }
        return id;
    }

    /// <summary>
    /// Joins separated land with bridges: the shortest crossings that link different land areas (big ones first),
    /// until every area holding a start position is connected. <paramref name="extra"/> adds that many more crossings
    /// between already-linked areas (alternative routes), keeping them apart from each other.
    /// </summary>
    public List<Crossing> Connect(YrMap map, LowBridgeType type, Random rng, int extra, Func<Crossing, bool> allowed)
    {
        var regions = LandRegions(map, out var sizes);
        int R(CellPos c) => regions[c.X, c.Y];
        var crossings = FindCrossings(map).Where(allowed)
            .Select(x => (X: x, A: R(Along(x.Start, x.EastWest, 0)), B: R(x.End)))
            .Where(t => t.A >= 0 && t.B >= 0 && t.A != t.B && sizes[t.A] >= 25 && sizes[t.B] >= 25)
            .OrderBy(t => t.X.Length).ThenBy(_ => rng.Next()).ToList();

        var parent = sizes.Keys.ToDictionary(k => k, k => k);
        int Find(int k) { while (parent[k] != k) k = parent[k] = parent[parent[k]]; return k; }
        var built = new List<Crossing>();
        bool FarFromBuilt(Crossing x) => built.All(b => Math.Abs(b.Start.X - x.Start.X) + Math.Abs(b.Start.Y - x.Start.Y) > 12);

        foreach (var t in crossings)
        {
            int a = Find(t.A), b = Find(t.B);
            if (a == b || !FarFromBuilt(t.X)) continue;
            parent[a] = b;
            Build(map, t.X, type, rng);
            built.Add(t.X);
        }
        int added = 0;
        foreach (var t in crossings)
        {
            if (added >= extra) break;
            if (built.Contains(t.X) || !FarFromBuilt(t.X) || Check(map, t.X.Start, t.X.End, out _) is not null) continue;
            Build(map, t.X, type, rng);
            built.Add(t.X);
            added++;
        }
        return built;
    }

    /// <summary>
    /// Gives water bodies a crossing near their middle (rivers, and lakes when asked): for every body chosen by
    /// <paramref name="which"/> (its size) that has no bridge yet, the valid crossing closest to the body's centre.
    /// </summary>
    public List<Crossing> CrossBodies(YrMap map, LowBridgeType type, Random rng, Func<int, bool> which, Func<Crossing, bool> allowed)
    {
        var g = map.Geometry;
        int maxX = g.AllCells().Max(c => c.X) + 2, maxY = g.AllCells().Max(c => c.Y) + 2;
        var body = new int[maxX, maxY];
        var cells = new List<List<CellPos>>();
        foreach (var s in g.AllCells())
        {
            if (body[s.X, s.Y] != 0 || !IsWaterish(map, s)) continue;
            var list = new List<CellPos>();
            var q = new Queue<CellPos>(); q.Enqueue(s); body[s.X, s.Y] = cells.Count + 1;
            while (q.Count > 0)
            {
                var c = q.Dequeue(); list.Add(c);
                foreach (var nb in new[] { new CellPos(c.X + 1, c.Y), new CellPos(c.X - 1, c.Y), new CellPos(c.X, c.Y + 1), new CellPos(c.X, c.Y - 1) })
                    if (g.IsValid(nb) && body[nb.X, nb.Y] == 0 && IsWaterish(map, nb)) { body[nb.X, nb.Y] = cells.Count + 1; q.Enqueue(nb); }
            }
            cells.Add(list);
        }
        var crossings = FindCrossings(map).Where(allowed).ToList();
        var built = new List<Crossing>();
        for (int b = 0; b < cells.Count; b++)
        {
            if (!which(cells[b].Count)) continue;
            int id = b + 1;
            var mine = crossings.Where(x => { var m = Along(x.Start, x.EastWest, x.Length / 2); return body[m.X, m.Y] == id; }).ToList();
            if (mine.Count == 0) continue;
            // already bridged? (a bridge piece over this body)
            if (cells[b].Any(c => map.Overlay[c.OverlayIndex] != YrMap.NoOverlay)) continue;
            double mx = cells[b].Average(c => c.X), my = cells[b].Average(c => c.Y);
            var pick = mine.OrderBy(x => { var m = Along(x.Start, x.EastWest, x.Length / 2); return Math.Abs(m.X - mx) + Math.Abs(m.Y - my) + x.Length * 0.5; }).First();
            if (Check(map, pick.Start, pick.End, out _) is not null) continue;
            Build(map, pick, type, rng);
            built.Add(pick);
        }
        return built;
    }
}
