// Automatic ground transitions ("LAT"). The transition rule (4 neighbours, NE=1 SE=2 SW=4 NW=8) and the
// ground/transition/connect-to tile sets follow World-Altering Editor (https://github.com/CnCNet/WorldAlteringEditor)
// and its RA2/YR theater configuration, by Rami "Rampastring" Pasanen and contributors, GPL-3.0-or-later. See NOTICE.md.

using KirovCartographer.Core.Graphics;
using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Generation;

public sealed record LatGround(string Name, int GroundSet, int TransitionSet, int[] ConnectTo);

/// <summary>Paints ground types (rough grass, sand, pavement...) and gives them soft edges automatically.</summary>
public sealed class LatSystem
{
    private readonly TheaterGraphics _gfx;
    private readonly int[] _setOfTile;

    public IReadOnlyList<LatGround> Grounds { get; }

    public LatSystem(TheaterGraphics gfx)
    {
        _gfx = gfx;
        int total = 0;
        for (int s = 0; s < gfx.TileSetCount; s++) total = Math.Max(total, gfx.SetRange(s).Start + gfx.SetRange(s).Count);
        _setOfTile = new int[total + 1];
        Array.Fill(_setOfTile, -1);
        for (int s = 0; s < gfx.TileSetCount; s++)
        {
            var (start, count) = gfx.SetRange(s);
            for (int i = 0; i < count; i++) _setOfTile[start + i] = s;
        }

        // RA2/YR theaters: shores connect to sand, roads and pavement bits connect to pavement (WAE YR config).
        bool hasShoreConnect = gfx.Theater is Theater.Temperate or Theater.Snow or Theater.Desert or Theater.NewUrban;
        int shore = gfx.GeneralSet("ShorePieces");
        var list = new List<LatGround>();
        void Add(string name, string tileKey, string latKey, int[] connect)
        {
            int g = gfx.GeneralSet(tileKey), t = gfx.GeneralSet(latKey);
            if (g >= 0 && t >= 0 && gfx.SetRange(g).Count > 0 && gfx.SetRange(t).Count >= 16) list.Add(new LatGround(name, g, t, connect));
        }
        Add("Rough grass", "RoughTile", "ClearToRoughLat", Array.Empty<int>());
        Add("Dry grass", "SandTile", "ClearToSandLat", Array.Empty<int>());
        Add("Sand", "GreenTile", "ClearToGreenLat", hasShoreConnect && shore >= 0 ? new[] { shore } : Array.Empty<int>());
        Add("Pavement", "PaveTile", "ClearToPaveLat", hasShoreConnect ? new[] { 20, 38, 40 } : Array.Empty<int>());
        Grounds = list;
    }

    public int SetOf(int tileIndex) => tileIndex >= 0 && tileIndex < _setOfTile.Length ? _setOfTile[tileIndex] : -1;

    public LatGround? Find(string name) => Grounds.FirstOrDefault(g => g.Name == name);

    /// <summary>The LAT ground a cell belongs to (ground or transition tile), or null.</summary>
    public LatGround? GroundAt(YrMap map, CellPos c)
    {
        if (!map.Tiles.TryGetValue(c, out var t)) return null;
        int s = SetOf(t.TileIndex);
        return Grounds.FirstOrDefault(g => g.GroundSet == s || g.TransitionSet == s);
    }

    /// <summary>True for plain clear ground or any LAT ground: cells it is safe to repaint.</summary>
    public bool IsPaintable(YrMap map, CellPos c)
    {
        if (!map.Tiles.TryGetValue(c, out var t)) return false;
        int idx = t.TileIndex == 0xFFFF ? 0 : t.TileIndex;
        int s = SetOf(idx);
        return idx == 0 || s == 0 || Grounds.Any(g => g.GroundSet == s || g.TransitionSet == s);
    }

