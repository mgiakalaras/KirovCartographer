using System.Text;
using KirovCartographer.Core.Codecs;
using KirovCartographer.Core.Ini;

namespace KirovCartographer.Core.Map;

/// <summary>Turns a <see cref="YrMap"/> into the text of a .map / .yrm file.</summary>
public static class MapWriter
{
    public static string Write(YrMap map) => BuildIni(map).Serialize();

    public static void WriteFile(YrMap map, string path) =>
        File.WriteAllText(path, Write(map), new UTF8Encoding(false));

    public static IniDocument BuildIni(YrMap map)
    {
        var g = map.Geometry;
        var ini = new IniDocument();
        int players = map.StartPositions.Count;

        if (map.OriginalBasic is { } ob)
        {
            // Loaded map: keep every original setting, update only the name (and player count for multiplayer maps).
            var b = ini["Basic"];
            foreach (var (k, v) in ob.Entries) b.Set(k, v);
            b.Set("Name", map.Name);
            if (map.IsMultiplayer && players > 0) b.Set("MaxPlayer", players);
        }
        else ini["Basic"]
            .Set("Name", map.Name)
            .Set("Author", map.Author)
            .Set("Percent", 0)
            .Set("GameMode", "standard")
            .Set("HomeCell", 98)
            .Set("InitTime", 10000)
            .Set("Official", false)
            .Set("EndOfGame", false)
            .Set("FreeRadar", false)
            .Set("MaxPlayer", players)
            .Set("MinPlayer", 2)
            .Set("SkipScore", false)
            .Set("TrainCrate", false)
            .Set("TruckCrate", false)
            .Set("AltHomeCell", 99)
            .Set("OneTimeOnly", false)
            .Set("CarryOverCap", 0)
            .Set("NewINIFormat", 4)
            .Set("NextScenario", "")
            .Set("SkipMapSelect", false)
            .Set("CarryOverMoney", "0.000000")
            .Set("AltNextScenario", "")
            .Set("MultiplayerOnly", 1)
            .Set("IceGrowthEnabled", true)
            .Set("VeinGrowthEnabled", true)
            .Set("TiberiumGrowthEnabled", true)
            .Set("IgnoreGlobalAITriggers", false)
            .Set("TiberiumDeathToVisceroid", false);

        var ls = g.LocalSize;
        ini["Map"]
            .Set("Size", $"0,0,{g.Width},{g.Height}")
            .Set("Theater", TheaterName(map.Theater))
            .Set("LocalSize", $"{ls.X},{ls.Y},{ls.W},{ls.H}");

        WriteHeader(ini["Header"], map);

        if (map.OriginalLighting is { } ol)
        {
            var l = ini["Lighting"];
            foreach (var (k, v) in ol.Entries) l.Set(k, v);
        }
        else ini["Lighting"]
            .Set("Red", "1.000000").Set("Green", "1.000000").Set("Blue", "1.000000")
            .Set("Level", "0.000000").Set("Ground", "0.000000").Set("Ambient", "1.000000")
            .Set("IonRed", "0.300000").Set("IonGreen", "0.400000").Set("IonBlue", "0.750000")
            .Set("IonLevel", "0.000000").Set("IonGround", "0.000000").Set("IonAmbient", "0.870000")
            .Set("DominatorRed", "0.850000").Set("DominatorGreen", "0.200000").Set("DominatorBlue", "0.300000")
            .Set("DominatorLevel", "0.000000").Set("DominatorGround", "0.000000").Set("DominatorAmbient", "1.500000")
            .Set("DominatorAmbientChangeRate", "0.001000");

        var wp = ini["Waypoints"];
        for (int i = 0; i < players; i++) wp.Set(i.ToString(), map.StartPositions[i].WaypointValue);
        foreach (var (k, v) in map.ExtraWaypoints)
            if (!int.TryParse(k, out int n) || n >= players) wp.Set(k, v);
        foreach (var (n, c) in map.EventWaypoints) wp.Set(n.ToString(), c.WaypointValue);

        WriteObjects(ini, map);

        WritePreview(ini, map);
        PackedSection.WriteTo(ini["IsoMapPack5"], BuildIsoMapPack(map), BlockCodec.Lzo);
        PackedSection.WriteTo(ini["OverlayPack"], map.Overlay, BlockCodec.Format80);
        PackedSection.WriteTo(ini["OverlayDataPack"], map.OverlayData, BlockCodec.Format80);

        // Sections from a loaded map that we don't edit (triggers, tags, AI, map code...) go back unchanged.
        foreach (var extra in map.ExtraSections)
        {
            var s = ini[extra.Name];
            foreach (var (k, v) in extra.Entries) s.Set(k, v);
        }

        // Default houses after the map's own sections: a reloaded map then writes them back in the same place.
        WriteHousesAndFlags(ini, map);

        // Generated random events: appended to the map's own triggers.
        for (int i = 0; i < map.GeneratedTriggers.Count; i++)
        {
            var t = map.GeneratedTriggers[i];
            ini["Triggers"].Set(t.Id, $"{t.House},<none>,{t.Name},0,1,1,1,0");
            ini["Events"].Set(t.Id, $"{t.Events.Count}," + string.Join(",", t.Events));
            ini["Actions"].Set(t.Id, $"{t.Actions.Count}," + string.Join(",", t.Actions));
            ini["Tags"].Set($"{Mods.RandomEvents.IdPrefix}{0x8000 + i:X4}", $"{(t.Repeating ? 2 : 0)},{t.Name} tag,{t.Id}");
        }

        // Map-specific rule overrides go last, as their own sections, like hand-made "map code".
        foreach (var (section, keys) in map.RuleOverrides)
        {
            var s = ini[section];
            foreach (var (k, v) in keys) s.Set(k, v);
        }

        return ini;
    }

