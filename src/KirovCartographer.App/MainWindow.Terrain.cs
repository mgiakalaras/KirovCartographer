using System.Windows.Controls;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;

namespace KirovCartographer.App;

/// <summary>Ground tool: paint LAT ground types with automatic soft edges, and water with automatic shores.</summary>
public sealed partial class MainWindow
{
    private ComboBox _groundBox = null!;
    private readonly Dictionary<Theater, LatSystem?> _latCache = new();
    private readonly Dictionary<Theater, WaterBuilder?> _waterCache = new();
    private readonly HashSet<CellPos> _waterStroke = new();

    /// <summary>Called when the mouse is released: builds proper shores for every water body the stroke touched.</summary>
    private void EndGroundStroke()
    {
        if (_map is null || _waterStroke.Count == 0) return;
        var lat = LatFor(_map.Theater);
        var wb = WaterFor(_map.Theater);
        if (lat is not null && wb is not null)
        {
            var region = lat.RebuildWater(_map, wb, _waterStroke, new Random(_waterStroke.Count * 7919 + _map.Objects.Count));
            _view.RedrawCells(region.SelectMany(c => new[] { c, new CellPos(c.X + 1, c.Y), new CellPos(c.X, c.Y + 1) }));
            MarkDirty();
        }
        _waterStroke.Clear();
    }

    private static readonly string[] GroundChoices = { "Grass", "Rough grass", "Dry grass", "Sand", "Pavement", "Water", "Land (remove water)" };

    private ComboBox BuildGroundCombo()
    {
        _groundBox = Combo(GroundChoices.Cast<object>().ToArray(), "Sand");
        _groundBox.Width = 150;
        _groundBox.ToolTip = "Ground type for the 🖌 Ground tool";
        _groundBox.SelectionChanged += (_, _) => SelectTool(EditTool.Ground);
        return _groundBox;
    }

    private LatSystem? LatFor(Theater t)
    {
        if (!_latCache.TryGetValue(t, out var lat))
        {
            var gfx = GraphicsFor(t);
            lat = gfx is null ? null : new LatSystem(gfx);
            _latCache[t] = lat;
        }
        return lat;
    }

    private WaterBuilder? WaterFor(Theater t)
    {
        if (!_waterCache.TryGetValue(t, out var wb))
        {
            var gfx = GraphicsFor(t);
            wb = gfx is null ? null : new WaterBuilder(gfx);
            if (wb is not null && !wb.Available) wb = null;
            _waterCache[t] = wb;
        }
        return wb;
    }

    private void PaintGround(CellPos cell)
    {
        if (_map is null) return;
        var lat = LatFor(_map.Theater);
        if (lat is null) { SetStatus("The Ground tool needs the game data (it uses your game's own tiles). Set the game folder in Settings."); return; }

        var g = _map.Geometry;
        int r = _view.BrushSize - 1;
        var brush = new List<CellPos>();
        for (int dx = -r; dx <= r; dx++)
            for (int dy = -r; dy <= r; dy++)
                if (Math.Sqrt(dx * dx + dy * dy) <= r + 0.4)
                {
                    var c = new CellPos(cell.X + dx, cell.Y + dy);
                    if (g.IsValid(c)) brush.Add(c);
                }

        var choice = (string)_groundBox.SelectedItem;
        var changed = new HashSet<CellPos>();

        if (choice is "Water" or "Land (remove water)")
        {
            if (WaterFor(_map.Theater) is null) { SetStatus("No water/shore tiles found for this theater."); return; }
            // while dragging: plain water (or grass) as quick feedback; shores are built when the mouse is released
            foreach (var b in brush)
            {
                if (choice == "Water")
                {
                    if (!lat.IsPaintable(_map, b) && !lat.IsWaterCell(_map, b)) continue;
                    _map.Tiles[b] = new IsoTile { TileIndex = lat.PlainWaterTile, Level = _map.Tiles[b].Level };
                    _map.ClearOverlay(b);
                    _map.Objects.RemoveAll(o => o.Kind != ObjectKind.Vehicle && o.Covers(b));
                }
                else if (lat.IsWaterCell(_map, b)) _map.Tiles[b] = new IsoTile { Level = _map.Tiles[b].Level };
                _waterStroke.Add(b);
                changed.Add(b);
            }
        }
        else
        {
            var ground = choice == "Grass" ? null : lat.Find(choice);
            if (choice != "Grass" && ground is null) { SetStatus($"{choice} is not available in this theater."); return; }
            lat.Paint(_map, brush, ground);
            lat.Refresh(_map, brush);
            foreach (var b in brush)
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        changed.Add(new CellPos(b.X + dx, b.Y + dy));
        }

        _view.RedrawCells(changed);
        MarkDirty();
    }
}
