using System.Globalization;
using KirovCartographer.Core.Ini;
using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Mods;

/// <summary>Time-of-day lighting. Values are taken from Westwood's own maps.</summary>
public enum TimeOfDay { KeepMapLighting, Day, Morning, GoldenAfternoon, Sunset, Dusk, Overcast, MoonlitNight, DarkNight, ColdWinter }

public static class Lighting
{
    public static (double Ambient, double R, double G, double B, double Level) Values(TimeOfDay t) => t switch
    {
        TimeOfDay.Morning => (0.85, 1.00, 0.92, 0.75, 0.028),
        TimeOfDay.GoldenAfternoon => (1.15, 1.05, 1.05, 1.00, 0.008),
        TimeOfDay.Sunset => (1.00, 1.00, 0.80, 0.68, 0.0),
        TimeOfDay.Dusk => (0.73, 1.00, 0.93, 0.75, 0.05),
        TimeOfDay.Overcast => (0.87, 0.87, 0.87, 0.87, 0.029),
        TimeOfDay.MoonlitNight => (0.68, 0.75, 0.75, 1.20, 0.028),
        TimeOfDay.DarkNight => (0.35, 0.51, 0.46, 1.41, 0.032),
        TimeOfDay.ColdWinter => (0.93, 0.68, 0.68, 1.00, 0.039),
        _ => (1.00, 1.00, 1.00, 1.00, 0.032),
    };

    public static void Apply(YrMap map, TimeOfDay t)
    {
        if (t == TimeOfDay.KeepMapLighting) return;
        var (a, r, g, b, level) = Values(t);
        var s = new IniSection("Lighting");
        if (map.OriginalLighting is { } old) foreach (var (k, v) in old.Entries) s.Set(k, v);
        string F(double v) => v.ToString("0.000000", CultureInfo.InvariantCulture);
        s.Set("Ambient", F(a)).Set("Red", F(r)).Set("Green", F(g)).Set("Blue", F(b)).Set("Level", F(level)).Set("Ground", F(0));
        foreach (var (k, v) in new[] { ("IonRed", "0.300000"), ("IonGreen", "0.400000"), ("IonBlue", "0.750000"), ("IonLevel", "0.000000"),
                                       ("IonGround", "0.000000"), ("IonAmbient", "0.870000") })
            if (s.Get(k) is null) s.Set(k, v);
        map.OriginalLighting = s;
    }

    /// <summary>Reads the map's lighting as (ambient, red, green, blue) for tinting the preview.</summary>
    public static (double A, double R, double G, double B) Of(YrMap map)
    {
        var l = map.OriginalLighting;
        double P(string k, double d) => double.TryParse(l?.Get(k), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : d;
        return (P("Ambient", 1), P("Red", 1), P("Green", 1), P("Blue", 1));
    }
}

/// <summary>One trigger written into the map: events → actions, owned by a house.</summary>
public sealed record GeneratedTrigger(string Id, string Name, string House, bool Repeating, List<string> Events, List<string> Actions);

/// <summary>
/// Random events that happen during a match, written as map triggers.
/// Action and event numbers match the game (checked against ModEnc and WAE's YR configuration).
/// </summary>
public sealed class RandomEvents
{
    // trigger actions
    private const int ActIonStorm = 44, ActAmbientLight = 73, ActLightningBolt = 90, ActNuke = 95,
                      ActLightningStorm = 102, ActCrate = 108, ActIronCurtain = 109;
    // trigger events
    private const int EvElapsedTime = 13;

    public const string IdPrefix = "4E59"; // "NY": lets MapForge find and replace its own triggers on the next save

    public int Nukes { get; set; }
    public int LightningStorms { get; set; }
    public int ElectricStorms { get; set; }
    public int LightningBolts { get; set; }
    public int IronCurtains { get; set; }
    public int SupplyDrops { get; set; }
    public bool DayNightCycle { get; set; }
    public int CycleMinutes { get; set; } = 10;
    public int EarliestMinute { get; set; } = 5;
    public int LatestMinute { get; set; } = 30;
    public bool AvoidBases { get; set; } = true;
    public int Seed { get; set; } = 1;

    public bool Any => Nukes + LightningStorms + ElectricStorms + LightningBolts + IronCurtains + SupplyDrops > 0 || DayNightCycle;

