using System.Text;
using System.Text.RegularExpressions;
using KirovCartographer.Core.Ini;
using KirovCartographer.Core.Mix;

namespace KirovCartographer.Core.Maps;

public enum MapSourceKind
{
    Custom,          // Maps\Custom
    Folder,          // Maps\Yuri's Revenge\... and other loose maps
    OfficialYR,      // inside multimd.mix
    OfficialRA2,     // inside MULTI.MIX
    BonusArchive,    // .mmx / .yro files (one map each)
    CampaignYR,      // inside mapsmd03.mix
    CampaignRA2,     // inside MAPS01.MIX / MAPS02.MIX
    Vera,            // VERA20k Maps folder
}

/// <summary>One map the user can open. Maps inside game archives are read-only; saving writes a new copy.</summary>
public sealed class MapEntry
{
    public required string Name { get; init; }
    public required MapSourceKind Kind { get; init; }
    public required string FileName { get; init; }      // map file name (inside the archive for packed maps)
    public string? LoosePath { get; init; }             // full path for loose files
    public string? ArchivePath { get; init; }           // .mix / .mmx / .yro holding the map
    public int Players { get; init; }
    public string? PreviewPng { get; init; }            // CnCNet preview next to the map, if any

    public bool ReadOnly => LoosePath is null;

    public string Category => Kind switch
    {
        MapSourceKind.Custom => "Custom maps",
        MapSourceKind.Folder => "Map folders",
        MapSourceKind.OfficialYR => "Official Yuri's Revenge",
        MapSourceKind.OfficialRA2 => "Official Red Alert 2",
        MapSourceKind.BonusArchive => "Bonus maps (.mmx/.yro)",
        MapSourceKind.CampaignYR => "Campaign — Yuri's Revenge",
        MapSourceKind.CampaignRA2 => "Campaign — Red Alert 2",
        MapSourceKind.Vera => "VERA20k maps",
        _ => "Other",
    };

    public string Display => (Players > 0 ? $"[{Players}] " : "") + Name;

    public string Location => LoosePath ?? $"{Path.GetFileName(ArchivePath)} ▸ {FileName}";

    public string LoadText()
    {
        if (LoosePath is not null) return File.ReadAllText(LoosePath, Encoding.Latin1);
        using var mix = MixArchive.Open(ArchivePath!);
        var data = mix.Read(FileName) ?? throw new FileNotFoundException($"{FileName} not found in {ArchivePath}");
        return Encoding.Latin1.GetString(data);
    }
}

/// <summary>Finds every map that belongs to the game install (and VERA20k), loose or packed in archives.</summary>
public static class MapLibrary
{
    private static readonly string[] MapExtensions = { ".map", ".yrm", ".mpr" };