    // Standard multiplayer house list, as Final Alert 2 writes it. Neutral/Special own placed objects.
    private static readonly string[] Houses =
        { "Americans", "Alliance", "French", "Germans", "British", "Africans", "Arabs", "Confederation",
          "Russians", "YuriCountry", "GDI", "Nod", "Neutral", "Special" };

    private static void WriteHousesAndFlags(IniDocument ini, YrMap map)
    {
        if (!map.ExtraSections.Any(s => s.Name.Equals("Houses", StringComparison.OrdinalIgnoreCase)))
        {
            var h = ini["Houses"];
            for (int i = 0; i < Houses.Length; i++) h.Set(i.ToString(), Houses[i]);
            foreach (var name in new[] { "Neutral", "Special" })
            {
                ini[name]
                    .Set("IQ", 0).Set("Edge", "North").Set("Color", "Grey").Set("Allies", name)
                    .Set("Country", name).Set("Credits", 0).Set("NodeCount", 0).Set("TechLevel", 1)
                    .Set("PercentBuilt", 0).Set("PlayerControl", false);
            }
        }

        if (map.ExtraSections.Any(s => s.Name.Equals("SpecialFlags", StringComparison.OrdinalIgnoreCase))) return;
        ini["SpecialFlags"]
            .Set("Inert", false).Set("FogOfWar", false).Set("IonStorms", false).Set("MCVDeploy", false)
            .Set("Meteorites", false).Set("Visceroids", false).Set("FixedAlliance", false)
            .Set("TiberiumGrows", true).Set("InitialVeteran", false).Set("HarvesterImmune", false)
            .Set("TiberiumSpreads", true).Set("TiberiumExplosive", false).Set("DestroyableBridges", true);
    }

    private static void WriteObjects(IniDocument ini, YrMap map)
    {
        var terrain = map.Objects.Where(o => o.Kind == ObjectKind.Terrain).ToList();
        if (terrain.Count > 0)
        {
            var t = ini["Terrain"];
            foreach (var o in terrain) t.Set(o.Cell.WaypointValue.ToString(), o.Type);
        }

        void List(string section, ObjectKind kind)
        {
            var items = map.Objects.Where(o => o.Kind == kind).ToList();
            if (items.Count == 0) return;
            var s = ini[section];
            for (int i = 0; i < items.Count; i++) s.Set(i.ToString(), items[i].ToCsv());
        }

        List("Structures", ObjectKind.Structure);
        List("Units", ObjectKind.Vehicle);
        List("Infantry", ObjectKind.Infantry);
    }

