using System.Windows;
using System.Windows.Controls;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Graphics;
using KirovCartographer.Core.Ini;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Mods;

namespace KirovCartographer.App;

/// <summary>World tab (time of day, random events) and the extra generator options.</summary>
public sealed partial class MainWindow
{
    // generator extras
    private ComboBox _waterBox = null!, _techBox = null!, _townsBox = null!, _cliffsBox = null!, _hillsBox = null!, _mountainsBox = null!;
    private CheckBox _rampsCheck = null!;
    private ComboBox _bridgesBox = null!, _bridgeStyleBox = null!, _roadsBox = null!;
    private Slider _waterSlider = null!;
    private CheckBox _lifeCheck = null!, _animalsCheck = null!, _dinoCheck = null!, _boatsCheck = null!, _groundCheck = null!;

    // world tab
    private ComboBox _timeBox = null!, _nukesBox = null!, _stormsBox = null!, _ionBox = null!, _boltsBox = null!, _curtainBox = null!, _cratesDropBox = null!;
    private CheckBox _cycleCheck = null!, _avoidBasesCheck = null!;
    private Slider _cycleSlider = null!;
    private TextBox _earliestBox = null!, _latestBox = null!;
    private IniSection? _baseLighting;

    private static readonly (string Label, WaterMode Mode)[] WaterModes =
    {
        ("Dry land", WaterMode.None), ("Lakes", WaterMode.Lakes), ("Rivers", WaterMode.Rivers),
        ("Continent (sea around)", WaterMode.Continent), ("Islands", WaterMode.Islands), ("Islands joined by land", WaterMode.IslandsLinked),
    };

    private static readonly (string Label, TimeOfDay Value)[] Times =
    {
        ("Keep map's lighting", TimeOfDay.KeepMapLighting), ("Day", TimeOfDay.Day), ("Morning", TimeOfDay.Morning),
        ("Golden afternoon", TimeOfDay.GoldenAfternoon), ("Sunset", TimeOfDay.Sunset), ("Dusk", TimeOfDay.Dusk),
        ("Overcast", TimeOfDay.Overcast), ("Moonlit night", TimeOfDay.MoonlitNight), ("Dark night", TimeOfDay.DarkNight),
        ("Cold winter", TimeOfDay.ColdWinter),
    };

    /// <summary>Terrain and object options added to the Generate panel.</summary>
    private void AddGeneratorExtras(Panel p, Panel objects)
    {
        _waterBox = Combo(WaterModes.Select(w => (object)w.Label).ToArray(), "Dry land");
        p.Children.Add(Field("Water", _waterBox));
        _waterSlider = new Slider { Minimum = 0, Maximum = 1, Value = 0.5, Margin = new Thickness(0, 2, 0, 4) };
        p.Children.Add(Field("Water amount", _waterSlider));
        _cliffsBox = Combo(new object[] { "None", "Some", "Many" }, "Some");
        _cliffsBox.ToolTip = "Raised plateaus ringed by real cliffs (Temperate, Snow, Desert, Urban)";
        _mountainsBox = Combo(new object[] { "None", "Some", "Many" }, "None");
        _mountainsBox.ToolTip = "Two cliff tiers: a smaller plateau on top of a big one (needs room: works best on bigger maps)";
        p.Children.Add(TwoColumns(Field("🏔 Plateaus", _cliffsBox), Field("🗻 Mountains", _mountainsBox)));
        _hillsBox = Combo(new object[] { "None", "Some", "Many" }, "Some");
        _hillsBox.ToolTip = "Gentle hills made of slope tiles; units drive over them anywhere";
        _rampsCheck = new CheckBox { Content = "Ramps up plateaus and mountains", IsChecked = true, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8),
                                     ToolTip = "Off: sheer cliffs all round, so the high ground can't be reached (it blocks movement and makes chokepoints)" };
        p.Children.Add(TwoColumns(Field("⛰ Hills", _hillsBox), _rampsCheck));
        _bridgesBox = Combo(new object[] { "None", "Where needed", "More" }, "Where needed");
        _bridgesBox.ToolTip = "Where needed: link every base across water, and cross every river. More: extra crossings (and over lakes)";
        _bridgeStyleBox = Combo(new object[] { "By climate", "Wooden", "Concrete" }, "By climate");
        p.Children.Add(TwoColumns(Field("🌉 Bridges", _bridgesBox), Field("Bridge style", _bridgeStyleBox)));
        _roadsBox = Combo(new object[] { "None", "By climate", "Dirt roads", "Paved roads" }, "By climate");
        _roadsBox.ToolTip = "Roads from each base to the towns beside it and to its tech buildings. By climate: dirt in the countryside, paved on urban maps";
        p.Children.Add(Field("🛣 Roads", _roadsBox));
        _groundCheck = new CheckBox { Content = "Ground variety", IsChecked = true, ToolTip = "Sandy beaches, rough and dry grass patches, paved towns" };
        p.Children.Add(_groundCheck);