    public static List<MapEntry> Scan(string gameDir, string? veraMapsDir, GameFileSystem? fs)
    {
        var list = new List<MapEntry>();
        var names = LoadCnCNetNames(gameDir);

        // ---- loose maps ----
        void AddLoose(string dir, MapSourceKind kind, bool recursive)
        {
            if (!Directory.Exists(dir)) return;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly); }
            catch { return; }
            foreach (var f in files)
            {
                if (!MapExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)) continue;
                var rel = Path.GetRelativePath(gameDir, Path.ChangeExtension(f, null)).Replace('/', '\\');
                names.TryGetValue(rel.ToLowerInvariant(), out var info);
                var png = Path.ChangeExtension(f, ".png");
                list.Add(new MapEntry
                {
                    Name = info.Name ?? Prettify(Path.GetFileNameWithoutExtension(f)),
                    Players = info.Players > 0 ? info.Players : PlayersFromFileName(Path.GetFileNameWithoutExtension(f)),
                    Kind = kind,
                    FileName = Path.GetFileName(f),
                    LoosePath = f,
                    PreviewPng = File.Exists(png) ? png : null,
                });
            }
        }

        AddLoose(Path.Combine(gameDir, "Maps", "Custom"), MapSourceKind.Custom, recursive: true);
        var mapsRoot = Path.Combine(gameDir, "Maps");
        if (Directory.Exists(mapsRoot))
            foreach (var sub in Directory.GetDirectories(mapsRoot))
                if (!Path.GetFileName(sub).Equals("Custom", StringComparison.OrdinalIgnoreCase))
                    AddLoose(sub, MapSourceKind.Folder, recursive: true);
        AddLoose(gameDir, MapSourceKind.Folder, recursive: false);
        if (!string.IsNullOrEmpty(veraMapsDir)) AddLoose(veraMapsDir, MapSourceKind.Vera, recursive: true);

        // ---- bonus maps: each .mmx / .yro is a small archive holding <name>.map ----
        foreach (var f in SafeFiles(gameDir, "*.mmx").Concat(SafeFiles(gameDir, "*.yro")))
        {
            var mapName = Path.GetFileNameWithoutExtension(f).ToLowerInvariant() + ".map";
            try
            {
                using var mix = MixArchive.Open(f);
                if (!mix.Contains(mapName)) continue;
                var pkt = mix.Read(Path.GetFileNameWithoutExtension(f).ToLowerInvariant() + ".pkt");
                int players = 0;
                if (pkt is not null && int.TryParse(IniDocument.Parse(Encoding.Latin1.GetString(pkt)).Sections
                        .FirstOrDefault(s => s.Get("MaxPlayers") is not null)?.Get("MaxPlayers"), out int mp)) players = mp;
                list.Add(new MapEntry
                {
                    Name = Prettify(Path.GetFileNameWithoutExtension(f)),
                    Players = players,
                    Kind = MapSourceKind.BonusArchive,
                    FileName = mapName,
                    ArchivePath = f,
                });
            }
            catch { /* skip unreadable */ }
        }

        // ---- official multiplayer maps packed in multimd.mix (YR: xmp##?#) and MULTI.MIX (RA2: mp##?#, tn##?#) ----
        AddPacked(list, Path.Combine(gameDir, "multimd.mix"), MapSourceKind.OfficialYR, OfficialCandidates("xmp"), names);
        AddPacked(list, Path.Combine(gameDir, "MULTI.MIX"), MapSourceKind.OfficialRA2,
            OfficialCandidates("mp").Concat(OfficialCandidates("tn")), names);

        // ---- campaign missions, named in missionmd.ini / mission.ini ----
        if (fs is not null)
        {
            var yr = MissionNames(fs.ReadText("missionmd.ini"));
            var ra2 = MissionNames(fs.ReadText("mission.ini"));
            AddPacked(list, Path.Combine(gameDir, "mapsmd03.mix"), MapSourceKind.CampaignYR, yr, names);
            AddPacked(list, Path.Combine(gameDir, "MAPS01.MIX"), MapSourceKind.CampaignRA2, ra2, names);
            AddPacked(list, Path.Combine(gameDir, "MAPS02.MIX"), MapSourceKind.CampaignRA2, ra2, names);
        }

        return list;
    }

    private static void AddPacked(List<MapEntry> list, string archive, MapSourceKind kind, IEnumerable<string> candidates,
        Dictionary<string, (string? Name, int Players)> names)
    {
        if (!File.Exists(archive)) return;
        try
        {
            using var mix = MixArchive.Open(archive);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in candidates)
            {
                if (!seen.Add(c) || !mix.Contains(c)) continue;
                var stem = Path.GetFileNameWithoutExtension(c);
                // CnCNet names official maps under "Maps\Yuri's Revenge\xmp01t4" etc.
                var info = names.FirstOrDefault(kv => kv.Key.EndsWith("\\" + stem.ToLowerInvariant())).Value;
                list.Add(new MapEntry
                {
                    Name = info.Name ?? stem.ToUpperInvariant(),
                    Players = info.Players > 0 ? info.Players : PlayersFromOfficialName(stem),
                    Kind = kind,
                    FileName = c,
                    ArchivePath = archive,
                });
            }
        }
        catch { /* skip unreadable */ }
    }

    /// <summary>Official map names follow prefix + 2 digits + a letter + max players, e.g. xmp17t6.map.</summary>
    private static IEnumerable<string> OfficialCandidates(string prefix)
    {
        for (int n = 0; n < 100; n++)
            for (char t = 'a'; t <= 'z'; t++)
                for (int p = 2; p <= 8; p++)
                    yield return $"{prefix}{n:D2}{t}{p}.map";
    }

    private static IEnumerable<string> MissionNames(string? missionIni)
    {
        if (missionIni is null) return Enumerable.Empty<string>();
        return Regex.Matches(missionIni, @"^\[([^\]]+\.map)\]", RegexOptions.Multiline | RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value.ToLowerInvariant());
    }

    private static Dictionary<string, (string? Name, int Players)> LoadCnCNetNames(string gameDir)
    {
        var result = new Dictionary<string, (string?, int)>();
        var path = Path.Combine(gameDir, "INI", "MPMaps.ini");
        if (!File.Exists(path)) return result;
        try
        {
            var ini = IniDocument.Parse(File.ReadAllText(path, Encoding.Latin1));
            foreach (var s in ini.Sections)
            {
                var desc = s.Get("Description");
                if (desc is null) continue;
                int.TryParse(s.Get("MaxPlayers"), out int players);
                var name = Regex.Replace(desc, @"^\[\d+\]\s*", "").Trim();
                result[s.Name.Replace('/', '\\').ToLowerInvariant()] = (name, players);
            }
        }
        catch { }
        return result;
    }

    private static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        try { return Directory.GetFiles(dir, pattern); } catch { return Array.Empty<string>(); }
    }

    private static int PlayersFromFileName(string stem) =>
        stem.Length > 1 && char.IsDigit(stem[0]) && stem[1] == '_' ? stem[0] - '0' : 0;

    private static int PlayersFromOfficialName(string stem) =>
        stem.Length > 0 && char.IsDigit(stem[^1]) ? stem[^1] - '0' : 0;

    /// <summary>"2_across_the_frost" → "Across The Frost".</summary>
    public static string Prettify(string stem)
    {
        var s = Regex.Replace(stem, @"^\d+_", "").Replace('_', ' ').Trim();
        return string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Length > 1 ? char.ToUpperInvariant(w[0]) + w[1..] : w.ToUpperInvariant()));
    }
}
