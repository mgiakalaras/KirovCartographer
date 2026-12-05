using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KirovCartographer.Core.Analysis;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Rules;

namespace KirovCartographer.App;

/// <summary>🏆 Check page: balance report for every player and the friendly map checker.</summary>
public sealed partial class MainWindow
{
    private TextBlock _scoreText = null!, _scoreVerdict = null!, _checkStale = null!;
    private StackPanel _metricsPanel = null!;
    private Grid _playersGrid = null!;
    private ListBox _issueList = null!;
    private CheckBox _showTerritory = null!, _showRoutes = null!, _showIssues = null!;
    private ComboBox _checkToleranceBox = null!;
    private BalanceReport? _report;
    private List<MapIssue> _issues = new();
    private HashSet<string>? _navalIds, _techIds;

    private FrameworkElement BuildCheckPage()
    {
        var page = new DockPanel();
        var footer = new StackPanel { Margin = new Thickness(12, 6, 12, 10) };
        var run = Btn("🏆 Check this map", (_, _) => RunCheck(showOverlay: true), "Run the balance report and the map checker");
        if (FindResourceSafe("AccentButton") is Style accent) run.Style = accent;
        run.Padding = new Thickness(10, 9, 10, 9);
        run.FontSize = 14;
        footer.Children.Add(run);
        _checkStale = Note("");
        footer.Children.Add(_checkStale);
        DockPanel.SetDock(footer, Dock.Bottom);
        page.Children.Add(new Border { Child = footer, BorderBrush = Theme.B(Theme.Border), BorderThickness = new Thickness(0, 1, 0, 0) });
        DockPanel.SetDock(page.Children[^1], Dock.Bottom);

        var p = new StackPanel { Margin = new Thickness(12, 0, 12, 12) };

        var score = Section(p, "Balance");
        var scoreRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        _scoreText = new TextBlock { Text = "–", FontSize = 34, FontWeight = FontWeights.Bold, Foreground = Theme.B(Theme.Dim) };
        _scoreVerdict = new TextBlock { Text = "Not checked yet", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Foreground = Theme.B(Theme.Dim), TextWrapping = TextWrapping.Wrap, MaxWidth = 210 };
        scoreRow.Children.Add(_scoreText); scoreRow.Children.Add(_scoreVerdict);
        score.Children.Add(scoreRow);
        _checkToleranceBox = Combo(Tolerances.Select(t => (object)t.Label).ToArray(), Tolerances[1].Label);
        _checkToleranceBox.SelectionChanged += (_, _) => { if (_report is not null) RunCheck(showOverlay: _showTerritory.IsChecked == true); };
        score.Children.Add(Field("Allowed difference between players", _checkToleranceBox));
        _metricsPanel = new StackPanel();
        score.Children.Add(_metricsPanel);

        var players = Section(p, "Players");
        _playersGrid = new Grid();
        players.Children.Add(new ScrollViewer { Content = _playersGrid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        players.Children.Add(Note("Walking distances in cells from each base. Ore nearby = credits a harvester can reach within 30 cells."));

        var show = Section(p, "Show on the map");
        _showTerritory = new CheckBox { Content = "Territory (who gets there first; white = contested)", IsChecked = true };
        _showRoutes = new CheckBox { Content = "Route from each base to its first ore", IsChecked = true };
        _showIssues = new CheckBox { Content = "Problems found by the checker", IsChecked = true };
        foreach (var cb in new[] { _showTerritory, _showRoutes, _showIssues })
        {
            cb.Click += (_, _) => UpdateOverlays();
            show.Children.Add(cb);
        }
        show.Children.Add(Btn("Hide all", (_, _) => { _showTerritory.IsChecked = _showRoutes.IsChecked = _showIssues.IsChecked = false; UpdateOverlays(); }, "Clear the map overlays"));

        var issues = Section(p, "Map checker");
        _issueList = new ListBox { MinHeight = 60, MaxHeight = 260 };
        ScrollViewer.SetHorizontalScrollBarVisibility(_issueList, ScrollBarVisibility.Disabled);
        _issueList.ItemTemplate = IssueTemplate();
        _issueList.SelectionChanged += (_, _) =>
        {
            if (_issueList.SelectedItem is MapIssue { Cell: { } c }) { _view.CenterOn(c); DescribeCell(c, toStatus: true); }
        };
        issues.Children.Add(_issueList);
        issues.Children.Add(Note("Click a finding to jump to it on the map."));

        page.Children.Add(Scroll(p));
        return page;
    }

    private static DataTemplate IssueTemplate()
    {
        var f = new FrameworkElementFactory(typeof(TextBlock));
        f.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("."));
        f.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        f.SetValue(TextBlock.MarginProperty, new Thickness(0, 2, 0, 2));
        return new DataTemplate { VisualTree = f };
    }

    /// <summary>Everything the analysis needs to know about the game: ground data, overlay names, tech and naval units.</summary>
    private MapContext ContextFor(YrMap map)
    {
        if (_catalog is not null && (_navalIds is null || _techIds is null))
        {
            _navalIds = new HashSet<string>(_catalog.Rules.Sections.Where(s => string.Equals(s.Get("Naval"), "yes", StringComparison.OrdinalIgnoreCase)).Select(s => s.Name), StringComparer.OrdinalIgnoreCase);
            _techIds = new HashSet<string>(_catalog.Assets.Where(a => a.Category == AssetCategory.TechBuildings).Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
        }
        var gfx = GraphicsFor(map.Theater);
        return new MapContext
        {
            Heights = gfx is null ? null : new HeightField(gfx),
            Tiles = TilesFor(map.Theater),
            OverlayNames = _catalog?.OverlayNames ?? Array.Empty<string>(),
            TechIds = _techIds ?? new HashSet<string>(_view.TechIds, StringComparer.OrdinalIgnoreCase),
            NavalIds = _navalIds ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        };
    }

    private BalanceReport? AnalyzeQuietly(YrMap map)
    {
        if (map.StartPositions.Count < 2) return null;
        try { return BalanceReport.Analyze(map, ContextFor(map), CheckTolerance); }
        catch { return null; }
    }

    private double CheckTolerance => Tolerances[Math.Max(0, _checkToleranceBox.SelectedIndex)].Value;

    private void RunCheck(bool showOverlay)
    {
        if (_map is null) { SetStatus("Generate or open a map first."); return; }
        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        try
        {
            var ctx = ContextFor(_map);
            var report = _map.StartPositions.Count >= 2 ? BalanceReport.Analyze(_map, ctx, CheckTolerance) : null;
            _issues = MapChecker.Check(_map, ctx, report);
            if (report is not null) ShowBalance(report, showOverlay);
            else { _report = null; _scoreText.Text = "–"; _scoreVerdict.Text = "Needs at least 2 start positions"; _metricsPanel.Children.Clear(); _playersGrid.Children.Clear(); }
            _issueList.ItemsSource = _issues.Count > 0 ? _issues : new List<MapIssue> { new(IssueLevel.Tip, "No problems found. ✔") };
            _checkStale.Text = ctx.Heights is null ? "Tip: load the game data (Settings) for exact cliffs, slopes and water." : "";
            UpdateOverlays();
            int problems = _issues.Count(i => i.Level == IssueLevel.Problem), warnings = _issues.Count(i => i.Level == IssueLevel.Warning);
            SetStatus((report is null ? "" : $"Balance {report.Score}/100 ({(report.Fair ? "fair" : "not fair")}). ") +
                      (problems + warnings == 0 ? "The checker found no problems." : $"The checker found {problems} problem(s) and {warnings} warning(s)."));
        }
        catch (Exception ex) { SetStatus("The check failed: " + ex.Message); }
        finally { System.Windows.Input.Mouse.OverrideCursor = null; }
    }

    private void ShowBalance(BalanceReport r, bool showOverlay)
    {
        _report = r;
        _checkStale.Text = "";
        var good = Color.FromRgb(0x22, 0xC5, 0x5E); var bad = Color.FromRgb(0xF5, 0x9E, 0x0B);
        _scoreText.Text = r.Score.ToString();
        _scoreText.Foreground = Theme.B(r.Fair ? good : bad);
        _scoreVerdict.Text = r.Fair ? $"FAIR\nevery number within {r.Tolerance:P0}" : "NOT FAIR\nsee the red lines below";
        _scoreVerdict.Foreground = Theme.B(r.Fair ? good : bad);

        _metricsPanel.Children.Clear();
        foreach (var m in r.Metrics)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var icon = new TextBlock { Text = m.Pass ? "✔" : "✖", Width = 18, Foreground = Theme.B(m.Pass ? good : Theme.Accent), FontWeight = FontWeights.Bold };
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            text.Inlines.Add(new System.Windows.Documents.Run(m.Name + ": ") { FontWeight = FontWeights.SemiBold });
            text.Inlines.Add(new System.Windows.Documents.Run(m.Verdict) { Foreground = Theme.B(Theme.Dim) });
            row.Children.Add(text);
            _metricsPanel.Children.Add(row);
        }
        foreach (var n in r.Notes) _metricsPanel.Children.Add(Note(n));

        // players table
        _playersGrid.Children.Clear(); _playersGrid.ColumnDefinitions.Clear(); _playersGrid.RowDefinitions.Clear();
        string[] heads = { "", "Ore", "Ore nearby", "Expand", "Tech", "Enemy", "Room" };
        foreach (var _ in heads) _playersGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        void Cell(int row, int col, UIElement e) { Grid.SetRow(e, row); Grid.SetColumn(e, col); _playersGrid.Children.Add(e); }
        TextBlock T(string s, bool head = false) => new()
        {
            Text = s, FontSize = 12, Margin = new Thickness(0, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = Theme.B(head ? Theme.Dim : Theme.Text), FontWeight = head ? FontWeights.SemiBold : FontWeights.Normal,
        };
        _playersGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int c = 0; c < heads.Length; c++) Cell(0, c, T(heads[c], head: true));
        string D(double v) => v < 0 ? "—" : v.ToString("0.#");
        for (int i = 0; i < r.Players.Count; i++)
        {
            var pl = r.Players[i];
            _playersGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var dot = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 10, 2) };
            dot.Children.Add(new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = Theme.B(MapView.PlayerColors[i % MapView.PlayerColors.Length]), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            dot.Children.Add(new TextBlock { Text = $"P{pl.Player}", FontSize = 12, FontWeight = FontWeights.SemiBold });
            Cell(i + 1, 0, dot);
            Cell(i + 1, 1, T(D(pl.OreDistance)));
            Cell(i + 1, 2, T($"{pl.OreNearby:N0}"));
            Cell(i + 1, 3, T(D(pl.ExpansionDistance)));
            Cell(i + 1, 4, T(D(pl.TechDistance)));
            Cell(i + 1, 5, T(D(pl.EnemyDistance)));
            Cell(i + 1, 6, T(pl.BuildSpace.ToString()));
        }

        if (showOverlay) UpdateOverlays();
    }

