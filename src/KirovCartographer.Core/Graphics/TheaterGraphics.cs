// Theater graphics loading for RA2/YR. File naming, palette choice and NewTheater rules follow
// World-Altering Editor (https://github.com/CnCNet/WorldAlteringEditor) and its RA2/YR configuration,
// by Rami "Rampastring" Pasanen and contributors, GPL-3.0-or-later. See NOTICE.md.

using System.Collections.Concurrent;
using KirovCartographer.Core.Ini;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Mix;

namespace KirovCartographer.Core.Graphics;

public sealed record TheaterInfo(string Ini, string Ext, string IsoPal, string UnitPal, string TibPal, char Letter, string? FallbackExt = null);

/// <summary>A sprite ready to draw: SHP plus the palette it uses.</summary>
public sealed record Sprite(ShpFile Shp, Palette Palette);

/// <summary>Loads (and caches) terrain tiles, palettes and object sprites for one theater from the game files.</summary>
public sealed class TheaterGraphics
{
    public static TheaterInfo Info(Theater t) => t switch
    {
        Theater.Snow => new("snowmd.ini", ".sno", "isosno.pal", "unitsno.pal", "snow.pal", 'A'),
        Theater.Desert => new("desertmd.ini", ".des", "isodes.pal", "unitdes.pal", "desert.pal", 'D'),
        Theater.Urban => new("urbanmd.ini", ".urb", "isourb.pal", "uniturb.pal", "urban.pal", 'U'),
        Theater.NewUrban => new("urbannmd.ini", ".ubn", "isoubn.pal", "unitubn.pal", "urbann.pal", 'N', ".urb"),
        Theater.Lunar => new("lunarmd.ini", ".lun", "isolun.pal", "unitlun.pal", "lunar.pal", 'L'),
        _ => new("temperatmd.ini", ".tem", "isotem.pal", "unittem.pal", "temperat.pal", 'T'),
    };

    private static readonly string[] NewTheaterPrefixes = { "CA", "CT", "GA", "GT", "NA", "NT" };

    private readonly GameFileSystem _fs;
    private readonly IniDocument _rules, _art;
    private readonly List<(string File, int Count)> _tileSets = new();
    private readonly int[] _tileSetStart;
    private readonly ConcurrentDictionary<(int Tile, int Variant), TmpFile?> _tiles = new();
    private readonly ConcurrentDictionary<int, int> _variants = new();
    private readonly ConcurrentDictionary<string, Sprite?> _sprites = new(StringComparer.OrdinalIgnoreCase);

    public Theater Theater { get; }
    public TheaterInfo Th { get; }
    public Palette IsoPalette { get; }
    public Palette UnitPalette { get; }
    public Palette TiberiumPalette { get; }
    public Palette AnimPalette { get; }

    public TheaterGraphics(GameFileSystem fs, IniDocument rules, IniDocument art, Theater theater)
    {
        _fs = fs; _rules = rules; _art = art;
        Theater = theater;
        Th = Info(theater);

        Palette Pal(string name, Palette? fallback = null) =>
            fs.Read(name) is { } d ? new Palette(d) : fallback ?? throw new FileNotFoundException($"Palette {name} not found in the game files.");
        IsoPalette = Pal(Th.IsoPal);
        UnitPalette = Pal(Th.UnitPal, IsoPalette);
        TiberiumPalette = Pal(Th.TibPal, IsoPalette);
        AnimPalette = Pal("anim.pal", UnitPalette);

        var theaterIni = IniDocument.Parse(fs.ReadText(Th.Ini) ?? "");
        General = theaterIni.Find("General");
        for (int i = 0; i < 10000; i++)
        {
            var s = theaterIni.Find($"TileSet{i:D4}");
            if (s is null) break;
            int.TryParse(s.Get("TilesInSet"), out int n);
            _tileSets.Add((s.Get("FileName") ?? "", Math.Max(0, n)));
            _setNames.Add(s.Get("SetName") ?? "");
        }
        _tileSetStart = new int[_tileSets.Count + 1];
        for (int i = 0; i < _tileSets.Count; i++) _tileSetStart[i + 1] = _tileSetStart[i] + _tileSets[i].Count;
    }

    /// <summary>[General] of the theater ini: which tile sets are water, shores, cliffs...</summary>
    public IniSection? General { get; }

    public int TileSetCount => _tileSets.Count;

    /// <summary>First tile index and tile count of a tile set.</summary>
    public (int Start, int Count) SetRange(int setId) =>
        setId >= 0 && setId < _tileSets.Count ? (_tileSetStart[setId], _tileSets[setId].Count) : (0, 0);

    private readonly List<string> _setNames = new();

