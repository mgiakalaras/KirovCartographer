using KirovCartographer.Core.Graphics;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Mix;
using KirovCartographer.Core.Rules;

namespace KirovCartographer.Tests;

/// <summary>The game's files, when KC_GAME_DIR points at a Red Alert 2 / Yuri's Revenge folder.</summary>
public static class GameData
{
    public static string? Folder { get; } = Find();

    // KC_GAME_DIR, or else the game folder saved by the app (%AppData%\KirovCartographer\settings.json)
    private static string? Find()
    {
        if (Environment.GetEnvironmentVariable("KC_SKIP_GAME_TESTS") is { Length: > 0 }) return null; // quick run (build.bat)
        if (Environment.GetEnvironmentVariable("KC_GAME_DIR") is { Length: > 0 } d && GameFileSystem.LooksLikeGameFolder(d)) return d;
        try
        {
            var settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KirovCartographer", "settings.json");
            if (!File.Exists(settings)) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(settings));
            return doc.RootElement.TryGetProperty("GameDirectory", out var g) && g.GetString() is { Length: > 0 } dir && GameFileSystem.LooksLikeGameFolder(dir) ? dir : null;
        }
        catch { return null; }
    }

    private static readonly Lazy<(GameFileSystem Fs, GameCatalog Catalog)> Loaded = new(() =>
    {
        var fs = GameFileSystem.Open(Folder!);
        return (fs, GameCatalog.Load(fs));
    });

    public static GameFileSystem Fs => Loaded.Value.Fs;
    public static GameCatalog Catalog => Loaded.Value.Catalog;

    private static readonly Dictionary<Theater, TheaterGraphics> Gfx = new();

    public static TheaterGraphics Graphics(Theater t)
    {
        lock (Gfx)
        {
            if (!Gfx.TryGetValue(t, out var g)) Gfx[t] = g = new TheaterGraphics(Fs, Catalog.Rules, Catalog.Art, t);
            return g;
        }
    }
}
