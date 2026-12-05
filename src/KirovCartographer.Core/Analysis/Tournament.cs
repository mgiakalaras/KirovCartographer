using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Analysis;

/// <summary>
/// Tournament mode: keeps generating until the balance report says the map is fair. Each retry moves to the next seed,
/// so the seed that is finally reported (and put in the map code) always re-creates the fair map.
/// </summary>
public static class Tournament
{
    public static MapContext ContextFor(FlatMapOptions o) => new()
    {
        Heights = o.Tiles is { } t ? new HeightField(t) : null,
        OverlayNames = o.OverlayNames ?? Array.Empty<string>(),
        TechIds = new HashSet<string>(o.TechBuildings.Select(a => a.Id), StringComparer.OrdinalIgnoreCase),
        NavalIds = new HashSet<string>(o.Boats, StringComparer.OrdinalIgnoreCase),
    };

    public static YrMap Generate(FlatMapOptions o, double tolerance, int maxTries, out BalanceReport report, out string notes, out int tries)
    {
        int firstSeed = o.Seed;
        YrMap? best = null; BalanceReport? bestReport = null; string bestNotes = ""; int bestSeed = firstSeed;
        tries = 0;
        for (int k = 0; k < maxTries; k++)
        {
            tries++;
            o.Seed = firstSeed + k;
            var map = FlatMapGenerator.Generate(o, out var n);
            var r = BalanceReport.Analyze(map, ContextFor(o), tolerance);
            if (bestReport is null || r.Fair && !bestReport.Fair || r.Fair == bestReport.Fair && r.Score > bestReport.Score)
            {
                best = map; bestReport = r; bestNotes = n; bestSeed = o.Seed;
            }
            if (r.Fair) break;
        }
        o.Seed = bestSeed;
        report = bestReport!;
        notes = bestNotes;
        return best!;
    }
}
