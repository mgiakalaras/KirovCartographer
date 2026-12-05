using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using KirovCartographer.Core.Mix;

namespace KirovCartographer.App;

/// <summary>Settings page: where the game is installed (found automatically, or chosen by hand) and where maps are saved.</summary>
public sealed partial class MainWindow
{
    private TextBox _veraDirBox = null!;
    private StackPanel _gameChecks = null!;
    private ListBox _installList = null!;
    private TextBlock _cncnetMapsText = null!;
    private CheckBox _startupLoadCheck = null!;

    private FrameworkElement BuildSettingsPanel()
    {
        var p = new StackPanel { Margin = new Thickness(12) };

        p.Children.Add(Header("Game installation"));
        p.Children.Add(Note("Kirov Cartographer reads the game's own graphics, rules and maps from your Red Alert 2 / Yuri's Revenge folder " +
                            "(the one with ra2.mix and ra2md.mix). Nothing in it is changed."));

        _gameDirBox = new TextBox { Text = _settings.GameDirectory, ToolTip = "Your Red Alert 2 / Yuri's Revenge folder" };
        _gameDirBox.TextChanged += (_, _) => RefreshGameChecks();
        var dirRow = new DockPanel();
        var browse = Btn("Browse…", (_, _) => BrowseGameDir(), "Choose the game folder yourself");
        DockPanel.SetDock(browse, Dock.Right);
        dirRow.Children.Add(browse);
        dirRow.Children.Add(_gameDirBox);
        p.Children.Add(Field("Game folder", dirRow));

        _gameChecks = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        p.Children.Add(new Border
        {
            Background = Theme.B(Theme.Bg), BorderBrush = Theme.B(Theme.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 6, 10, 6), Child = _gameChecks,
        });

        var row = new UniformGrid2(2);
        row.Add(Btn("🔍 Find automatically", async (_, _) => await FindInstallsAsync(), "Search the registry, Steam libraries, EA app/Origin and the usual folders on every drive"));
        var load = Btn("⟳ Load game data", async (_, _) => await LoadGameDataAsync(silent: false), "Read the game files from this folder");
        if (FindResourceSafe("AccentButton") is Style accent) load.Style = accent;
        row.Add(load);
        p.Children.Add(row.Panel);

        _installList = new ListBox { DisplayMemberPath = "Display", MaxHeight = 120, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
        _installList.SelectionChanged += (_, _) =>
        {
            if (_installList.SelectedItem is GameInstall gi) _gameDirBox.Text = gi.Path;
        };
        p.Children.Add(_installList);

        _catalogStatus = Note("Game data not loaded yet.");
        p.Children.Add(_catalogStatus);

        _startupLoadCheck = new CheckBox { Content = "Load the game data when Kirov Cartographer starts", IsChecked = _settings.LoadGameDataAtStartup };
        _startupLoadCheck.Click += (_, _) => { _settings.LoadGameDataAtStartup = _startupLoadCheck.IsChecked == true; _settings.Save(); };
        p.Children.Add(_startupLoadCheck);

        p.Children.Add(Header("Where maps are saved", top: 16));
        _cncnetMapsText = Note("");
        p.Children.Add(Field("CnCNet (\"Save to CnCNet\")", _cncnetMapsText));

        _veraDirBox = new TextBox { Text = _settings.VeraMapsDirectory, ToolTip = "VERA20k's Maps folder" };
        _veraDirBox.LostFocus += (_, _) => { _settings.VeraMapsDirectory = _veraDirBox.Text.Trim(); _settings.Save(); };
        var veraRow = new DockPanel();
        var veraButtons = new StackPanel { Orientation = Orientation.Horizontal };
        veraButtons.Children.Add(Btn("Find", (_, _) =>
        {
            var v = GameLocator.FindVeraMaps();
            if (v is null) { SetStatus("VERA20k was not found in AppData\\Local\\Programs. Use Browse… to choose its Maps folder."); return; }
            _veraDirBox.Text = v; _settings.VeraMapsDirectory = v; _settings.Save();
            SetStatus("VERA20k maps folder: " + v);
        }, "Look for VERA20k in its usual place"));
        veraButtons.Children.Add(Btn("Browse…", (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = "Choose VERA20k's Maps folder" };
            if (Directory.Exists(_veraDirBox.Text)) dlg.InitialDirectory = _veraDirBox.Text;
            if (dlg.ShowDialog(this) != true) return;
            _veraDirBox.Text = dlg.FolderName; _settings.VeraMapsDirectory = dlg.FolderName; _settings.Save();
        }));
        DockPanel.SetDock(veraButtons, Dock.Right);
        veraRow.Children.Add(veraButtons);
        veraRow.Children.Add(_veraDirBox);
        p.Children.Add(Field("VERA20k maps folder (\"Save to VERA20k\")", veraRow));

        p.Children.Add(Header("About", top: 16));
        p.Children.Add(Note($"Kirov Cartographer {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)} by Nyx Systems · GPL-3.0. " +
                            "Graphics code based on World-Altering Editor by Rampastring and the CnCNet team (see NOTICE.md)."));

        RefreshGameChecks();
        return p;
    }

