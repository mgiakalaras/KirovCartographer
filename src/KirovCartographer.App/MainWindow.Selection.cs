using System.Windows;
using System.Windows.Controls;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Rules;

namespace KirovCartographer.App;

/// <summary>Select tool + properties panel: select, move, edit, replace and delete objects and start positions.</summary>
public sealed partial class MainWindow
{
    private MapObject? _selected;
    private int _selectedStart = -1;
    private CellPos _moveOffset;
    private bool _movePushedUndo;
    private bool _loadingProps;
    private bool _propsUndoPushed;

    private Border _propsPanel = null!;
    private TextBlock _propsTitle = null!, _propsInfo = null!;
    private ComboBox _propsOwner = null!, _propsFacing = null!, _propsMission = null!;
    private Slider _propsHealth = null!;
    private TextBlock _propsHealthText = null!;
    private FrameworkElement _propsOwnerRow = null!, _propsHealthRow = null!, _propsFacingRow = null!, _propsMissionRow = null!, _propsReplaceRow = null!;
    private Button _replaceOne = null!, _replaceAll = null!;

    private static readonly string[] DefaultHouses =
        { "Neutral", "Special", "Americans", "Alliance", "French", "Germans", "British", "Africans", "Arabs",
          "Confederation", "Russians", "YuriCountry" };

    private static readonly (string Label, int Value)[] Facings =
        { ("N", 0), ("NE", 32), ("E", 64), ("SE", 96), ("S", 128), ("SW", 160), ("W", 192), ("NW", 224) };

    private static readonly string[] Missions = { "Guard", "Area Guard", "Sleep", "Hunt", "Sticky", "Harmless" };

    private UIElement BuildPropertiesPanel()
    {
        var s = new StackPanel { Margin = new Thickness(12) };
        s.Children.Add(Header("Selected"));
        _propsTitle = new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, FontSize = 14 };
        s.Children.Add(_propsTitle);
        _propsInfo = Note("");
        s.Children.Add(_propsInfo);

        _propsOwner = new ComboBox();
        _propsOwner.SelectionChanged += (_, _) => PropsChanged();
        s.Children.Add(_propsOwnerRow = (FrameworkElement)Field("Owner", _propsOwner));

        _propsHealth = new Slider { Minimum = 1, Maximum = 256, IsSnapToTickEnabled = true, TickFrequency = 1 };
        _propsHealthText = new TextBlock { Foreground = Theme.B(Theme.Dim), FontSize = 12 };
        _propsHealth.ValueChanged += (_, _) => { _propsHealthText.Text = $"{(int)_propsHealth.Value} / 256"; PropsChanged(); };
        var hp = new StackPanel();
        hp.Children.Add(_propsHealth);
        hp.Children.Add(_propsHealthText);
        s.Children.Add(_propsHealthRow = (FrameworkElement)Field("Health", hp));

        _propsFacing = Combo(Facings.Select(f => (object)$"{f.Label} ({f.Value})").ToArray(), "E (64)");
        _propsFacing.SelectionChanged += (_, _) => PropsChanged();
        s.Children.Add(_propsFacingRow = (FrameworkElement)Field("Facing", _propsFacing));

        _propsMission = Combo(Missions.Cast<object>().ToArray(), "Guard");
        _propsMission.SelectionChanged += (_, _) => PropsChanged();
        s.Children.Add(_propsMissionRow = (FrameworkElement)Field("Mission", _propsMission));

        var rep = new StackPanel();
        _replaceOne = Btn("Replace with asset picked in Assets", (_, _) => ReplaceSelected(all: false));
        _replaceAll = Btn("Replace ALL of this type", (_, _) => ReplaceSelected(all: true));
        rep.Children.Add(_replaceOne);
        rep.Children.Add(_replaceAll);
        s.Children.Add(_propsReplaceRow = (FrameworkElement)Field("Replace", rep));

        var del = Btn("✖ Delete", (_, _) => DeleteSelected());
        del.Margin = new Thickness(0, 10, 0, 0);
        s.Children.Add(del);
        s.Children.Add(Note("Drag the selected object on the map to move it. Delete key removes it."));

