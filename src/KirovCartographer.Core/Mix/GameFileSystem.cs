namespace KirovCartographer.Core.Mix;

/// <summary>
/// Looks up game files the way Yuri's Revenge does: loose files in the game folder first,
/// then expandmd##.mix (highest number first), ra2md.mix and ra2.mix with their inner archives.
/// Read-only.
/// </summary>
public sealed class GameFileSystem : IDisposable
{
    // Archives that may sit inside ra2md.mix / ra2.mix. Only the ones that exist get mounted.
    private static readonly string[] NestedNames =
    {
        "localmd.mix", "local.mix", "cachemd.mix", "cache.mix", "conqmd.mix", "conquer.mix",
        "genermd.mix", "generic.mix", "isogenmd.mix", "isogen.mix",
        "isotemmd.mix", "isotemp.mix", "temperatmd.mix", "temperat.mix", "tem.mix",
        "isosnomd.mix", "isosnow.mix", "snowmd.mix", "snow.mix", "sno.mix",
        "isourbmd.mix", "isourb.mix", "urbanmd.mix", "urban.mix", "urb.mix",
        "isoubnmd.mix", "isoubn.mix", "urbannmd.mix", "urbann.mix", "ubn.mix",
        "isodesmd.mix", "isodes.mix", "desertmd.mix", "desert.mix", "des.mix",
        "isolunmd.mix", "isolun.mix", "lunarmd.mix", "lunar.mix", "lun.mix",
    };

    private readonly List<MixArchive> _archives = new();
    private readonly List<MixArchive> _owned = new();

    public string GameDirectory { get; }
    public IReadOnlyList<MixArchive> Archives => _archives;

    private GameFileSystem(string gameDir) => GameDirectory = gameDir;

    public static bool LooksLikeGameFolder(string dir) =>
        Directory.Exists(dir) && File.Exists(Path.Combine(dir, "ra2md.mix")) && File.Exists(Path.Combine(dir, "ra2.mix"));

    public static GameFileSystem Open(string gameDir)
    {
        if (!LooksLikeGameFolder(gameDir))
            throw new DirectoryNotFoundException($"No Yuri's Revenge files (ra2md.mix, ra2.mix) in {gameDir}");

        var fs = new GameFileSystem(gameDir);
        var expands = Directory.GetFiles(gameDir, "expandmd*.mix")
            .OrderByDescending(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);
        foreach (var f in expands) fs.MountTop(f);
        fs.MountTop(Path.Combine(gameDir, "ra2md.mix"));
        fs.MountTop(Path.Combine(gameDir, "ra2.mix"));
        return fs;
    }

    private void MountTop(string path)
    {
        MixArchive mix;
        try { mix = MixArchive.Open(path); }
        catch { return; } // unreadable archive: skip, the rest still works
        _owned.Add(mix);
        _archives.Add(mix);
        MountNested(mix, depth: 0);
    }

    private void MountNested(MixArchive parent, int depth)
    {
        if (depth > 2) return;
        foreach (var name in NestedNames)
        {
            if (!parent.Contains(name)) continue;
            try
            {
                var inner = parent.OpenNested(name);
                if (inner is null) continue;
                _archives.Add(inner);
                MountNested(inner, depth + 1);
            }
            catch { /* skip damaged inner archive */ }
        }
    }

    public bool Exists(string fileName)
    {
        if (File.Exists(Path.Combine(GameDirectory, fileName))) return true;
        uint id = MixArchive.GetId(fileName);
        return _archives.Any(a => a.Ids.Contains(id));
    }

    public byte[]? Read(string fileName)
    {
        var loose = Path.Combine(GameDirectory, fileName);
        if (File.Exists(loose)) return File.ReadAllBytes(loose);
        uint id = MixArchive.GetId(fileName);
        foreach (var a in _archives)
        {
            var data = a.Read(id);
            if (data is not null) return data;
        }
        return null;
    }

    public string? ReadText(string fileName)
    {
        var b = Read(fileName);
        return b is null ? null : System.Text.Encoding.Latin1.GetString(b);
    }

    public void Dispose()
    {
        foreach (var a in _owned) a.Dispose();
    }
}