    /// <summary>Tile-set number by its SetName in the theater ini (e.g. "Cliffs"), or -1.</summary>
    public int SetByName(string name) => _setNames.FindIndex(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Tile-set number named in [General] (e.g. "WaterSet", "ShorePieces"), or -1.</summary>
    public int GeneralSet(string key) => int.TryParse(General?.Get(key), out int v) ? v : -1;

    // ---------------- terrain tiles ----------------

    private string? TileBaseName(int tileIndex)
    {
        if (tileIndex < 0) return null;
        for (int set = 0; set < _tileSets.Count; set++)
        {
            int local = tileIndex - _tileSetStart[set];
            if (local >= 0 && local < _tileSets[set].Count)
                return _tileSets[set].File + (local + 1).ToString("D2");
        }
        return null;
    }

    private byte[]? LoadTileFile(string baseName) =>
        _fs.Read(baseName + Th.Ext) ?? (Th.FallbackExt is { } fb ? _fs.Read(baseName + fb) : null);

    /// <summary>Number of graphic variants of a tile (clear01, clear01a, clear01b...).</summary>
    public int VariantCount(int tileIndex) => _variants.GetOrAdd(tileIndex, t =>
    {
        var b = TileBaseName(t);
        if (b is null) return 0;
        int n = 0;
        for (int v = 0; v < 6; v++)
        {
            var name = v == 0 ? b : b + (char)('a' + v - 1);
            if (LoadTileFile(name) is null) break;
            n++;
        }
        return n;
    });

    public TmpFile? GetTile(int tileIndex, int variant) => _tiles.GetOrAdd((tileIndex, variant), key =>
    {
        var b = TileBaseName(key.Tile);
        if (b is null) return null;
        var data = LoadTileFile(key.Variant == 0 ? b : b + (char)('a' + key.Variant - 1));
        if (data is null) return null;
        try { return TmpFile.Parse(data); } catch { return null; }
    });

    // ---------------- object sprites ----------------

    private string ArtName(string id) =>
        _rules.Find(id)?.Get("Image") is { Length: > 0 } img ? img : id;

    private IniSection? ArtSection(string id) => _art.Find(ArtName(id)) ?? _art.Find(id);

    private static bool Yes(IniSection? s, string key) =>
        s?.Get(key) is { } v && (v.StartsWith("y", StringComparison.OrdinalIgnoreCase) || v.StartsWith("t", StringComparison.OrdinalIgnoreCase) || v == "1");

    private byte[]? LoadShp(string image, bool theaterFile, bool newTheater, bool hardcodedNewTheaterId)
    {
        string file = image + (theaterFile ? Th.Ext : ".shp");
        if ((newTheater || hardcodedNewTheaterId) && file.Length > 2)
        {
            var d = _fs.Read(file[..1] + Th.Letter + file[2..]);
            if (d is not null) return d;
            d = _fs.Read(file[..1] + 'G' + file[2..]);
            if (d is not null) return d;
        }
        return _fs.Read(file);
    }

    private Sprite? Make(byte[]? data, Palette pal) => data is not null && ShpFile.TryParse(data) is { } shp ? new Sprite(shp, pal) : null;

    /// <summary>Tree / rock / lamp post.</summary>
    public Sprite? Terrain(string id) => _sprites.GetOrAdd("T:" + id, _ =>
    {
        var art = ArtSection(id);
        var pal = Yes(_rules.Find(id), "SpawnsTiberium") ? UnitPalette : IsoPalette;
        // terrain objects are theater-specific in RA2 even when Theater= isn't written
        return Make(LoadShp(ArtName(id), theaterFile: true, false, false) ?? LoadShp(ArtName(id), false, false, false), pal);
    });

    /// <summary>Building main image (frame 0 = healthy).</summary>
    public Sprite? Building(string id) => _sprites.GetOrAdd("B:" + id, _ =>
    {
        var art = ArtSection(id);
        var image = art?.Get("Image") is { Length: > 0 } ai ? ai : ArtName(id);
        bool hard = NewTheaterPrefixes.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        var pal = Yes(art, "TerrainPalette") ? IsoPalette : UnitPalette;
        return Make(LoadShp(image, Yes(art, "Theater"), Yes(art, "NewTheater"), hard), pal);
    });

    // Westwood left a placeholder (a green cube labelled "Front") in some climate-specific building files,
    // e.g. ctlond06.shp (Tower of London, temperate). The game shows that cube too, so such buildings are skipped.
    private const string PlaceholderHash = "71565D154F0C620268E2D0B062D37C5842543562";

    /// <summary>True when this building's picture in this climate is Westwood's leftover placeholder cube.</summary>
    public bool IsPlaceholder(string id) => _placeholder.GetOrAdd(id, _ =>
    {
        var art = ArtSection(id);
        var image = art?.Get("Image") is { Length: > 0 } ai ? ai : ArtName(id);
        bool hard = NewTheaterPrefixes.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        var data = LoadShp(image, Yes(art, "Theater"), Yes(art, "NewTheater"), hard);
        if (data is null || ShpFile.TryParse(data) is not { Frames.Length: > 0 } shp || shp.Frames[0].Pixels is not { } px) return false;
        return Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(px)) == PlaceholderHash;
    });
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _placeholder = new(StringComparer.OrdinalIgnoreCase);

