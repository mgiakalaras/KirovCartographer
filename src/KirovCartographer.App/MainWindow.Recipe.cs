using System.Windows;
using System.Windows.Controls;
using KirovCartographer.Core.Analysis;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Mods;

namespace KirovCartographer.App;

/// <summary>Game modes, Tournament mode and shareable map codes (Random page), and the recipe ⇄ controls glue.</summary>
public sealed partial class MainWindow
{
    private ComboBox _modeBox = null!;
    private TextBlock _modeNote = null!;
    private CheckBox _tournamentCheck = null!;
    private ComboBox _toleranceBox = null!;
    private TextBox _codeBox = null!;
    private bool _applyingRecipe;

    private static readonly (string Label, double Value)[] Tolerances = { ("Strict (5 %)", 0.05), ("Normal (10 %)", 0.10), ("Relaxed (15 %)", 0.15) };

    private GameMode SelectedMode => GameModes.All[Math.Max(0, _modeBox.SelectedIndex)].Mode;
    private double SelectedTolerance => Tolerances[Math.Max(0, _toleranceBox.SelectedIndex)].Value;

    /// <summary>Game mode, Tournament mode and map code, at the top of the Random page.</summary>
    private void AddModeAndCode(Panel p)
    {
        var mode = Section(p, "Game mode");
        _modeBox = Combo(GameModes.All.Select(m => (object)m.Name).ToArray(), GameModes.All[0].Name);
        _modeNote = Note(GameModes.All[0].Description);
        _modeBox.SelectionChanged += (_, _) =>
        {
            _modeNote.Text = GameModes.Info(SelectedMode).Description;
            if (_applyingRecipe) return;
            RecipeToUi(GameModes.Apply(RecipeFromUi(), SelectedMode));
            SetStatus($"Game mode: {GameModes.Info(SelectedMode).Name}. The options below were set for it — change any you like.");
        };
        mode.Children.Add(_modeBox);
        mode.Children.Add(_modeNote);

        _tournamentCheck = new CheckBox
        {
            Content = "🏆 Tournament mode: only fair maps",
            ToolTip = "Keeps generating until every player's distances to ore, expansions, tech and enemies match, and refuses to save a map that isn't fair",
            Margin = new Thickness(0, 6, 0, 2),
        };
        _toleranceBox = Combo(Tolerances.Select(t => (object)t.Label).ToArray(), Tolerances[1].Label);
        _toleranceBox.ToolTip = "How much the players' numbers may differ";
        _toleranceBox.SelectionChanged += (_, _) => { if (_checkToleranceBox is not null) _checkToleranceBox.SelectedIndex = _toleranceBox.SelectedIndex; };
        mode.Children.Add(TwoColumns(_tournamentCheck, _toleranceBox));

        var code = Section(p, "Map code");
        _codeBox = new TextBox { FontFamily = new System.Windows.Media.FontFamily("Consolas"), ToolTip = "Share this code: pasting it re-creates the identical map" };
        var copy = Btn("📋", (_, _) =>
        {
            if (_codeBox.Text.Trim().Length == 0) { SetStatus("Generate a map first — its code appears here."); return; }
            try { Clipboard.SetText(_codeBox.Text.Trim()); SetStatus("Map code copied. Paste it on Discord: anyone with Kirov Cartographer can re-create this map."); }
            catch { SetStatus("Could not reach the clipboard — select the code and press Ctrl+C."); }
        }, "Copy the code");
        var use = Btn("⤵ Make", (_, _) => UseMapCode(), "Re-create the map from the code in the box");
        copy.Margin = use.Margin = new Thickness(4, 2, 0, 2);
        var row = new DockPanel();
        DockPanel.SetDock(use, Dock.Right); DockPanel.SetDock(copy, Dock.Right);
        row.Children.Add(use); row.Children.Add(copy); row.Children.Add(_codeBox);
        code.Children.Add(row);
        code.Children.Add(Note("The code holds the seed and every setting on this page (not the map name or custom INI). " +
                               "Paste a friend's code and click Make to get the same map. Codes match within the same version of the app."));
    }

    private MapRecipe RecipeFromUi()
    {
        int.TryParse(_widthBox.Text, out int w);
        int.TryParse(_heightBox.Text, out int h);
        int.TryParse(_seedBox.Text, out int seed);
        int.TryParse(_earliestBox.Text, out int early);
        int.TryParse(_latestBox.Text, out int late);
        return new MapRecipe
        {
            Players = (int)_playersBox.SelectedItem, Theater = (Theater)_theaterBox.SelectedItem,
            Width = Math.Clamp(w, 32, 200), Height = Math.Clamp(h, 32, 200), Seed = Math.Clamp(seed, 0, 0xFFFFFF),
            Water = WaterModes[Math.Max(0, _waterBox.SelectedIndex)].Mode, WaterAmount = (int)Math.Round(_waterSlider.Value * 10),
            Cliffs = Math.Max(0, _cliffsBox.SelectedIndex), Mountains = Math.Max(0, _mountainsBox.SelectedIndex),
            Hills = Math.Max(0, _hillsBox.SelectedIndex), Ramps = _rampsCheck.IsChecked == true,
            Bridges = Math.Max(0, _bridgesBox.SelectedIndex), BridgeStyle = Math.Max(0, _bridgeStyleBox.SelectedIndex),
            Roads = Math.Max(0, _roadsBox.SelectedIndex), GroundVariety = _groundCheck.IsChecked == true,
            CenterGems = _gemsCheck.IsChecked == true, OreMines = _minesCheck.IsChecked == true,
            Trees = _treesCheck.IsChecked == true, TreeDensity = (int)_treeSlider.Value,
            TechPerPlayer = (int)_techBox.SelectedItem, TownsPerPlayer = (int)_townsBox.SelectedItem,
            Civilians = _lifeCheck.IsChecked == true, Animals = _animalsCheck.IsChecked == true,
            Dinosaurs = _dinoCheck.IsChecked == true, Boats = _boatsCheck.IsChecked == true,
            Crates = (CrateMode)Math.Max(0, _cratesBox.SelectedIndex), Ore = (OreMode)Math.Max(0, _oreBox.SelectedIndex),
            Time = Times[Math.Max(0, _timeBox.SelectedIndex)].Value,
            Nukes = (int)_nukesBox.SelectedItem, LightningStorms = (int)_stormsBox.SelectedItem, ElectricStorms = (int)_ionBox.SelectedItem,
            LightningBolts = (int)_boltsBox.SelectedItem, IronCurtains = (int)_curtainBox.SelectedItem, SupplyDrops = (int)_cratesDropBox.SelectedItem,
            DayNightCycle = _cycleCheck.IsChecked == true, CycleMinutes = (int)_cycleSlider.Value,
            EarliestMinute = Math.Clamp(early, 1, 180), LatestMinute = Math.Clamp(late, 2, 240), AvoidBases = _avoidBasesCheck.IsChecked == true,
            Mode = SelectedMode, Tournament = _tournamentCheck.IsChecked == true,
        };
    }

