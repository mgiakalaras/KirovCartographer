using System.Reflection;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Graphics;
using KirovCartographer.Core.Ini;
using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Cliffs;

/// <summary>
/// Builds raised plateaus with real cliff pieces: a closed outline is turned into a continuous chain of
/// cliff tiles by World-Altering Editor's connected-tile planner, and the ground inside is lifted to the cliff top.
/// </summary>
public sealed class CliffBuilder
{
    private static WaeIniFile? _defs;
    private readonly TheaterGraphics _gfx;
    private readonly ConnectedTileType _type;

    /// <summary>How many height levels one cliff raises the ground (RA2 cliffs are 4 levels high).</summary>
    public const int CliffHeight = 4;

    private CliffBuilder(TheaterGraphics gfx, ConnectedTileType type) { _gfx = gfx; _type = type; }

    public string Name => _type.Name;

    /// <summary>The cliff set for this theater, or null where none is defined (urban, lunar).</summary>
    public static CliffBuilder? For(TheaterGraphics gfx, Theater theater)
    {
        _defs ??= LoadDefinitions();
        if (_defs is null) return null;
        string? section = theater switch
        {
            Theater.Temperate or Theater.Snow or Theater.Desert => "CliffSet",
            Theater.Urban or Theater.NewUrban => "CliffStoneSet",
            _ => null,
        };
        if (section is null) return null;
        var type = LoadType(gfx, section);
        if (type is null) return null;
        return new CliffBuilder(gfx, type);
    }

    /// <summary>A connected-tile type (cliffs, roads...) whose tile sets all exist in this theater, or null.</summary>
    internal static ConnectedTileType? LoadType(TheaterGraphics gfx, string section)
    {
        _defs ??= LoadDefinitions();
        if (_defs is null) return null;
        ConnectedTileType? type;
        try { type = ConnectedTileType.FromIniSection(_defs, section); } catch { return null; }
        if (type is null || type.Tiles.Count == 0) return null;
        foreach (var t in type.Tiles)
        {
            int set = gfx.SetByName(t.TileSetName ?? "");
            if (set < 0) return null;
            var (start, count) = gfx.SetRange(set);
            if (t.IndicesInTileSet.Any(i => i >= count || gfx.GetTile(start + i, 0) is null)) return null;
            t.Foundation ??= FoundationOf(gfx.GetTile(start + t.IndicesInTileSet[0], 0)!);
        }
        return type;
    }

    private static HashSet<Point2D> FoundationOf(TmpFile tmp)
    {
        var f = new HashSet<Point2D>();
        for (int i = 0; i < tmp.Cells.Length; i++)
            if (tmp.Cells[i] is not null) f.Add(new Point2D(i % tmp.CellsX, i / tmp.CellsX));
        return f;
    }

