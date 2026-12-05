using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Analysis;

/// <summary>One player's numbers. Distances are walking distances in cells; -1 = can't get there by land.</summary>
public sealed record PlayerStats(
    int Player, CellPos Start,
    double OreDistance, int OreNearby, double ExpansionDistance, double TechDistance,
    double EnemyDistance, int BuildSpace, int ReachableEnemies);

/// <summary>One compared number across all players.</summary>
public sealed record BalanceMetric(string Name, string Unit, double[] Values, bool Pass, string Verdict, double Allowed = 0)
{
    public double Min => Values.Min();
    public double Max => Values.Max();
}

/// <summary>
/// Fairness check: for every player, how far it is to the first ore field, the next expansion, the nearest tech building
/// and the nearest enemy, how much ore sits near the base and how much room there is to build. A map is fair when every
/// number matches between players within the tolerance (a small absolute slack forgives one or two cells).
/// </summary>
public sealed class BalanceReport
{
    public const int Contested = -2, Unreachable = -1;

    public required IReadOnlyList<PlayerStats> Players { get; init; }
    public required IReadOnlyList<BalanceMetric> Metrics { get; init; }
    public required double Tolerance { get; init; }
    /// <summary>Per cell (overlay index): the player who gets there first, <see cref="Contested"/> or <see cref="Unreachable"/>.</summary>
    public required int[] Territory { get; init; }
    /// <summary>Per player: the walking route from the base to its first ore field.</summary>
    public required IReadOnlyList<List<CellPos>> OreRoutes { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }

    public bool Fair => Metrics.All(m => m.Pass);

    /// <summary>0..100: how close the players' numbers are (100 = identical).</summary>
    public int Score
    {
        get
        {
            if (Metrics.Count == 0) return 0;
            double s = 0;
            foreach (var m in Metrics)
            {
                if (m.Values.Any(v => v < 0)) continue; // contributes 0
                if (m.Allowed <= 0) { s += m.Pass ? 1 : 0; continue; }
                s += Math.Max(0, 1 - (m.Max - m.Min) / (2 * m.Allowed)); // a passing number scores 50-100%
            }
            return (int)Math.Round(100 * s / Metrics.Count);
        }
    }

    public string Summary()
    {
        var lines = new List<string>
        {
            Fair ? $"FAIR — balance score {Score}/100 (every number within {Tolerance:P0})."
                 : $"NOT FAIR — balance score {Score}/100.",
        };
        foreach (var m in Metrics) lines.Add($"{(m.Pass ? "✔" : "✖")} {m.Name}: {m.Verdict}");
        lines.AddRange(Notes);
        return string.Join(Environment.NewLine, lines);
    }

    public static BalanceReport Analyze(YrMap map, MapContext ctx, double tolerance = 0.10)
    {
        var pass = new Passability(map, ctx);
        var g = map.Geometry;
        int n = map.StartPositions.Count;
        var notes = new List<string>();

        // ---- ore fields: groups of resource cells (gaps of one cell still join) ----
        var fields = new List<List<CellPos>>();
        var seen = new HashSet<CellPos>();
        foreach (var c in g.AllCells())
        {
            if (seen.Contains(c) || !ctx.IsResource(map.Overlay[c.OverlayIndex])) continue;
            var f = new List<CellPos>();
            var q = new Queue<CellPos>();
            q.Enqueue(c); seen.Add(c);
            while (q.Count > 0)
            {
                var p = q.Dequeue();
                f.Add(p);
                for (int dx = -2; dx <= 2; dx++)
                    for (int dy = -2; dy <= 2; dy++)
                    {
                        var nb = new CellPos(p.X + dx, p.Y + dy);
                        if (!g.IsValid(nb) || seen.Contains(nb) || !ctx.IsResource(map.Overlay[nb.OverlayIndex])) continue;
                        seen.Add(nb); q.Enqueue(nb);
                    }
            }
            if (f.Count >= 3) fields.Add(f);
        }

        // ---- per-player distance fields ----
        var dists = new int[n][];
        for (int i = 0; i < n; i++) dists[i] = pass.DistancesFrom(pass.BaseCells(map.StartPositions[i]));

        // distance to a set of cells: harvesters and units stop next to them, so take the best walkable neighbour too
        double DistTo(int[] d, IEnumerable<CellPos> cells)
        {
            int best = -1;
            foreach (var c in cells)
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        var nb = new CellPos(c.X + dx, c.Y + dy);
                        if (nb.X < 0 || nb.Y < 0 || nb.X >= 512 || nb.Y >= 512) continue;
                        int v = d[nb.OverlayIndex];
                        if (v >= 0 && (best < 0 || v < best)) best = v;
                    }
            return best < 0 ? -1 : best / 10.0;
        }

