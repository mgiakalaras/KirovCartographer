using KirovCartographer.Core.Ini;
using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Mods;

public enum CrateMode { GameDefault, Minimal, Increased, Extreme, CrateMadness }

public enum OreMode { Normal, NoRegrowth, FastRegrowth }

/// <summary>A rules file found in the CnCNet install (INI\Map Code, INI\Game Options) that can be baked into a map.</summary>
public sealed record IniPreset(string Name, string Path)
{
    public override string ToString() => Name;
}

/// <summary>
/// "Mods inside the map": rule overrides written into the map file, active only while that map is played.
/// Note: crates still need the Crates option turned on in the game lobby.
/// </summary>
public sealed class MapMods
{
    public CrateMode Crates { get; set; } = CrateMode.GameDefault;
    public OreMode Ore { get; set; } = OreMode.Normal;
    public List<IniPreset> Presets { get; } = new();
    public string CustomIni { get; set; } = "";
    public GameMode Mode { get; set; } = GameMode.Standard;

    private static readonly string[] OreTypes = { "Riparius", "Cruentus", "Vinifera", "Aboreus" };

    public void ApplyTo(YrMap map)
    {
        map.RuleOverrides.Clear();

        switch (Crates)
        {
            case CrateMode.Minimal:
                map.SetRule("CrateRules", "CrateMaximum", "1");
                break;
            case CrateMode.Increased:
                map.SetRule("CrateRules", "CrateMaximum", "255");
                map.SetRule("CrateRules", "CrateMinimum", "8");
                break;
            case CrateMode.Extreme:
                map.SetRule("CrateRules", "CrateMaximum", "255");
                map.SetRule("CrateRules", "CrateMinimum", "40");
                break;
            case CrateMode.CrateMadness:
                map.SetRule("CrateRules", "CrateMaximum", "255");
                map.SetRule("CrateRules", "CrateMinimum", "80");
                map.SetRule("CrateRules", "CrateRegen", "1");
                break;
        }

        switch (Ore)
        {
            case OreMode.NoRegrowth:
                foreach (var t in OreTypes)
                {
                    map.SetRule(t, "GrowthPercentage", "0");
                    map.SetRule(t, "SpreadPercentage", "0");
                }
                break;
            case OreMode.FastRegrowth:
                map.SetRule("General", "GrowthRate", "2");
                foreach (var t in new[] { "Riparius", "Vinifera", "Aboreus" })
                {
                    map.SetRule(t, "GrowthPercentage", ".15");
                    map.SetRule(t, "SpreadPercentage", ".15");
                }
                break;
        }

        GameModes.ApplyRules(map, Mode);

        foreach (var p in Presets)
        {
            if (!File.Exists(p.Path)) continue;
            Merge(map, IniDocument.Parse(File.ReadAllText(p.Path)));
        }

        if (!string.IsNullOrWhiteSpace(CustomIni))
            Merge(map, IniDocument.Parse(CustomIni));
    }

    private static void Merge(YrMap map, IniDocument doc)
    {
        foreach (var s in doc.Sections)
            foreach (var (k, v) in s.Entries)
                map.SetRule(s.Name, k, v);
    }

    /// <summary>Finds the CnCNet client's rule presets in the game folder (empty if not installed).</summary>
    public static List<IniPreset> FindCnCNetPresets(string gameDir)
    {
        var list = new List<IniPreset>();
        foreach (var sub in new[] { Path.Combine("INI", "Map Code"), Path.Combine("INI", "Game Options") })
        {
            var dir = Path.Combine(gameDir, sub);
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.GetFiles(dir, "*.ini", SearchOption.AllDirectories).OrderBy(f => f))
            {
                if (new FileInfo(f).Length == 0) continue;
                var rel = Path.GetRelativePath(Path.Combine(gameDir, "INI"), f);
                list.Add(new IniPreset(Path.ChangeExtension(rel, null).Replace('\\', '/'), f));
            }
        }
        return list;
    }
}