    /// <summary>Shows what the chosen folder contains: ✓ / ✗ for each part MapForge cares about.</summary>
    private void RefreshGameChecks()
    {
        if (_gameChecks is null) return;
        var dir = _gameDirBox.Text.Trim();
        var c = GameCheck.Of(dir);
        _gameChecks.Children.Clear();
        void Line(bool ok, string text, bool optional = false)
        {
            var t = new TextBlock
            {
                Text = (ok ? "✓  " : optional ? "–  " : "✗  ") + text, FontSize = 12, Margin = new Thickness(0, 1, 0, 1),
                Foreground = Theme.B(ok ? Theme.C("#69DB7C") : optional ? Theme.Dim : Theme.C("#FF6B6B")),
            };
            _gameChecks.Children.Add(t);
        }
        if (!c.Exists) { Line(false, string.IsNullOrWhiteSpace(dir) ? "No folder chosen" : "Folder not found"); }
        else
        {
            Line(c.Ra2, "Red Alert 2 files (ra2.mix)");
            Line(c.Yr, "Yuri's Revenge files (ra2md.mix)");
            Line(c.GameExe, "Game (gamemd.exe)", optional: true);
            Line(c.CnCNetClient, "CnCNet client", optional: true);
            Line(c.Ares, "Ares", optional: true);
            Line(c.Phobos, "Phobos", optional: true);
        }
        if (_cncnetMapsText is not null)
            _cncnetMapsText.Text = c.Usable ? Path.Combine(dir, "Maps", "Custom") + (c.MapsCustom ? "" : "  (will be created)") : "— choose the game folder first";
    }

    private async Task FindInstallsAsync()
    {
        SetStatus("Looking for Red Alert 2 / Yuri's Revenge…");
        var found = await Task.Run(() => { try { return GameLocator.FindAll(); } catch { return new List<GameInstall>(); } });
        _installList.Items.Clear();
        foreach (var f in found) _installList.Items.Add(f);
        _installList.Visibility = found.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (found.Count == 0)
        {
            SetStatus("No installation found automatically. Click Browse… and choose the folder that contains ra2md.mix.");
            MessageBox.Show(this, "Kirov Cartographer could not find Red Alert 2 / Yuri's Revenge automatically.\n\n" +
                                  "Click Browse… and choose the game folder (the one that contains ra2.mix and ra2md.mix).",
                "Kirov Cartographer", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _gameDirBox.Text = found[0].Path;
        if (found.Count > 1) _installList.SelectedIndex = 0;
        SetStatus(found.Count == 1 ? $"Found the game: {found[0].Path} ({found[0].Source})."
                                   : $"Found {found.Count} installations — pick one in the list, then Load game data.");
        if (found.Count == 1) await LoadGameDataAsync(silent: false);
    }

    /// <summary>Two buttons side by side, filling the width.</summary>
    private sealed class UniformGrid2
    {
        public readonly System.Windows.Controls.Primitives.UniformGrid Panel;
        public UniformGrid2(int columns) => Panel = new System.Windows.Controls.Primitives.UniformGrid { Columns = columns, Margin = new Thickness(-2, 4, -2, 0) };
        public void Add(UIElement e) => Panel.Children.Add(e);
    }
}