        var techs = map.Objects.Where(o => o.Kind == ObjectKind.Structure && ctx.TechIds.Contains(o.Type))
            .Select(o => Enumerable.Range(0, o.FootprintW).SelectMany(x => Enumerable.Range(0, o.FootprintH)
                .Select(y => new CellPos(o.Cell.X + x, o.Cell.Y + y))).ToList()).ToList();

        var stats = new List<PlayerStats>();
        var routes = new List<List<CellPos>>();
        const int NearbyRange = 300; // 30 cells of walking
        for (int i = 0; i < n; i++)
        {
            var d = dists[i];
            var fieldDist = fields.Select(f => DistTo(d, f)).ToList();
            var reachable = fieldDist.Select((v, k) => (v, k)).Where(t => t.v >= 0).OrderBy(t => t.v).ToList();
            double ore = reachable.Count > 0 ? reachable[0].v : -1;
            double exp = reachable.Count > 1 ? reachable[1].v : -1;
            int nearby = 0;
            foreach (var f in fields)
                foreach (var c in f)
                {
                    // a cell counts when the harvester can reach a neighbour of it within range
                    bool near = false;
                    for (int dx = -1; dx <= 1 && !near; dx++)
                        for (int dy = -1; dy <= 1 && !near; dy++)
                        {
                            var nb = new CellPos(c.X + dx, c.Y + dy);
                            int v = d[nb.OverlayIndex];
                            near = v >= 0 && v <= NearbyRange;
                        }
                    if (near) nearby += ctx.ValueOf(map, c);
                }
            double tech = techs.Count == 0 ? 0 : techs.Select(t => DistTo(d, t)).Where(v => v >= 0).DefaultIfEmpty(-1).Min();
            double enemy = -1; int reachEnemies = 0;
            for (int j = 0; j < n; j++)
            {
                if (j == i) continue;
                double v = DistTo(d, pass.BaseCells(map.StartPositions[j], 0));
                if (v < 0) continue;
                reachEnemies++;
                if (enemy < 0 || v < enemy) enemy = v;
            }
            int space = 0;
            foreach (var c in g.AllCells())
            {
                int v = d[c.OverlayIndex];
                if (v < 0 || v > 120) continue; // 12 cells around the base
                if (map.Overlay[c.OverlayIndex] == YrMap.NoOverlay && Math.Abs(pass.HeightAt(c) - Math.Round(pass.HeightAt(c))) < 0.01) space++;
            }
            stats.Add(new PlayerStats(i + 1, map.StartPositions[i], ore, nearby, exp, tech, enemy, space, reachEnemies));

            var route = new List<CellPos>();
            if (reachable.Count > 0)
            {
                var f = fields[reachable[0].k];
                var target = f.SelectMany(c => new[] { c, new CellPos(c.X + 1, c.Y), new CellPos(c.X - 1, c.Y), new CellPos(c.X, c.Y + 1), new CellPos(c.X, c.Y - 1) })
                    .Where(c => c.X >= 0 && c.Y >= 0 && c.X < 512 && c.Y < 512 && d[c.OverlayIndex] >= 0)
                    .OrderBy(c => d[c.OverlayIndex]).FirstOrDefault();
                route = pass.PathTo(d, target);
            }
            routes.Add(route);
        }

