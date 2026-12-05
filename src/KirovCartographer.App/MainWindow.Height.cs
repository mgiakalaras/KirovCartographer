using System.Windows;
using System.Windows.Controls;
using KirovCartographer.Core.Cliffs;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;

namespace KirovCartographer.App;

/// <summary>Height tool (raise / lower / flatten with slope tiles) and Plateau tool (cliffs around a clicked outline, with a ramp).</summary>
public sealed partial class MainWindow
{
    private ComboBox _heightModeBox = null!;
    private FrameworkElement _heightOptions = null!;
    private readonly Dictionary<Theater, HeightField?> _heightCache = new();
    private int _heightTarget = -1;

    private FrameworkElement BuildHeightOptions()
    {
        _heightModeBox = Combo(new object[] { "Raise", "Lower", "Flatten" }, "Raise");
        _heightModeBox.ToolTip = "Raise or lower the ground one level per stroke, or flatten it to the level where you start";
        _heightOptions = (FrameworkElement)Field("Height", _heightModeBox);
        return _heightOptions;
    }

    private HeightField? HeightFor(Theater t)
    {
        if (!_heightCache.TryGetValue(t, out var hf))
        {
            var gfx = GraphicsFor(t);
            hf = gfx is null ? null : new HeightField(gfx);
            if (hf is { Available: false }) hf = null;
            _heightCache[t] = hf;
        }
        return hf;
    }

    /// <summary>Cells the height brush may reshape: plain ground, not water, shores or cliffs (nor the cells right next to a cliff).</summary>
    private bool HeightEditable(HeightField hf, CellPos c)
    {
        var g = _map!.Geometry;
        if (!g.IsValid(c)) return false;
        var tc = hf.CellOf(_map, c);
        if (tc is null || tc.TerrainType is 9 or 10 or 15) return false;
        foreach (var n in new[] { new CellPos(c.X + 1, c.Y), new CellPos(c.X - 1, c.Y), new CellPos(c.X, c.Y + 1), new CellPos(c.X, c.Y - 1) })
            if (g.IsValid(n) && hf.CellOf(_map, n) is { TerrainType: 15 or 9 or 10 }) return false;
        return true;
    }

    private void PaintHeight(CellPos cell, bool first)
    {
        if (_map is null) return;
        var hf = HeightFor(_map.Theater);
        if (hf is null) { SetStatus("The Height tool needs the game data (it uses your game's slope tiles). Set the game folder in Settings."); return; }
        var mode = (string)_heightModeBox.SelectedItem;
        if (first)
        {
            int level = _map.Tiles[cell].Level;
            _heightTarget = mode switch { "Raise" => Math.Min(14, level + 1), "Lower" => Math.Max(0, level - 1), _ => level };
        }
        if (_heightTarget < 0) return;

        var g = _map.Geometry;
        int r = _view.BrushSize - 1;
        var corners = new Dictionary<(int X, int Y), int>();
        for (int dx = -r; dx <= r; dx++)
            for (int dy = -r; dy <= r; dy++)
            {
                if (Math.Sqrt(dx * dx + dy * dy) > r + 0.4) continue;
                var c = new CellPos(cell.X + dx, cell.Y + dy);
                if (!HeightEditable(hf, c)) continue;
                corners[(c.X, c.Y)] = _heightTarget; corners[(c.X + 1, c.Y)] = _heightTarget;
                corners[(c.X, c.Y + 1)] = _heightTarget; corners[(c.X + 1, c.Y + 1)] = _heightTarget;
            }
        if (corners.Count == 0) { SetStatus("Water, shores and cliffs can't be raised or lowered with the brush."); return; }
        var changed = hf.Set(_map, corners, c => HeightEditable(hf, c), up: mode != "Lower", down: mode != "Raise");
        if (changed.Count > 0)
        {
            _view.RedrawCells(changed.SelectMany(c => new[] { c, new CellPos(c.X + 1, c.Y), new CellPos(c.X, c.Y + 1), new CellPos(c.X + 1, c.Y + 1) }));
            MarkDirty();
        }
    }

    // ---------------- Plateau tool ----------------

    private void PlateauClick(CellPos cell)
    {
        if (_map is null) return;
        var pts = _view.PathPoints;
        // clicking the first point again closes the outline
        if (pts.Count >= 3 && Math.Abs(pts[0].X - cell.X) + Math.Abs(pts[0].Y - cell.Y) <= 2) { BuildPlateau(); return; }
        if (pts.Count > 0 && pts[^1] == cell) return;
        pts.Add(cell);
        _view.InvalidateVisual();
        SetStatus(pts.Count < 3
            ? $"Plateau outline: {pts.Count} point(s). Keep clicking around the area to raise."
            : $"Plateau outline: {pts.Count} points. Click the first point (or press Enter) to build it · Backspace removes the last point · Esc cancels.");
    }

