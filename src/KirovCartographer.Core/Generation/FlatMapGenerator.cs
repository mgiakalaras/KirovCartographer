using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Generation;

/// <summary>A regional town style: its main buildings and small props (benches, phone booths, barrels...).</summary>
public sealed record TownStyle(string Name, List<AssetSpec> Buildings, List<AssetSpec> Props);

public sealed record AssetSpec(string Id, int W = 1, int H = 1);

public sealed class FlatMapOptions
{
    public int Width { get; set; } = 80;
    public int Height { get; set; } = 80;
    public int Players { get; set; } = 4;
    public Theater Theater { get; set; } = Theater.Temperate;
    public int Seed { get; set; } = 1;
    public string Name { get; set; } = "Kirov Cartographer Test";
    public bool CenterGems { get; set; } = true;

    /// <summary>Tree IDs to scatter (from the game catalog, matching the theater). Empty = no trees.</summary>
    public List<string> TreeTypes { get; set; } = new();

    /// <summary>Number of tree clusters per 1000 playable cells.</summary>
    public double TreeClusters { get; set; } = 3;

    // ---- terrain ----
    public WaterMode Water { get; set; } = WaterMode.None;
    /// <summary>0 = a little water, 1 = a lot.</summary>
    public double WaterAmount { get; set; } = 0.5;
    /// <summary>The theater's tiles (needed for water and shores). Without it the map stays dry.</summary>
    public Graphics.TheaterGraphics? Tiles { get; set; }

    // ---- objects (lists come from the game catalog; empty = none) ----
    public int TechPerPlayer { get; set; } = 1;
    public List<AssetSpec> TechBuildings { get; set; } = new();
    public int TownsPerPlayer { get; set; } = 1;
    public List<AssetSpec> CivilianBuildings { get; set; } = new();
    /// <summary>Regional town styles that fit the climate (each town uses one); empty = mix all civilian buildings.</summary>
    public List<TownStyle> TownStyles { get; set; } = new();
    public List<string> Civilians { get; set; } = new();
    public List<string> CivilianVehicles { get; set; } = new();
    public List<string> Animals { get; set; } = new();
    public List<string> Boats { get; set; } = new();

    /// <summary>Sandy beaches, rough and dry grass patches (needs <see cref="Tiles"/>).</summary>
    public bool GroundVariety { get; set; } = true;
    /// <summary>Pavement under towns.</summary>
    public bool TownPavement { get; set; } = true;

    /// <summary>Raised plateaus with real cliffs, per player: 0 none, 1 some, 2 many (needs <see cref="Tiles"/>).</summary>
    public int Cliffs { get; set; } = 0;
    /// <summary>Mountains: two cliff tiers, a smaller plateau on a bigger one, per player: 0 none, 1 some, 2 many.</summary>
    public int Mountains { get; set; } = 0;
    /// <summary>Ramps up plateaus and mountains (false = sheer cliffs all round: impassable high ground).</summary>
    public bool Ramps { get; set; } = true;
    /// <summary>An ore mine (TIBTRE01-03) in the middle of every ore field, so the ore regrows as in Westwood's maps.</summary>
    public bool OreMines { get; set; } = true;

    /// <summary>Bridges over water that separates land: 0 none, 1 where needed (link every base), 2 more (extra routes).</summary>
    public int Bridges { get; set; } = 1;
    /// <summary>Bridge style: null = by climate (wooden in the countryside, concrete in towns and cities).</summary>
    public LowBridgeType? BridgeType { get; set; }
    /// <summary>Roads between bases, towns and tech buildings: 0 none, 1 by climate, 2 dirt, 3 paved.</summary>
    public int Roads { get; set; } = 1;

    /// <summary>The game's overlay names in index order (from the catalog), needed for bridges.</summary>
    public IReadOnlyList<string>? OverlayNames { get; set; }
    /// <summary>Whether the game has the Bridge Repair Hut (CABHUT).</summary>
    public bool HasBridgeHut { get; set; }

    /// <summary>Gentle hills made of slope tiles, per player: 0 none, 1 some, 2 many (needs <see cref="Tiles"/>).</summary>
    public int Hills { get; set; } = 0;
}

/// <summary>
/// Random layout generator (flat ground). The seed decides everything: where the bases sit, the shape,
/// size and position of each ore field, extra expansion fields, the centre gems and the trees.
/// Fairness: every player gets the same layout, rotated around the map centre.
/// Optional water (lakes, rivers, sea, islands) with real shore tiles, tech buildings, towns, civilians, animals and boats.
/// </summary>
public static class FlatMapGenerator
{
    public const byte OreFirst = 102, OreLast = 121; // TIB01..TIB20 (Riparius ore)
    public const byte GemFirst = 27, GemLast = 38;   // GEM01..GEM12

    /// <summary>An ore/gem field described relative to a player's base, so it can be copied to every player.</summary>
    private sealed record FieldTemplate(double AngleOffset, double Distance, double Radius, bool Gems, double[] Amp, double[] Phase);

    public static YrMap Generate(FlatMapOptions o) => Generate(o, out _);

    /// <summary>Optional diagnostics (tests only).</summary>
    public static Action<string>? DebugLog { get; set; }

