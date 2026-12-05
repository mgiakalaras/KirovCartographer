using System.Text.RegularExpressions;
using Microsoft.Win32;
using KirovCartographer.Core.Mix;

namespace KirovCartographer.App;

/// <summary>A Red Alert 2 / Yuri's Revenge install found on this PC.</summary>
public sealed record GameInstall(string Path, string Source)
{
    public string Display => $"{Path}   ({Source})";
}

/// <summary>What a game folder contains, for the Settings page.</summary>
public sealed record GameCheck(bool Exists, bool Ra2, bool Yr, bool GameExe, bool Ares, bool Phobos, bool CnCNetClient, bool MapsCustom)
{
    public bool Usable => Ra2 && Yr;

    public static GameCheck Of(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return new(false, false, false, false, false, false, false, false);
        bool F(string name) => File.Exists(System.IO.Path.Combine(dir, name));
        return new(true, F("ra2.mix"), F("ra2md.mix"), F("gamemd.exe"), F("Ares.dll"), F("Phobos.dll"),
            F("CnCNetYRLauncher.exe") || F("clientdx.exe") || F("CnCNetClientDX.exe") || Directory.Exists(System.IO.Path.Combine(dir, "Resources", "Default Theme")) || Directory.Exists(System.IO.Path.Combine(dir, "INI", "Game Options")),
            Directory.Exists(System.IO.Path.Combine(dir, "Maps", "Custom")));
    }
}

/// <summary>
/// Finds Red Alert 2 / Yuri's Revenge installs: the Westwood registry keys (written by the original, Origin/EA app
/// and Steam installers), every Steam library, and the usual folders on every fixed drive.
/// </summary>
public static class GameLocator
{
    private static readonly string[] SteamFolderNames =
        { "Command & Conquer Red Alert II", "Command and Conquer Red Alert II", "Red Alert 2", "CnC Red Alert 2" };

    public static List<GameInstall> FindAll()
    {
        var found = new List<GameInstall>();
        void Add(string? path, string source)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                path = System.IO.Path.GetFullPath(path.Trim().Trim('"')).TrimEnd('\\', '/');
                if (File.Exists(path)) path = System.IO.Path.GetDirectoryName(path)!; // registry values often point at the .exe
                if (!GameFileSystem.LooksLikeGameFolder(path)) return;
                if (found.Any(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
                found.Add(new GameInstall(path, source));
            }
            catch { /* bad path in the registry or a drive that is not ready */ }
        }

        // 1. Westwood registry keys
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            foreach (var key in new[] { @"SOFTWARE\WOW6432Node\Westwood\Yuri's Revenge", @"SOFTWARE\Westwood\Yuri's Revenge",
                                        @"SOFTWARE\WOW6432Node\Westwood\Red Alert 2", @"SOFTWARE\Westwood\Red Alert 2" })
                try
                {
                    using var k = hive.OpenSubKey(key);
                    Add(k?.GetValue("InstallPath") as string, "registry");
                }
                catch { }

        // 2. EA app / Origin registry
        foreach (var key in new[] { @"SOFTWARE\WOW6432Node\EA Games\Command and Conquer Red Alert II",
                                    @"SOFTWARE\WOW6432Node\Electronic Arts\EA Games\Command and Conquer Red Alert II",
                                    @"SOFTWARE\WOW6432Node\EA Games\Command & Conquer Red Alert II" })
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(key);
                Add(k?.GetValue("Install Dir") as string, "EA app");
            }
            catch { }

        // 3. Steam: every library listed in libraryfolders.vdf
        foreach (var lib in SteamLibraries())
            foreach (var name in SteamFolderNames)
                Add(System.IO.Path.Combine(lib, "steamapps", "common", name), "Steam");

        // 4. Usual folders on every fixed drive
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var common = new List<string>
        {
            System.IO.Path.Combine(pf86, "Origin Games", "Command and Conquer Red Alert II"),
            System.IO.Path.Combine(pf86, "EA Games", "Command and Conquer Red Alert II"),
            System.IO.Path.Combine(pf, "EA Games", "Command and Conquer Red Alert II"),
            System.IO.Path.Combine(pf86, "EA Games", "Command & Conquer The Ultimate Collection", "Red Alert 2"),
            System.IO.Path.Combine(pf86, "Westwood", "Red Alert 2"),
            System.IO.Path.Combine(docs, "CnCNet", "Yuri's Revenge"),
        };
        foreach (var d in SafeDrives())
            foreach (var rel in new[] { @"Games\Red Alert 2", @"Games\Yuri's Revenge", @"Games\RA2", @"Games\CnCNet\Yuri's Revenge",
                                        @"CnCNet\Yuri's Revenge", @"Westwood\Red Alert 2", @"Red Alert 2", @"RA2",
                                        @"SteamLibrary\steamapps\common\Command & Conquer Red Alert II",
                                        @"Program Files (x86)\Steam\steamapps\common\Command & Conquer Red Alert II",
                                        @"EA Games\Command and Conquer Red Alert II", @"Origin Games\Command and Conquer Red Alert II" })
                common.Add(System.IO.Path.Combine(d, rel));
        foreach (var c in common) Add(c, "found on disk");

        return found;
    }

    /// <summary>The best install: Yuri's Revenge with Ares/CnCNet first, then any usable one.</summary>
    public static GameInstall? FindBest() =>
        FindAll().OrderByDescending(i => { var c = GameCheck.Of(i.Path); return (c.CnCNetClient ? 2 : 0) + (c.Ares ? 1 : 0); }).FirstOrDefault();

    /// <summary>VERA20k's Maps folder, if VERA20k is installed.</summary>
    public static string? FindVeraMaps()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var p in new[] { System.IO.Path.Combine(local, "Programs", "VERA20K", "Maps"), System.IO.Path.Combine(local, "Programs", "vera20k", "Maps") })
            if (Directory.Exists(p)) return p;
        var root = System.IO.Path.Combine(local, "Programs", "VERA20K");
        return Directory.Exists(root) ? System.IO.Path.Combine(root, "Maps") : null;
    }

    private static IEnumerable<string> SteamLibraries()
    {
        var roots = new List<string>();
        foreach (var (hive, key, value) in new[] { (Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
                                                   (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                                                   (Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath") })
            try
            {
                using var k = hive.OpenSubKey(key);
                if (k?.GetValue(value) is string s && Directory.Exists(s)) roots.Add(s.Replace('/', '\\'));
            }
            catch { }
        roots.Add(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));

        var libs = new List<string>();
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            libs.Add(root);
            var vdf = System.IO.Path.Combine(root, "steamapps", "libraryfolders.vdf");
            try
            {
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            }
            catch { }
        }
        return libs.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> SafeDrives()
    {
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); } catch { yield break; }
        foreach (var d in drives)
        {
            bool ok;
            try { ok = d.DriveType == DriveType.Fixed && d.IsReady; } catch { ok = false; }
            if (ok) yield return d.RootDirectory.FullName;
        }
    }
}
