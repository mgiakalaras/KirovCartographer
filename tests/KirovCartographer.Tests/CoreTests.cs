using KirovCartographer.Core.Analysis;
using KirovCartographer.Core.Codecs;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Mods;

namespace KirovCartographer.Tests;

/// <summary>Tests that need nothing but the code itself.</summary>
public static class CoreTests
{
    [Test]
    public static void Format80_RoundTrips()
    {
        var rng = new Random(5);
        foreach (int size in new[] { 0, 1, 7, 300, 8192 })
        {
            var data = new byte[size];
            for (int i = 0; i < size; i++) data[i] = (byte)(i % 37 < 20 ? 0 : rng.Next(256)); // runs and noise
            var packed = Format80Encoder.Encode(data);
            var back = new byte[size];
            Format80Decoder.Decode(packed, back);
            Assert.True(back.AsSpan().SequenceEqual(data), $"Format80 changed {size} bytes");
        }
    }

    [Test]
    public static void Lzo_RoundTrips()
    {
        var rng = new Random(9);
        var data = new byte[5000];
        rng.NextBytes(data);
        var packed = Lzo1xLiteralEncoder.Encode(data);
        var back = new byte[data.Length];
        Lzo1xDecoder.Decode(packed, back);
        Assert.True(back.AsSpan().SequenceEqual(data), "LZO changed the data");
    }

    [Test]
    public static void GeneratedMap_SurvivesSaveAndLoad()
    {
        var map = FlatMapGenerator.Generate(new FlatMapOptions { Seed = 42, Players = 4, Width = 80, Height = 80 });
        var text = MapWriter.Write(map);
        var back = MapReader.Read(text);
        Assert.Equal(map.StartPositions.Count, back.StartPositions.Count, "start positions");
        Assert.True(map.StartPositions.SequenceEqual(back.StartPositions), "start cells changed");
        Assert.True(map.Overlay.AsSpan().SequenceEqual(back.Overlay), "overlay changed");
        Assert.True(map.OverlayData.AsSpan().SequenceEqual(back.OverlayData), "overlay data changed");
        Assert.Equal(map.Objects.Count, back.Objects.Count, "objects");
        Assert.Equal(text, MapWriter.Write(back), "second save");
    }

    [Test]
    public static void SameSeed_SameMap()
    {
        var a = MapWriter.Write(FlatMapGenerator.Generate(new FlatMapOptions { Seed = 7, Players = 3 }));
        var b = MapWriter.Write(FlatMapGenerator.Generate(new FlatMapOptions { Seed = 7, Players = 3 }));
        Assert.Equal(a, b, "two maps from seed 7");
    }

    [Test]
    public static void MapCode_DefaultsAreShort()
    {
        var code = (MapRecipe.Default with { Seed = 302189 }).ToCode();
        Assert.Equal("KC1-4P-TEM-302189", code, "default code");
        Assert.True(MapRecipe.TryParse(code, out var r, out _), "parse default code");
        Assert.Equal(MapRecipe.Default with { Seed = 302189 }, r, "recipe");
    }

    [Test]
    public static void MapCode_RoundTripsEverySetting()
    {
        var r = GameModes.Apply(MapRecipe.Default with
        {
            Players = 6, Theater = Theater.Snow, Seed = 123456, Width = 150, Height = 120, Mountains = 2, Roads = 3,
            Nukes = 3, DayNightCycle = true, CycleMinutes = 12, Tournament = true, Dinosaurs = true,
        }, GameMode.SurviveTheStorms);
        var code = r.ToCode();
        Assert.True(MapRecipe.TryParse(code, out var back, out var err), "parse: " + err);
        Assert.Equal(r, back, "recipe after the round trip");
        Assert.True(MapRecipe.TryParse(code.ToLowerInvariant().Replace('0', 'o'), out back, out _) && back == r, "lower case and O for 0 are forgiven");
    }

    [Test]
    public static void MapCode_CatchesTypos()
    {
        var code = (MapRecipe.Default with { Seed = 5, Mountains = 2 }).ToCode();
        var typo = code[..^1] + (code[^1] == 'A' ? 'B' : 'A');
        Assert.True(!MapRecipe.TryParse(typo, out _, out _), "a changed character must be caught");
        Assert.True(!MapRecipe.TryParse("hello", out _, out _), "not a code");
        Assert.True(!MapRecipe.TryParse("KC9-4P-TEM-1", out _, out var err) && err.Contains("version"), "other version");
    }

