using KirovCartographer.Core.Analysis;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Maps;

namespace KirovCartographer.Tests;

/// <summary>Tests that read the game's own files (set KC_GAME_DIR to the Red Alert 2 folder).</summary>
public static class GameTests
{
    private static FlatMapOptions Full(Theater t, int seed)
    {
        var gfx = GameData.Graphics(t);
        var o = new FlatMapOptions
        {
            Theater = t, Seed = seed, Players = 4, Width = 100, Height = 100, Tiles = gfx,
            Water = (WaterMode)(seed % 5), Cliffs = 1, Hills = 1, Mountains = seed % 2, Bridges = 1, Roads = 1,
        };
        o.TreeTypes = GameData.Catalog.TreesFor(t).Select(a => a.Id).ToList();
        GeneratorAssets.Fill(o, GameData.Catalog, gfx, true, true, false, true);
        return o;
    }

    [Test(NeedsGame = true)]
    public static void EveryClimate_GeneratesAndSaves()
    {
        foreach (var t in new[] { Theater.Temperate, Theater.Snow, Theater.Desert, Theater.Urban, Theater.NewUrban, Theater.Lunar })
        {
            var map = FlatMapGenerator.Generate(Full(t, 3), out _);
            var text = MapWriter.Write(map);
            var back = MapReader.Read(text);
            Assert.Equal(text, MapWriter.Write(back), $"{t} map changes when saved again");
            Assert.Equal(4, back.StartPositions.Count, $"{t} starts");
        }
    }

    [Test(NeedsGame = true)]
    public static void GeneratedGround_HasNoGaps()
    {
        for (int seed = 1; seed <= 6; seed++)
        {
            var o = Full(Theater.Temperate, seed);
            var map = FlatMapGenerator.Generate(o, out _);
            int gaps = new HeightField(o.Tiles!).Mismatches(map, map.Geometry.AllCells());
            Assert.Equal(0, gaps, $"slope gaps on seed {seed}");
        }
    }

    [Test(NeedsGame = true)]
    public static void FullMaps_AreMostlyFair()
    {
        int fair = 0;
        for (int seed = 1; seed <= 10; seed++)
        {
            var o = Full(Theater.Temperate, seed);
            var map = FlatMapGenerator.Generate(o, out _);
            if (BalanceReport.Analyze(map, Tournament.ContextFor(o)).Fair) fair++;
        }
        Assert.True(fair >= 7, $"only {fair} of 10 full maps were fair");
    }

    [Test(NeedsGame = true)]
    public static void GameMaps_SurviveSaveAndLoad()
    {
        // Westwood's own maps (official, bonus, campaign); custom CnCNet maps are too many for a quick test
        var maps = MapLibrary.Scan(GameData.Folder!, null, GameData.Fs)
            .Where(e => e.Kind is not (MapSourceKind.Custom or MapSourceKind.Folder or MapSourceKind.Vera)).ToList();
        if (maps.Count == 0) throw new SkipException("no maps found in the game folder");
        int changed = 0;
        foreach (var e in maps)
        {
            string text;
            try { text = e.LoadText(); } catch { continue; }
            var once = MapWriter.Write(MapReader.Read(text));
            if (MapWriter.Write(MapReader.Read(once)) != once) { changed++; Console.WriteLine($"        changed: {e.Display}"); }
        }
        Assert.Equal(0, changed, "game maps that change when saved twice");
    }
}
