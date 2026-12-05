using KirovCartographer.Core.Analysis;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Graphics;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Mix;
using KirovCartographer.Core.Mods;
using KirovCartographer.Core.Rules;

// Kirov Cartographer command line: random maps without the window, map codes, balance checks.
//   KirovCartographer.Cli --code KC1-4P-TEM-302189 --game "C:\...\Red Alert II" --out "C:\...\Maps\Custom"
//   KirovCartographer.Cli --players 2 --theater snow --size 96x96 --seed 7 --mode NavalWar --tournament
//   KirovCartographer.Cli --check "C:\...\Maps\Custom\my_map.map" --game "C:\...\Red Alert II"

var recipe = MapRecipe.Default with { Seed = Random.Shared.Next(1, 999999) };
var outputs = new List<string>();
string? gameDir = null, checkFile = null, name = null;
bool tournament = false;

try
{
    for (int i = 0; i < args.Length; i++)
    {
        string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Missing value after {args[i]}");
        switch (args[i].ToLowerInvariant())
        {
            case "--code":
                if (!MapRecipe.TryParse(Next(), out recipe, out var err)) { Console.Error.WriteLine(err); return 1; }
                break;
            case "--size":
                var p = Next().Split('x', 'X');
                recipe = recipe with { Width = int.Parse(p[0]), Height = int.Parse(p[1]) };
                break;
            case "--players": recipe = recipe with { Players = int.Parse(Next()) }; break;
            case "--theater": recipe = recipe with { Theater = Enum.Parse<Theater>(Next(), ignoreCase: true) }; break;
            case "--seed": recipe = recipe with { Seed = int.Parse(Next()) }; break;
            case "--water": recipe = recipe with { Water = Enum.Parse<WaterMode>(Next(), ignoreCase: true) }; break;
            case "--mode": recipe = GameModes.Apply(recipe, Enum.Parse<GameMode>(Next(), ignoreCase: true)); break;
            case "--tournament": tournament = true; recipe = recipe with { Tournament = true }; break;
            case "--name": name = Next(); break;
            case "--game": gameDir = Next(); break;
            case "--check": checkFile = Next(); break;
            case "--out": outputs.Add(Next()); break;
            case "-h":
            case "--help":
                Console.WriteLine("""
                    Kirov Cartographer command line

                      --code KC1-…           re-create a map from its map code
                      --players N            2-8                      --size WxH     32-200 each
                      --theater NAME         temperate snow urban newurban desert lunar
                      --water MODE           none lakes rivers continent islands islandslinked
                      --mode NAME            standard cratemadness navalwar kingofthehill survivethestorms
                                             nightops nosuperweapons infantryonly goldrush scorchedearth
                      --seed N               --name TEXT
                      --tournament           keep generating until the map is fair
                      --game FOLDER          your Red Alert 2 folder: real water, cliffs, trees and buildings
                                             (map codes match the app only when both use the game data)
                      --check FILE.map       print the balance report and the map checker for a map
                      --out FOLDER-or-FILE   where to write (repeatable; default: this folder)
                    """);
                return 0;
            default:
                Console.Error.WriteLine($"Unknown option {args[i]} (try --help)");
                return 1;
        }
    }
}
catch (Exception ex) when (ex is ArgumentException or FormatException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

GameFileSystem? fs = null;
GameCatalog? catalog = null;
if (gameDir is not null)
{
    if (!GameFileSystem.LooksLikeGameFolder(gameDir)) { Console.Error.WriteLine($"Not a Red Alert 2 folder: {gameDir}"); return 1; }
    fs = GameFileSystem.Open(gameDir);
    catalog = GameCatalog.Load(fs);
}
TheaterGraphics? Gfx(Theater t) => fs is null || catalog is null ? null : new TheaterGraphics(fs, catalog.Rules, catalog.Art, t);

MapContext ContextFor(YrMap m, TheaterGraphics? gfx) => new()
{
    Heights = gfx is null ? null : new HeightField(gfx),
    Tiles = fs is null ? TileClassifier.Empty : TileClassifier.Load(fs, m.Theater),
    OverlayNames = catalog?.OverlayNames ?? Array.Empty<string>(),
    TechIds = new HashSet<string>(catalog?.Assets.Where(a => a.Category == AssetCategory.TechBuildings).Select(a => a.Id) ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase),
    NavalIds = new HashSet<string>(catalog?.Rules.Sections.Where(s => string.Equals(s.Get("Naval"), "yes", StringComparison.OrdinalIgnoreCase)).Select(s => s.Name) ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase),
};

// ---- check an existing map ----
if (checkFile is not null)
{
    var map = MapReader.ReadFile(checkFile);
    if (catalog is not null)
        foreach (var o in map.Objects.Where(o => o.Kind == ObjectKind.Structure)) (o.FootprintW, o.FootprintH) = catalog.FootprintOf(o.Type);
    var ctx = ContextFor(map, Gfx(map.Theater));
    var report = map.StartPositions.Count >= 2 ? BalanceReport.Analyze(map, ctx) : null;
    Console.WriteLine($"{map.Name}  ({map.Geometry.Width}x{map.Geometry.Height} {map.Theater}, {map.StartPositions.Count} starts)");
    if (report is not null) Console.WriteLine(report.Summary());
    foreach (var issue in MapChecker.Check(map, ctx, report)) Console.WriteLine(issue + (issue.Cell is { } c ? $"  at {c.X},{c.Y}" : ""));
    return report is null || report.Fair ? 0 : 2;
}

// ---- generate ----
var gfxGen = Gfx(recipe.Theater);
var opts = new FlatMapOptions { Name = name ?? "Kirov Random" };
recipe.ApplyTo(opts);
opts.Tiles = gfxGen;
if (catalog is not null)
{
    if (recipe.Trees) opts.TreeTypes = catalog.TreesFor(recipe.Theater).Select(a => a.Id).ToList();
    GeneratorAssets.Fill(opts, catalog, gfxGen, recipe.Civilians, recipe.Animals, recipe.Dinosaurs, recipe.Boats);
}

YrMap result;
BalanceReport balance;
if (tournament)
{
    result = Tournament.Generate(opts, 0.10, 25, out balance, out var notes, out int tries);
    Console.WriteLine($"Tournament mode: {(balance.Fair ? "fair" : "fairest")} layout after {tries} tries. {notes}");
}
else
{
    result = FlatMapGenerator.Generate(opts, out var notes);
    balance = BalanceReport.Analyze(result, Tournament.ContextFor(opts));
    if (notes.Length > 0) Console.WriteLine(notes);
}
recipe = recipe with { Seed = opts.Seed };
var mods = new MapMods { Crates = recipe.Crates, Ore = recipe.Ore, Mode = recipe.Mode };
mods.ApplyTo(result);
Lighting.Apply(result, recipe.Time);
new RandomEvents
{
    Nukes = recipe.Nukes, LightningStorms = recipe.LightningStorms, ElectricStorms = recipe.ElectricStorms,
    LightningBolts = recipe.LightningBolts, IronCurtains = recipe.IronCurtains, SupplyDrops = recipe.SupplyDrops,
    DayNightCycle = recipe.DayNightCycle, CycleMinutes = recipe.CycleMinutes, EarliestMinute = recipe.EarliestMinute,
    LatestMinute = recipe.LatestMinute, AvoidBases = recipe.AvoidBases, Seed = recipe.Seed,
}.ApplyTo(result);

if (outputs.Count == 0) outputs.Add(".");
string fileName = $"kirov_{recipe.Players}p_{recipe.Theater.ToString().ToLowerInvariant()}_{recipe.Seed}.map";
foreach (var target in outputs)
{
    string path = Directory.Exists(target) ? Path.Combine(target, fileName) : target;
    MapWriter.WriteFile(result, path);
    Console.WriteLine($"Wrote {path}");
}
Console.WriteLine($"Map code: {(recipe with { Tournament = false }).ToCode()}");
Console.WriteLine(balance.Summary());
if (catalog is null) Console.WriteLine("(No --game folder: flat ground without water, trees or buildings.)");
return 0;
