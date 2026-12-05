using System.Text.Json;
using KirovCartographer.Core.Mix;

namespace KirovCartographer.App;

public sealed class AppSettings
{
    public string GameDirectory { get; set; } = "";
    public string VeraMapsDirectory { get; set; } = "";
    public string LastOpenDirectory { get; set; } = "";
    public bool LoadGameDataAtStartup { get; set; } = true;
    public bool SidebarOpen { get; set; } = true;

    public static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KirovCartographer");
    private static string FilePath => Path.Combine(DataFolder, "settings.json");

    // settings saved by the app under its old name (Nyx MapForge) are carried over once
    private static void Migrate()
    {
        try
        {
            var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NyxMapForge", "settings.json");
            if (!File.Exists(FilePath) && File.Exists(old)) { Directory.CreateDirectory(DataFolder); File.Copy(old, FilePath); }
        }
        catch { }
    }

    public static AppSettings Load()
    {
        Migrate();
        AppSettings s;
        try { s = File.Exists(FilePath) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch { s = new(); }

        if (!GameFileSystem.LooksLikeGameFolder(s.GameDirectory))
            s.GameDirectory = DetectGameDirectory() ?? s.GameDirectory;
        if (string.IsNullOrWhiteSpace(s.VeraMapsDirectory) || !Directory.Exists(s.VeraMapsDirectory))
            s.VeraMapsDirectory = GameLocator.FindVeraMaps() ?? s.VeraMapsDirectory;
        return s;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* settings are a convenience */ }
    }

    public static string? DetectGameDirectory()
    {
        try { return GameLocator.FindBest()?.Path; } catch { return null; }
    }
}
