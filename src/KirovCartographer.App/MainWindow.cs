using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Mix;
using KirovCartographer.Core.Mods;
using KirovCartographer.Core.Rules;

namespace KirovCartographer.App;

public enum EditTool { Select, Ore, Gems, EraseOverlay, Starts, Place, Delete, Ground, Height, Plateau, Ramp, Bridge, Road, CopyArea }

public sealed partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly MapView _view = new();
    private readonly MapMods _mods = new();

    private GameFileSystem? _fs;
    private GameCatalog? _catalog;
    private readonly Dictionary<Theater, TileClassifier> _tileCache = new();

    private YrMap? _map;
    private string? _mapPath;        // file the map was opened from / last saved to
    private bool _dirty;
    private EditTool _tool = EditTool.Select;
    private readonly Random _rng = new();
    private readonly Stack<Snapshot> _undo = new();
    private int _dragStart = -1;

    // ---- controls we read later ----
    private TextBox _nameBox = null!, _widthBox = null!, _heightBox = null!, _seedBox = null!;
    private ComboBox _playersBox = null!, _theaterBox = null!, _cratesBox = null!, _oreBox = null!, _brushBox = null!;
    private ComboBox _categoryBox = null!, _ownerBox = null!;
    private CheckBox _gemsCheck = null!, _treesCheck = null!, _keepSeedCheck = null!;
    private Slider _treeSlider = null!;
    private TextBox _customIni = null!, _gameDirBox = null!, _searchBox = null!;
    private ListBox _presetList = null!, _assetList = null!;
    private TextBlock _status = null!, _hoverText = null!, _catalogStatus = null!, _mapInfo = null!;
    private readonly Dictionary<EditTool, ToggleButton> _toolButtons = new();
    private readonly Dictionary<string, FrameworkElement> _panels = new();
    private readonly Dictionary<string, ToggleButton> _panelButtons = new();

    public MainWindow()
    {
        Title = "Kirov Cartographer — Red Alert 2 / Yuri's Revenge map generator & editor";
        Width = 1440; Height = 900;
        MinWidth = 1000; MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Theme.B(Theme.Bg);
        Foreground = Theme.B(Theme.Text);
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        Icon = EmbeddedImage("KirovCartographer.app.ico");
        Content = BuildLayout();

        _view.HoverChanged += OnHover;
        _view.CellPressed += OnCellPressed;
        _view.StrokeEnded += OnStrokeEnded;
        KeyDown += OnKey;
        Closing += OnClosing;
        Loaded += async (_, _) =>
        {
            if (!GameFileSystem.LooksLikeGameFolder(_settings.GameDirectory))
            {
                ShowPanel("Settings", toggle: false);
                SetStatus("Welcome! Red Alert 2 / Yuri's Revenge was not found automatically — click \"Find automatically\" or \"Browse…\" in Settings.");
                return;
            }
            if (_settings.LoadGameDataAtStartup) await LoadGameDataAsync(silent: true);
        };

        SelectTool(EditTool.Select);
        ShowPanel("Random", toggle: false);
        if (!_settings.SidebarOpen) SetSidebar(false);
        SetStatus("Ready. Generate a map, or open an existing one.");
    }

    // =====================================================================
    // Layout
    //   top bar      : brand · file actions · undo ............ view · settings
    //   tools row    : Edit | Resources | Terrain tools · options of the active tool
    //   left         : icon rail (pages) + the page itself
    //   centre/right : map view · properties of the selection
    //   bottom       : status · map summary · cell under the mouse
    // =====================================================================

    private Border _sidebarHost = null!;
    private TextBlock _pageTitle = null!, _pageHint = null!, _toolHint = null!;
    private StackPanel _toolOptions = null!;
    private FrameworkElement _groundOptions = null!, _brushOptions = null!;

    private static readonly (string Name, string Icon, string Hint)[] Pages =
    {
        ("Library", "📚", "Every map in your game: open one to view or edit it."),
        ("Random", "⚡", "A new random map, with its time of day and random events. Every player gets the same fair layout."),
        ("Edit", "✏", "Every editing tool: objects, resources, terrain, height, cliffs, and the game's assets to place."),
        ("Check", "🏆", "Is the map fair? Balance report for every player, and a map checker that finds anything broken."),
        ("Mods", "🧩", "Rules written into the map: crates, ore, CnCNet presets, custom INI."),
        ("Settings", "⚙", "Game folder, save folders and start-up options."),
    };

    private UIElement BuildLayout()
    {
        var root = new DockPanel();

        var top = BuildTopBar();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);


        var statusBar = new Border
        {
            Background = Theme.B(Theme.Panel), BorderBrush = Theme.B(Theme.Border), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(10, 4, 10, 4),
        };
        var sb = new DockPanel();
        _hoverText = new TextBlock { Foreground = Theme.B(Theme.Dim), Margin = new Thickness(16, 0, 0, 0) };
        DockPanel.SetDock(_hoverText, Dock.Right);
        sb.Children.Add(_hoverText);
        _mapInfo = new TextBlock { Foreground = Theme.B(Theme.Dim), Margin = new Thickness(16, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 620 };
        DockPanel.SetDock(_mapInfo, Dock.Right);
        sb.Children.Add(_mapInfo);
        _status = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        sb.Children.Add(_status);
        statusBar.Child = sb;
        DockPanel.SetDock(statusBar, Dock.Bottom);
        root.Children.Add(statusBar);

        var rail = BuildRail();
        DockPanel.SetDock(rail, Dock.Left);
        root.Children.Add(rail);

        _sidebarHost = BuildSidebar();
        DockPanel.SetDock(_sidebarHost, Dock.Left);
        root.Children.Add(_sidebarHost);

        var props = BuildPropertiesPanel();
        DockPanel.SetDock(props, Dock.Right);
        root.Children.Add(props);

        var viewBorder = new Border { Child = _view, BorderBrush = Theme.B(Theme.Border), BorderThickness = new Thickness(1, 0, 0, 0) };
        root.Children.Add(viewBorder);
        return root;
    }

    private UIElement BuildTopBar()
    {
        var bar = new DockPanel { Margin = new Thickness(8, 5, 8, 5), LastChildFill = false };
        var border = new Border { Background = Theme.B(Theme.Panel), Child = bar };

        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 18, 0) };
        if (EmbeddedImage("KirovCartographer.logo.png") is { } logo)
            brand.Children.Add(new Image { Source = logo, Width = 30, Height = 30, Margin = new Thickness(0, 0, 8, 0) });
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = "KIROV", FontWeight = FontWeights.Bold, FontSize = 15, Foreground = Theme.B(Theme.Accent) });
        title.Children.Add(new TextBlock { Text = " CARTOGRAPHER", FontWeight = FontWeights.SemiBold, FontSize = 15 });
        names.Children.Add(title);
        names.Children.Add(new TextBlock { Text = "by Nyx Systems", FontSize = 10, Foreground = Theme.B(Theme.Dim), Margin = new Thickness(1, -2, 0, 0) });
        brand.Children.Add(names);
        DockPanel.SetDock(brand, Dock.Left);
        bar.Children.Add(brand);

        var file = new StackPanel { Orientation = Orientation.Horizontal };
        file.Children.Add(Btn("⚡ New random", (_, _) => { ShowPanel("Random", toggle: false); Generate(); }, "Generate a new random map with the settings in the Random page"));
        file.Children.Add(Btn("📂 Open…", (_, _) => OpenMap(), "Open a .map / .yrm / .mpr file (or use the Library page for the game's own maps)"));

        // Save + ▾ menu with the other destinations
        var save = Btn("💾 Save", (_, _) => SaveTo(SaveTarget.Original), "Save back to the file it came from (Ctrl+S)");
        save.Margin = new Thickness(2, 2, 0, 2);
        var more = Btn("▾", (_, _) => { }, "More ways to save");
        more.Margin = new Thickness(0, 2, 2, 2);
        more.Padding = new Thickness(7, 5, 7, 5);
        var menu = new ContextMenu();
        void Item(string text, SaveTarget t) { var mi = new MenuItem { Header = text }; mi.Click += (_, _) => SaveTo(t); menu.Items.Add(mi); }
        Item("Save to CnCNet  (game\\Maps\\Custom)", SaveTarget.CnCNet);
        Item("Save to VERA20k  (VERA20k\\Maps)", SaveTarget.Vera);
        Item("Save as…", SaveTarget.Choose);
        more.Click += (_, _) => { menu.PlacementTarget = more; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.IsOpen = true; };
        file.Children.Add(save);
        file.Children.Add(more);
        file.Children.Add(Separator());
        file.Children.Add(Btn("↶ Undo", (_, _) => Undo(), "Undo the last edit (Ctrl+Z)"));
        file.Children.Add(Btn("↷ Redo", (_, _) => Redo(), "Redo what was undone (Ctrl+Y)"));
        DockPanel.SetDock(file, Dock.Left);
        bar.Children.Add(file);

        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(Btn("⤢ Fit", (_, _) => _view.FitToView(), "Fit the whole map in the window (F)"));
        right.Children.Add(BuildGraphicsToggle());
        right.Children.Add(Btn("⚙ Settings", (_, _) => ShowPanel("Settings", toggle: false), "Game folder and save folders"));
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        return border;
    }

    private FrameworkElement BuildEditPage()
    {
        var page = new DockPanel { Margin = new Thickness(12, 0, 12, 12) };
        var top = new StackPanel();

        System.Windows.Controls.Primitives.UniformGrid Group(string caption)
        {
            top.Children.Add(Header(caption, top: top.Children.Count == 0 ? 2 : 10));
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(-2, 0, -2, 0) };
            top.Children.Add(grid);
            return grid;
        }
        var objects = Group("Objects");
        AddTool(objects, EditTool.Select, "🖱 Select", "Click to select, drag to move, Delete to remove (V)");
        AddTool(objects, EditTool.Place, "🏗 Place", "Place the asset picked in the list below (P)");
        AddTool(objects, EditTool.Delete, "✖ Delete", "Click an object or start position to delete it (D)");
        AddTool(objects, EditTool.Starts, "🚩 Starts", "Drag a start position; click empty ground to add one (S)");
        var res = Group("Resources");
        AddTool(res, EditTool.Ore, "⛏ Ore", "Paint ore (O)");
        AddTool(res, EditTool.Gems, "💎 Gems", "Paint gems (G)");
        AddTool(res, EditTool.EraseOverlay, "🧽 Erase", "Remove ore and gems (E)");
        var terrain = Group("Terrain");
        AddTool(terrain, EditTool.Ground, "🖌 Ground", "Paint grass, rough, sand, pavement or water/land with automatic shores (T)");
        AddTool(terrain, EditTool.Height, "⛰ Height", "Raise, lower or flatten the ground with smooth slopes (H)");
        AddTool(terrain, EditTool.Plateau, "🏔 Plateau", "Click an outline: the ground inside is raised with real cliffs and a ramp (C)");
        AddTool(terrain, EditTool.Ramp, "🛤 Ramp", "Click a cliff edge to cut a ramp up it there (R)");
        AddTool(terrain, EditTool.Bridge, "🌉 Bridge", "Click one bank, then the other: a bridge is built straight across (B)");
        AddTool(terrain, EditTool.Road, "🛣 Road", "Click points along the way, then Enter: a road follows them (W)");
        var clip = Group("Copy & paste");
        AddTool(clip, EditTool.CopyArea, "⬚ Copy area", "Drag over part of the map to copy its ground, ore and objects (A, then Ctrl+C)");
        var paste = Btn("📥 Paste", (_, _) => StartPaste(), "Paste the copied area: click where its top corner goes (Ctrl+V)");
        paste.HorizontalContentAlignment = HorizontalAlignment.Left; paste.Padding = new Thickness(8, 6, 6, 6);
        clip.Children.Add(paste);

        // options of the active tool
        top.Children.Add(Header("Tool options", top: 10));
        _toolOptions = new StackPanel();
        var ground = new StackPanel();
        ground.Children.Add(Field("Paint", BuildGroundCombo()));
        _groundOptions = ground;
        _brushBox = Combo(new object[] { 1, 2, 3, 4, 5, 6 }, 1);
        _brushBox.SelectionChanged += (_, _) => _view.BrushSize = (int)_brushBox.SelectedItem;
        _brushOptions = (FrameworkElement)Field("Brush size (keys 1–6)", _brushBox);
        _toolHint = new TextBlock { Foreground = Theme.B(Theme.Dim), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), FontSize = 12 };
        _toolOptions.Children.Add(_groundOptions);
        _toolOptions.Children.Add(BuildHeightOptions());
        _toolOptions.Children.Add(BuildBridgeOptions());
        _toolOptions.Children.Add(BuildRoadOptions());
        _toolOptions.Children.Add(_brushOptions);
        _toolOptions.Children.Add(_toolHint);
        top.Children.Add(_toolOptions);

        top.Children.Add(Header("Game assets (for 🏗 Place)", top: 12));
        DockPanel.SetDock(top, Dock.Top);
        page.Children.Add(top);

        var assets = BuildAssetsPanel();
        assets.Margin = new Thickness(0);
        page.Children.Add(assets);
        return page;
    }

    private void AddTool(Panel bar, EditTool tool, string text, string tip)
    {
        var b = new ToggleButton { Content = text, ToolTip = tip, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 6, 6, 6) };
        b.Click += (_, _) => SelectTool(tool);
        _toolButtons[tool] = b;
        bar.Children.Add(b);
    }

    private UIElement BuildRail()
    {
        var rail = new DockPanel { Width = 64, Background = Theme.B(Theme.Bg), LastChildFill = false };
        var style = FindResourceSafe("RailButton") as Style;
        foreach (var (name, icon, hint) in Pages)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = icon, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, Foreground = null });
            content.Children.Add(new TextBlock { Text = name, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
            foreach (TextBlock t in content.Children)
                t.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(ToggleButton), 1) });
            var tb = new ToggleButton { Content = content, ToolTip = hint };
            if (style is not null) tb.Style = style;
            tb.Click += (_, _) => ShowPanel(name);
            _panelButtons[name] = tb;
            DockPanel.SetDock(tb, name == "Settings" ? Dock.Bottom : Dock.Top);
            rail.Children.Add(tb);
        }
        return new Border { Child = rail, BorderBrush = Theme.B(Theme.Border), BorderThickness = new Thickness(0, 0, 1, 0) };
    }

    private Border BuildSidebar()
    {
        var outer = new DockPanel { Width = 340, Background = Theme.B(Theme.Panel) };

        var head = new StackPanel { Margin = new Thickness(14, 12, 14, 6) };
        var titleRow = new DockPanel();
        var close = Btn("«", (_, _) => SetSidebar(false), "Hide this panel (click the page icon again to show it)");
        close.Padding = new Thickness(7, 2, 7, 2);
        DockPanel.SetDock(close, Dock.Right);
        titleRow.Children.Add(close);
        _pageTitle = new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(_pageTitle);
        head.Children.Add(titleRow);
        _pageHint = new TextBlock { Foreground = Theme.B(Theme.Dim), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
        head.Children.Add(_pageHint);
        DockPanel.SetDock(head, Dock.Top);
        outer.Children.Add(head);

        var host = new Grid();
        _panels["Library"] = BuildLibraryPanel();
        _panels["Random"] = BuildGeneratePage();
        _panels["Edit"] = BuildEditPage();
        _panels["Check"] = BuildCheckPage();
        _panels["Mods"] = Scroll(BuildModsPanel());
        _panels["Settings"] = Scroll(BuildSettingsPanel());
        foreach (var p in _panels.Values) host.Children.Add(p);
        outer.Children.Add(host);
        return new Border { Child = outer, BorderBrush = Theme.B(Theme.Border), BorderThickness = new Thickness(0, 0, 1, 0) };
    }

    /// <summary>A section with a header you can click to fold it away.</summary>
    private StackPanel Section(Panel parent, string title, bool open = true)
    {
        var body = new StackPanel { Margin = new Thickness(0, 2, 0, 4), Visibility = open ? Visibility.Visible : Visibility.Collapsed };
        var head = new ToggleButton
        {
            Content = new TextBlock { Text = title.ToUpperInvariant(), FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.B(Theme.Accent2) },
            IsChecked = open,
        };
        if (FindResourceSafe("SectionToggle") is Style st) head.Style = st;
        head.Click += (_, _) => body.Visibility = head.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        parent.Children.Add(head);
        parent.Children.Add(body);
        return body;
    }

    private FrameworkElement BuildGeneratePage()
    {
        var page = new DockPanel();

        // pinned at the bottom: the Generate button
        var footer = new StackPanel { Margin = new Thickness(12, 6, 12, 10) };
        var gen = Btn("⚡ Generate map", (_, _) => Generate(), "Create a new map with these settings");
        if (FindResourceSafe("AccentButton") is Style accent) gen.Style = accent;
        gen.Padding = new Thickness(10, 9, 10, 9);
        gen.FontSize = 14;
        footer.Children.Add(gen);
        footer.Children.Add(Note("Each click makes a new layout (tick \"Keep this seed\" to re-make the same one)."));
        DockPanel.SetDock(footer, Dock.Bottom);
        page.Children.Add(new Border { Child = footer, BorderBrush = Theme.B(Theme.Border), BorderThickness = new Thickness(0, 1, 0, 0) });
        DockPanel.SetDock(page.Children[^1], Dock.Bottom);

        var p = new StackPanel { Margin = new Thickness(12, 0, 12, 12) };
        AddModeAndCode(p);
        var basics = Section(p, "Basics");

        _nameBox = new TextBox { Text = "Kirov Random" };
        basics.Children.Add(Field("Map name", _nameBox));

        _widthBox = new TextBox { Text = "96" };
        _heightBox = new TextBox { Text = "96" };
        var size = new Grid();
        size.ColumnDefinitions.Add(new ColumnDefinition());
        size.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        size.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(_heightBox, 2);
        var x = new TextBlock { Text = " × ", VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.B(Theme.Dim) };
        Grid.SetColumn(x, 1);
        size.Children.Add(_widthBox); size.Children.Add(x); size.Children.Add(_heightBox);
        basics.Children.Add(Field("Size (width × height, 32–200)", size));

        _playersBox = Combo(new object[] { 2, 3, 4, 5, 6, 7, 8 }, 4);
        _theaterBox = Combo(Enum.GetValues<Theater>().Cast<object>().ToArray(), Theater.Temperate);
        basics.Children.Add(TwoColumns(Field("Players", _playersBox), Field("Climate", _theaterBox)));

        _seedBox = new TextBox { Text = _rng.Next(1, 999999).ToString() };
        var seedRow = new DockPanel();
        var dice = Btn("🎲", (_, _) => _seedBox.Text = _rng.Next(1, 999999).ToString(), "New random seed");
        dice.Margin = new Thickness(4, 2, 0, 2);
        DockPanel.SetDock(dice, Dock.Right);
        seedRow.Children.Add(dice);
        seedRow.Children.Add(_seedBox);
        basics.Children.Add(Field("Seed (same seed = same map)", seedRow));
        _keepSeedCheck = new CheckBox { Content = "Keep this seed", IsChecked = false, ToolTip = "Re-make the same map instead of a new one" };
        basics.Children.Add(_keepSeedCheck);

        var terrain = Section(p, "Terrain");
        var objects = Section(p, "Objects");
        AddGeneratorExtras(terrain, objects);

        _gemsCheck = new CheckBox { Content = "Gem field in the centre", IsChecked = true };
        terrain.Children.Add(_gemsCheck);
        _minesCheck = new CheckBox { Content = "Ore mines in the ore fields (ore regrows)", IsChecked = true,
                                     ToolTip = "An ore mine (TIBTRE) in the middle of every ore field, as on Westwood's maps. Gem fields have no mine in RA2." };
        terrain.Children.Add(_minesCheck);
        _treesCheck = new CheckBox { Content = "Scatter trees", IsChecked = true };
        terrain.Children.Add(_treesCheck);
        _treeSlider = new Slider { Minimum = 0, Maximum = 12, Value = 4, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0, 2, 0, 4) };
        terrain.Children.Add(Field("Tree amount", _treeSlider));

        // world: time of day and random events (they also apply to maps you open and save)
        var world = BuildWorldPanel();
        if (world is FrameworkElement fe) fe.Margin = new Thickness(0);
        p.Children.Add(world);

        page.Children.Add(Scroll(p));
        return page;
    }

    private static UIElement TwoColumns(UIElement a, UIElement b)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(b, 2);
        g.Children.Add(a); g.Children.Add(b);
        return g;
    }

    private UIElement BuildModsPanel()
    {
        var p = new StackPanel { Margin = new Thickness(12, 0, 12, 12) };
        p.Children.Add(Note("These rules are written into the map file and only apply while this map is played."));

        var quick = Section(p, "Quick options");
        _cratesBox = Combo(new object[] { "Game default", "Minimal (1 crate)", "Increased (8+)", "Extreme (40+)", "Crate madness (80+, fast respawn)" }, "Game default");
        quick.Children.Add(Field("Crates (turn Crates on in the lobby)", _cratesBox));
        _oreBox = Combo(new object[] { "Normal", "No regrowth (MegaWealth style)", "Fast regrowth" }, "Normal");
        quick.Children.Add(Field("Ore", _oreBox));

        var presets = Section(p, "CnCNet presets from your install");
        _presetList = new ListBox { Height = 190, SelectionMode = SelectionMode.Multiple };
        presets.Children.Add(_presetList);
        presets.Children.Add(Note("Tick any to bake them into the map (e.g. Map Code/Megawealth, Game Options/Crates/Extreme)."));

        var custom = Section(p, "Custom rules (INI)", open: false);
        _customIni = new TextBox
        {
            AcceptsReturn = true, AcceptsTab = true, Height = 150, TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"), FontSize = 12,
            Text = "; Example:\n; [HTNK]\n; Strength=600\n",
        };
        custom.Children.Add(_customIni);
        custom.Children.Add(Note("Any rulesmd.ini section/key. Applied last, so it wins over the options above."));
        return p;
    }

    private FrameworkElement BuildAssetsPanel()
    {
        var p = new DockPanel { Margin = new Thickness(12, 0, 12, 12) };
        var top = new StackPanel();

        _assetsStatus = Note("Game data not loaded — set the game folder in Settings.");
        top.Children.Add(_assetsStatus);

        _categoryBox = Combo(new object[] { "All" }, "All");
        _categoryBox.SelectionChanged += (_, _) => RefreshAssetList();
        _ownerBox = Combo(new object[] { "Neutral", "Special" }, "Neutral");
        _ownerBox.ToolTip = "Owner of buildings and units you place";
        top.Children.Add(TwoColumns(Field("Category", _categoryBox), Field("Owner", _ownerBox)));

        _searchBox = new TextBox { ToolTip = "Type part of a name or ID (e.g. derrick, HTNK)" };
        _searchBox.TextChanged += (_, _) => RefreshAssetList();
        top.Children.Add(Field("🔍 Search", _searchBox));

        DockPanel.SetDock(top, Dock.Top);
        p.Children.Add(top);

        var hint = Note("Pick an asset, then click on the map. Trees, walls and overlays can be painted by dragging. " +
                        "To swap an object: select it on the map, pick the new asset here, then use Replace.");
        DockPanel.SetDock(hint, Dock.Bottom);
        p.Children.Add(hint);

        _assetList = new ListBox { DisplayMemberPath = "Display", Margin = new Thickness(0, 4, 0, 0) };
        _assetList.SelectionChanged += (_, _) => { if (_assetList.SelectedItem is not null) SelectTool(EditTool.Place); };
        ScrollViewer.SetHorizontalScrollBarVisibility(_assetList, ScrollBarVisibility.Disabled);
        p.Children.Add(_assetList);
        return p;
    }

    private TextBlock _assetsStatus = null!;
    private CheckBox _minesCheck = null!;

    // ---------- small UI factories ----------

    private object? FindResourceSafe(string key) => TryFindResource(key);

    /// <summary>An image built into the app (icon, logo), or null.</summary>
    private static System.Windows.Media.Imaging.BitmapFrame? EmbeddedImage(string name)
    {
        try
        {
            var stream = typeof(MainWindow).Assembly.GetManifestResourceStream(name);
            return stream is null ? null : System.Windows.Media.Imaging.BitmapFrame.Create(stream, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        }
        catch { return null; }
    }

    private static Button Btn(string text, RoutedEventHandler click, string? tip = null)
    {
        var b = new Button { Content = text, ToolTip = tip };
        b.Click += click;
        return b;
    }

    private static UIElement Separator() =>
        new Border { Width = 1, Margin = new Thickness(8, 4, 8, 4), Background = Theme.B(Theme.Border) };

    private static ComboBox Combo(object[] items, object selected)
    {
        var c = new ComboBox();
        foreach (var i in items) c.Items.Add(i);
        c.SelectedItem = selected;
        return c;
    }

    private static TextBlock Header(string text, double top = 0) => new()
    {
        Text = text.ToUpperInvariant(), FontWeight = FontWeights.SemiBold, FontSize = 12,
        Foreground = Theme.B(Theme.Accent2), Margin = new Thickness(0, top, 0, 6),
    };

    private static TextBlock Note(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Theme.B(Theme.Dim), FontSize = 12, Margin = new Thickness(0, 4, 0, 4),
    };

    private static UIElement Field(string label, UIElement control)
    {
        var s = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        s.Children.Add(new TextBlock { Text = label, Foreground = Theme.B(Theme.Dim), FontSize = 12, Margin = new Thickness(0, 0, 0, 2) });
        s.Children.Add(control);
        return s;
    }

    private static ScrollViewer Scroll(UIElement content) =>
        new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    private string _currentPage = "Random";

    private void ShowPanel(string name, bool toggle = true)
    {
        // clicking the page that is already open folds the sidebar away (more room for the map)
        if (toggle && name == _currentPage && _sidebarHost.Visibility == Visibility.Visible) { SetSidebar(false); return; }
        _currentPage = name;
        foreach (var (k, v) in _panels) v.Visibility = k == name ? Visibility.Visible : Visibility.Collapsed;
        var page = Pages.First(pg => pg.Name == name);
        _pageTitle.Text = page.Icon + "  " + name;
        _pageHint.Text = page.Hint;
        SetSidebar(true);
    }

    private void SetSidebar(bool open)
    {
        _sidebarHost.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (k, b) in _panelButtons) b.IsChecked = open && k == _currentPage;
        if (_settings.SidebarOpen != open) { _settings.SidebarOpen = open; _settings.Save(); }
    }

    private static readonly Dictionary<EditTool, string> ToolHints = new()
    {
        [EditTool.Select] = "Click an object to select it · drag to move · Delete key removes it",
        [EditTool.Place] = "Click the map to place the asset picked in the Assets page",
        [EditTool.Delete] = "Click an object or start position to delete it",
        [EditTool.Starts] = "Drag a start position · click empty ground to add one",
        [EditTool.Ore] = "Drag to paint ore",
        [EditTool.Gems] = "Drag to paint gems",
        [EditTool.EraseOverlay] = "Drag to remove ore and gems",
        [EditTool.Ground] = "Drag to paint · water gets its shore when you release the mouse",
        [EditTool.Height] = "Each stroke raises / lowers one level (or flattens to where you start) · slopes are added around it",
        [EditTool.Plateau] = "Click points around an area · click the first point or press Enter to raise it with cliffs and a ramp",
        [EditTool.Ramp] = "Click on or next to a cliff edge: a ramp is cut there so units can drive up",
        [EditTool.Bridge] = "Click a bank (flat land at the water's edge), then the bank opposite, straight across",
        [EditTool.Road] = "Click points along the way · Enter lays the road · Backspace removes the last point · Esc cancels",
        [EditTool.CopyArea] = "Drag over an area to copy it (ground, height, ore and objects) · Ctrl+V pastes it · Esc cancels a paste",
    };

    private void SelectTool(EditTool tool)
    {
        _tool = tool;
        if (_pasting) CancelPaste();
        if (tool != EditTool.CopyArea && _view.AreaSelection is not null) { _view.AreaSelection = null; _view.InvalidateVisual(); }
        foreach (var (k, b) in _toolButtons) b.IsChecked = k == tool;
        bool brush = tool is EditTool.Ore or EditTool.Gems or EditTool.EraseOverlay or EditTool.Ground or EditTool.Height;
        if (tool is not (EditTool.Plateau or EditTool.Bridge or EditTool.Road) && _view.PathPoints.Count > 0) { _view.PathPoints.Clear(); _view.InvalidateVisual(); }
        _view.ShowBrush = brush;
        _view.Cursor = tool == EditTool.Select ? Cursors.Arrow : Cursors.Cross;
        _groundOptions.Visibility = tool == EditTool.Ground ? Visibility.Visible : Visibility.Collapsed;
        _heightOptions.Visibility = tool == EditTool.Height ? Visibility.Visible : Visibility.Collapsed;
        _bridgeOptions.Visibility = tool == EditTool.Bridge ? Visibility.Visible : Visibility.Collapsed;
        _roadOptions.Visibility = tool == EditTool.Road ? Visibility.Visible : Visibility.Collapsed;
        _brushOptions.Visibility = brush ? Visibility.Visible : Visibility.Collapsed;
        _toolHint.Text = tool == EditTool.Place && _assetList?.SelectedItem is GameAsset ga
            ? (_map is not null && ga.Category is AssetCategory.CivilianBuildings or AssetCategory.TechBuildings && GraphicsFor(_map.Theater)?.IsPlaceholder(ga.Id) == true
                ? $"⚠ {ga.Display}: in this climate the game's own picture for this building is a placeholder cube (a Westwood leftover), so it looks like that in the game too."
                : $"Placing {ga.Display} · click the map")
            : ToolHints[tool];
        if (tool == EditTool.Place && _assetList?.SelectedItem is null)
        {
            ShowPanel("Edit", toggle: false);
            SetStatus(_catalog is null ? "Set the game folder in Settings first, then pick something to place." : "Pick an asset to place.");
        }
    }

    private void SetStatus(string text) => _status.Text = text;
}