        p = objects;
        _techBox = Combo(new object[] { 0, 1, 2, 3 }, 1);
        _townsBox = Combo(new object[] { 0, 1, 2, 3 }, 1);
        p.Children.Add(TwoColumns(Field("Tech buildings / player", _techBox), Field("Towns / player", _townsBox)));
        _lifeCheck = new CheckBox { Content = "Civilians and civilian cars", IsChecked = true };
        _animalsCheck = new CheckBox { Content = "Animals (by climate)", IsChecked = true };
        _dinoCheck = new CheckBox { Content = "Dinosaurs (T-Rex, Brontosaurus)", IsChecked = false };
        _boatsCheck = new CheckBox { Content = "Boats on the water", IsChecked = true };
        p.Children.Add(_lifeCheck); p.Children.Add(_animalsCheck); p.Children.Add(_dinoCheck); p.Children.Add(_boatsCheck);
    }

    private TheaterGraphics? GraphicsFor(Theater t)
    {
        if (_fs is null || _catalog is null) return null;
        if (!_gfxCache.TryGetValue(t, out var gfx))
        {
            try { gfx = new TheaterGraphics(_fs, _catalog.Rules, _catalog.Art, t); } catch { gfx = null; }
            _gfxCache[t] = gfx;
        }
        return gfx;
    }

    private UIElement BuildWorldPanel()
    {
        var root = new StackPanel();
        var p = Section(root, "World · time of day");
        p.Children.Add(Note("Time of day and events are written into the map when you save — also for maps you opened from the Library."));
        _timeBox = Combo(Times.Select(t => (object)t.Label).ToArray(), "Keep map's lighting");
        _timeBox.SelectionChanged += (_, _) => ApplyTimeOfDay(preview: true);
        p.Children.Add(_timeBox);
        p.Children.Add(Note("Lighting values come from Westwood's own maps. The preview shows the result."));

        p = Section(root, "World · random events", open: false);
        object[] nums(int max) => Enumerable.Range(0, max + 1).Cast<object>().ToArray();
        _nukesBox = Combo(nums(5), 0); _stormsBox = Combo(nums(5), 0);
        p.Children.Add(TwoColumns(Field("☢ Nuclear strikes", _nukesBox), Field("⚡ Lightning storms", _stormsBox)));
        _ionBox = Combo(nums(3), 0); _boltsBox = Combo(nums(5), 0);
        p.Children.Add(TwoColumns(Field("🌩 Electric storms", _ionBox), Field("Lightning bursts", _boltsBox)));
        _curtainBox = Combo(nums(3), 0); _cratesDropBox = Combo(nums(10), 0);
        p.Children.Add(TwoColumns(Field("Iron Curtain flashes", _curtainBox), Field("🎁 Supply drops", _cratesDropBox)));

        p = Section(root, "World · day / night", open: false);
        _cycleCheck = new CheckBox { Content = "🌗 Day / night cycle (light fades over time)" };
        p.Children.Add(_cycleCheck);
        _cycleSlider = new Slider { Minimum = 3, Maximum = 20, Value = 8, IsSnapToTickEnabled = true, TickFrequency = 1 };
        p.Children.Add(Field("Minutes per phase", _cycleSlider));

        p = Section(root, "World · when events happen", open: false);
        _earliestBox = new TextBox { Text = "5" };
        _latestBox = new TextBox { Text = "30" };
        var times = new Grid();
        times.ColumnDefinitions.Add(new ColumnDefinition());
        times.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        times.ColumnDefinitions.Add(new ColumnDefinition());
        var dash = new TextBlock { Text = "  to  ", VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.B(Theme.Dim) };
        Grid.SetColumn(dash, 1); Grid.SetColumn(_latestBox, 2);
        times.Children.Add(_earliestBox); times.Children.Add(dash); times.Children.Add(_latestBox);
        p.Children.Add(Field("Between minute … and minute …", times));
        _avoidBasesCheck = new CheckBox { Content = "Keep strikes away from starting bases", IsChecked = true };
        p.Children.Add(_avoidBasesCheck);
        p.Children.Add(Note("Events are written as map triggers when you save, and fire at a random time (chosen with the map's seed). " +
                            "They work in multiplayer and skirmish."));
        return root;
    }

    private void ApplyTimeOfDay(bool preview)
    {
        if (_map is null) return;
        _map.OriginalLighting = _baseLighting;
        var t = Times[Math.Max(0, _timeBox.SelectedIndex)].Value;
        Lighting.Apply(_map, t);
        if (preview) MarkDirty();
    }

    private void ApplyEvents(YrMap map)
    {
        int.TryParse(_earliestBox.Text, out int early);
        int.TryParse(_latestBox.Text, out int late);
        int.TryParse(_seedBox.Text, out int seed);
        var ev = new RandomEvents
        {
            Nukes = (int)_nukesBox.SelectedItem,
            LightningStorms = (int)_stormsBox.SelectedItem,
            ElectricStorms = (int)_ionBox.SelectedItem,
            LightningBolts = (int)_boltsBox.SelectedItem,
            IronCurtains = (int)_curtainBox.SelectedItem,
            SupplyDrops = (int)_cratesDropBox.SelectedItem,
            DayNightCycle = _cycleCheck.IsChecked == true,
            CycleMinutes = (int)_cycleSlider.Value,
            EarliestMinute = Math.Clamp(early, 1, 180),
            LatestMinute = Math.Clamp(Math.Max(late, early + 1), 2, 240),
            AvoidBases = _avoidBasesCheck.IsChecked == true,
            Seed = seed,
        };
        ev.ApplyTo(map);
    }
}