    public void ApplyTo(YrMap map)
    {
        // forget triggers from a previous save, keep everything else the map has
        map.GeneratedTriggers.Clear();
        map.EventWaypoints.Clear();
        foreach (var name in new[] { "Triggers", "Events", "Actions", "Tags" })
            if (map.ExtraSections.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } sec)
            {
                var keep = sec.Entries.Where(e => !e.Key.StartsWith(IdPrefix) && !e.Value.Contains("," + IdPrefix)).ToList();
                sec.Clear();
                foreach (var (k, v) in keep) sec.Set(k, v);
            }
        if (!Any) return;

        var rng = new Random(Seed * 31 + 7);
        var g = map.Geometry;
        var used = new HashSet<int>(map.ExtraWaypoints.Keys.Select(k => int.TryParse(k, out int n) ? n : -1));
        for (int i = 0; i < map.StartPositions.Count; i++) used.Add(i);
        int nextWp = 100;
        int counter = 0;

        int Seconds() => rng.Next(Math.Max(1, EarliestMinute) * 60, Math.Max(EarliestMinute + 1, LatestMinute) * 60);

        string Waypoint()
        {
            CellPos c;
            int tries = 0;
            do
            {
                c = g.AtFraction(0.08 + rng.NextDouble() * 0.84, 0.08 + rng.NextDouble() * 0.84);
                tries++;
            } while (tries < 200 && (!g.IsValid(c) || AvoidBases && map.StartPositions.Any(s => Math.Abs(s.X - c.X) + Math.Abs(s.Y - c.Y) < 22)));
            while (used.Contains(nextWp)) nextWp++;
            used.Add(nextWp);
            map.EventWaypoints[nextWp] = c;
            return Letters(nextWp++);
        }

        void Add(string name, int seconds, params string[] actions)
        {
            var id = $"{IdPrefix}{counter++:X4}";
            map.GeneratedTriggers.Add(new GeneratedTrigger(id, name, "Neutral", false,
                new List<string> { $"{EvElapsedTime},0,{seconds}" }, actions.ToList()));
        }

        static string Act(int type, int p2 = 0, string wp = "A") => $"{type},0,{p2},0,0,0,0,{wp}";

        for (int i = 0; i < Nukes; i++) Add($"Nyx: nuclear strike {i + 1}", Seconds(), Act(ActNuke, 0, Waypoint()));
        for (int i = 0; i < LightningStorms; i++) Add($"Nyx: lightning storm {i + 1}", Seconds(), Act(ActLightningStorm, 0, Waypoint()));
        for (int i = 0; i < ElectricStorms; i++) Add($"Nyx: electric storm {i + 1}", Seconds(), Act(ActIonStorm, rng.Next(60, 180)));
        for (int i = 0; i < LightningBolts; i++)
        {
            int t = Seconds();
            var acts = Enumerable.Range(0, rng.Next(3, 7)).Select(_ => Act(ActLightningBolt, 0, Waypoint())).ToArray();
            Add($"Nyx: lightning bolts {i + 1}", t, acts);
        }
        for (int i = 0; i < IronCurtains; i++) Add($"Nyx: iron curtain {i + 1}", Seconds(), Act(ActIronCurtain, 0, Waypoint()));
        int[] crates = { 0, 1, 9, 10, 11, 14, 8 }; // money, unit, armour, speed, firepower, veteran, reveal
        for (int i = 0; i < SupplyDrops; i++) Add($"Nyx: supply drop {i + 1}", Seconds(), Act(ActCrate, crates[rng.Next(crates.Length)], Waypoint()));

        if (DayNightCycle)
        {
            int[] phases = { 75, 50, 35, 60, 100 }; // dusk, evening, night, dawn, day (ambient %)
            int step = Math.Max(2, CycleMinutes) * 60;
            int t = step, k = 0;
            while (t <= 120 * 60)
            {
                Add($"Nyx: daylight {phases[k % phases.Length]}%", t, Act(ActAmbientLight, phases[k % phases.Length]));
                t += step; k++;
            }
        }
    }

    /// <summary>Waypoint number in trigger-action letters: 0 = A, 25 = Z, 26 = AA...</summary>
    public static string Letters(int n)
    {
        var s = "";
        n += 1;
        while (n > 0) { n--; s = (char)('A' + n % 26) + s; n /= 26; }
        return s;
    }
}
