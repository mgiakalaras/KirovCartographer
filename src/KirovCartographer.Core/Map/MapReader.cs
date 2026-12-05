using System.Buffers.Binary;
using KirovCartographer.Core.Codecs;
using KirovCartographer.Core.Ini;

namespace KirovCartographer.Core.Map;

/// <summary>Loads an existing .map / .yrm / .mpr file so it can be viewed and corrected.</summary>
public static class MapReader
{
    // Sections MapForge rebuilds itself on save. Everything else is kept untouched.
    private static readonly HashSet<string> Managed = new(StringComparer.OrdinalIgnoreCase)
    {
        "Basic", "Map", "Header", "Lighting", "Waypoints", "Preview", "PreviewPack",
        "IsoMapPack5", "OverlayPack", "OverlayDataPack", "Terrain", "Structures", "Units", "Infantry", "Digest",
    };

    public static YrMap ReadFile(string path) => Read(File.ReadAllText(path, System.Text.Encoding.Latin1));

    public static YrMap Read(string text)
    {
        var ini = IniDocument.Parse(text);
        var mapSec = ini.Find("Map") ?? throw new InvalidDataException("Not a map file: [Map] section missing.");
        var size = (mapSec.Get("Size") ?? "").Split(',');
        if (size.Length < 4) throw new InvalidDataException("Invalid [Map] Size.");
        int w = int.Parse(size[2]), h = int.Parse(size[3]);

        var map = new YrMap(w, h, ParseTheater(mapSec.Get("Theater")))
        {
            Name = ini.Find("Basic")?.Get("Name") ?? Path.GetFileNameWithoutExtension("map"),
            Author = ini.Find("Basic")?.Get("Author") ?? "",
        };

        map.OriginalBasic = ini.Find("Basic");
        map.OriginalLighting = ini.Find("Lighting");
        var local = (mapSec.Get("LocalSize") ?? "").Split(',');
        if (local.Length == 4 && local.All(v => int.TryParse(v, out _)))
            map.Geometry.LocalSizeOverride = (int.Parse(local[0]), int.Parse(local[1]), int.Parse(local[2]), int.Parse(local[3]));

        // Terrain tiles.
        if (ini.Find("IsoMapPack5") is { } isoSec)
        {
            var iso = PackedSectionReader.Read(isoSec, BlockCodec.Lzo);
            for (int o = 0; o + 11 <= iso.Length; o += 11)
            {
                var c = new CellPos(BinaryPrimitives.ReadUInt16LittleEndian(iso.AsSpan(o)),
                                    BinaryPrimitives.ReadUInt16LittleEndian(iso.AsSpan(o + 2)));
                if (c.X == 0 && c.Y == 0) continue; // trailing padding
                if (!map.Tiles.ContainsKey(c)) continue;
                int tile = BinaryPrimitives.ReadInt32LittleEndian(iso.AsSpan(o + 4));
                map.Tiles[c] = new IsoTile { TileIndex = tile, SubTile = iso[o + 8], Level = iso[o + 9], IceGrowth = iso[o + 10] };
            }
        }

        if (ini.Find("OverlayPack") is { } ovSec)
        {
            var ov = PackedSectionReader.Read(ovSec, BlockCodec.Format80);
            ov.AsSpan(0, Math.Min(ov.Length, map.Overlay.Length)).CopyTo(map.Overlay);
        }
        if (ini.Find("OverlayDataPack") is { } odSec)
        {
            var od = PackedSectionReader.Read(odSec, BlockCodec.Format80);
            od.AsSpan(0, Math.Min(od.Length, map.OverlayData.Length)).CopyTo(map.OverlayData);
        }

        // Start positions = waypoints 0..7 (in order, stopping at the first gap).
        if (ini.Find("Waypoints") is { } wp)
        {
            for (int i = 0; i < 8; i++)
            {
                var v = wp.Get(i.ToString());
                if (v is null || !int.TryParse(v, out int n)) break;
                map.StartPositions.Add(new CellPos(n % 1000, n / 1000));
            }
            foreach (var (k, v) in wp.Entries)
                if (!int.TryParse(k, out int idx) || idx >= map.StartPositions.Count) map.ExtraWaypoints[k] = v;
        }

        if (ini.Find("Terrain") is { } ter)
            foreach (var (k, v) in ter.Entries)
                if (int.TryParse(k, out int n))
                    map.Objects.Add(new MapObject(ObjectKind.Terrain, v, new CellPos(n % 1000, n / 1000)));

        void LoadList(string section, ObjectKind kind)
        {
            if (ini.Find(section) is not { } s) return;
            foreach (var (_, v) in s.Entries)
                if (MapObject.FromCsv(kind, v) is { } o) map.Objects.Add(o);
        }
        LoadList("Structures", ObjectKind.Structure);
        LoadList("Units", ObjectKind.Vehicle);
        LoadList("Infantry", ObjectKind.Infantry);

        foreach (var s in ini.Sections)
            if (!Managed.Contains(s.Name)) map.ExtraSections.Add(s);

        return map;
    }

    public static Theater ParseTheater(string? s) => (s ?? "").Trim().ToUpperInvariant() switch
    {
        "SNOW" => Theater.Snow,
        "URBAN" => Theater.Urban,
        "NEWURBAN" => Theater.NewUrban,
        "DESERT" => Theater.Desert,
        "LUNAR" => Theater.Lunar,
        _ => Theater.Temperate,
    };
}