    /// <summary>11 bytes per cell: X u16, Y u16, tile i32, subtile u8, level u8, ice u8; then 4 zero bytes, like Final Alert 2.</summary>
    public static byte[] BuildIsoMapPack(YrMap map)
    {
        var buf = new byte[map.Tiles.Count * 11 + 4];
        int o = 0;
        foreach (var c in map.Geometry.AllCells())
        {
            var t = map.Tiles[c];
            BitConverter.TryWriteBytes(buf.AsSpan(o, 2), (ushort)c.X);
            BitConverter.TryWriteBytes(buf.AsSpan(o + 2, 2), (ushort)c.Y);
            BitConverter.TryWriteBytes(buf.AsSpan(o + 4, 4), t.TileIndex);
            buf[o + 8] = t.SubTile;
            buf[o + 9] = t.Level;
            buf[o + 10] = t.IceGrowth;
            o += 11;
        }
        return buf;
    }

    /// <summary>[Header] is used by the game's map list for preview start markers.</summary>
    private static void WriteHeader(IniSection h, YrMap map)
    {
        var g = map.Geometry;
        var ls = g.LocalSize;
        h.Set("Width", ls.W - 1)
         .Set("Height", ls.H)
         .Set("StartX", 256 - g.Width / 2 + ls.X)
         .Set("StartY", ls.Y + g.Width / 2 + 1);
        for (int i = 0; i < 8; i++)
        {
            string v = "0,0";
            if (i < map.StartPositions.Count)
            {
                var c = map.StartPositions[i];
                v = $"{(512 + c.X - c.Y) / 2},{(c.X + c.Y + 1) / 2}";
            }
            h.Set($"Waypoint{i + 1}", v);
        }
        h.Set("NumberStartingPoints", map.StartPositions.Count);
    }

    /// <summary>A simple top-down preview image (RGB, LZO-packed), so map lists show something useful.</summary>
    private static void WritePreview(IniDocument ini, YrMap map)
    {
        var g = map.Geometry;
        var ls = g.LocalSize;
        int pw = ls.W * 2 - 1, ph = ls.H;
        var rgb = new byte[pw * ph * 3];
        var ground = GroundColor(map.Theater);

        for (int py = 0; py < ph; py++)
        for (int px = 0; px < pw; px++)
        {
            int dx = px + ls.X * 2, dy = (py + ls.Y) * 2 + ((px + ls.X * 2) & 1);
            var c = g.FromScreen(dx, dy);
            var color = ground;
            if (g.IsValid(c))
            {
                byte ov = map.Overlay[c.OverlayIndex];
                if (ov >= 102 && ov <= 121) color = (190, 160, 40);      // ore
                else if (ov >= 27 && ov <= 38) color = (60, 140, 200);  // gems
            }
            int o = (py * pw + px) * 3;
            rgb[o] = color.R; rgb[o + 1] = color.G; rgb[o + 2] = color.B;
        }

        ini["Preview"].Set("Size", $"0,0,{pw},{ph}");
        PackedSection.WriteTo(ini["PreviewPack"], rgb, BlockCodec.Lzo);
    }

    private static (byte R, byte G, byte B) GroundColor(Theater t) => t switch
    {
        Theater.Snow => (215, 220, 225),
        Theater.Desert => (190, 165, 110),
        Theater.Lunar => (120, 120, 125),
        Theater.Urban or Theater.NewUrban => (95, 105, 80),
        _ => (70, 110, 50),
    };

    public static string TheaterName(Theater t) => t switch
    {
        Theater.Temperate => "TEMPERATE",
        Theater.Snow => "SNOW",
        Theater.Urban => "URBAN",
        Theater.NewUrban => "NEWURBAN",
        Theater.Desert => "DESERT",
        Theater.Lunar => "LUNAR",
        _ => "TEMPERATE",
    };
}
