using System.Windows.Input;
using KirovCartographer.Core.Map;

namespace KirovCartographer.App;

/// <summary>Redo, and copying / pasting an area of the map (ground, height, ore and objects).</summary>
public sealed partial class MainWindow
{
    private readonly Stack<Snapshot> _redo = new();

    private sealed record ClipObject(MapObject Object, int Dx, int Dy);
    private sealed record AreaClip(int W, int H, IsoTile?[,] Tiles, byte[,] Overlay, byte[,] OverlayData, List<ClipObject> Objects, Theater Theater);

    private AreaClip? _clip;
    private bool _pasting, _pasteStroke;

    // ---------------- undo / redo ----------------

    private Snapshot Capture() => new((byte[])_map!.Overlay.Clone(), (byte[])_map.OverlayData.Clone(),
        _map.Objects.Select(Clone).ToList(), _map.StartPositions.ToList(), new Dictionary<CellPos, IsoTile>(_map.Tiles));

    private void Restore(Snapshot s)
    {
        s.Overlay.CopyTo(_map!.Overlay, 0);
        s.OverlayData.CopyTo(_map.OverlayData, 0);
        _map.Objects.Clear(); _map.Objects.AddRange(s.Objects);
        _map.StartPositions.Clear(); _map.StartPositions.AddRange(s.Starts);
        foreach (var (c, t) in s.Tiles) _map.Tiles[c] = t;
        _view.RedrawAll();
        MarkDirty();
        Select(null);
        UpdateMapInfo();
    }

    private void Redo()
    {
        if (_map is null || _redo.Count == 0) { SetStatus("Nothing to redo."); return; }
        _undo.Push(Capture());
        Restore(_redo.Pop());
        SetStatus("Redone.");
    }

    // ---------------- copy ----------------

    private CellPos _areaStart;

    private void CopyAreaPressed(CellPos cell, bool first)
    {
        if (first) _areaStart = cell;
        _view.AreaSelection = (_areaStart, cell);
        _view.InvalidateVisual();
    }

    private void CopySelection()
    {
        if (_map is null || _view.AreaSelection is not { } a) { SetStatus("Drag over an area with ⬚ Copy area first."); return; }
        int x0 = Math.Min(a.A.X, a.B.X), y0 = Math.Min(a.A.Y, a.B.Y);
        int w = Math.Abs(a.A.X - a.B.X) + 1, h = Math.Abs(a.A.Y - a.B.Y) + 1;
        var tiles = new IsoTile?[w, h];
        var ov = new byte[w, h];
        var od = new byte[w, h];
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                var c = new CellPos(x0 + x, y0 + y);
                tiles[x, y] = _map.Tiles.TryGetValue(c, out var t) ? t : null;
                ov[x, y] = _map.Geometry.IsValid(c) ? _map.Overlay[c.OverlayIndex] : YrMap.NoOverlay;
                od[x, y] = _map.Geometry.IsValid(c) ? _map.OverlayData[c.OverlayIndex] : (byte)0;
            }
        var objs = _map.Objects.Where(o => o.Cell.X >= x0 && o.Cell.Y >= y0 && o.Cell.X + o.FootprintW <= x0 + w && o.Cell.Y + o.FootprintH <= y0 + h)
            .Select(o => new ClipObject(Clone(o), o.Cell.X - x0, o.Cell.Y - y0)).ToList();
        _clip = new AreaClip(w, h, tiles, ov, od, objs, _map.Theater);
        SetStatus($"Copied {w}×{h} cells with {objs.Count} objects. Press Ctrl+V (or 📥 Paste) and click where the top corner should go.");
    }

    // ---------------- paste ----------------

    private void StartPaste()
    {
        if (_map is null) return;
        if (_clip is null) { SetStatus("Nothing copied yet: pick ⬚ Copy area and drag over part of the map."); return; }
        if (_clip.Theater != _map.Theater) { SetStatus($"The copied area is from a {_clip.Theater} map; it can only be pasted into a {_clip.Theater} map."); return; }
        _pasting = true;
        _view.PastePreview = (_clip.W, _clip.H);
        _view.Cursor = Cursors.Cross;
        _view.InvalidateVisual();
        SetStatus("Click where the top corner of the copied area should go · Esc cancels.");
    }

    private void CancelPaste()
    {
        if (!_pasting) return;
        _pasting = false;
        _view.PastePreview = null;
        _view.InvalidateVisual();
        SetStatus("Paste cancelled.");
    }

    private void PasteAt(CellPos origin)
    {
        if (_map is null || _clip is null) return;
        PushUndo();
        var g = _map.Geometry;
        var changed = new List<CellPos>();
        // stamping replaces what was there: objects inside the target area go first
        _map.Objects.RemoveAll(o => o.Cell.X >= origin.X && o.Cell.Y >= origin.Y && o.Cell.X < origin.X + _clip.W && o.Cell.Y < origin.Y + _clip.H);
        for (int x = 0; x < _clip.W; x++)
            for (int y = 0; y < _clip.H; y++)
            {
                var c = new CellPos(origin.X + x, origin.Y + y);
                if (!g.IsValid(c)) continue;
                if (_clip.Tiles[x, y] is { } t) _map.Tiles[c] = t;
                _map.SetOverlay(c, _clip.Overlay[x, y], _clip.OverlayData[x, y]);
                changed.Add(c);
            }
        int placed = 0;
        foreach (var co in _clip.Objects)
        {
            var cell = new CellPos(origin.X + co.Dx, origin.Y + co.Dy);
            if (!g.IsValid(cell)) continue;
            var o = Clone(co.Object);
            o.Cell = cell;
            _map.Objects.Add(o);
            placed++;
        }
        _view.RedrawCells(changed);
        _pasting = false;
        _view.PastePreview = null;
        MarkDirty();
        UpdateMapInfo();
        SetStatus($"Pasted {_clip.W}×{_clip.H} cells and {placed} objects at {origin}. If heights don't meet at the edges, smooth them with ⛰ Height → Flatten (🏆 Check finds any gaps).");
    }
}
