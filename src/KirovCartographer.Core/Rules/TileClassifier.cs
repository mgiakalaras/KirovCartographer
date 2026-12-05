using KirovCartographer.Core.Ini;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Mix;

namespace KirovCartographer.Core.Rules;

public enum TileKind : byte { Clear, Rough, Water, Shore, Cliff, Road, Pavement, Bridge, Other }

/// <summary>
/// Maps a tile index to what it looks like (water, cliff, road...) using the theater's tileset list
/// (temperatmd.ini, snowmd.ini...). Used to draw a readable schematic of loaded maps.
/// </summary>
public sealed class TileClassifier
{
    private readonly TileKind[] _kinds;

    private TileClassifier(TileKind[] kinds) => _kinds = kinds;

    public static readonly TileClassifier Empty = new(Array.Empty<TileKind>());

    public static string TheaterIni(Theater t) => t switch
    {
        Theater.Snow => "snowmd.ini",
        Theater.Urban => "urbanmd.ini",
        Theater.NewUrban => "urbannmd.ini",
        Theater.Desert => "desertmd.ini",
        Theater.Lunar => "lunarmd.ini",
        _ => "temperatmd.ini",
    };

    public static TileClassifier Load(GameFileSystem fs, Theater t)
    {
        var text = fs.ReadText(TheaterIni(t));
        return text is null ? Empty : FromIni(IniDocument.Parse(text));
    }

    public static TileClassifier FromIni(IniDocument ini)
    {
        var kinds = new List<TileKind>();
        for (int set = 0; set < 10000; set++)
        {
            var s = ini.Find($"TileSet{set:D4}");
            if (s is null) break;
            if (!int.TryParse(s.Get("TilesInSet"), out int count) || count < 0) count = 0;
            var kind = Classify(s.Get("SetName") ?? "");
            for (int i = 0; i < count; i++) kinds.Add(kind);
        }
        return new TileClassifier(kinds.ToArray());
    }

    private static TileKind Classify(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("bridge")) return TileKind.Bridge;
        if (n.Contains("shore") || n.Contains("beach")) return TileKind.Shore;
        if (n.Contains("water") || n.Contains("ocean") || n.Contains("river") || n.Contains("lake")) return TileKind.Water;
        if (n.Contains("cliff")) return TileKind.Cliff;
        if (n.Contains("road") || n.Contains("highway") || n.Contains("dirt") && n.Contains("track")) return TileKind.Road;
        if (n.Contains("pave") || n.Contains("parking") || n.Contains("sidewalk") || n.Contains("plaza") || n.Contains("city")) return TileKind.Pavement;
        if (n.Contains("rough") || n.Contains("rock") || n.Contains("crater")) return TileKind.Rough;
        if (n.Contains("clear") || n.Contains("grass") || n.Contains("ground") || n.Contains("snow") || n.Contains("sand")) return TileKind.Clear;
        return TileKind.Other;
    }

    public TileKind KindOf(int tileIndex) =>
        tileIndex >= 0 && tileIndex < _kinds.Length ? _kinds[tileIndex] : TileKind.Clear;
}
