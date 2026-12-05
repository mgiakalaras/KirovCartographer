using KirovCartographer.Core.Ini;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Mix;

namespace KirovCartographer.Core.Rules;

public enum AssetCategory
{
    Trees,
    TerrainProps,
    CivilianBuildings,
    TechBuildings,
    AlliedBuildings,
    SovietBuildings,
    YuriBuildings,
    Vehicles,
    Infantry,
    Walls,
    Overlays,
}

public sealed record GameAsset(string Id, string Name, AssetCategory Category, ObjectKind Kind, int FootW, int FootH)
{
    /// <summary>Overlay type number (position in [OverlayTypes]) for walls/fences/props; -1 for objects.</summary>
    public int OverlayIndex { get; init; } = -1;

    public string Display => string.IsNullOrWhiteSpace(Name) || Name == Id ? Id : $"{Name}  ({Id})";
}

/// <summary>Everything placeable on a map, read from the game's own rulesmd.ini / artmd.ini.</summary>
public sealed class GameCatalog
{
    public IReadOnlyList<GameAsset> Assets { get; private init; } = Array.Empty<GameAsset>();

    /// <summary>Terrain object IDs that have art for each theater (so trees match the map's climate).</summary>
    public IReadOnlyDictionary<Theater, HashSet<string>> TerrainByTheater { get; private init; } =
        new Dictionary<Theater, HashSet<string>>();

    public string Source { get; private init; } = "";

    /// <summary>The parsed rulesmd.ini / artmd.ini, reused by the graphics renderer.</summary>
    public IniDocument Rules { get; private init; } = new();
    public IniDocument Art { get; private init; } = new();

    /// <summary>Overlay ID per overlay number, for describing cells.</summary>
    public IReadOnlyList<string> OverlayNames { get; private init; } = Array.Empty<string>();

    public string OverlayName(byte index) => index < OverlayNames.Count ? OverlayNames[index] ?? $"#{index}" : $"#{index}";

    private static readonly Dictionary<Theater, string> TheaterExt = new()
    {
        [Theater.Temperate] = "tem", [Theater.Snow] = "sno", [Theater.Urban] = "urb",
        [Theater.NewUrban] = "ubn", [Theater.Desert] = "des", [Theater.Lunar] = "lun",
    };

    public static GameCatalog Load(GameFileSystem fs)
    {
        var rulesText = fs.ReadText("rulesmd.ini") ?? throw new FileNotFoundException("rulesmd.ini not found in the game files.");
        var artText = fs.ReadText("artmd.ini") ?? "";
        var rules = IniDocument.Parse(rulesText);
        var art = IniDocument.Parse(artText);
        var assets = new List<GameAsset>();
        var byTheater = new Dictionary<Theater, HashSet<string>>();
        foreach (var t in TheaterExt.Keys) byTheater[t] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        IEnumerable<string> ListOf(string section) =>
            rules.Find(section)?.Entries.Select(e => e.Value.Trim()).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            ?? Enumerable.Empty<string>();

        // RA2 still calls its ore mines "Tiberium Tree" (left over from Tiberian Sun)
        string NameOf(string id) =>
            id.StartsWith("TIBTRE", StringComparison.OrdinalIgnoreCase) ? "Ore Mine (ore regrows around it)"
            : rules.Find(id)?.Get("Name") ?? id;

        string ArtSectionOf(string id) => rules.Find(id)?.Get("Image") is { Length: > 0 } img ? img : id;

        (int, int) Foundation(string id)
        {
            var f = art.Find(ArtSectionOf(id))?.Get("Foundation") ?? art.Find(id)?.Get("Foundation");
            if (f is null) return (1, 1);
            var p = f.ToLowerInvariant().Split('x');
            return p.Length == 2 && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h) ? (w, h) : (1, 1);
        }

