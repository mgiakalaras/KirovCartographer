using KirovCartographer.Core.Graphics;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Rules;

namespace KirovCartographer.Core.Generation;

/// <summary>Chooses which game assets the generator may use, per climate, from the player's own game files.</summary>
public static class GeneratorAssets
{
    private static readonly string[] CivilianInfantry = { "CIV1", "CIV2", "CIV3" };
    private static readonly string[] SnowCivilians = { "CIVSF", "CIVSFM", "CIVSTM" };
    private static readonly string[] DesertCivilians = { "CIVA", "CIVB", "CIVC" };
    private static readonly string[] Cars =
        { "CAR", "BUS", "WINI", "PICK", "TRUCKA", "TRUCKB", "COP", "EUROC", "LIMO", "STANG", "SUVB", "SUVW", "TAXI",
          "PTRUCK", "YCAB", "DDBX", "BCAB", "JEEP", "FTRK", "AMBU" };
    private static readonly string[] Ships = { "CRUISE", "TUG" };

    // Buildings that make no sense scattered on a random map.
    private static readonly string[] SkipParts = { "BHUT", "LITE", "LAMP", "FLAG", "BRDG", "BRIDGE", "WALL", "FNC", "INV", "DUMMY", "ZZZ" };

    // Pieces of bigger landmarks (they only look right next to their other pieces), bridge decks,
    // invisible light sources and street props that look like debris on their own.
    private static readonly string[] SkipPrefixes =
    {
        "CASTL05",                                      // Busch Stadium A-H
        "CAWA2",                                        // Pentagon A-D
        "CARUS02", "CARUS08", "CARUS09", "CARUS10", "CARUS11", "CAKRMW", // Kremlin and Gum walls
        "CAMIAM08",                                     // Arizona Memorial deck
        "CASANF04", "CASANF09", "CASANF1",              // Golden Gate Bridge segments (CASANF10-14; 15/16 re-added below)
        "CALA03", "CALA13", "CALA11", "CALA12",         // Hollywood sign and Hollywood Bowl seat halves
        "CAEGYP01", "CAEGYP04", "CAEGYP05", "CAEGYP06", // Great Pyramid quarters
        "CALIT", "CAPOL", "CASTRT01", "CAURB03",        // lights, poles, traffic light, spotlight
        "CABARR", "CASIN03",                            // barricades, road-block signs
    };
    private static readonly string[] KeepAnyway = { "CASANF15", "CASANF16", "CASANF17", "CASANF18" };

    // Regional town styles: ID prefixes of the main buildings, of the small props, and the climates they suit.
    private static readonly (string Name, string[] Buildings, string[] Props, Theater[] Climates)[] Styles =
    {
        ("American farmland", new[] { "CAFARM01", "CAFARM02", "CAFRMA", "CAFRMB", "CABARN", "CATS01", "CAWT01" }, new[] { "CAMISC01", "CAMISC02" },
            new[] { Theater.Temperate, Theater.Snow }),
        ("American small town", new[] { "CAHSE", "CAGAS01", "CAMOV0", "CASWST01", "CAWT01" }, new[] { "CAPARK", "CAURB01", "CAURB02", "CAMISC04", "CASTRT05", "CAMSC01" },
            new[] { Theater.Temperate, Theater.Desert, Theater.Urban, Theater.NewUrban }),
        ("San Francisco", new[] { "CASANF01", "CASANF02", "CASANF03", "CASANF05", "CASANF06", "CASANF07", "CASANF08" }, new[] { "CAURB01", "CAURB02", "CASTRT05" },
            new[] { Theater.Temperate, Theater.Urban, Theater.NewUrban }),
        ("Paris", new[] { "CAPARS", "CAEUR" }, new[] { "CAPARS07", "CAPARK01", "CAPARK04" },
            new[] { Theater.Temperate, Theater.Urban, Theater.NewUrban }),
        ("London", new[] { "CALOND", "CAEUR" }, new[] { "CAURB01", "CAPARK01" },
            new[] { Theater.Temperate, Theater.Urban, Theater.NewUrban }),
        ("European village", new[] { "CAEUR", "CAFRMA", "CAFARM02" }, new[] { "CAPARS07", "CAMISC02" },
            new[] { Theater.Temperate, Theater.Snow }),
        ("Russian town", new[] { "CARUS01", "CARUS03", "CARUS04", "CARUS05", "CARUS06", "CARUS07", "CAEUR" }, new[] { "CAMISC01", "CAMISC03" },
            new[] { Theater.Snow }),
        ("Transylvania", new[] { "CATRAN", "CAEUR" }, Array.Empty<string>(),
            new[] { Theater.Snow, Theater.Temperate }),
        ("Mayan ruins", new[] { "CAMEX" }, Array.Empty<string>(),
            new[] { Theater.Temperate, Theater.Desert }),
        ("Egypt", new[] { "CAEGYP02", "CAEGYP03", "CAMORR" }, new[] { "CAMISC01" },
            new[] { Theater.Desert }),
        ("Morocco", new[] { "CAMORR" }, new[] { "CAMISC01", "CAMISC03" },
            new[] { Theater.Desert }),
        ("Texas", new[] { "CATEXS", "CASWST01", "CAGAS01", "CAHSE" }, new[] { "CAMISC04", "CASTRT05", "CAURB02" },
            new[] { Theater.Desert, Theater.Urban, Theater.NewUrban }),
        ("Los Angeles", new[] { "CALA01", "CALA05", "CALA07", "CALA08", "CALA09", "CALA10", "CALA14", "CALA15" }, new[] { "CAURB01", "CAURB02", "CASTRT05" },
            new[] { Theater.Desert, Theater.Urban, Theater.NewUrban }),
        ("Miami beach", new[] { "CAMIAM" }, new[] { "CAMSC02", "CAMSC03", "CAMSC04", "CAMSC05", "CAMSC01" },
            new[] { Theater.Temperate, Theater.Desert, Theater.Urban, Theater.NewUrban }),
        ("New York", new[] { "CANEWY", "CANWY" }, new[] { "CAURB01", "CAURB02", "CAMISC04", "CASTRT05" },
            new[] { Theater.Urban, Theater.NewUrban }),
        ("Chicago", new[] { "CACHIG" }, new[] { "CAURB01", "CAURB02", "CAMISC03" },
            new[] { Theater.Urban, Theater.NewUrban, Theater.Snow }),
        ("Washington", new[] { "CAWASH", "CAWSH" }, new[] { "CAPARK01", "CAURB01" },
            new[] { Theater.Urban, Theater.NewUrban, Theater.Temperate }),
        ("St. Louis", new[] { "CASTL01", "CASTL02", "CASTL03", "CASTL04" }, new[] { "CAURB01", "CAURB02" },
            new[] { Theater.Urban, Theater.NewUrban }),
        ("Army camp", new[] { "CAARMY", "CABUNK", "CAGARD01" }, new[] { "CAMISC01", "CAMISC02", "CAMISC06" },
            new[] { Theater.Temperate, Theater.Snow, Theater.Desert, Theater.Urban, Theater.NewUrban, Theater.Lunar }),
    };