    public sealed record BuildingPart(Sprite Sprite, int X, int Y, bool Behind);

    /// <summary>Bib and animations (oil derrick pump, flags, lights...) drawn with a building.</summary>
    public IReadOnlyList<BuildingPart> BuildingParts(string id)
    {
        var art = ArtSection(id);
        var list = new List<BuildingPart>();
        if (art is null) return list;
        bool hard = NewTheaterPrefixes.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        var pal = Yes(art, "TerrainPalette") ? IsoPalette : UnitPalette;

        if (art.Get("BibShape") is { Length: > 0 } bib)
        {
            var s = _sprites.GetOrAdd("BIB:" + bib + id, _ => Make(LoadShp(bib, Yes(art, "Theater"), Yes(art, "NewTheater"), hard), pal));
            if (s is not null) list.Add(new BuildingPart(s, 0, 0, true));
        }

        foreach (var key in new[] { "ActiveAnim", "ActiveAnimTwo", "ActiveAnimThree", "ActiveAnimFour", "IdleAnim", "IdleAnimTwo", "SuperAnim" })
        {
            if (art.Get(key) is not { Length: > 0 } anim) continue;
            var animArt = _art.Find(anim);
            var animImage = animArt?.Get("Image") is { Length: > 0 } im ? im : anim;
            var s = _sprites.GetOrAdd("A:" + anim + ":" + id, _ =>
                Make(LoadShp(animImage, Yes(animArt, "Theater"), Yes(animArt, "NewTheater") || Yes(art, "NewTheater"), hard), pal));
            if (s is null) continue;
            int.TryParse(art.Get(key + "X"), out int x);
            int.TryParse(art.Get(key + "Y"), out int y);
            int.TryParse(art.Get(key + "ZAdjust"), out int z);
            list.Add(new BuildingPart(s, x, y, false));
        }
        return list;
    }

    /// <summary>Overlay by type number (ore, gems, walls, fences, crates...).</summary>
    public Sprite? Overlay(string id, bool tiberium, bool wall) => _sprites.GetOrAdd("O:" + id, _ =>
    {
        var art = ArtSection(id);
        var image = art?.Get("Image") is { Length: > 0 } ai ? ai : ArtName(id);
        var pal = wall ? UnitPalette : tiberium ? TiberiumPalette : IsoPalette;
        return Make(LoadShp(image, Yes(art, "Theater"), Yes(art, "NewTheater"), false), pal);
    });

    /// <summary>Infantry or SHP vehicles. Returns null for voxel vehicles (drawn as markers for now).</summary>
    public Sprite? Unit(string id) => _sprites.GetOrAdd("U:" + id, _ =>
    {
        if (Yes(_rules.Find(id), "Voxel")) return null;
        var art = ArtSection(id);
        var image = art?.Get("Image") is { Length: > 0 } ai ? ai : ArtName(id);
        return Make(LoadShp(image, false, false, false), UnitPalette);
    });

    // ---------------- voxel vehicles ----------------

    private readonly ConcurrentDictionary<string, (VxlFile, HvaFile)?> _vxl = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string, int), VoxelImage?> _voxelImages = new();
    private VplFile? _vpl;
    private bool _vplLoaded;

    private (VxlFile, HvaFile)? LoadVxl(string name) => _vxl.GetOrAdd(name, n =>
    {
        var v = _fs.Read(n + ".vxl");
        var h = _fs.Read(n + ".hva");
        if (v is null || h is null) return null;
        var vx = VxlFile.TryParse(v);
        var hv = HvaFile.TryParse(h);
        return vx is not null && hv is not null ? (vx, hv) : null;
    });

    /// <summary>A voxel vehicle (body + turret + barrel) rendered at a facing (0-255). Cached in 32 directions.</summary>
    public VoxelImage? Voxel(string id, int facing)
    {
        int f32 = ((facing + 4) / 8) & 31;
        return _voxelImages.GetOrAdd((id.ToUpperInvariant(), f32), key =>
        {
            if (!_vplLoaded) { _vpl = _fs.Read("voxels.vpl") is { } d ? VplFile.TryParse(d) : null; _vplLoaded = true; }
            var image = ArtSection(id)?.Get("Image") is { Length: > 0 } ai ? ai : ArtName(id);
            var parts = new List<(VxlFile, HvaFile)>();
            if (LoadVxl(image) is { } body) parts.Add(body); else return null;
            if (LoadVxl(image + "tur") is { } tur) parts.Add(tur);
            if (LoadVxl(image + "barl") is { } barl) parts.Add(barl);
            try { return VoxelRenderer.Render(parts, UnitPalette, _vpl, key.Item2 * 8); } catch { return null; }
        });
    }

    public bool IsWall(string overlayId) => Yes(_rules.Find(overlayId), "Wall");
    public bool IsTiberium(string overlayId) => Yes(_rules.Find(overlayId), "Tiberium");
    public bool IsCrate(string overlayId) => Yes(_rules.Find(overlayId), "Crate");
}