    public static YrMap Generate(FlatMapOptions o, out string notes)
    {
        if (o.Players < 2 || o.Players > 8) throw new ArgumentOutOfRangeException(nameof(o.Players), "2 to 8 players.");
        var rng = new Random(o.Seed);
        var noise = new Noise(o.Seed * 7919 + 17);
        var map = new YrMap(o.Width, o.Height, o.Theater) { Name = $"[{o.Players}] {o.Name}" };
        var g = map.Geometry;
        var ls = g.LocalSize;
        var log = new List<string>();

        // Work in "screen units": 1 unit = one cell column/row of the visible area.
        double cx = ls.X + ls.W / 2.0, cy = ls.Y + ls.H / 2.0;
        const double edge = 9;
        double rx = ls.W / 2.0 - edge, ry = ls.H / 2.0 - edge;

        // ---- bases: evenly spaced on an ellipse, random rotation and ring size ----
        double rotation = rng.NextDouble() * Math.PI * 2;
        double ring = o.Water is WaterMode.Islands or WaterMode.IslandsLinked ? 0.62 + rng.NextDouble() * 0.2 : 0.70 + rng.NextDouble() * 0.30;
        var baseAngles = new double[o.Players];
        var bases = new (double X, double Y)[o.Players];
        for (int i = 0; i < o.Players; i++)
        {
            double a = rotation + i * Math.PI * 2 / o.Players;
            baseAngles[i] = a;
            bases[i] = (cx + Math.Cos(a) * rx * ring, cy + Math.Sin(a) * ry * ring);
            map.StartPositions.Add(ToCell(g, bases[i].X, bases[i].Y));
        }

        // ---- ore templates shared by all players ----
        var templates = new List<FieldTemplate>
        {
            NewTemplate(rng, angle: (rng.NextDouble() - 0.5) * 1.6, dist: 7 + rng.NextDouble() * 4, radius: 3.2 + rng.NextDouble() * 1.8, gems: false),
        };
        if (rng.NextDouble() < 0.6)
            templates.Add(NewTemplate(rng, angle: (rng.NextDouble() < 0.5 ? -1 : 1) * (1.0 + rng.NextDouble() * 0.8),
                dist: 9 + rng.NextDouble() * 5, radius: 2.2 + rng.NextDouble() * 1.6, gems: rng.NextDouble() < 0.2));

        var fields = new List<(double X, double Y, FieldTemplate T, double Rot)>();
        foreach (var t in templates)
            for (int i = 0; i < o.Players; i++)
            {
                double toCentre = baseAngles[i] + Math.PI + t.AngleOffset;
                fields.Add((bases[i].X + Math.Cos(toCentre) * t.Distance, bases[i].Y + Math.Sin(toCentre) * t.Distance, t, baseAngles[i]));
            }

        int expansions = rng.Next(0, 3);
        for (int e = 0; e < expansions; e++)
        {
            var t = NewTemplate(rng, angle: 0, dist: 0, radius: 2.5 + rng.NextDouble() * 2, gems: rng.NextDouble() < 0.3);
            double ringE = 0.35 + rng.NextDouble() * 0.35;
            double shift = (rng.NextDouble() - 0.5) * 0.5;
            for (int i = 0; i < o.Players; i++)
            {
                double a = baseAngles[i] + Math.PI / o.Players * (1 + shift);
                fields.Add((cx + Math.Cos(a) * rx * ringE, cy + Math.Sin(a) * ry * ringE, t, a));
            }
        }
        if (o.CenterGems)
            fields.Add((cx, cy, NewTemplate(rng, angle: 0, dist: 0, radius: 2.5 + rng.NextDouble() * 2.5, gems: true), 0));

        // ---- water ----
        var water = new HashSet<CellPos>();
        if (o.Water != WaterMode.None)
        {
            var builder = o.Tiles is not null ? new WaterBuilder(o.Tiles) : null;
            if (builder is null || !builder.Available)
                log.Add("Water skipped: load the game data first (water and shore tiles come from your game files).");
            else
            {
                var mask = WaterMask(map, o, noise, rotation, bases, fields, cx, cy, ls.W / 2.0, ls.H / 2.0);
                water = builder.Apply(map, mask, rng);
                log.Add($"{water.Count} water cells.");
                if (o.Water == WaterMode.Rivers)
                    log.Add($"River layout: {RiverStyle.Make(new Random(unchecked(o.Seed * 7919 + 17)), o.Players).Layout.ToString().ToLowerInvariant()}.");
            }
        }

        foreach (var f in fields) PaintBlob(map, f.X, f.Y, f.T, f.Rot, rng, water);

        // ore mines in the middle of the ore fields (gems have no mine in RA2); one variant per field template, so every player gets the same
        if (o.OreMines)
        {
            int mines = 0;
            foreach (var f in fields.Where(f => !f.T.Gems))
            {
                var c = ToCell(g, f.X, f.Y);
                if (!g.IsPlayable(c, 2) || water.Contains(c)) continue;
                string id = "TIBTRE0" + (1 + (int)(f.T.Radius * 1000) % 3);
                map.ClearOverlay(c);
                map.Objects.Add(new MapObject(ObjectKind.Terrain, id, c));
                mines++;
            }
            if (mines > 0) log.Add($"{mines} ore mines.");
        }

        // ---- high ground: plateaus with cliffs and a ramp, gentle hills ----
        if (o.Tiles is not null && (o.Cliffs > 0 || o.Mountains > 0 || o.Hills > 0))
            AddHighGround(map, o, rng, bases, baseAngles, cx, cy, rx, ry, water, log);

        // ---- bridges over water that separates land ----
        if (o.Bridges > 0 && water.Count > 0 && o.Tiles is not null && o.OverlayNames is { Count: > 0 } names)
        {
            var bb = new BridgeBuilder(o.Tiles, n => { for (int i = 0; i < names.Count; i++) if (string.Equals(names[i], n, StringComparison.OrdinalIgnoreCase)) return i; return -1; });
            var type = o.BridgeType ?? (o.Theater is Theater.Urban or Theater.NewUrban or Theater.Desert ? LowBridgeType.Concrete : LowBridgeType.Wooden);
            // keep bridge ends away from the bases' build area
            bool BridgeAwayFromBases(Crossing x) => map.StartPositions.All(sp => Math.Abs(sp.X - x.Start.X) + Math.Abs(sp.Y - x.Start.Y) > 8 && Math.Abs(sp.X - x.End.X) + Math.Abs(sp.Y - x.End.Y) > 8);
            var built = bb.Connect(map, type, rng, o.Bridges >= 2 ? o.Players : 0, BridgeAwayFromBases);
            // rivers always get crossings; lakes too with "More"
            if (o.Water == WaterMode.Rivers) built.AddRange(bb.CrossBodies(map, type, rng, size => size >= 40, BridgeAwayFromBases));
            if (o.Bridges >= 2 && o.Water == WaterMode.Lakes) built.AddRange(bb.CrossBodies(map, type, rng, size => size >= 60, BridgeAwayFromBases));
            foreach (var x in built)
            {
                // a Bridge Repair Hut beside the start, so engineers can rebuild it
                foreach (int side in new[] { -3, 3, -4, 4 })
                {
                    var hut = x.EastWest ? new CellPos(x.Start.X - 1, x.Start.Y + side) : new CellPos(x.Start.X + side, x.Start.Y - 1);
                    if (!g.IsPlayable(hut, 2) || map.Overlay[hut.OverlayIndex] != YrMap.NoOverlay || water.Contains(hut)) continue;
                    if (o.Tiles is { } tg && new HeightField(tg).CellOf(map, hut) is not { RampType: 0, TerrainType: not (9 or 10 or 15) }) continue;
                    if (o.HasBridgeHut) map.Objects.Add(new MapObject(ObjectKind.Structure, "CABHUT", hut) { FootprintW = 1, FootprintH = 1 });
                    break;
                }
            }
            if (built.Count > 0) log.Add($"{built.Count} bridges.");
            var regions = bb.LandRegions(map, out _);
            var baseRegions = map.StartPositions.Select(sp => regions[sp.X, sp.Y]).Where(r => r >= 0).Distinct().Count();
            if (baseRegions > 1 && built.Count > 0) log.Add("Some bases are still cut off by water (too wide to bridge).");
        }

        // ---- ground variety (LAT): beaches, rough and dry grass, all with soft edges ----
        var lat = o.Tiles is not null ? new LatSystem(o.Tiles) : null;
        double SymNoise(CellPos c, double scale, double salt)
        {
            var (dx, dy) = g.ToScreen(c);
            double u = (dx / 2.0 - cx) / (ls.W / 2.0), v = (dy / 2.0 - cy) / (ls.H / 2.0);
            double r = Math.Sqrt(u * u + v * v), sector = Math.PI * 2 / o.Players;
            double a = (Math.Atan2(v, u) - rotation) % sector; if (a < 0) a += sector;
            if (a > sector / 2) a = sector - a;
            return noise.Fbm(r * Math.Cos(a) * scale + salt, r * Math.Sin(a) * scale + salt);
        }
        if (lat is not null && o.GroundVariety)
        {
            int shoreSet = o.Tiles!.GeneralSet("ShorePieces");
            var beach = new List<CellPos>();
            var rough = new List<CellPos>();
            var dry = new List<CellPos>();
            foreach (var c in g.AllCells())
            {
                if (water.Contains(c) || !lat.IsPaintable(map, c)) continue;
                bool nearShore = false;
                for (int dx = -2; dx <= 2 && !nearShore; dx++)
                    for (int dy = -2; dy <= 2 && !nearShore; dy++)
                    {
                        var n = new CellPos(c.X + dx, c.Y + dy);
                        if (map.Tiles.TryGetValue(n, out var nt) && lat.SetOf(nt.TileIndex) == shoreSet)
                            nearShore = Math.Abs(dx) + Math.Abs(dy) <= 1 || SymNoise(c, 9, 300) > 0.45;
                    }
                if (nearShore) { beach.Add(c); continue; }
                if (SymNoise(c, 5, 100) > 0.63) rough.Add(c);
                else if (SymNoise(c, 4, 200) > 0.66) dry.Add(c);
            }
            if (lat.Find("Sand") is { } sand) lat.Paint(map, beach, sand);
            if (lat.Find("Rough grass") is { } rg) lat.Paint(map, rough, rg);
            if (lat.Find("Dry grass") is { } dg) lat.Paint(map, dry, dg);
        }

        // ---- objects ----
        var occupied = new HashSet<CellPos>(map.Objects.SelectMany(m =>
            Enumerable.Range(0, m.FootprintW).SelectMany(x => Enumerable.Range(0, m.FootprintH).Select(y => new CellPos(m.Cell.X + x, m.Cell.Y + y)))));
        var heights = o.Tiles is not null ? new HeightField(o.Tiles) : null;
        bool Flat(CellPos c) => heights?.CellOf(map, c) is not { } tc || (tc.RampType == 0 && tc.TerrainType != 15);
        bool Land(CellPos c) => g.IsPlayable(c, margin: 2) && !water.Contains(c) && map.Overlay[c.OverlayIndex] == YrMap.NoOverlay && !occupied.Contains(c) && Flat(c);
        bool AwayFromBases(CellPos c, int d) => map.StartPositions.All(s => Dist(s, c) > d);

        var techZone = new HashSet<CellPos>();
        bool avoidTech = false;

        bool TryPlace(AssetSpec a, ObjectKind kind, CellPos origin, int baseClearance)
        {
            for (int x = 0; x < a.W; x++)
                for (int y = 0; y < a.H; y++)
                {
                    var c = new CellPos(origin.X + x, origin.Y + y);
                    if (!Land(c) || !AwayFromBases(c, baseClearance)) return false;
                }
            // town buildings stay clear of tech buildings, so nothing tall stands in front of them
            if (avoidTech && kind == ObjectKind.Structure)
                for (int x = 0; x < a.W; x++)
                    for (int y = 0; y < a.H; y++)
                        if (techZone.Contains(new CellPos(origin.X + x, origin.Y + y))) return false;
            // keep one free cell around buildings so units can pass
            if (kind == ObjectKind.Structure)
                for (int x = -1; x <= a.W; x++)
                    for (int y = -1; y <= a.H; y++)
                        if (occupied.Contains(new CellPos(origin.X + x, origin.Y + y))) return false;
            for (int x = 0; x < a.W; x++)
                for (int y = 0; y < a.H; y++)
                    occupied.Add(new CellPos(origin.X + x, origin.Y + y));
            map.Objects.Add(new MapObject(kind, a.Id, origin) { FootprintW = a.W, FootprintH = a.H });
            return true;
        }

        bool PlaceNear(AssetSpec a, ObjectKind kind, double sx, double sy, int searchRadius, int baseClearance)
        {
            var c0 = ToCell(g, sx, sy);
            for (int r = 0; r <= searchRadius; r++)
                for (int dx = -r; dx <= r; dx++)
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                        if (TryPlace(a, kind, new CellPos(c0.X + dx, c0.Y + dy), baseClearance)) return true;
                    }
            return false;
        }