    /// <summary>Sets cells to a ground type (null = plain grass/clear). Call <see cref="Refresh"/> afterwards.</summary>
    public void Paint(YrMap map, IEnumerable<CellPos> cells, LatGround? ground)
    {
        foreach (var c in cells)
        {
            if (!IsPaintable(map, c)) continue;
            int tile = ground is null ? 0 : _gfx.SetRange(ground.GroundSet).Start;
            map.Tiles[c] = new IsoTile { TileIndex = tile, SubTile = 0, Level = map.Tiles[c].Level };
        }
    }

    /// <summary>Recomputes transition tiles for the given cells and their neighbours (all cells if null).</summary>
    public void Refresh(YrMap map, IEnumerable<CellPos>? around = null)
    {
        var g = map.Geometry;
        IEnumerable<CellPos> cells = around is null ? g.AllCells()
            : around.SelectMany(c => new[] { c, new CellPos(c.X, c.Y - 1), new CellPos(c.X - 1, c.Y), new CellPos(c.X + 1, c.Y), new CellPos(c.X, c.Y + 1) })
                    .Distinct();

        // first decide each cell's ground, then pick tiles (so results don't depend on order)
        var ground = new Dictionary<CellPos, LatGround?>();
        LatGround? GroundOf(CellPos c)
        {
            if (!ground.TryGetValue(c, out var gr)) ground[c] = gr = GroundAt(map, c);
            return gr;
        }
        bool Matches(CellPos n, LatGround gr)
        {
            if (!g.IsValid(n)) return true;                       // off the map counts as the same ground
            if (GroundOf(n) == gr) return true;
            int s = map.Tiles.TryGetValue(n, out var t) ? SetOf(t.TileIndex) : -1;
            return gr.ConnectTo.Contains(s);
        }

        var updates = new List<(CellPos, int)>();
        foreach (var c in cells)
        {
            if (!g.IsValid(c)) continue;
            var gr = GroundOf(c);
            if (gr is null) continue;
            int mask = 0;
            if (!Matches(new CellPos(c.X, c.Y - 1), gr)) mask |= 1; // NE
            if (!Matches(new CellPos(c.X + 1, c.Y), gr)) mask |= 2; // SE
            if (!Matches(new CellPos(c.X, c.Y + 1), gr)) mask |= 4; // SW
            if (!Matches(new CellPos(c.X - 1, c.Y), gr)) mask |= 8; // NW
            int tile = mask == 0 ? _gfx.SetRange(gr.GroundSet).Start : _gfx.SetRange(gr.TransitionSet).Start + mask;
            updates.Add((c, tile));
        }
        foreach (var (c, tile) in updates)
            map.Tiles[c] = new IsoTile { TileIndex = tile, SubTile = 0, Level = map.Tiles[c].Level };
    }

