using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Rules;

namespace KirovCartographer.Core.Analysis;

/// <summary>What the game's ground, ore and object layers mean for movement and economy.</summary>
public sealed class MapContext
{
    /// <summary>TMP ground data (terrain type + slope). Null when the game graphics are not loaded.</summary>
    public HeightField? Heights { get; init; }

    /// <summary>Fallback ground classes from the theater's tile set names, used when <see cref="Heights"/> is null.</summary>
    public TileClassifier Tiles { get; init; } = TileClassifier.Empty;

    /// <summary>Overlay ID per overlay number (from the catalog). Empty = Westwood's default numbering.</summary>
    public IReadOnlyList<string> OverlayNames { get; init; } = Array.Empty<string>();

    /// <summary>Tech building IDs (oil derricks, airports, hospitals...).</summary>
    public ISet<string> TechIds { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Ships and other units that belong in the water (Naval=yes).</summary>
    public ISet<string> NavalIds { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public string OverlayName(byte o) => o < OverlayNames.Count ? OverlayNames[o] ?? "" : "";

    public bool IsOre(byte o)
    {
        if (o == YrMap.NoOverlay) return false;
        var n = OverlayName(o);
        if (n.Length > 0) return n.StartsWith("TIB", StringComparison.OrdinalIgnoreCase) && !n.StartsWith("TIBTRE", StringComparison.OrdinalIgnoreCase);
        return o is >= FlatMapGenerator.OreFirst and <= FlatMapGenerator.OreLast;
    }

    public bool IsGem(byte o)
    {
        if (o == YrMap.NoOverlay) return false;
        var n = OverlayName(o);
        if (n.Length > 0) return n.StartsWith("GEM", StringComparison.OrdinalIgnoreCase);
        return o is >= FlatMapGenerator.GemFirst and <= FlatMapGenerator.GemLast;
    }

    public bool IsResource(byte o) => IsOre(o) || IsGem(o);

    public bool IsBridge(byte o)
    {
        var n = OverlayName(o);
        return n.StartsWith("LOBRD", StringComparison.OrdinalIgnoreCase) || n.StartsWith("BRIDGE", StringComparison.OrdinalIgnoreCase)
            || n.StartsWith("BRDG", StringComparison.OrdinalIgnoreCase);
    }

    public bool IsBlockingOverlay(byte o)
    {
        if (o == YrMap.NoOverlay || IsResource(o) || IsBridge(o)) return false;
        var n = OverlayName(o).ToUpperInvariant();
        return n.Contains("WALL") || n.Contains("FENC") || n.Contains("SBAG") || n.Contains("BARB") || n.Contains("GATE");
    }

    /// <summary>Credits a harvester gets from one cell: (density + 1) bales, ore 25 and gems 50 per bale.</summary>
    public int ValueOf(YrMap map, CellPos c)
    {
        byte o = map.Overlay[c.OverlayIndex];
        int bales = map.OverlayData[c.OverlayIndex] + 1;
        return IsGem(o) ? bales * 50 : IsOre(o) ? bales * 25 : 0;
    }

    /// <summary>Ground type (TMP byte 41: 9 water, 10 beach, 15 rock/cliff...) and the cell's mean height.</summary>
    public (byte Terrain, double Height) Ground(YrMap map, CellPos c)
    {
        if (!map.Tiles.TryGetValue(c, out var t)) return (9, 0);
        if (Heights is not null)
        {
            var cell = Heights.CellOf(map, c);
            if (cell is not null) return (cell.TerrainType, Heights.CornersOf(map, c).Average());
        }
        return (Tiles.KindOf(t.TileIndex) switch { TileKind.Water => 9, TileKind.Cliff => 15, _ => 13 }, t.Level);
    }
}

/// <summary>
/// Where a ground unit can drive, built once per analysis. Water and cliff rock block, so do buildings, trees and walls;
/// bridges carry traffic over water; neighbouring cells may differ by at most about one height level (a slope).
/// </summary>
public sealed class Passability
{
    private readonly YrMap _map;
    private readonly bool[] _walk = new bool[512 * 512];
    private readonly double[] _height = new double[512 * 512];
    private readonly bool[] _water = new bool[512 * 512];

    public Passability(YrMap map, MapContext ctx)
    {
        _map = map;
        var g = map.Geometry;
        var blocked = new HashSet<CellPos>();
        foreach (var o in map.Objects)
        {
            if (o.Kind is not (ObjectKind.Structure or ObjectKind.Terrain)) continue;
            for (int x = 0; x < o.FootprintW; x++)
                for (int y = 0; y < o.FootprintH; y++)
                    blocked.Add(new CellPos(o.Cell.X + x, o.Cell.Y + y));
        }
        foreach (var c in g.AllCells())
        {
            int i = c.OverlayIndex;
            var (terrain, h) = ctx.Ground(map, c);
            _height[i] = h;
            byte ov = map.Overlay[i];
            bool bridge = ctx.IsBridge(ov);
            _water[i] = terrain == 9 && !bridge;
            bool ground = terrain is not (9 or 15) || bridge;
            _walk[i] = g.IsPlayable(c) && ground && !blocked.Contains(c) && !ctx.IsBlockingOverlay(ov);
        }
    }

    public YrMap Map => _map;

    public bool Walkable(CellPos c) => c.X >= 0 && c.Y >= 0 && c.X < 512 && c.Y < 512 && _walk[c.OverlayIndex];
    public bool IsWater(CellPos c) => c.X >= 0 && c.Y >= 0 && c.X < 512 && c.Y < 512 && _water[c.OverlayIndex];
    public double HeightAt(CellPos c) => _height[c.OverlayIndex];

    private static readonly (int X, int Y, int Cost)[] Steps =
    {
        (1, 0, 10), (-1, 0, 10), (0, 1, 10), (0, -1, 10), (1, 1, 14), (1, -1, 14), (-1, 1, 14), (-1, -1, 14),
    };

    public bool CanStep(CellPos a, CellPos b)
    {
        if (!Walkable(b)) return false;
        if (Math.Abs(_height[a.OverlayIndex] - _height[b.OverlayIndex]) > 1.01) return false;
        if (a.X != b.X && a.Y != b.Y) // no cutting corners past blocked cells
            return Walkable(new CellPos(b.X, a.Y)) && Walkable(new CellPos(a.X, b.Y));
        return true;
    }

    /// <summary>Walking distance in cells (10 = one straight step) from the given sources to every reachable cell; -1 = unreachable.</summary>
    public int[] DistancesFrom(IEnumerable<CellPos> sources)
    {
        var dist = new int[512 * 512];
        Array.Fill(dist, -1);
        var pq = new PriorityQueue<CellPos, int>();
        foreach (var s in sources)
        {
            if (s.X < 0 || s.Y < 0 || s.X >= 512 || s.Y >= 512) continue;
            dist[s.OverlayIndex] = 0;
            pq.Enqueue(s, 0);
        }
        while (pq.TryDequeue(out var c, out int d))
        {
            if (d > dist[c.OverlayIndex]) continue;
            foreach (var (sx, sy, cost) in Steps)
            {
                var n = new CellPos(c.X + sx, c.Y + sy);
                if (!CanStep(c, n)) continue;
                int nd = d + cost;
                int ni = n.OverlayIndex;
                if (dist[ni] < 0 || nd < dist[ni]) { dist[ni] = nd; pq.Enqueue(n, nd); }
            }
        }
        return dist;
    }

    /// <summary>The walkable cells a base's construction yard can start from: the start cell and its walkable neighbours.</summary>
    public List<CellPos> BaseCells(CellPos start, int radius = 2)
    {
        var list = new List<CellPos>();
        for (int dx = -radius; dx <= radius; dx++)
            for (int dy = -radius; dy <= radius; dy++)
            {
                var c = new CellPos(start.X + dx, start.Y + dy);
                if (Walkable(c)) list.Add(c);
            }
        if (list.Count == 0) list.Add(start);
        return list;
    }

    /// <summary>Follows a distance field downhill from <paramref name="to"/> back to a source: the shortest route.</summary>
    public List<CellPos> PathTo(int[] dist, CellPos to)
    {
        var path = new List<CellPos>();
        if (dist[to.OverlayIndex] < 0) return path;
        var c = to;
        path.Add(c);
        for (int guard = 0; guard < 4000 && dist[c.OverlayIndex] > 0; guard++)
        {
            CellPos best = c; int bd = dist[c.OverlayIndex];
            foreach (var (sx, sy, cost) in Steps)
            {
                var n = new CellPos(c.X + sx, c.Y + sy);
                if (n.X < 0 || n.Y < 0 || n.X >= 512 || n.Y >= 512) continue;
                int nd = dist[n.OverlayIndex];
                if (nd >= 0 && nd + cost == dist[c.OverlayIndex] && nd < bd && CanStep(n, c)) { best = n; bd = nd; }
            }
            if (best == c) break;
            c = best;
            path.Add(c);
        }
        path.Reverse();
        return path;
    }
}