    private void UpdateOverlays()
    {
        if (_map is null) return;
        _view.SetTerritory(_report is not null && _showTerritory.IsChecked == true ? _report.Territory : null);
        _view.Routes.Clear();
        if (_report is not null && _showRoutes.IsChecked == true) _view.Routes.AddRange(_report.OreRoutes);
        _view.IssueMarkers.Clear();
        if (_showIssues.IsChecked == true)
            foreach (var i in _issues.Where(i => i.Cell is not null && i.Level != IssueLevel.Tip))
                _view.IssueMarkers.Add((i.Cell!.Value, (int)i.Level));
        _view.InvalidateVisual();
    }

    /// <summary>The map changed: overlays of an older check would mislead, so they are hidden until the next check.</summary>
    private void InvalidateCheck()
    {
        if (_report is null && _issues.Count == 0) return;
        _report = null;
        _issues = new();
        _view.ClearAnalysis();
        if (_checkStale is not null) _checkStale.Text = "The map changed since the last check — click Check again.";
    }

    /// <summary>Tournament mode refuses to save an unfair map.</summary>
    private bool PassesTournament()
    {
        if (_map is null || _tournamentCheck.IsChecked != true || !_map.IsMultiplayer) return true;
        if (_map.StartPositions.Count < 2) return true;
        var r = BalanceReport.Analyze(_map, ContextFor(_map), SelectedTolerance);
        if (r.Fair) return true;
        ShowBalance(r, showOverlay: true);
        ShowPanel("Check", toggle: false);
        MessageBox.Show(this,
            "Tournament mode is on, and this map is not fair yet, so it was not saved.\n\n" + r.Summary() +
            "\n\nFix the red lines (the Check page shows who is ahead), or turn off Tournament mode on the Random page.",
            "Kirov Cartographer — Tournament mode", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }
}
