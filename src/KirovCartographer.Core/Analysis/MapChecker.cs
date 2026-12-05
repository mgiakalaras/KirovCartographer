using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Analysis;

public enum IssueLevel { Problem, Warning, Tip }

/// <summary>One finding of the map checker, in plain words, with the cell to jump to.</summary>
public sealed record MapIssue(IssueLevel Level, string Message, CellPos? Cell = null)
{
    public string Icon => Level switch { IssueLevel.Problem => "⛔", IssueLevel.Warning => "⚠", _ => "💡" };
    public override string ToString() => $"{Icon} {Message}";
}

/// <summary>
/// Friendly map checks: things that break a match or look wrong in the game (bases on water, overlapping buildings,
/// tanks stuck on cliffs, ore nobody can reach, gaps in the ground...). Every issue says what is wrong and where.
/// </summary>
public static class MapChecker
{
    public static List<MapIssue> Check(YrMap map, MapContext ctx, BalanceReport? balance = null)
    {
        var issues = new List<MapIssue>();
        var g = map.Geometry;
        var pass = new Passability(map, ctx);
        int n = map.StartPositions.Count;

        // ---- start positions ----
        if (map.IsMultiplayer && n < 2) issues.Add(new(IssueLevel.Problem, "A multiplayer map needs at least 2 start positions (Edit → Starts)."));
        for (int i = 0; i < n; i++)
        {
            var s = map.StartPositions[i];
            if (!g.IsPlayable(s, 2)) issues.Add(new(IssueLevel.Problem, $"Start {i + 1} is outside the playable area or too close to its edge.", s));
            else if (pass.IsWater(s)) issues.Add(new(IssueLevel.Problem, $"Start {i + 1} is in the water — the Construction Yard can't deploy there.", s));
            else if (!pass.Walkable(s)) issues.Add(new(IssueLevel.Problem, $"Start {i + 1} is on a cliff, a building or a tree.", s));
            for (int j = i + 1; j < n; j++)
            {
                var t = map.StartPositions[j];
                double d = Math.Sqrt(Math.Pow(s.X - t.X, 2) + Math.Pow(s.Y - t.Y, 2));
                if (d < 16) issues.Add(new(IssueLevel.Warning, $"Starts {i + 1} and {j + 1} are only {d:0} cells apart: the bases will overlap.", s));
            }
            // room for a base: free flat ground within 6 cells
            int room = 0;
            for (int dx = -6; dx <= 6; dx++)
                for (int dy = -6; dy <= 6; dy++)
                {
                    var c = new CellPos(s.X + dx, s.Y + dy);
                    if (pass.Walkable(c) && map.Overlay[c.OverlayIndex] == YrMap.NoOverlay) room++;
                }
            if (g.IsPlayable(s) && room < 80) issues.Add(new(IssueLevel.Warning, $"Base {i + 1} is cramped: little free flat ground around the start ({room} cells).", s));
        }

        // ---- objects ----
        var covered = new Dictionary<CellPos, MapObject>();
        foreach (var o in map.Objects)
        {
            if (!g.IsValid(o.Cell)) { issues.Add(new(IssueLevel.Problem, $"{o.Type} sits outside the map ({o.Cell.X},{o.Cell.Y}).")); continue; }
            if (o.Kind == ObjectKind.Structure)
            {
                for (int x = 0; x < o.FootprintW; x++)
                    for (int y = 0; y < o.FootprintH; y++)
                    {
                        var c = new CellPos(o.Cell.X + x, o.Cell.Y + y);
                        if (covered.TryGetValue(c, out var other) && other != o)
                        {
                            issues.Add(new(IssueLevel.Warning, $"{o.Type} overlaps {other.Type}.", o.Cell));
                            x = o.FootprintW; break;
                        }
                        covered[c] = o;
                    }
                var (terrain, _) = ctx.Ground(map, o.Cell);
                if (terrain == 9 && !ctx.IsBridge(map.Overlay[o.Cell.OverlayIndex]) && !ctx.NavalIds.Contains(o.Type))
                    issues.Add(new(IssueLevel.Warning, $"{o.Type} stands in the water.", o.Cell));
                if (ctx.TechIds.Contains(o.Type) && o.Owner is not ("Neutral" or "Special"))
                    issues.Add(new(IssueLevel.Tip, $"Tech building {o.Type} belongs to {o.Owner}; tech buildings are normally Neutral so anyone can capture them.", o.Cell));
            }
            else if (o.Kind is ObjectKind.Vehicle or ObjectKind.Infantry)
            {
                bool naval = ctx.NavalIds.Contains(o.Type);
                bool water = pass.IsWater(o.Cell);
                if (naval && !water) issues.Add(new(IssueLevel.Problem, $"Ship {o.Type} is on land.", o.Cell));
                else if (!naval && water) issues.Add(new(IssueLevel.Problem, $"{o.Type} is in the water and will be stuck or sink.", o.Cell));
                else if (!naval && ctx.Ground(map, o.Cell).Terrain == 15) issues.Add(new(IssueLevel.Problem, $"{o.Type} is on cliff rock and can't move.", o.Cell));
                else if (!g.IsPlayable(o.Cell)) issues.Add(new(IssueLevel.Warning, $"{o.Type} is outside the playable area.", o.Cell));
            }
        }

        // ---- ore ----
        int badOre = 0; CellPos? firstBad = null;
        foreach (var c in g.AllCells())
        {
            if (!ctx.IsResource(map.Overlay[c.OverlayIndex])) continue;
            var (terrain, _) = ctx.Ground(map, c);
            if (terrain is 9 or 15) { badOre++; firstBad ??= c; }
        }
        if (badOre > 0) issues.Add(new(IssueLevel.Warning, $"{badOre} ore/gem cells are on water or cliff rock where harvesters can't reach them.", firstBad));

        // ---- ground gaps (black diamonds) ----
        if (ctx.Heights is { } hf)
        {
            var cells = g.AllCells().ToList();
            int gaps = hf.Mismatches(map, cells);
            if (gaps > 0)
            {
                var at = cells.FirstOrDefault(c => hf.Mismatches(map, new[] { c }) > 0);
                issues.Add(new(IssueLevel.Tip, $"{gaps} places where neighbouring slopes don't meet; they may show as black gaps in the game. Smooth them with Height → Flatten.", at));
            }
        }

        // ---- balance-derived ----
        balance ??= n >= 2 ? BalanceReport.Analyze(map, ctx) : null;
        if (balance is not null)
        {
            foreach (var p in balance.Players)
            {
                if (p.OreDistance < 0) issues.Add(new(IssueLevel.Problem, $"Player {p.Player} can't reach any ore by land.", p.Start));
                if (p.ReachableEnemies == 0 && n >= 2 && balance.Players.Any(q => q.ReachableEnemies > 0))
                    issues.Add(new(IssueLevel.Warning, $"Base {p.Player} is cut off: no land route to any other base, while other bases have one.", p.Start));
            }
            if (!balance.Fair) issues.Add(new(IssueLevel.Tip, $"Balance score {balance.Score}/100 — see the Balance report for which player is ahead."));
        }

        if (string.IsNullOrWhiteSpace(map.Name)) issues.Add(new(IssueLevel.Tip, "The map has no name; the CnCNet lobby will show the file name."));
        return issues.OrderBy(i => i.Level).ToList();
    }
}