    /// <summary>
    /// Rebuilds water after brush strokes: every water body touched by <paramref name="touched"/> (plus a margin)
    /// gets fresh water tiles and shore pieces, so no shore piece is ever cut in half.
    /// </summary>
    public HashSet<CellPos> RebuildWater(YrMap map, WaterBuilder wb, IEnumerable<CellPos> touched, Random rng)
    {
        var g = map.Geometry;
        int shoreSet = _gfx.GeneralSet("ShorePieces"), waterSet = _gfx.GeneralSet("WaterSet");
        var water = new HashSet<CellPos>(g.AllCells().Where(c => IsWaterCell(map, c)));

        // flood the water bodies that touch the stroke
        var seeds = touched.SelectMany(c => Enumerable.Range(-2, 5).SelectMany(dx => Enumerable.Range(-2, 5).Select(dy => new CellPos(c.X + dx, c.Y + dy))))
                           .Where(water.Contains).ToHashSet();
        var body = new HashSet<CellPos>();
        var q = new Queue<CellPos>(seeds);
        foreach (var s in seeds) body.Add(s);
        while (q.Count > 0)
        {
            var p = q.Dequeue();
            foreach (var n in new[] { new CellPos(p.X + 1, p.Y), new CellPos(p.X - 1, p.Y), new CellPos(p.X, p.Y + 1), new CellPos(p.X, p.Y - 1) })
                if (water.Contains(n) && body.Add(n)) q.Enqueue(n);
        }

        // region: the bodies and the stroke, plus 4 cells around (shore pieces reach at most 2 cells inland)
        var region = new HashSet<CellPos>();
        foreach (var c in body.Concat(touched))
            for (int dx = -4; dx <= 4; dx++)
                for (int dy = -4; dy <= 4; dy++)
                {
                    var n = new CellPos(c.X + dx, c.Y + dy);
                    if (g.IsValid(n)) region.Add(n);
                }

        // never cut a shore or water piece in half: take in every piece the region touches, whole
        var pending = new Queue<CellPos>(region);
        while (pending.Count > 0)
        {
            var c = pending.Dequeue();
            var t = map.Tiles[c];
            int set = SetOf(t.TileIndex);
            if (set != shoreSet && set != waterSet) continue;
            var tmp = _gfx.GetTile(t.TileIndex, 0);
            if (tmp is null || tmp.Cells.Length <= 1 || t.SubTile >= tmp.Cells.Length) continue;
            int ox = c.X - t.SubTile % tmp.CellsX, oy = c.Y - t.SubTile / tmp.CellsX;
            for (int k = 0; k < tmp.Cells.Length; k++)
            {
                if (tmp.Cells[k] is null) continue;
                var n = new CellPos(ox + k % tmp.CellsX, oy + k / tmp.CellsX);
                if (!g.IsValid(n)) continue;
                var tn = map.Tiles[n];
                if (tn.TileIndex == t.TileIndex && tn.SubTile == k && region.Add(n)) pending.Enqueue(n);
            }
        }

        var mask = new HashSet<CellPos>(water);
        foreach (var c in region.ToList())
        {
            int set = SetOf(map.Tiles[c].TileIndex);
            if (set == shoreSet || set == waterSet) map.Tiles[c] = new IsoTile { Level = map.Tiles[c].Level };
            else if (!IsPaintable(map, c)) { mask.Remove(c); region.Remove(c); }
        }
        wb.Apply(map, mask, rng, region);

        // the shore builder may grow the water a little to fit its pieces: nothing may stand in the new water
        foreach (var c in region)
            if (IsWaterCell(map, c))
            {
                if (map.Overlay[c.OverlayIndex] != YrMap.NoOverlay) map.ClearOverlay(c);
                map.Objects.RemoveAll(o => o.Kind is ObjectKind.Structure or ObjectKind.Infantry or ObjectKind.Terrain && o.Covers(c));
            }

        // a ring of sand around the new shore blends it into the grass (sand connects to shore pieces)
        if (Find("Sand") is { } sand)
        {
            var ring = region.Where(c => IsPaintable(map, c) && GroundAt(map, c) is null &&
                Enumerable.Range(-1, 3).Any(dx => Enumerable.Range(-1, 3).Any(dy =>
                    map.Tiles.TryGetValue(new CellPos(c.X + dx, c.Y + dy), out var t) && SetOf(t.TileIndex) == shoreSet))).ToList();
            Paint(map, ring, sand);
        }
        Refresh(map, region);
        return region;
    }

    /// <summary>A plain open-water tile, used as quick feedback while painting water.</summary>
    public int PlainWaterTile
    {
        get
        {
            var (start, count) = _gfx.SetRange(_gfx.GeneralSet("WaterSet"));
            for (int i = 0; i < count; i++)
            {
                var t = _gfx.GetTile(start + i, 0);
                if (t is not null && t.CellsX == 1 && t.CellsY == 1 && t.Cells[0]?.TerrainType == 9) return start + i;
            }
            return start;
        }
    }

    /// <summary>Cells that are water or the waterline of a shore piece (for the water brush).</summary>
    public bool IsWaterCell(YrMap map, CellPos c)
    {
        if (!map.Tiles.TryGetValue(c, out var t)) return false;
        var tmp = _gfx.GetTile(t.TileIndex == 0xFFFF ? 0 : t.TileIndex, 0);
        var cell = tmp is not null && t.SubTile < tmp.Cells.Length ? tmp.Cells[t.SubTile] : null;
        return cell is not null && (cell.TerrainType == 9 || cell.TerrainType == 10);
    }
}