    private static WaeIniFile? LoadDefinitions()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("KirovCartographer.ConnectedTileDrawer.ini");
        if (s is null) return null;
        using var r = new StreamReader(s);
        return new WaeIniFile(IniDocument.Parse(r.ReadToEnd()));
    }

    /// <summary>
    /// Raises the ground inside a closed outline by one cliff. <paramref name="outline"/> lists the corners of the
    /// loop in cell coordinates. Returns the cells inside (now on top), or null if no cliff loop could be planned
    /// there. Cells for which <paramref name="canUse"/> is false are never touched.
    /// </summary>
    public HashSet<CellPos>? Raise(YrMap map, IReadOnlyList<CellPos> outline, int seed, Func<CellPos, bool> canUse)
    {
        var g = map.Geometry;
        var verts = outline.Select(c => new Point2D(c.X, c.Y)).ToList();
        bool Valid(Point2D p) => g.IsValid(new CellPos(p.X, p.Y)) && canUse(new CellPos(p.X, p.Y));
        int baseLevel = map.Tiles[outline[0]].Level;

        foreach (var side in new[] { ConnectedTileSide.Front, ConnectedTileSide.Back })
        {
            ConnectedTilePlanResult result;
            try { result = ConnectedTilePlanner.Plan(_type, verts, side, seed, false, true, Valid); }
            catch { continue; }
            if (!result.Success) continue;

            // resolve the pieces into cells
            var rng = new Random(seed);
            var cells = new Dictionary<CellPos, IsoTile>();
            foreach (var p in result.Plan.Placements)
            {
                int set = _gfx.SetByName(p.Tile.TileSetName);
                var (start, _) = _gfx.SetRange(set);
                int tileIndex = start + p.Tile.IndicesInTileSet[rng.Next(p.Tile.IndicesInTileSet.Count)];
                var tmp = _gfx.GetTile(tileIndex, 0);
                if (tmp is null) continue;
                for (int i = 0; i < tmp.Cells.Length; i++)
                {
                    if (tmp.Cells[i] is not { } tc) continue;
                    var c = new CellPos(p.Location.X + i % tmp.CellsX, p.Location.Y + i / tmp.CellsX);
                    cells[c] = new IsoTile { TileIndex = tileIndex, SubTile = (byte)i, Level = (byte)Math.Min(14, baseLevel + tc.Height) };
                }
            }
            if (cells.Count == 0 || cells.Keys.Any(c => !g.IsValid(c) || !canUse(c))) continue;

            // inside = what a flood from the middle of the outline reaches without crossing the cliff
            // (small pockets between cliff pieces at the corners stay on the low ground)
            var mid = new CellPos((int)Math.Round(outline.Average(c => c.X)), (int)Math.Round(outline.Average(c => c.Y)));
            var seedCell = new[] { mid }.Concat(Enumerable.Range(1, 3).SelectMany(r => new[] {
                new CellPos(mid.X + r, mid.Y), new CellPos(mid.X - r, mid.Y), new CellPos(mid.X, mid.Y + r), new CellPos(mid.X, mid.Y - r) }))
                .FirstOrDefault(c => g.IsValid(c) && !cells.ContainsKey(c), new CellPos(-1, -1));
            if (seedCell.X < 0) continue;
            var inside = new HashSet<CellPos> { seedCell };
            var q = new Queue<CellPos>(inside);
            bool leaked = false;
            while (q.Count > 0 && !leaked)
            {
                var c = q.Dequeue();
                foreach (var n in Four(c))
                {
                    if (!g.IsValid(n) || cells.ContainsKey(n) || !inside.Add(n)) continue;
                    if (!g.IsPlayable(n, 0)) { leaked = true; break; }
                    q.Enqueue(n);
                }
            }
            if (leaked) continue;
            if (inside.Count == 0 || inside.Any(c => !canUse(c))) continue;

            // the cliff's top edge must face the inside, otherwise this is a pit: try the other side
            int top = 0, bottom = 0;
            foreach (var c in inside)
                foreach (var n in Four(c))
                    if (cells.TryGetValue(n, out var t)) { if (t.Level >= baseLevel + CliffHeight) top++; else bottom++; }
            if (top <= bottom) continue;

            foreach (var (c, t) in cells) map.Tiles[c] = t;
            foreach (var c in inside)
            {
                var old = map.Tiles[c];
                map.Tiles[c] = new IsoTile { TileIndex = old.TileIndex, SubTile = old.SubTile, Level = (byte)(baseLevel + CliffHeight) };
            }
            LastCliffCells = cells.Keys.ToHashSet();
            return inside;
        }
        return null;
    }

    public static Action<string>? Debug { get; set; }

    /// <summary>The cliff cells of the last successful <see cref="Raise"/>.</summary>
    public HashSet<CellPos> LastCliffCells { get; private set; } = new();

    /// <summary>
    /// Cuts a 3-cell-wide ramp through the back (top-left or top-right) side of a raised plateau, so units can drive up.
    /// The ramp descends one level per cell with the game's slope tiles. Returns false if there was no room for one.
    /// </summary>
    public bool AddRamp(YrMap map, HashSet<CellPos> inside, HeightField hf, int seed, Func<CellPos, bool> canUse) =>
        AddRamp(map, inside, LastCliffCells, hf, canUse, near: null);

    /// <summary>
    /// Cuts a ramp from the plateau top (<paramref name="inside"/>) down through the cliff (<paramref name="cliff"/>).
    /// With <paramref name="near"/>, the spot closest to that cell is preferred (the Ramp tool).
    /// </summary>
    public bool AddRamp(YrMap map, HashSet<CellPos> inside, HashSet<CellPos> cliff, HeightField hf, Func<CellPos, bool> canUse, CellPos? near)
    {
        var g = map.Geometry;
        if (inside.Count == 0 || cliff.Count == 0) return false;
        int top = map.Tiles[inside.First()].Level, low = top - CliffHeight;
        if (low < 0) return false;

        var options = new List<(CellPos S, (int X, int Y) Dir, (int X, int Y) Perp, int Band)>();
        int stBand = 0, stFoot = 0;
        var dirs = new[] { ((-1, 0), (0, 1)), ((0, -1), (1, 0)), ((1, 0), (0, 1)), ((0, 1), (1, 0)) };
        foreach (var (dir, perp) in dirs)
            foreach (var s in inside)
            {
                // the centre: cliff right behind it (1-3 cells), then low ground
                int band = 0;
                while (band < 3 && cliff.Contains(new CellPos(s.X + dir.Item1 * (band + 1), s.Y + dir.Item2 * (band + 1)))) band++;
                if (band == 0) continue;
                // the two side cells at the top must be plateau or cliff, not low ground
                bool ok = true;
                foreach (int j in new[] { -1, 1 })
                {
                    var b = new CellPos(s.X + perp.Item1 * j, s.Y + perp.Item2 * j);
                    if (!inside.Contains(b) && !cliff.Contains(b)) ok = false;
                }
                if (!ok) continue;
                stBand++;
                // the foot: open low ground past the cliff, 3 wide
                for (int k = band + 1; k <= CliffHeight + 2 && ok; k++)
                    for (int j = -1; j <= 1 && ok; j++)
                    {
                        var c = new CellPos(s.X + dir.Item1 * k + perp.Item1 * j, s.Y + dir.Item2 * k + perp.Item2 * j);
                        if (!g.IsPlayable(c, 1) || !canUse(c)) { ok = false; break; }
                        if (k > 3 && (cliff.Contains(c) || inside.Contains(c) || map.Tiles[c].Level != low)) ok = false;
                    }
                if (ok) { stFoot++; options.Add((s, dir, perp, band)); }
            }
        Debug?.Invoke($"ramp candidates: band {stBand}, foot {stFoot}");
        if (options.Count == 0) return false;

        // order: closest to the clicked cell (Ramp tool), or the back sides first, from the middle of each side outwards
        IEnumerable<(CellPos S, (int X, int Y) Dir, (int X, int Y) Perp, int Band)> ordered;
        if (near is { } n)
            ordered = options.OrderBy(o => Math.Abs(o.S.X + o.Dir.Item1 - n.X) + Math.Abs(o.S.Y + o.Dir.Item2 - n.Y));
        else
            ordered = options.GroupBy(o => o.Dir).OrderBy(gr => gr.Key.Item1 + gr.Key.Item2 > 0 ? 1 : 0).ThenByDescending(gr => gr.Count())
                .SelectMany(gr =>
                {
                    var side = gr.OrderBy(o => o.S.X * o.Perp.X + o.S.Y * o.Perp.Y).ToList();
                    int mid = side.Count / 2;
                    return side.Select((o, i) => (o, i)).OrderBy(t => Math.Abs(t.i - mid)).Select(t => t.o);
                });

        foreach (var (sCell, d, pp, _) in ordered.Take(120))
        {
            var corridor = new HashSet<CellPos>();
            var fixedCorners = new Dictionary<(int X, int Y), int>();
            for (int k = 1; k <= CliffHeight; k++)
                for (int j = -1; j <= 1; j++)
                    corridor.Add(new CellPos(sCell.X + d.Item1 * k + pp.Item1 * j, sCell.Y + d.Item2 * k + pp.Item2 * j));
            // corners: u = how far a corner is from the plateau edge (in the ramp direction)
            foreach (var c in corridor)
                for (int cx = 0; cx <= 1; cx++)
                    for (int cy = 0; cy <= 1; cy++)
                    {
                        var p = (c.X + cx, c.Y + cy);
                        int u = d.Item1 < 0 ? sCell.X - p.Item1 : d.Item1 > 0 ? p.Item1 - (sCell.X + 1)
                              : d.Item2 < 0 ? sCell.Y - p.Item2 : p.Item2 - (sCell.Y + 1);
                        fixedCorners[p] = top - Math.Clamp(u, 0, CliffHeight);
                    }
            // the slope may not climb against the bottom of a cliff face
            var nearFace = new HashSet<CellPos>();
            foreach (var c in cliff)
                if (!corridor.Contains(c) && map.Tiles[c].Level == low)
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dy = -1; dy <= 1; dy++) nearFace.Add(new CellPos(c.X + dx, c.Y + dy));

            var area = new List<CellPos>();
            for (int dx = -CliffHeight - 6; dx <= CliffHeight + 6; dx++)
                for (int dy = -CliffHeight - 6; dy <= CliffHeight + 6; dy++)
                {
                    var c = new CellPos(sCell.X + dx, sCell.Y + dy);
                    if (g.IsValid(c)) area.Add(c);
                }
            var before = area.ToDictionary(c => c, c => map.Tiles[c]);
            hf.Raise(map, fixedCorners, c => (canUse(c) || inside.Contains(c)) && !nearFace.Contains(c) && (!cliff.Contains(c) || corridor.Contains(c)));
            hf.Set(map, fixedCorners, c => (canUse(c) || inside.Contains(c)) && !nearFace.Contains(c) && (!cliff.Contains(c) || corridor.Contains(c)), up: false, down: true);

            Debug?.Invoke("  tried " + sCell);
            if (JoinsCleanly(map, hf, area, corridor))
            {
                foreach (var c in corridor) cliff.Remove(c);
                return true;
            }
            foreach (var (c, t) in before) map.Tiles[c] = t;
        }
        return false;
    }

    /// <summary>
    /// The Ramp tool: cuts a ramp into an existing cliff near <paramref name="click"/>. Works out the plateau top and the
    /// cliff around the click from the map itself.
    /// </summary>
    public bool AddRampAt(YrMap map, HeightField hf, CellPos click, Func<CellPos, bool> canUse)
    {
        var g = map.Geometry;
        var cliffSets = _type.Tiles.Select(t => _gfx.SetByName(t.TileSetName)).Where(s => s >= 0).Distinct()
            .Select(s => _gfx.SetRange(s)).ToList();
        bool IsCliff(CellPos c) => g.IsValid(c) && cliffSets.Any(r => map.Tiles[c].TileIndex >= r.Start && map.Tiles[c].TileIndex < r.Start + r.Count);

        // cliff cells near the click
        var cliff = new HashSet<CellPos>();
        for (int dx = -14; dx <= 14; dx++)
            for (int dy = -14; dy <= 14; dy++)
            {
                var c = new CellPos(click.X + dx, click.Y + dy);
                if (IsCliff(c)) cliff.Add(c);
            }
        if (cliff.Count == 0) return false;
        // the plateau top: the highest flat ground touching the cliff near the click
        var tops = cliff.Where(c => Math.Abs(c.X - click.X) + Math.Abs(c.Y - click.Y) <= 4)
            .SelectMany(Four).Where(n => g.IsValid(n) && !cliff.Contains(n) && hf.CellOf(map, n) is { RampType: 0, TerrainType: not 15 })
            .ToList();
        if (tops.Count == 0) return false;
        int top = tops.Max(c => map.Tiles[c].Level);
        if (top < CliffHeight) return false;
        var inside = new HashSet<CellPos>();
        var q = new Queue<CellPos>(tops.Where(c => map.Tiles[c].Level == top));
        foreach (var c in q) inside.Add(c);
        while (q.Count > 0 && inside.Count < 4000)
        {
            var c = q.Dequeue();
            foreach (var nb in Four(c))
                if (g.IsValid(nb) && !cliff.Contains(nb) && map.Tiles[nb].Level == top && hf.CellOf(map, nb) is { RampType: 0 } && inside.Add(nb))
                    q.Enqueue(nb);
        }
        return AddRamp(map, inside, cliff, hf, canUse, near: click);
    }

    /// <summary>No step of two or more levels between neighbouring ground cells, and every corridor cell is a slope or flat ground.</summary>
    private static bool JoinsCleanly(YrMap map, HeightField hf, List<CellPos> area, HashSet<CellPos> corridor)
    {
        var g = map.Geometry;
        foreach (var c in corridor)
            if (hf.CellOf(map, c) is not { } t || t.TerrainType == 15) return false;
        if (hf.Mismatches(map, area) > 0)
        {
            if (Debug is not null)
                foreach (var c in area)
                {
                    if (hf.Mismatches(map, new[] { c }) == 0) continue;
                    var a = hf.CornersOf(map, c);
                    var r = hf.CornersOf(map, new CellPos(c.X + 1, c.Y)); var dn = hf.CornersOf(map, new CellPos(c.X, c.Y + 1));
                    Debug($"    mismatch at {c} in corridor {corridor.Contains(c)} corners {string.Join(",", a)} right {string.Join(",", r)} down {string.Join(",", dn)}");
                }
            return false;
        }
        foreach (var c in area)
        {
            var tc = hf.CellOf(map, c);
            if (tc is null) continue;
            foreach (var n in new[] { new CellPos(c.X + 1, c.Y), new CellPos(c.X, c.Y + 1) })
            {
                if (!g.IsValid(n)) continue;
                var tn = hf.CellOf(map, n);
                if (tn is null || tn.TerrainType == 15) continue;
                int d = map.Tiles[c].Level - map.Tiles[n].Level;
                // ground next to ground: at most one level apart
                if (tc.TerrainType != 15 && Math.Abs(d) >= 2) return false;
                // anything standing 2+ levels above the ground in front of it leaves a gap (no cliff face covers it)
                if (tc.TerrainType == 15 && d >= 2 && (corridor.Contains(n) || tn.RampType > 0)) return false;
            }
        }
        return true;
    }

    private static IEnumerable<CellPos> Four(CellPos c)
    {
        yield return new CellPos(c.X + 1, c.Y); yield return new CellPos(c.X - 1, c.Y);
        yield return new CellPos(c.X, c.Y + 1); yield return new CellPos(c.X, c.Y - 1);
    }
}