    private void RecipeToUi(MapRecipe r)
    {
        _applyingRecipe = true;
        try
        {
            _playersBox.SelectedItem = r.Players; _theaterBox.SelectedItem = r.Theater;
            _widthBox.Text = r.Width.ToString(); _heightBox.Text = r.Height.ToString(); _seedBox.Text = r.Seed.ToString();
            _waterBox.SelectedIndex = Array.FindIndex(WaterModes, m => m.Mode == r.Water); _waterSlider.Value = r.WaterAmount / 10.0;
            _cliffsBox.SelectedIndex = r.Cliffs; _mountainsBox.SelectedIndex = r.Mountains; _hillsBox.SelectedIndex = r.Hills;
            _rampsCheck.IsChecked = r.Ramps; _bridgesBox.SelectedIndex = r.Bridges; _bridgeStyleBox.SelectedIndex = r.BridgeStyle;
            _roadsBox.SelectedIndex = r.Roads; _groundCheck.IsChecked = r.GroundVariety;
            _gemsCheck.IsChecked = r.CenterGems; _minesCheck.IsChecked = r.OreMines; _treesCheck.IsChecked = r.Trees; _treeSlider.Value = r.TreeDensity;
            _techBox.SelectedItem = r.TechPerPlayer; _townsBox.SelectedItem = r.TownsPerPlayer;
            _lifeCheck.IsChecked = r.Civilians; _animalsCheck.IsChecked = r.Animals; _dinoCheck.IsChecked = r.Dinosaurs; _boatsCheck.IsChecked = r.Boats;
            _cratesBox.SelectedIndex = (int)r.Crates; _oreBox.SelectedIndex = (int)r.Ore;
            _timeBox.SelectedIndex = Array.FindIndex(Times, t => t.Value == r.Time);
            _nukesBox.SelectedItem = r.Nukes; _stormsBox.SelectedItem = r.LightningStorms; _ionBox.SelectedItem = r.ElectricStorms;
            _boltsBox.SelectedItem = r.LightningBolts; _curtainBox.SelectedItem = r.IronCurtains; _cratesDropBox.SelectedItem = r.SupplyDrops;
            _cycleCheck.IsChecked = r.DayNightCycle; _cycleSlider.Value = r.CycleMinutes;
            _earliestBox.Text = r.EarliestMinute.ToString(); _latestBox.Text = r.LatestMinute.ToString(); _avoidBasesCheck.IsChecked = r.AvoidBases;
            _modeBox.SelectedIndex = Array.FindIndex(GameModes.All, m => m.Mode == r.Mode);
            _tournamentCheck.IsChecked = r.Tournament;
        }
        finally { _applyingRecipe = false; }
    }

    private void UseMapCode()
    {
        if (!MapRecipe.TryParse(_codeBox.Text, out var r, out var error))
        {
            MessageBox.Show(this, error, "Kirov Cartographer", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        RecipeToUi(r);
        _keepSeedCheck.IsChecked = true;
        // the code's seed is already the fair one: don't let Tournament mode move to another seed
        Generate(fromCode: true);
        SetStatus($"Re-created the map from code {r.ToCode()}.");
    }

    /// <summary>Builds the generator options from a recipe (catalog lists, tiles and the map name added).</summary>
    private FlatMapOptions OptionsFor(MapRecipe r)
    {
        var o = new FlatMapOptions { Name = string.IsNullOrWhiteSpace(_nameBox.Text) ? "Kirov Random" : _nameBox.Text.Trim() };
        r.ApplyTo(o);
        if (r.Trees && _catalog is not null) o.TreeTypes = _catalog.TreesFor(r.Theater).Select(a => a.Id).ToList();
        var gfx = GraphicsFor(r.Theater);
        o.Tiles = gfx;
        if (_catalog is not null)
            GeneratorAssets.Fill(o, _catalog, gfx, r.Civilians, r.Animals, r.Dinosaurs, r.Boats);
        return o;
    }

    private (YrMap Map, string Notes, BalanceReport? Report, int Tries, int Seed) GenerateFrom(MapRecipe r, bool fromCode)
    {
        var o = OptionsFor(r);
        if (r.Tournament && !fromCode)
        {
            var map = Tournament.Generate(o, SelectedTolerance, maxTries: 25, out var report, out var notes, out int tries);
            return (map, notes, report, tries, o.Seed);
        }
        var m = FlatMapGenerator.Generate(o, out var n);
        return (m, n, null, 1, o.Seed);
    }
}