        _propsPanel = new Border
        {
            Width = 270, Background = Theme.B(Theme.Panel), BorderBrush = Theme.B(Theme.Border),
            BorderThickness = new Thickness(1, 0, 0, 0), Child = Scroll(s), Visibility = Visibility.Collapsed,
        };
        return _propsPanel;
    }

    private void Select(MapObject? obj, int start = -1)
    {
        _selected = obj;
        _propsUndoPushed = false;
        _selectedStart = obj is null ? start : -1;
        _view.Selected = _selected;
        _view.SelectedStart = _selectedStart;
        _view.InvalidateVisual();
        RefreshProperties();
    }

    private void RefreshProperties()
    {
        if (_map is null || (_selected is null && _selectedStart < 0)) { _propsPanel.Visibility = Visibility.Collapsed; return; }
        _propsPanel.Visibility = Visibility.Visible;
        _loadingProps = true;
        try
        {
            if (_selectedStart >= 0)
            {
                _propsTitle.Text = $"Start position {_selectedStart + 1}";
                _propsInfo.Text = $"Cell {_map.StartPositions[_selectedStart]} — drag to move.";
                foreach (var r in new[] { _propsOwnerRow, _propsHealthRow, _propsFacingRow, _propsMissionRow, _propsReplaceRow })
                    r.Visibility = Visibility.Collapsed;
                return;
            }

            var o = _selected!;
            var name = _catalog?.Find(o.Type)?.Name;
            _propsTitle.Text = name is null || name == o.Type ? o.Type : $"{name} ({o.Type})";
            _propsInfo.Text = $"{o.Kind} · cell {o.Cell}" + (o.Kind == ObjectKind.Structure ? $" · {o.FootprintW}×{o.FootprintH}" : "");

            bool owned = o.Kind != ObjectKind.Terrain;
            _propsOwnerRow.Visibility = _propsHealthRow.Visibility = owned ? Visibility.Visible : Visibility.Collapsed;
            _propsFacingRow.Visibility = owned ? Visibility.Visible : Visibility.Collapsed;
            _propsMissionRow.Visibility = o.Kind is ObjectKind.Vehicle or ObjectKind.Infantry ? Visibility.Visible : Visibility.Collapsed;
            _propsReplaceRow.Visibility = Visibility.Visible;
            _replaceAll.Content = $"Replace ALL {o.Type} on the map";

            if (owned)
            {
                _propsOwner.Items.Clear();
                foreach (var h in HousesOfMap().Append(o.Owner).Distinct(StringComparer.OrdinalIgnoreCase)) _propsOwner.Items.Add(h);
                _propsOwner.SelectedItem = _propsOwner.Items.Cast<string>().First(h => h.Equals(o.Owner, StringComparison.OrdinalIgnoreCase));

                _propsHealth.Value = int.TryParse(o.Fields.ElementAtOrDefault(2), out int hp) ? Math.Clamp(hp, 1, 256) : 256;
                _propsHealthText.Text = $"{(int)_propsHealth.Value} / 256";

                int fi = FacingIndex(o.Kind);
                int facing = int.TryParse(o.Fields.ElementAtOrDefault(fi), out int f) ? f : 64;
                var nearest = Facings.OrderBy(x => Math.Abs(x.Value - facing)).First();
                _propsFacing.SelectedItem = $"{nearest.Label} ({nearest.Value})";

                if (o.Kind is ObjectKind.Vehicle or ObjectKind.Infantry)
                {
                    var m = o.Fields.ElementAtOrDefault(6) ?? "Guard";
                    if (!_propsMission.Items.Contains(m)) _propsMission.Items.Add(m);
                    _propsMission.SelectedItem = m;
                }
            }
        }
        finally { _loadingProps = false; }
    }

    private static int FacingIndex(ObjectKind k) => k == ObjectKind.Infantry ? 7 : 5;

    private IEnumerable<string> HousesOfMap()
    {
        var fromMap = _map?.ExtraSections.FirstOrDefault(s => s.Name.Equals("Houses", StringComparison.OrdinalIgnoreCase))
            ?.Entries.Select(e => e.Value) ?? Enumerable.Empty<string>();
        return fromMap.Concat(DefaultHouses).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private void PropsChanged()
    {
        if (_loadingProps || _selected is null || _selected.Kind == ObjectKind.Terrain) return;
        if (!_propsUndoPushed) { PushUndo(); _propsUndoPushed = true; }
        var o = _selected;
        if (_propsOwner.SelectedItem is string owner) o.Owner = owner;
        o.Fields[2] = ((int)_propsHealth.Value).ToString();
        int fi = FacingIndex(o.Kind);
        if (_propsFacing.SelectedIndex >= 0 && fi < o.Fields.Length) o.Fields[fi] = Facings[_propsFacing.SelectedIndex].Value.ToString();
        if (o.Kind is ObjectKind.Vehicle or ObjectKind.Infantry && _propsMission.SelectedItem is string m) o.Fields[6] = m;
        MarkDirty();
        UpdateMapInfo();
    }

    private void ReplaceSelected(bool all)
    {
        if (_map is null || _selected is null) return;
        if (_assetList.SelectedItem is not GameAsset a || a.Kind == ObjectKind.Overlay)
        {
            ShowPanel("Edit", toggle: false);
            SetStatus("Pick the replacement in the Assets page first (a tree, building, vehicle or infantry).");
            return;
        }
        if (a.Kind != _selected.Kind)
        {
            SetStatus($"Pick a replacement of the same kind ({_selected.Kind}).");
            return;
        }
        PushUndo();
        var targets = all ? _map.Objects.Where(o => o.Kind == _selected.Kind && o.Type.Equals(_selected.Type, StringComparison.OrdinalIgnoreCase)).ToList()
                          : new List<MapObject> { _selected };
        MapObject? newSel = null;
        foreach (var t in targets)
        {
            var n = new MapObject(t.Kind, a.Id, t.Cell, t.Owner) { FootprintW = a.FootW, FootprintH = a.FootH };
            if (t.Fields.Length == n.Fields.Length) { n.Fields = (string[])t.Fields.Clone(); }
            int i = _map.Objects.IndexOf(t);
            _map.Objects[i] = n;
            if (t == _selected) newSel = n;
        }
        MarkDirty();
        Select(newSel);
        UpdateMapInfo();
        SetStatus($"Replaced {targets.Count} × with {a.Display}.");
    }

    private void DeleteSelected()
    {
        if (_map is null) return;
        if (_selectedStart >= 0)
        {
            if (_map.StartPositions.Count <= 2) { SetStatus("A map needs at least 2 start positions."); return; }
            PushUndo();
            _map.StartPositions.RemoveAt(_selectedStart);
        }
        else if (_selected is not null)
        {
            PushUndo();
            _map.Objects.Remove(_selected);
        }
        else return;
        MarkDirty();
        Select(null);
        UpdateMapInfo();
    }

    /// <summary>Select tool: press selects (and starts a move), dragging moves.</summary>
    private void SelectToolPressed(CellPos cell, bool first)
    {
        if (_map is null) return;
        if (first)
        {
            _movePushedUndo = false;
            int s = NearestStart(cell, maxDist: 1);
            if (s >= 0) { Select(null, s); return; }
            var o = _map.ObjectAt(cell);
            Select(o);
            if (o is not null) _moveOffset = new CellPos(cell.X - o.Cell.X, cell.Y - o.Cell.Y);
            DescribeCell(cell, toStatus: true);
            return;
        }

        // dragging
        if (_selectedStart >= 0)
        {
            if (!_movePushedUndo) { PushUndo(); _movePushedUndo = true; }
            _map.StartPositions[_selectedStart] = cell;
            MarkDirty();
            _view.InvalidateVisual();
            return;
        }
        if (_selected is null) return;
        var target = new CellPos(cell.X - _moveOffset.X, cell.Y - _moveOffset.Y);
        if (target == _selected.Cell) return;
        if (!CanPlace(_selected, target)) return;
        if (!_movePushedUndo) { PushUndo(); _movePushedUndo = true; }
        _selected.Cell = target;
        MarkDirty();
        _view.InvalidateVisual();
        RefreshProperties();
    }

    private bool CanPlace(MapObject o, CellPos origin)
    {
        var g = _map!.Geometry;
        for (int x = 0; x < o.FootprintW; x++)
        for (int y = 0; y < o.FootprintH; y++)
        {
            var c = new CellPos(origin.X + x, origin.Y + y);
            if (!g.IsValid(c)) return false;
            if (o.Kind == ObjectKind.Infantry) continue;
            if (_map.Objects.Any(other => other != o && other.Kind != ObjectKind.Infantry && other.Covers(c))) return false;
        }
        return true;
    }
}