        // Terrain objects: trees and props. Keep only those with art in at least one theater.
        foreach (var id in ListOf("TerrainTypes"))
        {
            if (rules.Find(id) is null) continue;
            var img = ArtSectionOf(id);
            bool any = false;
            foreach (var (theater, ext) in TheaterExt)
            {
                if (fs.Exists($"{img}.{ext}")) { byTheater[theater].Add(id); any = true; }
            }
            if (!any) continue;
            var cat = id.StartsWith("TREE", StringComparison.OrdinalIgnoreCase) ? AssetCategory.Trees : AssetCategory.TerrainProps;
            assets.Add(new GameAsset(id, NameOf(id), cat, ObjectKind.Terrain, 1, 1));
        }

        foreach (var id in ListOf("BuildingTypes"))
        {
            var sec = rules.Find(id);
            if (sec is null) continue;
            var (w, h) = Foundation(id);
            var cat = id.ToUpperInvariant() switch
            {
                var s when s.StartsWith("GA") || s.StartsWith("AT") => AssetCategory.AlliedBuildings,
                var s when s.StartsWith("NA") => AssetCategory.SovietBuildings,
                var s when s.StartsWith("YA") => AssetCategory.YuriBuildings,
                var s when IsTech(sec) => AssetCategory.TechBuildings,
                _ => AssetCategory.CivilianBuildings,
            };
            assets.Add(new GameAsset(id, NameOf(id), cat, ObjectKind.Structure, w, h));
        }

        foreach (var id in ListOf("VehicleTypes"))
            if (rules.Find(id) is not null) assets.Add(new GameAsset(id, NameOf(id), AssetCategory.Vehicles, ObjectKind.Vehicle, 1, 1));

        foreach (var id in ListOf("InfantryTypes"))
            if (rules.Find(id) is not null) assets.Add(new GameAsset(id, NameOf(id), AssetCategory.Infantry, ObjectKind.Infantry, 1, 1));

        // Overlays: walls, fences, rocks... (ore and gems have their own brushes; bridges/tracks need special handling)
        var overlayIds = rules.Find("OverlayTypes")?.Entries.Select(e => e.Value.Trim()).ToList() ?? new List<string>();
        var overlayNames = new string[overlayIds.Count];
        for (int i = 0; i < overlayIds.Count && i < 255; i++)
        {
            var id = overlayIds[i];
            overlayNames[i] = id;
            var sec = rules.Find(id);
            if (sec is null) continue;
            var up = id.ToUpperInvariant();
            if (up.StartsWith("TIB") || up.StartsWith("GEM") || up.Contains("BRDG") || up.Contains("BRIDGE")
                || up.Contains("TRACK") || up.StartsWith("BRUB") || up.StartsWith("RAMP") || up.StartsWith("LOBR") || up.StartsWith("VEIN")) continue;
            bool wall = string.Equals(sec.Get("Wall"), "yes", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(sec.Get("Wall"), "true", StringComparison.OrdinalIgnoreCase);
            assets.Add(new GameAsset(id, NameOf(id), wall ? AssetCategory.Walls : AssetCategory.Overlays, ObjectKind.Overlay, 1, 1)
            {
                OverlayIndex = i,
            });
        }

        return new GameCatalog
        {
            OverlayNames = overlayNames,
            Rules = rules,
            Art = art,
            Assets = assets,
            TerrainByTheater = byTheater,
            Source = fs.GameDirectory,
        };
    }

    // Tech buildings can be captured by engineers and give a bonus (oil derrick, hospital, airport...).
    private static bool IsTech(IniSection sec) =>
        string.Equals(sec.Get("Capturable"), "yes", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(sec.Get("Capturable"), "true", StringComparison.OrdinalIgnoreCase);

    public GameAsset? Find(string id) => Assets.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public (int W, int H) FootprintOf(string id) => Find(id) is { } a ? (a.FootW, a.FootH) : (1, 1);

    public IEnumerable<GameAsset> TreesFor(Theater t) =>
        Assets.Where(a => a.Category == AssetCategory.Trees && TerrainByTheater.TryGetValue(t, out var set) && set.Contains(a.Id));

    public bool AvailableIn(GameAsset a, Theater t) =>
        a.Kind != ObjectKind.Terrain || (TerrainByTheater.TryGetValue(t, out var set) && set.Contains(a.Id));
}
