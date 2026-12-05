using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using KirovCartographer.Core.Graphics;
using KirovCartographer.Core.Map;

namespace KirovCartographer.App;

/// <summary>Game-graphics preview: renders the map in the background with the game's own art.</summary>
public sealed partial class MainWindow
{
    private ToggleButton _gfxToggle = null!;
    private readonly Dictionary<Theater, TheaterGraphics?> _gfxCache = new();
    private readonly DispatcherTimer _renderTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private bool _rendering, _renderPending;
    private int _renderGeneration;

    private ToggleButton BuildGraphicsToggle()
    {
        _gfxToggle = new ToggleButton { Content = "🎨 Game graphics", IsChecked = true, ToolTip = "Show the map with the game's real graphics (needs the game data). Off = schematic colours." };
        _gfxToggle.Click += (_, _) =>
        {
            _view.GraphicsMode = _gfxToggle.IsChecked == true;
            if (_view.GraphicsMode && !_view.HasGraphics) RequestRender();
            _view.InvalidateVisual();
        };
        _renderTimer.Tick += (_, _) => { _renderTimer.Stop(); StartRender(); };
        return _gfxToggle;
    }

    /// <summary>Marks the map as changed and schedules a graphics refresh shortly after editing pauses.</summary>
    private void MarkDirty()
    {
        _dirty = true;
        InvalidateCheck();
        RequestRender();
    }

    private void RequestRender()
    {
        if (_gfxToggle?.IsChecked != true || _catalog is null || _fs is null || _map is null) return;
        _renderTimer.Stop();
        _renderTimer.Start();
    }

    private void StartRender()
    {
        if (_map is null || _catalog is null || _fs is null) return;
        if (_rendering) { _renderPending = true; return; }

        var theater = _map.Theater;
        var gfx = GraphicsFor(theater);
        if (gfx is null) { SetStatus($"Game graphics unavailable for {theater} (palette or tiles not found)."); return; }

        var snapshot = SnapshotForRender(_map);
        var catalog = _catalog;
        int gen = ++_renderGeneration;
        _rendering = true;
        SetStatus("Drawing game graphics…");

        var light = KirovCartographer.Core.Mods.Lighting.Of(_map);
        Task.Run(() => MapRenderer.Render(snapshot, gfx, i => catalog.OverlayName(i), null, light)).ContinueWith(t =>
        {
            _rendering = false;
            if (t.Exception is not null)
                SetStatus("Could not draw the game graphics: " + t.Exception.InnerException?.Message);
            else if (gen == _renderGeneration && ReferenceEquals(snapshotSource, _map))
            {
                _view.SetRendered(t.Result);
                SetStatus(t.Result.MissingTiles > 0
                    ? $"Game graphics ready ({t.Result.MissingTiles} cells use tiles not found in your game files)."
                    : "Game graphics ready." + (t.Result.Scale > 1 ? " Large map: drawn at half resolution." : ""));
            }
            if (_renderPending) { _renderPending = false; StartRender(); }
        }, TaskScheduler.FromCurrentSynchronizationContext());

        snapshotSource = _map;
    }

    private YrMap? snapshotSource;

    /// <summary>Copies what the renderer needs, so editing can continue while it draws in the background.</summary>
    private static YrMap SnapshotForRender(YrMap m)
    {
        var copy = new YrMap(m.Geometry.Width, m.Geometry.Height, m.Theater);
        copy.Geometry.LocalSizeOverride = m.Geometry.LocalSizeOverride;
        foreach (var (c, t) in m.Tiles) copy.Tiles[c] = t;
        m.Overlay.CopyTo(copy.Overlay, 0);
        m.OverlayData.CopyTo(copy.OverlayData, 0);
        foreach (var o in m.Objects)
            copy.Objects.Add(new MapObject(o.Kind, o.Type, o.Cell, o.Owner)
            {
                Fields = (string[])o.Fields.Clone(), FootprintW = o.FootprintW, FootprintH = o.FootprintH,
            });
        return copy;
    }
}