    [Test]
    public static void GameModes_WriteTheirRules()
    {
        var map = new YrMap(50, 50, Theater.Temperate);
        new MapMods { Mode = GameMode.NoSuperweapons }.ApplyTo(map);
        foreach (var id in new[] { "NAMISL", "GAWEAT", "NAIRON", "GACSPH", "YAGNTC", "YAPPET" })
            Assert.Equal("-1", map.RuleOverrides[id]["TechLevel"], id);
        new MapMods { Mode = GameMode.InfantryOnly }.ApplyTo(map);
        Assert.True(map.RuleOverrides.ContainsKey("GAWEAP") && !map.RuleOverrides.ContainsKey("NAMISL"), "infantry-only rules replace the old ones");
    }

    [Test]
    public static void Passability_MeasuresWalkingDistance()
    {
        var map = new YrMap(60, 60, Theater.Temperate);
        var pass = new Passability(map, new MapContext());
        var a = map.Geometry.AtFraction(0.5, 0.5);
        var d = pass.DistancesFrom(new[] { a });
        Assert.Equal(50, d[new CellPos(a.X + 5, a.Y).OverlayIndex], "5 straight steps");
        Assert.Equal(28, d[new CellPos(a.X + 2, a.Y + 2).OverlayIndex], "2 diagonal steps");

        // a wall of buildings forces a detour
        for (int y = a.Y - 10; y <= a.Y + 10; y++) map.Objects.Add(new MapObject(ObjectKind.Structure, "WALL", new CellPos(a.X + 2, y)));
        pass = new Passability(map, new MapContext());
        d = pass.DistancesFrom(new[] { a });
        Assert.True(d[new CellPos(a.X + 4, a.Y).OverlayIndex] > 100, "detour around the wall");
    }

    [Test]
    public static void Balance_GeneratedMapsAreFair()
    {
        int fair = 0;
        for (int seed = 1; seed <= 8; seed++)
        {
            var map = FlatMapGenerator.Generate(new FlatMapOptions { Seed = seed, Players = 4, Width = 96, Height = 96 });
            var r = BalanceReport.Analyze(map, new MapContext());
            Assert.Equal(4, r.Players.Count, "players");
            if (r.Fair) fair++;
        }
        Assert.True(fair >= 7, $"only {fair} of 8 rotated layouts were fair");
    }

    [Test]
    public static void Balance_SeesAnUnfairMap()
    {
        var map = FlatMapGenerator.Generate(new FlatMapOptions { Seed = 3, Players = 2, Width = 80, Height = 80 });
        // give player 1 a big extra ore field next to the base
        var s = map.StartPositions[0];
        for (int dx = 4; dx < 10; dx++)
            for (int dy = -3; dy <= 3; dy++)
                map.SetOverlay(new CellPos(s.X + dx, s.Y + dy), FlatMapGenerator.OreFirst, 11);
        var r = BalanceReport.Analyze(map, new MapContext());
        Assert.True(!r.Fair, "extra ore for one player must be unfair");
        Assert.True(r.Metrics.Any(m => !m.Pass && m.Name.Contains("Ore")), "the ore line is the one that fails");
    }

    [Test]
    public static void Checker_FindsCommonProblems()
    {
        var map = FlatMapGenerator.Generate(new FlatMapOptions { Seed = 4, Players = 2, Width = 80, Height = 80 });
        var s = map.StartPositions[0];
        map.Objects.Add(new MapObject(ObjectKind.Structure, "CAHOSP", new CellPos(s.X + 8, s.Y)) { FootprintW = 3, FootprintH = 3 });
        map.Objects.Add(new MapObject(ObjectKind.Structure, "CAOILD", new CellPos(s.X + 9, s.Y + 1)) { FootprintW = 2, FootprintH = 2 });
        map.StartPositions.Add(new CellPos(s.X + 3, s.Y + 3));
        var issues = MapChecker.Check(map, new MapContext());
        Assert.True(issues.Any(i => i.Message.Contains("overlaps")), "overlapping buildings");
        Assert.True(issues.Any(i => i.Message.Contains("apart")), "starts too close");
    }

    [Test]
    public static void Tournament_ReturnsTheSeedItUsed()
    {
        var o = new FlatMapOptions { Seed = 11, Players = 4, Width = 96, Height = 96 };
        var map = Tournament.Generate(o, 0.10, 10, out var report, out _, out _);
        var again = FlatMapGenerator.Generate(new FlatMapOptions { Seed = o.Seed, Players = 4, Width = 96, Height = 96 });
        Assert.Equal(MapWriter.Write(map), MapWriter.Write(again), "the reported seed re-creates the map");
        Assert.True(report.Fair, "tournament map is fair");
    }
}