    private static List<TownStyle> BuildStyles(List<AssetSpec> available, Theater theater)
    {
        bool Match(AssetSpec a, string[] prefixes) => prefixes.Any(p => a.Id.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        var list = new List<TownStyle>();
        foreach (var (name, b, p, climates) in Styles)
        {
            if (!climates.Contains(theater)) continue;
            var buildings = available.Where(a => Match(a, b) && a.W * a.H > 1).ToList();
            var props = available.Where(a => Match(a, p) && a.W * a.H == 1).ToList();
            if (buildings.Count >= 2) list.Add(new TownStyle(name, buildings, props));
        }
        return list;
    }

    public static void Fill(FlatMapOptions o, GameCatalog catalog, TheaterGraphics? gfx, bool civilians, bool animals, bool dinosaurs, bool boats)
    {
        bool Has(string id) => catalog.Find(id) is not null;
        bool HasArt(GameAsset a) => gfx is null || gfx.Building(a.Id) is not null && !gfx.IsPlaceholder(a.Id);
        bool Yes(string? v) => v is { Length: > 0 } && "yt1".Contains(char.ToLowerInvariant(v[0]));
        bool Invisible(GameAsset a)
        {
            var r = catalog.Rules.Find(a.Id);
            var img = r?.Get("Image") ?? a.Id;
            return Yes(r?.Get("InvisibleInGame")) || Yes(catalog.Art.Find(img)?.Get("InvisibleInGame"));
        }
        bool Ok(GameAsset a) => !SkipParts.Any(p => a.Id.Contains(p, StringComparison.OrdinalIgnoreCase))
                                && (KeepAnyway.Contains(a.Id, StringComparer.OrdinalIgnoreCase)
                                    || !SkipPrefixes.Any(p => a.Id.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                                && !a.Id.EndsWith("FGL", StringComparison.OrdinalIgnoreCase)   // flags
                                && !a.Id.EndsWith("FGR", StringComparison.OrdinalIgnoreCase)
                                && !Invisible(a)
                                && !a.Name.Contains("ZZZ") && a.FootW is >= 1 and <= 5 && a.FootH is >= 1 and <= 5;

        // Only real neutral tech buildings (CA...), never a faction's own building such as AMRADR.
        o.TechBuildings = catalog.Assets
            .Where(a => a.Category == AssetCategory.TechBuildings && a.Id.StartsWith("CA", StringComparison.OrdinalIgnoreCase) && Ok(a) && HasArt(a))
            .Select(a => new AssetSpec(a.Id, a.FootW, a.FootH)).ToList();

        o.CivilianBuildings = catalog.Assets
            .Where(a => a.Category == AssetCategory.CivilianBuildings && a.Id.StartsWith("CA", StringComparison.OrdinalIgnoreCase) && Ok(a) && HasArt(a))
            .Select(a => new AssetSpec(a.Id, a.FootW, a.FootH)).ToList();

        o.TownStyles = BuildStyles(o.CivilianBuildings, o.Theater);

        o.Civilians = !civilians ? new() : CivilianInfantry
            .Concat(o.Theater == Theater.Snow ? SnowCivilians : o.Theater == Theater.Desert ? DesertCivilians : Array.Empty<string>())
            .Where(Has).ToList();
        o.CivilianVehicles = !civilians ? new() : Cars.Where(Has).ToList();

        var animalList = new List<string>();
        if (animals)
            animalList.AddRange(o.Theater switch
            {
                Theater.Snow => new[] { "POLARB", "COW" },
                Theater.Desert => new[] { "CAML", "COW" },
                Theater.Temperate => new[] { "COW", "JOSH", "ALL" },
                Theater.Urban or Theater.NewUrban => new[] { "COW" },
                _ => Array.Empty<string>(),
            });
        if (dinosaurs) animalList.AddRange(new[] { "DNOA", "DNOB" });
        o.Animals = animalList.Where(Has).Distinct().ToList();

        o.Boats = boats ? Ships.Where(Has).ToList() : new();
        o.OverlayNames = catalog.OverlayNames;
        o.HasBridgeHut = Has("CABHUT");
    }
}