        // Tech buildings: the same building at the same spot relative to every base (rotated).
        int techPlaced = 0;
        if (o.TechBuildings.Count > 0)
            for (int k = 0; k < o.TechPerPlayer; k++)
            {
                var a = o.TechBuildings[rng.Next(o.TechBuildings.Count)];
                double off = (rng.NextDouble() - 0.5) * 2.2, dist = 12 + rng.NextDouble() * 9;
                // all or nothing: every player gets this building at about the same distance, or it is tried somewhere else
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    if (attempt > 0) { off = (rng.NextDouble() - 0.5) * 2.2; dist = 12 + rng.NextDouble() * 9; }
                    int before = map.Objects.Count;
                    var dists = new List<double>();
                    for (int i = 0; i < o.Players; i++)
                    {
                        double ang = baseAngles[i] + Math.PI + off;
                        if (!PlaceNear(a, ObjectKind.Structure, bases[i].X + Math.Cos(ang) * dist, bases[i].Y + Math.Sin(ang) * dist, 6, 8)) break;
                        dists.Add(Dist(map.Objects[^1].Cell, map.StartPositions[i]));
                    }
                    if (dists.Count == o.Players && dists.Max() - dists.Min() <= 2.5) { techPlaced += o.Players; break; }
                    // undo this attempt
                    foreach (var t in map.Objects.Skip(before))
                        for (int x = 0; x < t.FootprintW; x++)
                            for (int y = 0; y < t.FootprintH; y++)
                                occupied.Remove(new CellPos(t.Cell.X + x, t.Cell.Y + y));
                    map.Objects.RemoveRange(before, map.Objects.Count - before);
                }
            }
        // 3 cells behind a tech building and 6 in front of it (the screen-front is +X/+Y) stay free of town buildings
        foreach (var t in map.Objects.Where(m => m.Kind == ObjectKind.Structure))
            for (int x = -3; x < t.FootprintW + 6; x++)
                for (int y = -3; y < t.FootprintH + 6; y++)
                    techZone.Add(new CellPos(t.Cell.X + x, t.Cell.Y + y));
        avoidTech = true;

        // Towns: clusters of civilian buildings between the players, mirrored for every player.
        var townCentres = new List<(double X, double Y)>();
        if (o.CivilianBuildings.Count > 0)
            for (int k = 0; k < o.TownsPerPlayer; k++)
            {
                double ringT = 0.40 + rng.NextDouble() * 0.40, shift = (rng.NextDouble() - 0.5) * 0.6;
                int count = rng.Next(4, 10);
                List<AssetSpec> pick;
                if (o.TownStyles.Count > 0)
                {
                    // one regional style per town (the same for every player's copy): main buildings plus a few small props
                    var style = o.TownStyles[rng.Next(o.TownStyles.Count)];
                    pick = Enumerable.Range(0, count).Select(_ => style.Buildings[rng.Next(style.Buildings.Count)]).ToList();
                    if (style.Props.Count > 0)
                        pick.AddRange(Enumerable.Range(0, rng.Next(1, 4)).Select(_ => style.Props[rng.Next(style.Props.Count)]));
                    log.Add($"Town style: {style.Name}.");
                }
                else pick = Enumerable.Range(0, count).Select(_ => o.CivilianBuildings[rng.Next(o.CivilianBuildings.Count)]).ToList();
                var offsets = pick.Select(_ => ((rng.NextDouble() - 0.5) * 12, (rng.NextDouble() - 0.5) * 8)).ToList();
                for (int i = 0; i < o.Players; i++)
                {
                    double a = baseAngles[i] + Math.PI / o.Players * (1 + shift);
                    double tx = cx + Math.Cos(a) * rx * ringT, ty = cy + Math.Sin(a) * ry * ringT;
                    townCentres.Add((tx, ty));
                    if (lat is not null && o.TownPavement && lat.Find("Pavement") is { } pave)
                    {
                        var tc = ToCell(g, tx, ty);
                        var cells = new List<CellPos>();
                        for (int dx = -7; dx <= 7; dx++)
                            for (int dy = -7; dy <= 7; dy++)
                            {
                                var c = new CellPos(tc.X + dx, tc.Y + dy);
                                double d = Math.Sqrt(dx * dx + dy * dy) / 6.5;
                                if (d < 0.75 + SymNoise(c, 12, 400) * 0.5 && g.IsValid(c) && !water.Contains(c) && AwayFromBases(c, 9)) cells.Add(c);
                            }
                        lat.Paint(map, cells, pave);
                    }
                    for (int b = 0; b < pick.Count; b++)
                        PlaceNear(pick[b], ObjectKind.Structure, tx + offsets[b].Item1, ty + offsets[b].Item2, 3, 10);
                }
            }

        // ---- roads: each base to the towns either side of it and to its tech buildings ----
        if (o.Roads > 0 && o.Tiles is not null)
        {
            var kind = o.Roads switch { 2 => Cliffs.RoadKind.Dirt, 3 => Cliffs.RoadKind.Paved,
                                        _ => o.Theater is Theater.Urban or Theater.NewUrban ? Cliffs.RoadKind.Paved : Cliffs.RoadKind.Dirt };
            var roads = Cliffs.RoadBuilder.For(o.Tiles, o.Theater, kind);
            var rh = new HeightField(o.Tiles);
            bool RoadOk(CellPos c) => g.IsPlayable(c, 2) && !water.Contains(c) && !occupied.Contains(c) &&
                map.Overlay[c.OverlayIndex] == YrMap.NoOverlay && map.Tiles[c].Level == 0 &&
                rh.CellOf(map, c) is { RampType: 0 } t && t.TerrainType is not (9 or 10 or 15) &&
                (lat is null || lat.IsPaintable(map, c)) && AwayFromBases(c, 4);
            CellPos NearestOk(CellPos c)
            {
                for (int r = 0; r <= 5; r++)
                    for (int dx = -r; dx <= r; dx++)
                        for (int dy = -r; dy <= r; dy++)
                        {
                            var n = new CellPos(c.X + dx, c.Y + dy);
                            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r && RoadOk(n)) return n;
                        }
                return new CellPos(-1, -1);
            }
            int laid = 0;
            if (roads is not null)
            {
                var targets = new List<(int Player, CellPos To)>();
                for (int k = 0; k < townCentres.Count; k++)
                {
                    int i = k % o.Players;  // the town between player i and player i+1
                    var tc = ToCell(g, townCentres[k].X, townCentres[k].Y);
                    targets.Add((i, tc));
                    targets.Add(((i + 1) % o.Players, tc));
                }
                var techIds = o.TechBuildings.Select(t => t.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var t in map.Objects.Where(m => m.Kind == ObjectKind.Structure && techIds.Contains(m.Type)).ToList())
                {
                    int nearest = Enumerable.Range(0, o.Players).OrderBy(i => Dist(map.StartPositions[i], t.Cell)).First();
                    targets.Add((nearest, new CellPos(t.Cell.X + t.FootprintW + 1, t.Cell.Y + t.FootprintH / 2)));
                }
                int seed = rng.Next();
                foreach (var (player, to) in targets)
                {
                    var b = map.StartPositions[player];
                    // start a few cells out of the base, heading for the target
                    double ang = Math.Atan2(to.Y - b.Y, to.X - b.X);
                    var from = NearestOk(new CellPos(b.X + (int)Math.Round(Math.Cos(ang) * 6), b.Y + (int)Math.Round(Math.Sin(ang) * 6)));
                    var end = NearestOk(to);
                    if (from.X < 0 || end.X < 0 || Dist(from, end) < 4) continue;
                    var mid = NearestOk(new CellPos((from.X + end.X) / 2, (from.Y + end.Y) / 2));
                    var path = mid.X >= 0 && Dist(from, mid) > 3 && Dist(mid, end) > 3 ? new List<CellPos> { from, mid, end } : new List<CellPos> { from, end };
                    var cells = roads.Lay(map, path, seed + laid, RoadOk);
                    if (cells is null) continue;
                    laid++;
                    foreach (var c in cells) occupied.Add(c);
                }
                if (laid > 0) { lat?.Refresh(map); log.Add($"{laid} roads."); }
            }
        }

        lat?.Refresh(map);

        if (o.TreeTypes.Count > 0)
            ScatterTrees(map, o, rng, c => Land(c) && (lat is null || lat.GroundAt(map, c)?.Name != "Pavement"), occupied);

        // Life: civilians and cars around towns, animals in the countryside, boats on the water.
        int life = 0;
        foreach (var (tx, ty) in townCentres)
        {
            for (int k = 0; o.Civilians.Count > 0 && k < rng.Next(2, 6); k++)
                if (PlaceNear(new AssetSpec(o.Civilians[rng.Next(o.Civilians.Count)]), ObjectKind.Infantry, tx + rng.Next(-7, 8), ty + rng.Next(-5, 6), 3, 9)) life++;
            for (int k = 0; o.CivilianVehicles.Count > 0 && k < rng.Next(1, 4); k++)
                if (PlaceNear(new AssetSpec(o.CivilianVehicles[rng.Next(o.CivilianVehicles.Count)]), ObjectKind.Vehicle, tx + rng.Next(-7, 8), ty + rng.Next(-5, 6), 3, 9)) life++;
        }
        if (o.Animals.Count > 0)
        {
            var land = g.AllCells().Where(c => Land(c) && AwayFromBases(c, 12)).ToList();
            int groups = Math.Max(2, land.Count / 1500);
            for (int k = 0; k < groups && land.Count > 0; k++)
            {
                var c = land[rng.Next(land.Count)];
                var animal = o.Animals[rng.Next(o.Animals.Count)];
                for (int n = rng.Next(1, 4); n > 0; n--)
                    if (PlaceNear(new AssetSpec(animal), ObjectKind.Infantry, g.ToScreen(c).Dx / 2.0 + rng.Next(-2, 3), g.ToScreen(c).Dy / 2.0 + rng.Next(-2, 3), 2, 12)) life++;
            }
        }
        if (o.Boats.Count > 0 && water.Count > 30)
        {
            var open = water.Where(c => g.IsPlayable(c, 3)).ToList();
            for (int k = 0; k < Math.Min(6, open.Count / 150 + 1); k++)
            {
                var c = open[rng.Next(open.Count)];
                if (map.Overlay[c.OverlayIndex] == YrMap.NoOverlay && occupied.Add(c)) { map.Objects.Add(new MapObject(ObjectKind.Vehicle, o.Boats[rng.Next(o.Boats.Count)], c)); life++; }
            }
        }

        if (techPlaced > 0) log.Add($"{techPlaced} tech buildings.");
        if (townCentres.Count > 0) log.Add($"{townCentres.Count} towns.");
        if (life > 0) log.Add($"{life} civilians, animals and vehicles.");
        notes = string.Join(" ", log);
        return map;
    }

    private static double Dist(CellPos a, CellPos b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>
    /// Builds the water mask. The noise is read through an N-fold mirror symmetry around the map centre,
    /// so every player gets the same coastline.
    /// </summary>
    private static HashSet<CellPos> WaterMask(YrMap map, FlatMapOptions o, Noise noise, double rotation,
        (double X, double Y)[] bases, List<(double X, double Y, FieldTemplate T, double Rot)> fields,
        double cx, double cy, double hw, double hh)
    {
        var g = map.Geometry;
        int n = o.Players;
        double sector = Math.PI * 2 / n;
        double amt = Math.Clamp(o.WaterAmount, 0, 1);
        var mask = new HashSet<CellPos>();
        // river shapes come from their own random stream, so the other water modes stay as they were
        var river = o.Water == WaterMode.Rivers ? RiverStyle.Make(new Random(unchecked(o.Seed * 7919 + 17)), n) : null;
        // at least ~3 cells across: thinner rivers on small maps fall apart into ponds on the diamond grid
        if (river is not null)
        {
            river.MinHalfWidth = 3.0 / Math.Min(hw, hh);
            // the moat runs where no ore field needs to stay dry
            river.FitMoat(fields.Select(f =>
            {
                double fu = (f.X - cx) / hw, fv = (f.Y - cy) / hh;
                return (Math.Sqrt(fu * fu + fv * fv), (f.T.Radius * 1.7 + 3) * 1.2 / Math.Min(hw, hh));
            }).ToList());
        }

        (double U, double V) Norm(double sx, double sy) => ((sx - cx) / hw, (sy - cy) / hh);
        var baseN = bases.Select(b => Norm(b.X, b.Y)).ToArray();

        foreach (var c in g.AllCells())
        {
            var (dx, dy) = g.ToScreen(c);
            var (u, v) = Norm(dx / 2.0, dy / 2.0);
            double r = Math.Sqrt(u * u + v * v);
            double a = Math.Atan2(v, u) - rotation;
            a %= sector; if (a < 0) a += sector;
            double aRot = a; // rotational copy only (rivers); the mirror fold below is for the other modes
            if (a > sector / 2) a = sector - a;
            double cu = r * Math.Cos(a), cv = r * Math.Sin(a);
            double nz = noise.Fbm(cu * 3.2 + 50, cv * 3.2 + 50);

            bool w = o.Water switch
            {
                WaterMode.Lakes => nz > 0.64 - amt * 0.12,
                WaterMode.Continent => r + (nz - 0.5) * 0.55 > 1.08 - amt * 0.38,
                WaterMode.Rivers => river!.IsWater(r, aRot, sector, noise.Fbm(r * Math.Cos(aRot) * 3.2 + 90, r * Math.Sin(aRot) * 3.2 + 90), amt),
                WaterMode.Islands or WaterMode.IslandsLinked => IslandScore(u, v, r, nz, baseN, amt, o.Water == WaterMode.IslandsLinked) < 0.5,
                _ => false,
            };
            if (w) mask.Add(c);
        }

        // Keep bases and ore fields dry.
        foreach (var s in map.StartPositions)
            foreach (var c in g.AllCells().Where(c => Dist(c, s) < 11)) mask.Remove(c);
        foreach (var f in fields)
        {
            var fc = ToCell(g, f.X, f.Y);
            int rad = (int)Math.Ceiling(f.T.Radius * 1.7) + 2;
            for (int x = -rad; x <= rad; x++)
                for (int y = -rad; y <= rad; y++)
                    mask.Remove(new CellPos(fc.X + x, fc.Y + y));
        }

        // Smooth: drop lonely water/land specks, then tiny ponds.
        for (int pass = 0; pass < 2; pass++)
        {
            var next = new HashSet<CellPos>(mask);
            foreach (var c in g.AllCells())
            {
                int wn = 0;
                for (int x = -1; x <= 1; x++)
                    for (int y = -1; y <= 1; y++)
                        if ((x != 0 || y != 0) && mask.Contains(new CellPos(c.X + x, c.Y + y))) wn++;
                if (mask.Contains(c) && wn <= 3) next.Remove(c);
                else if (!mask.Contains(c) && wn >= 6) next.Add(c);
            }
            mask = next;
        }
        foreach (var s in map.StartPositions)
            foreach (var c in g.AllCells().Where(c => Dist(c, s) < 11)) mask.Remove(c);

        var seen = new HashSet<CellPos>();
        foreach (var c in mask.ToList())
        {
            if (seen.Contains(c)) continue;
            var body = new List<CellPos>();
            var q = new Queue<CellPos>();
            q.Enqueue(c); seen.Add(c);
            while (q.Count > 0)
            {
                var p = q.Dequeue(); body.Add(p);
                foreach (var nb in new[] { new CellPos(p.X + 1, p.Y), new CellPos(p.X - 1, p.Y), new CellPos(p.X, p.Y + 1), new CellPos(p.X, p.Y - 1) })
                    if (mask.Contains(nb) && seen.Add(nb)) q.Enqueue(nb);
            }
            if (body.Count < 12) foreach (var p in body) mask.Remove(p);
        }
        return mask;
    }

    /// <summary>
    /// The rivers of one map. The seed picks a layout (spokes, pinwheel, moat around the middle, inlets from the edge,
    /// or a wheel: moat plus spokes), then bends, branches, crossings and the middle. Every player's sector gets the same
    /// rivers, rotated, so the map stays fair.
    /// </summary>
    private sealed class RiverStyle
    {
        public enum RiverLayout { Spokes, Pinwheel, Moat, Inlets, Wheel }

        private readonly record struct River(double Offset, double Start, double End, double Amp, double Freq, double Phase, double Width, double Drift, double Twist);

        private readonly List<River> _rivers = new();
        private double[] _fords = Array.Empty<double>();
        private double _lake, _island;
        // moat: radius, wobble, crossings (sector fractions)
        private double _moat, _moatAmp, _moatPhase, _moatWidth = 1;
        private int _moatWaves;
        private double[] _moatCrossings = Array.Empty<double>();

        public RiverLayout Layout { get; private set; }
        public double MinHalfWidth { get; set; }

        public static RiverStyle Make(Random rng, int players)
        {
            var st = new RiverStyle();
            double roll = rng.NextDouble();
            st.Layout = roll < 0.1 ? RiverLayout.Spokes : roll < 0.35 ? RiverLayout.Pinwheel : roll < 0.55 ? RiverLayout.Moat
                      : roll < 0.8 ? RiverLayout.Inlets : RiverLayout.Wheel;

            River Spoke(double offset, double start, double end) => new(offset, start, end,
                Amp: rng.NextDouble() * 0.06, Freq: 0.8 + rng.NextDouble() * 2.2, Phase: rng.NextDouble() * Math.PI * 2,
                Width: 0.8 + rng.NextDouble() * 0.45, Drift: 0, Twist: 0);

            if (st.Layout is RiverLayout.Moat or RiverLayout.Wheel)
            {
                st._moat = 0.3 + rng.NextDouble() * 0.18;
                st._moatAmp = rng.NextDouble() * 0.05;
                st._moatWaves = 1 + rng.Next(0, 2);
                st._moatPhase = rng.NextDouble() * Math.PI * 2;
                st._moatWidth = 0.9 + rng.NextDouble() * 0.4;
                double c1 = rng.NextDouble();
                st._moatCrossings = players <= 4 && rng.NextDouble() < 0.4 ? new[] { c1, (c1 + 0.5) % 1 } : new[] { c1 };
            }

            switch (st.Layout)
            {
                case RiverLayout.Spokes:
                case RiverLayout.Pinwheel:
                {
                    double centre = rng.NextDouble();
                    st._lake = centre < 0.45 ? 0 : 0.11 + rng.NextDouble() * 0.12;
                    st._island = st._lake > 0.15 && rng.NextDouble() < 0.5 ? st._lake * (0.35 + rng.NextDouble() * 0.25) : 0;
                    double start = st._lake > 0 ? st._lake * 0.8 : 0.12 + rng.NextDouble() * 0.2;
                    double ford1 = 0.4 + rng.NextDouble() * 0.35;
                    st._fords = rng.NextDouble() < 0.35 ? new[] { ford1, ford1 < 0.58 ? ford1 + 0.3 : ford1 - 0.25 } : new[] { ford1 };
                    int count = players <= 4 && rng.NextDouble() < 0.4 ? 2 : 1;
                    double twist = st.Layout == RiverLayout.Pinwheel ? (rng.NextDouble() < 0.5 ? -1 : 1) * (0.7 + rng.NextDouble() * 0.7) : 0;
                    for (int k = 0; k < count; k++)
                    {
                        double offset = count == 1 ? 0.5 + (rng.NextDouble() - 0.5) * 0.3 : (k == 0 ? 0.28 : 0.72) + (rng.NextDouble() - 0.5) * 0.1;
                        var main = Spoke(offset, k == 0 ? start : 0.2 + rng.NextDouble() * 0.15, 9) with { Twist = twist };
                        st._rivers.Add(main);
                        if (rng.NextDouble() < 0.45)
                            st._rivers.Add(main with
                            {
                                Start = Math.Max(main.Start + 0.1, 0.35 + rng.NextDouble() * 0.3), Width = main.Width * 0.65, Phase = main.Phase + 1.3,
                                Drift = (rng.NextDouble() < 0.5 ? -1 : 1) * (0.25 + rng.NextDouble() * 0.2),
                            });
                    }
                    break;
                }
                case RiverLayout.Inlets:
                {
                    // rivers come in from the map edge and stop in the countryside: the middle stays dry
                    int count = players <= 4 ? 1 + rng.Next(0, 2) : 1;
                    double twist = rng.NextDouble() < 0.5 ? 0 : (rng.NextDouble() < 0.5 ? -1 : 1) * (0.4 + rng.NextDouble() * 0.6);
                    for (int k = 0; k < count; k++)
                    {
                        double offset = count == 1 ? 0.5 + (rng.NextDouble() - 0.5) * 0.3 : (k == 0 ? 0.3 : 0.7) + (rng.NextDouble() - 0.5) * 0.1;
                        st._rivers.Add(Spoke(offset, 0.42 + rng.NextDouble() * 0.25, 9) with { Twist = twist, Width = 1.0 + rng.NextDouble() * 0.5 });
                    }
                    break;
                }
                case RiverLayout.Wheel:
                {
                    // a moat around the middle with spokes running from it to the edge
                    double twist = rng.NextDouble() < 0.5 ? 0 : (rng.NextDouble() < 0.5 ? -1 : 1) * (0.5 + rng.NextDouble() * 0.6);
                    double ford = st._moat + 0.15 + rng.NextDouble() * 0.3;
                    st._fords = new[] { ford };
                    var spoke = Spoke(0.5 + (rng.NextDouble() - 0.5) * 0.3, st._moat, 9) with { Twist = twist };
                    st._rivers.Add(spoke);
                    st._moatCrossings = new[] { (spoke.Offset + 0.5) % 1 }; // half-way between two spokes, so it really crosses
                    break;
                }
                case RiverLayout.Moat:
                {
                    // just the moat, sometimes with short inlets from the edge
                    if (rng.NextDouble() < 0.5)
                        st._rivers.Add(Spoke(0.5 + (rng.NextDouble() - 0.5) * 0.3, 0.6 + rng.NextDouble() * 0.2, 9));
                    break;
                }
            }
            return st;
        }

        /// <summary>Moves the moat (and the spokes that start at it) to the radius with the most room between ore fields.</summary>
        public void FitMoat(List<(double R, double Rad)> fields)
        {
            if (_moat <= 0) return;
            double wanted = _moat, best = wanted, bestScore = double.MinValue;
            for (double r = 0.18; r <= 0.6; r += 0.01)
            {
                double room = fields.Count == 0 ? 1 : fields.Min(f => Math.Abs(f.R - r) - f.Rad);
                double score = Math.Min(room, 0.1) - Math.Abs(r - wanted) * 0.03; // enough room first, then close to the seed's choice
                if (score > bestScore) { bestScore = score; best = r; }
            }
            for (int i = 0; i < _rivers.Count; i++)
                if (Math.Abs(_rivers[i].Start - _moat) < 1e-9) _rivers[i] = _rivers[i] with { Start = best };
            for (int i = 0; i < _fords.Length; i++) _fords[i] += best - _moat;
            _moat = best;
        }

        private double HalfWidth(double nz, double amt, double scale) =>
            Math.Max(MinHalfWidth * Math.Min(1, scale), (0.04 + amt * 0.05) * (0.75 + nz * 0.5) * scale);

        private static double Wrap(double da, double sector) => da - sector * Math.Round(da / sector);

        public bool IsWater(double r, double a, double sector, double nz, double amt)
        {
            if (_lake > 0 && r < _lake + (nz - 0.5) * 0.06) return r >= _island + (nz - 0.5) * 0.04;

            if (_moat > 0)
            {
                double ring = _moat + _moatAmp * Math.Sin(_moatWaves * Math.PI * 2 * a / sector + _moatPhase);
                if (Math.Abs(r - ring) < HalfWidth(nz, amt, _moatWidth))
                {
                    // a crossing is a few cells wide, never more than a slice of the ring
                    bool crossing = _moatCrossings.Any(c => Math.Abs(Wrap(a - c * sector, sector)) < Math.Min(0.034 / Math.Max(r, 0.05), sector * 0.1));
                    if (!crossing) return true;
                }
            }

            foreach (var f in _fords) if (Math.Abs(r - f) < 0.035) return false; // land crossings
            foreach (var rv in _rivers)
            {
                if (r < rv.Start || r > rv.End) continue;
                double drift = rv.Drift * (r - rv.Start) / Math.Max(r, 0.15);              // a branch leaving its river
                double bend = rv.Amp * Math.Sin(rv.Freq * r * Math.PI * 2 + rv.Phase) / Math.Max(r, 0.2);
                double twist = rv.Twist * (r - rv.Start);                                     // pinwheel arms
                double centre = sector * (rv.Offset + drift + twist) + bend;
                if (Math.Abs(Wrap(a - centre, sector)) * r < HalfWidth(nz, amt, rv.Width)) return true;
            }
            return false;
        }
    }

    private static double IslandScore(double u, double v, double r, double nz, (double U, double V)[] bases, double amt, bool linked)
    {
        double best = 0;
        foreach (var (bu, bv) in bases)
        {
            double d = Math.Sqrt((u - bu) * (u - bu) + (v - bv) * (v - bv));
            best = Math.Max(best, Math.Exp(-d * d / 0.045));
            if (linked)
            {
                // land bridge from the island towards the centre
                double len = Math.Sqrt(bu * bu + bv * bv);
                double t = Math.Clamp((u * bu + v * bv) / (len * len), 0, 1);
                double px = bu * t - u, py = bv * t - v;
                if (Math.Sqrt(px * px + py * py) < 0.04) best = Math.Max(best, 0.9);
            }
        }
        best = Math.Max(best, Math.Exp(-r * r / 0.025) * 0.9); // centre island
        return best + (nz - 0.5) * 0.35 + (0.5 - amt) * 0.25;
    }

    private static CellPos ToCell(MapGeometry g, double sx, double sy) =>
        g.FromScreen((int)Math.Round(sx * 2), (int)Math.Round(sy * 2));

    private static FieldTemplate NewTemplate(Random rng, double angle, double dist, double radius, bool gems)
    {
        // a few random harmonics make each field an irregular blob instead of a circle
        var amp = new double[4];
        var phase = new double[4];
        for (int k = 0; k < 4; k++)
        {
            amp[k] = rng.NextDouble() * (k == 0 ? 0.28 : 0.14);
            phase[k] = rng.NextDouble() * Math.PI * 2;
        }
        return new FieldTemplate(angle, dist, radius, gems, amp, phase);
    }

    private static void PaintBlob(YrMap map, double sx, double sy, FieldTemplate t, double rotation, Random rng, HashSet<CellPos>? water = null)
    {
        var g = map.Geometry;
        double maxR = t.Radius * 1.6;
        int dx0 = (int)Math.Floor((sx - maxR) * 2), dx1 = (int)Math.Ceiling((sx + maxR) * 2);
        int dy0 = (int)Math.Floor((sy - maxR) * 2), dy1 = (int)Math.Ceiling((sy + maxR) * 2);

        for (int dy = dy0; dy <= dy1; dy++)
        for (int dx = dx0; dx <= dx1; dx++)
        {
            if (((dx + dy) & 1) != 0) continue;
            double px = dx / 2.0 - sx, py = dy / 2.0 - sy;
            double dist = Math.Sqrt(px * px + py * py);
            double phi = Math.Atan2(py, px) - rotation;
            double r = t.Radius;
            for (int k = 0; k < 4; k++) r *= 1 + t.Amp[k] * Math.Cos((k + 2) * phi + t.Phase[k]);
            if (dist > r) continue;

            var c = g.FromScreen(dx, dy);
            if (!g.IsPlayable(c, margin: 2) || water?.Contains(c) == true) continue;
            if (map.StartPositions.Any(s => Math.Abs(s.X - c.X) + Math.Abs(s.Y - c.Y) < 6)) continue;

            byte type = t.Gems ? (byte)rng.Next(GemFirst, GemLast + 1) : (byte)rng.Next(OreFirst, OreLast + 1);
            byte density = (byte)Math.Clamp(11 - (int)Math.Round(dist / Math.Max(r, 0.5) * 7), 4, 11);
            map.SetOverlay(c, type, density);
        }
    }

    /// <summary>
    /// Plateaus (closed cliff loops with the ground inside raised one cliff, plus a ramp) and gentle hills,
    /// the same for every player (rotated). A feature that does not fit for every player is left out for all.
    /// </summary>
    private static void AddHighGround(YrMap map, FlatMapOptions o, Random rng, (double X, double Y)[] bases, double[] baseAngles,
        double cx, double cy, double rx, double ry, HashSet<CellPos> water, List<string> log)
    {
        var g = map.Geometry;
        var hf = new HeightField(o.Tiles!);
        var cliffs = o.Cliffs + o.Mountains > 0 ? Cliffs.CliffBuilder.For(o.Tiles!, o.Theater) : null;
        if (o.Cliffs + o.Mountains > 0 && cliffs is null) log.Add("No cliffs in this climate (hills only).");
        if (!hf.Available) return;

        // cells near water, ore or a base never change height
        var blocked = new HashSet<CellPos>();
        foreach (var c in g.AllCells())
        {
            bool bad = water.Contains(c) || map.Overlay[c.OverlayIndex] != YrMap.NoOverlay || hf.CellOf(map, c) is { TerrainType: 9 or 10 };
            if (!bad) continue;
            for (int dx = -2; dx <= 2; dx++)
                for (int dy = -2; dy <= 2; dy++) blocked.Add(new CellPos(c.X + dx, c.Y + dy));
        }
        bool FlatGround(CellPos c) => hf.CellOf(map, c) is { RampType: 0 } tc && tc.TerrainType != 15 && map.Tiles[c].Level == 0;
        bool Free(CellPos c, int baseGap) => g.IsPlayable(c, 3) && !blocked.Contains(c) && FlatGround(c) &&
                                             map.StartPositions.All(s => Math.Abs(s.X - c.X) + Math.Abs(s.Y - c.Y) > baseGap);
        Dictionary<CellPos, IsoTile> Snapshot() => new(map.Tiles);
        void Restore(Dictionary<CellPos, IsoTile> snap) { foreach (var (c, t) in snap) map.Tiles[c] = t; }
        double Rx(double a, double d) => Math.Cos(a) * d;

        // screen position of a cell (same units as the base ring)
        var playable = g.AllCells().Where(c => g.IsPlayable(c, 3)).Select(c => (C: c, P: (g.ToScreen(c).Dx / 2.0, g.ToScreen(c).Dy / 2.0))).ToList();
        bool AreaFree(double px, double py, double radius, int baseGap) =>
            playable.Where(t => (t.P.Item1 - px) * (t.P.Item1 - px) + (t.P.Item2 - py) * (t.P.Item2 - py) <= radius * radius)
                    .All(t => Free(t.C, baseGap)) &&
            g.IsPlayable(ToCell(g, px, py), (int)radius + 3);

        bool FreeAt(CellPos c, int baseGap, int level) => g.IsPlayable(c, 3) && !blocked.Contains(c) &&
            hf.CellOf(map, c) is { RampType: 0 } tc && tc.TerrainType != 15 && map.Tiles[c].Level == level &&
            map.StartPositions.All(s => Math.Abs(s.X - c.X) + Math.Abs(s.Y - c.Y) > baseGap);

        // ---- plateaus (1 tier) and mountains (2 tiers) ----
        int plateaus = 0, mesas = 0, mountains = 0;
        void Features(int count, int tiers)
        {
            if (cliffs is null) return;
            for (int k = 0; k < count; k++)
                for (int attempt = 0; attempt < 60; attempt++)
                {
                    double ringT = 0.30 + rng.NextDouble() * 0.45, shift = (rng.NextDouble() - 0.5) * 1.6;
                    double size = (tiers == 2 ? 9.5 : 4.5) + rng.NextDouble() * 3 - attempt * 0.04;
                    int n = 7 + rng.Next(0, 3);
                    var radii = Enumerable.Range(0, n).Select(_ => size * (0.75 + rng.NextDouble() * 0.5)).ToArray();
                    double spin = rng.NextDouble() * Math.PI * 2;
                    int seed = rng.Next();
                    var spots = Enumerable.Range(0, o.Players).Select(i =>
                    {
                        double a = baseAngles[i] + Math.PI / o.Players * (1 + shift);
                        return (X: cx + Math.Cos(a) * rx * ringT, Y: cy + Math.Sin(a) * ry * ringT);
                    }).ToList();
                    if (!spots.All(sp => AreaFree(sp.X, sp.Y, radii.Max() + 1.5, 11))) continue;

                    List<CellPos> Outline(int i, double scale)
                    {
                        var outline = new List<CellPos>();
                        for (int v = 0; v < n; v++)
                        {
                            double va = spin + baseAngles[i] + v * Math.PI * 2 / n;
                            var c = ToCell(g, spots[i].X + Rx(va, radii[v] * scale), spots[i].Y + Math.Sin(va) * radii[v] * scale * 0.75);
                            if (outline.Count == 0 || outline[^1] != c) outline.Add(c);
                        }
                        return outline;
                    }

                    var snap = Snapshot();
                    // pass 0: with ramps (if wanted); pass 1: the same cliffs without ramps, when a ramp didn't fit for someone
                    int result = -1; // -1 failed, 0 with ramps, 1 without
                    for (int pass = o.Ramps ? 0 : 1; pass < 2 && result < 0; pass++)
                    {
                        bool ok = true;
                        for (int i = 0; i < o.Players && ok; i++)
                        {
                            var lower = Outline(i, 1.0);
                            var inside = lower.Count >= 3 ? cliffs.Raise(map, lower, seed + i, c => FreeAt(c, 12, 0)) : null;
                            if (inside is null) { ok = false; DebugLog?.Invoke($"tier1 {k}.{attempt} p{i}: no loop"); break; }
                            var lowerCliff = cliffs.LastCliffCells;
                            if (pass == 0 && !cliffs.AddRamp(map, inside, hf, seed + i, c => FreeAt(c, 10, 0) || lowerCliff.Contains(c)))
                            { ok = false; DebugLog?.Invoke($"tier1 {k}.{attempt} p{i}: no ramp"); break; }
                            if (tiers < 2) continue;
                            // the upper tier: a smaller loop on the plateau, kept 2 cells from the lower cliff
                            var top = inside.Where(c => map.Tiles[c].Level == Cliffs.CliffBuilder.CliffHeight &&
                                Enumerable.Range(-1, 3).All(dx => Enumerable.Range(-1, 3).All(dy => !lowerCliff.Contains(new CellPos(c.X + dx, c.Y + dy))))).ToHashSet();
                            var upper = Outline(i, 0.45);
                            var inside2 = upper.Count >= 3 ? cliffs.Raise(map, upper, seed + 77 + i, c => top.Contains(c)) : null;
                            if (inside2 is null) { ok = false; DebugLog?.Invoke($"tier2 {k}.{attempt} p{i}: no loop (top {top.Count}/{inside.Count}, vertices on top {upper.Count(top.Contains)}/{upper.Count}, levels {string.Join(",", upper.Select(c => map.Tiles[c].Level))})"); break; }
                            var upperCliff = cliffs.LastCliffCells;
                            if (pass == 0 && !cliffs.AddRamp(map, inside2, hf, seed + 77 + i, c => top.Contains(c) || upperCliff.Contains(c)))
                            { ok = false; DebugLog?.Invoke($"tier2 {k}.{attempt} p{i}: no ramp"); break; }
                        }
                        if (ok) result = pass;
                        else
                        {
                            Restore(snap);
                            if (pass == 0 && o.Ramps) continue; // try the same spot as sheer cliffs
                        }
                    }
                    if (result < 0) { Restore(snap); continue; }
                    if (tiers == 2) mountains++;
                    else if (result == 0) plateaus++;
                    else mesas++;
                    break;
                }
        }
        Features(o.Mountains, 2);
        Features(o.Cliffs * 2 - 1 + (o.Cliffs > 0 ? rng.Next(0, 2) : 1), 1);

        // ---- hills ----
        int hills = 0;
        for (int k = 0; k < o.Hills * 2 + rng.Next(0, 2); k++)
        {
            for (int attempt = 0; attempt < 40; attempt++)
            {
                double ringT = 0.20 + rng.NextDouble() * 0.60, shift = (rng.NextDouble() - 0.5) * 1.9;
                int top = 1 + rng.Next(0, 3);
                double r = 1.5 + rng.NextDouble() * 2.5;
                var spots = Enumerable.Range(0, o.Players).Select(i =>
                {
                    double a = baseAngles[i] + Math.PI / o.Players * (1 + shift);
                    return (X: cx + Math.Cos(a) * rx * ringT, Y: cy + Math.Sin(a) * ry * ringT);
                }).ToList();
                if (!spots.All(sp => AreaFree(sp.X, sp.Y, r + top + 1.5, 9))) continue;
                for (int i = 0; i < o.Players; i++)
                {
                    var centre = ToCell(g, spots[i].X, spots[i].Y);
                    var corners = new Dictionary<(int X, int Y), int>();
                    for (int dx = -(int)r; dx <= (int)r + 1; dx++)
                        for (int dy = -(int)r; dy <= (int)r + 1; dy++)
                            if (dx * dx + dy * dy <= r * r) corners[(centre.X + dx, centre.Y + dy)] = top;
                    hf.Raise(map, corners, c => Free(c, 0));
                }
                hills++;
                break;
            }
        }

        if (mountains > 0) log.Add($"{mountains * o.Players} mountains{(o.Ramps ? "" : " (no ramps)")}.");
        if (plateaus > 0) log.Add($"{plateaus * o.Players} plateaus with ramps.");
        if (mesas > 0) log.Add($"{mesas * o.Players} plateaus{(o.Ramps ? " (no room for a ramp)" : "")}.");
        if (hills > 0) log.Add($"{hills * o.Players} hills.");
    }

    private static void ScatterTrees(YrMap map, FlatMapOptions o, Random rng, Func<CellPos, bool> land, HashSet<CellPos> occupied)
    {
        var g = map.Geometry;
        var cells = g.AllCells().Where(land).ToList();
        if (cells.Count == 0) return;
        int clusters = (int)Math.Round(cells.Count / 1000.0 * o.TreeClusters);

        bool Free(CellPos c) => land(c) && map.StartPositions.All(s => Math.Abs(s.X - c.X) + Math.Abs(s.Y - c.Y) > 9);

        for (int i = 0; i < clusters; i++)
        {
            var centre = cells[rng.Next(cells.Count)];
            int count = rng.Next(3, 9);
            for (int k = 0; k < count * 3 && count > 0; k++)
            {
                var c = new CellPos(centre.X + rng.Next(-3, 4), centre.Y + rng.Next(-3, 4));
                if (!Free(c)) continue;
                map.Objects.Add(new MapObject(ObjectKind.Terrain, o.TreeTypes[rng.Next(o.TreeTypes.Count)], c));
                occupied.Add(c);
                count--;
            }
        }
    }
}
