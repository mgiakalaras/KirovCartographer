using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Mods;

/// <summary>Ready-made party modes. Each sets generator, mod and event options; some add rules to the map file.</summary>
public enum GameMode
{
    Standard,
    CrateMadness,
    NavalWar,
    KingOfTheHill,
    SurviveTheStorms,
    NightOps,
    NoSuperweapons,
    InfantryOnly,
    GoldRush,
    ScorchedEarth,
}

public sealed record GameModeInfo(GameMode Mode, string Name, string Description);

public static class GameModes
{
    public static readonly GameModeInfo[] All =
    {
        new(GameMode.Standard, "Standard", "Your own settings, no extra rules."),
        new(GameMode.CrateMadness, "Crate madness", "80+ crates that respawn fast, plus supply drops. Turn Crates on in the lobby."),
        new(GameMode.NavalWar, "Naval war", "Every base on its own island with no bridges: win the sea or lose."),
        new(GameMode.KingOfTheHill, "King of the Hill", "Plateaus, a rich gem field in the centre and three tech buildings per player to fight over."),
        new(GameMode.SurviveTheStorms, "Survive the storms", "Lightning storms, electric storms and nuclear strikes hit the map at random (away from the bases)."),
        new(GameMode.NightOps, "Night ops", "A dark night map: you see little beyond your own lights."),
        new(GameMode.NoSuperweapons, "No superweapons", "Nuclear Missile, Weather Control, Iron Curtain, Chronosphere, Genetic Mutator and Psychic Dominator can't be built."),
        new(GameMode.InfantryOnly, "Infantry only", "No War Factories, Naval Shipyards or air force buildings: infantry wars."),
        new(GameMode.GoldRush, "Gold rush", "Ore regrows fast, with ore mines in every field and gems in the centre."),
        new(GameMode.ScorchedEarth, "Scorched earth", "Ore never regrows (MegaWealth style): fight for the oil derricks and tech buildings."),
    };

    public static GameModeInfo Info(GameMode m) => All.First(i => i.Mode == m);

    /// <summary>The recipe with this mode's options set. Basics (size, players, climate, seed) are kept.</summary>
    public static MapRecipe Apply(MapRecipe r, GameMode mode)
    {
        r = r with { Mode = mode };
        return mode switch
        {
            GameMode.CrateMadness => r with { Crates = CrateMode.CrateMadness, SupplyDrops = 6 },
            GameMode.NavalWar => r with { Water = WaterMode.Islands, WaterAmount = 7, Bridges = 0, Boats = true },
            GameMode.KingOfTheHill => r with { Cliffs = 2, Ramps = true, CenterGems = true, TechPerPlayer = 3 },
            GameMode.SurviveTheStorms => r with { LightningStorms = 4, ElectricStorms = 2, LightningBolts = 4, Nukes = 2, AvoidBases = true, EarliestMinute = 5, LatestMinute = 40 },
            GameMode.NightOps => r with { Time = TimeOfDay.DarkNight, DayNightCycle = false },
            GameMode.GoldRush => r with { Ore = OreMode.FastRegrowth, OreMines = true, CenterGems = true },
            GameMode.ScorchedEarth => r with { Ore = OreMode.NoRegrowth, OreMines = false, TechPerPlayer = 3 },
            _ => r,
        };
    }

    private static readonly string[] Superweapons = { "NAMISL", "GAWEAT", "NAIRON", "GACSPH", "YAGNTC", "YAPPET" };
    private static readonly string[] Factories = { "GAWEAP", "NAWEAP", "YAWEAP", "GAYARD", "NAYARD", "YAYARD", "GAAIRC", "AMRADR" };

    /// <summary>Rules a mode writes into the map file (TechLevel=-1 takes a building off every sidebar).</summary>
    public static void ApplyRules(YrMap map, GameMode mode)
    {
        var ids = mode switch
        {
            GameMode.NoSuperweapons => Superweapons,
            GameMode.InfantryOnly => Factories,
            _ => Array.Empty<string>(),
        };
        foreach (var id in ids) map.SetRule(id, "TechLevel", "-1");
    }
}
