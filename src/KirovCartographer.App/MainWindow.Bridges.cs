using System.Windows;
using System.Windows.Controls;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;

namespace KirovCartographer.App;

/// <summary>Bridge tool: click one bank, then the other; a low bridge (concrete or wooden) is built straight across.</summary>
public sealed partial class MainWindow
{
    private ComboBox _bridgeTypeBox = null!;
    private FrameworkElement _bridgeOptions = null!;

    private FrameworkElement BuildBridgeOptions()
    {
        _bridgeTypeBox = Combo(new object[] { "Wooden", "Concrete" }, "Wooden");
        _bridgeTypeBox.ToolTip = "Low bridges: units can destroy them, and engineers repair them at a Bridge Repair Hut";
        var p = new StackPanel();
        p.Children.Add(Field("Bridge", _bridgeTypeBox));
        _bridgeHutCheck = new CheckBox { Content = "Add a Bridge Repair Hut", IsChecked = true };
        p.Children.Add(_bridgeHutCheck);
        _bridgeOptions = p;
        return p;
    }

    private CheckBox _bridgeHutCheck = null!;

    private BridgeBuilder? BridgesFor(YrMap map)
    {
        var gfx = GraphicsFor(map.Theater);
        if (gfx is null || _catalog is null) return null;
        var names = _catalog.OverlayNames;
        return new BridgeBuilder(gfx, n => { for (int i = 0; i < names.Count; i++) if (string.Equals(names[i], n, StringComparison.OrdinalIgnoreCase)) return i; return -1; });
    }

    private void BridgeClick(CellPos cell)
    {
        if (_map is null) return;
        var bb = BridgesFor(_map);
        if (bb is null) { SetStatus("The Bridge tool needs the game data. Set the game folder in Settings."); return; }
        var pts = _view.PathPoints;
        if (pts.Count == 0)
        {
            pts.Add(cell);
            _view.InvalidateVisual();
            SetStatus("Bridge: now click the other bank, straight across (along a grid line). Esc cancels.");
            return;
        }
        var start = pts[0];
        pts.Clear();
        _view.InvalidateVisual();
        var problem = bb.Check(_map, start, cell, out var crossing);
        if (problem is not null) { SetStatus("No bridge: " + problem); return; }

        PushUndo();
        var type = (string)_bridgeTypeBox.SelectedItem == "Concrete" ? LowBridgeType.Concrete : LowBridgeType.Wooden;
        var cells = bb.Build(_map, crossing, type, _rng);
        _map.Objects.RemoveAll(o => o.Kind != ObjectKind.Vehicle && cells.Any(o.Covers));
        if (_bridgeHutCheck.IsChecked == true && _catalog?.Find("CABHUT") is not null)
        {
            foreach (int side in new[] { -3, 3, -4, 4 })
            {
                var hut = crossing.EastWest ? new CellPos(crossing.Start.X - 1, crossing.Start.Y + side) : new CellPos(crossing.Start.X + side, crossing.Start.Y - 1);
                if (!_map.Geometry.IsPlayable(hut, 1) || _map.Overlay[hut.OverlayIndex] != YrMap.NoOverlay || _map.Objects.Any(o => o.Covers(hut))) continue;
                if (HeightFor(_map.Theater)?.CellOf(_map, hut) is not { RampType: 0, TerrainType: not (9 or 10 or 15) }) continue;
                _map.Objects.Add(new MapObject(ObjectKind.Structure, "CABHUT", hut, (string)_ownerBox.SelectedItem) { FootprintW = 1, FootprintH = 1 });
                break;
            }
        }
        _view.RedrawCells(cells);
        MarkDirty();
        UpdateMapInfo();
        SetStatus($"{type.Name} bridge built ({crossing.Length + 1} cells long).");
    }

    // ---------------- Road tool ----------------

    private ComboBox _roadKindBox = null!;
    private FrameworkElement _roadOptions = null!;

    private FrameworkElement BuildRoadOptions()
    {
        _roadKindBox = Combo(new object[] { "Dirt road", "Paved road" }, "Dirt road");
        _roadKindBox.ToolTip = "Dirt roads bend smoothly; paved roads (two lanes) work best in straight lines. Urban maps use their small paved roads.";
        _roadOptions = (FrameworkElement)Field("Road", _roadKindBox);
        return _roadOptions;
    }

    private void RoadClick(CellPos cell)
    {
        if (_map is null) return;
        var pts = _view.PathPoints;
        if (pts.Count > 0 && pts[^1] == cell) return;
        pts.Add(cell);
        _view.InvalidateVisual();
        SetStatus(pts.Count < 2 ? "Road: click the next point (the road follows your points)."
                                : $"Road: {pts.Count} points. Keep clicking, or press Enter to lay it · Backspace removes the last point · Esc cancels.");
    }

    private void BuildRoad()
    {
        if (_map is null) return;
        var pts = _view.PathPoints.ToList();
        if (pts.Count < 2) { SetStatus("A road needs at least 2 points."); return; }
        var gfx = GraphicsFor(_map.Theater);
        var hf = HeightFor(_map.Theater);
        var kind = (string)_roadKindBox.SelectedItem == "Paved road" ? KirovCartographer.Core.Cliffs.RoadKind.Paved : KirovCartographer.Core.Cliffs.RoadKind.Dirt;
        var roads = gfx is null ? null : KirovCartographer.Core.Cliffs.RoadBuilder.For(gfx, _map.Theater, kind);
        if (roads is null || hf is null) { SetStatus(gfx is null ? "The Road tool needs the game data. Set the game folder in Settings." : "This climate has no road pieces."); return; }
        int level = _map.Tiles[pts[0]].Level;
        var lat = LatFor(_map.Theater);
        bool CanUse(CellPos c) => hf.CellOf(_map, c) is { RampType: 0 } t && t.TerrainType is not (9 or 10 or 15) && _map.Tiles[c].Level == level &&
                                  !_map.Objects.Any(o => o.Kind == ObjectKind.Structure && o.Covers(c));
        PushUndo();
        var cells = roads.Lay(_map, pts, _rng.Next(), CanUse);
        if (cells is null)
        {
            Undo();
            SetStatus("No road fits along those points. Keep them on flat ground at one height, away from water, cliffs and buildings, and not too close together.");
            return;
        }
        foreach (var c in cells) _map.ClearOverlay(c);
        _map.Objects.RemoveAll(o => o.Kind == ObjectKind.Terrain && cells.Any(o.Covers));
        lat?.Refresh(_map, cells);
        _view.PathPoints.Clear();
        _view.RedrawAll();
        MarkDirty();
        SetStatus($"{roads.Name}: {cells.Count} cells laid.");
    }
}