        // ---- territory: who gets to each cell first ----
        var territory = new int[512 * 512];
        Array.Fill(territory, Unreachable);
        foreach (var c in g.AllCells())
        {
            int idx = c.OverlayIndex, best = -1, bestD = int.MaxValue, second = int.MaxValue;
            for (int i = 0; i < n; i++)
            {
                int v = dists[i][idx];
                if (v < 0) continue;
                if (v < bestD) { second = bestD; bestD = v; best = i; }
                else if (v < second) second = v;
            }
            if (best < 0) continue;
            territory[idx] = second != int.MaxValue && second - bestD <= Math.Max(40, bestD / 10) ? Contested : best;
        }

        // ---- compare ----
        var metrics = new List<BalanceMetric>();
        if (n >= 2)
        {
            metrics.Add(Compare("First ore field", "cells", stats.Select(s => s.OreDistance).ToArray(), tolerance, 3, lowerIsBetter: true));
            if (stats.Any(s => s.ExpansionDistance >= 0))
                metrics.Add(Compare("Next expansion", "cells", stats.Select(s => s.ExpansionDistance).ToArray(), tolerance, 4, lowerIsBetter: true));
            // ore within reach reacts to single cells of water or cliff on the diamond grid, so it gets the same extra allowance as room to build
            metrics.Add(Compare("Ore near the base", "credits", stats.Select(s => (double)s.OreNearby).ToArray(), tolerance * 1.5, 250, lowerIsBetter: false));
            if (techs.Count > 0)
                metrics.Add(Compare("Nearest tech building", "cells", stats.Select(s => s.TechDistance).ToArray(), tolerance, 4, lowerIsBetter: true));
            metrics.Add(Compare("Nearest enemy", "cells", stats.Select(s => s.EnemyDistance).ToArray(), tolerance, 4, lowerIsBetter: false));
            metrics.Add(Compare("Room to build", "cells", stats.Select(s => (double)s.BuildSpace).ToArray(), tolerance * 1.5, 20, lowerIsBetter: false));

            var reach = stats.Select(s => (double)s.ReachableEnemies).ToArray();
            bool sameReach = reach.Distinct().Count() == 1;
            metrics.Add(new BalanceMetric("Land routes", "enemies", reach, sameReach,
                sameReach ? (reach[0] == n - 1 ? "every base can drive to every other base" : reach[0] == 0 ? "no land routes: a naval map, the same for everyone" : $"each base reaches {reach[0]} enemies by land")
                          : "some bases can be reached by land and others can't: " + string.Join(", ", stats.Select(s => $"P{s.Player} reaches {s.ReachableEnemies}"))));
            if (!sameReach) notes.Add("Tip: add a bridge (Edit → Bridge) or a ramp so every base has the same land routes.");
        }
        else notes.Add("A balance check needs at least 2 start positions.");
        if (fields.Count == 0) notes.Add("The map has no ore or gems.");

        return new BalanceReport
        {
            Players = stats, Metrics = metrics, Tolerance = tolerance, Territory = territory, OreRoutes = routes, Notes = notes,
        };
    }

    private static BalanceMetric Compare(string name, string unit, double[] v, double tol, double slack, bool lowerIsBetter)
    {
        if (v.Any(x => x < 0))
        {
            var cut = v.Select((x, i) => (x, i)).Where(t => t.x < 0).Select(t => $"P{t.i + 1}");
            return new BalanceMetric(name, unit, v, false, $"{string.Join(", ", cut)} can't get there by land");
        }
        double min = v.Min(), max = v.Max(), mean = v.Average();
        double allowed = Math.Max(tol * mean, slack);
        bool ok = max - min <= allowed;
        string Fmt(double x) => unit == "credits" ? $"{x:N0}" : $"{x:0.#}";
        if (ok) return new BalanceMetric(name, unit, v, true, $"{Fmt(min)}–{Fmt(max)} {unit}", allowed);
        int worst = Array.IndexOf(v, lowerIsBetter ? max : min) + 1;
        int best = Array.IndexOf(v, lowerIsBetter ? min : max) + 1;
        return new BalanceMetric(name, unit, v, false,
            $"P{worst} gets {Fmt(lowerIsBetter ? max : min)} {unit}, P{best} gets {Fmt(lowerIsBetter ? min : max)} {unit} (allowed difference {Fmt(allowed)})", allowed);
    }
}