    private void BuildPlateau()
    {
        if (_map is null) return;
        var pts = _view.PathPoints.ToList();
        if (pts.Count < 3) { SetStatus("A plateau needs at least 3 outline points."); return; }
        var gfx = GraphicsFor(_map.Theater);
        var hf = HeightFor(_map.Theater);
        var cliffs = gfx is null ? null : CliffBuilder.For(gfx, _map.Theater);
        if (cliffs is null || hf is null)
        {
            SetStatus(gfx is null ? "The Plateau tool needs the game data. Set the game folder in Settings." : "This climate has no cliff set (cliffs are available on Temperate, Snow, Desert and Urban maps).");
            return;
        }

        PushUndo();
        var lat = LatFor(_map.Theater);
        bool CanUse(CellPos c)
        {
            var tc = hf.CellOf(_map, c);
            return tc is not null && tc.TerrainType is not (9 or 10 or 15) && tc.RampType == 0 && _map.Tiles[c].Level == _map.Tiles[pts[0]].Level;
        }
        var inside = cliffs.Raise(_map, pts, _rng.Next(), CanUse);
        if (inside is null)
        {
            Undo();
            SetStatus("No cliff fits that outline. Try a bigger or rounder shape on flat ground, away from water and other cliffs.");
            return;
        }
        bool ramp = cliffs.AddRamp(_map, inside, hf, _rng.Next(), c => CanUse(c) || cliffs.LastCliffCells.Contains(c));
        // nothing may stand inside the cliff band
        _map.Objects.RemoveAll(o => o.Kind != ObjectKind.Vehicle && cliffs.LastCliffCells.Any(o.Covers));
        foreach (var c in cliffs.LastCliffCells) _map.ClearOverlay(c);
        _view.PathPoints.Clear();
        _view.RedrawAll();
        MarkDirty();
        UpdateMapInfo();
        SetStatus(ramp ? $"Plateau built: {inside.Count} cells raised, with a ramp up one side."
                       : $"Plateau built ({inside.Count} cells raised), but no ramp fitted by itself. Use 🛤 Ramp (R) and click a cliff edge where you want one.");
    }

    // ---------------- Ramp tool ----------------

    private void RampClick(CellPos cell)
    {
        if (_map is null) return;
        var gfx = GraphicsFor(_map.Theater);
        var hf = HeightFor(_map.Theater);
        var cliffs = gfx is null ? null : CliffBuilder.For(gfx, _map.Theater);
        if (cliffs is null || hf is null) { SetStatus(gfx is null ? "The Ramp tool needs the game data. Set the game folder in Settings." : "This climate has no cliff set."); return; }
        PushUndo();
        bool CanUse(CellPos c) => hf.CellOf(_map, c) is { } tc && tc.TerrainType is not (9 or 10);
        if (cliffs.AddRampAt(_map, hf, cell, CanUse))
        {
            _view.RedrawAll();
            MarkDirty();
            SetStatus("Ramp cut. Units can now drive up here.");
        }
        else
        {
            Undo();
            SetStatus("No ramp fits here. Click right on a cliff edge with open flat ground in front of it (about 5 cells); back (top) sides work best.");
        }
    }

    private bool PlateauKey(System.Windows.Input.Key key)
    {
        if (_view.PathPoints.Count == 0) return false;
        if (_tool == EditTool.Bridge)
        {
            if (key != System.Windows.Input.Key.Escape) return false;
            _view.PathPoints.Clear(); _view.InvalidateVisual(); SetStatus("Bridge cancelled."); return true;
        }
        if (_tool is not (EditTool.Plateau or EditTool.Road)) return false;
        switch (key)
        {
            case System.Windows.Input.Key.Enter: if (_tool == EditTool.Road) BuildRoad(); else BuildPlateau(); return true;
            case System.Windows.Input.Key.Back: _view.PathPoints.RemoveAt(_view.PathPoints.Count - 1); _view.InvalidateVisual(); return true;
            case System.Windows.Input.Key.Escape: _view.PathPoints.Clear(); _view.InvalidateVisual(); SetStatus(_tool == EditTool.Road ? "Road cancelled." : "Plateau outline cancelled."); return true;
        }
        return false;
    }
}
