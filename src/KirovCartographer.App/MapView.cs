using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Rules;

namespace KirovCartographer.App;

/// <summary>
/// Schematic isometric view of a map. Ground, ore and gems are drawn into a bitmap (one diamond per cell);
/// objects and start positions are drawn on top as vector shapes so they stay sharp at any zoom.
/// Mouse: left = use tool, right/middle drag = pan, wheel = zoom.
/// </summary>
public sealed class MapView : FrameworkElement
{
    public const int HalfW = 8; // half diamond width in bitmap pixels
    public const int HalfH = 4; // half diamond height

    private YrMap? _map;
    private TileClassifier _tiles = TileClassifier.Empty;
    private WriteableBitmap? _bmp;
    private int[] _px = Array.Empty<int>();
    private int _bw, _bh;

    private double _scale = 1, _ox, _oy;
    private Point? _panStart;
    private (double X, double Y) _panOrigin;
    private CellPos? _hover;

    public event Action<CellPos?>? HoverChanged;
    public event Action<CellPos, bool>? CellPressed;   // (cell, isFirstPressOfStroke)
    public event Action? StrokeEnded;

    public int BrushSize { get; set; } = 1;
    public MapObject? Selected { get; set; }
    public int SelectedStart { get; set; } = -1;
    public bool ShowBrush { get; set; }

    /// <summary>Points of an outline being drawn (Plateau tool), shown as a line with dots.</summary>
    public List<CellPos> PathPoints { get; } = new();

    public YrMap? Map => _map;

    // ---------- analysis overlays ----------
    private WriteableBitmap? _territoryBmp;

    /// <summary>Ore routes of the balance report, one per player, drawn in the player's colour.</summary>
    public List<List<CellPos>> Routes { get; } = new();

    /// <summary>Map-checker markers (cell + problem level 0..2).</summary>
    public List<(CellPos Cell, int Level)> IssueMarkers { get; } = new();

    /// <summary>Cell rectangle being selected for copying (inclusive corners), or null.</summary>
    public (CellPos A, CellPos B)? AreaSelection { get; set; }

    /// <summary>Size (cells) of the clipboard while pasting: drawn at the mouse.</summary>
    public (int W, int H)? PastePreview { get; set; }

    public static readonly Color[] PlayerColors =
    {
        Color.FromRgb(0xE5, 0x3A, 0x3A), Color.FromRgb(0x3B, 0x82, 0xF6), Color.FromRgb(0x22, 0xC5, 0x5E), Color.FromRgb(0xFA, 0xCC, 0x15),
        Color.FromRgb(0xF9, 0x73, 0x16), Color.FromRgb(0xA8, 0x55, 0xF7), Color.FromRgb(0x14, 0xB8, 0xA6), Color.FromRgb(0xEC, 0x48, 0x99),
    };

    /// <summary>
    /// Shows who reaches each cell first (territory) as a transparent colour layer: -1 nobody, -2 contested.
    /// Pass null to hide it.
    /// </summary>
    public void SetTerritory(int[]? territory)
    {
        if (territory is null || _map is null) { _territoryBmp = null; InvalidateVisual(); return; }
        var px = new int[_bw * _bh];
        foreach (var c in _map.Geometry.AllCells())
        {
            int owner = territory[c.OverlayIndex];
            if (owner == -1) continue;
            Color col = owner == -2 ? Color.FromArgb(150, 255, 255, 255) : PlayerColors[owner % PlayerColors.Length];
            byte a = owner == -2 ? (byte)120 : (byte)85;
            int argb = (a << 24) | (col.R << 16) | (col.G << 8) | col.B;
            var (cx, cy) = Center(c);
            int icx = (int)cx, icy = (int)cy;
            for (int j = -HalfH; j < HalfH; j++)
            {
                int y = icy + j;
                if (y < 0 || y >= _bh) continue;
                int half = (int)Math.Round(HalfW * (1 - Math.Abs(j + 0.5) / HalfH));
                for (int x = icx - half; x < icx + half; x++)
                    if (x >= 0 && x < _bw) px[y * _bw + x] = argb;
            }
        }
        var bmp = new WriteableBitmap(_bw, _bh, 96, 96, PixelFormats.Bgra32, null);
        bmp.WritePixels(new Int32Rect(0, 0, _bw, _bh), px, _bw * 4, 0);
        bmp.Freeze();
        _territoryBmp = bmp;
        InvalidateVisual();
    }

    public void ClearAnalysis()
    {
        _territoryBmp = null;
        Routes.Clear();
        IssueMarkers.Clear();
        InvalidateVisual();
    }

    /// <summary>Scrolls so the cell is in the middle of the view (zooming in a little if the whole map is shown).</summary>
    public void CenterOn(CellPos c)
    {
        if (_map is null || !_map.Geometry.IsValid(c)) return;
        if (_scale < 2) _scale = 2.5;
        var (cx, cy) = Center(c);
        _ox = ActualWidth / 2 - cx * _scale;
        _oy = ActualHeight / 2 - cy * _scale;
        InvalidateVisual();
    }

    public CellPos? HoverCell => _hover;

    // ---------- game graphics ----------
    private WriteableBitmap? _gfx;
    private KirovCartographer.Core.Graphics.RenderedMap? _gfxInfo;

    /// <summary>Show the game-graphics render (when available) instead of the schematic colours.</summary>
    public bool GraphicsMode { get; set; } = true;
    public bool HasGraphics => _gfx is not null;

    public void SetRendered(KirovCartographer.Core.Graphics.RenderedMap? r)
    {
        _gfxInfo = r;
        if (r is null) { _gfx = null; InvalidateVisual(); return; }
        var bmp = new WriteableBitmap(r.Width, r.Height, 96, 96, PixelFormats.Bgra32, null);
        bmp.WritePixels(new Int32Rect(0, 0, r.Width, r.Height), r.Pixels, r.Width * 4, 0);
        bmp.Freeze();
        _gfx = bmp;
        InvalidateVisual();
    }

    public MapView()
    {
        ClipToBounds = true;
        Focusable = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    public void SetMap(YrMap? map, TileClassifier tiles, bool fit = true)
    {
        _map = map;
        _tiles = tiles;
        _territoryBmp = null; Routes.Clear(); IssueMarkers.Clear(); AreaSelection = null; PastePreview = null;
        if (map is null) { _bmp = null; InvalidateVisual(); return; }
        _bw = 2 * map.Geometry.Width * HalfW + HalfW;
        _bh = 2 * map.Geometry.Height * HalfH + HalfH * 2;
        _bmp = new WriteableBitmap(_bw, _bh, 96, 96, PixelFormats.Bgra32, null);
        _px = new int[_bw * _bh];
        RedrawAll();
        if (fit) FitToView();
        InvalidateVisual();
    }

    public void SetTileClassifier(TileClassifier tiles)
    {
        _tiles = tiles;
        RedrawAll();
    }

    // ---------- bitmap ----------

    public void RedrawAll()
    {
        if (_map is null || _bmp is null) return;
        Array.Fill(_px, unchecked((int)0xFF0B0D12));
        foreach (var c in _map.Geometry.AllCells()) PaintCell(c);
        _bmp.WritePixels(new Int32Rect(0, 0, _bw, _bh), _px, _bw * 4, 0);
        InvalidateVisual();
    }

    public void RedrawCells(IEnumerable<CellPos> cells)
    {
        if (_map is null || _bmp is null) return;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var c in cells)
        {
            if (!_map.Geometry.IsValid(c)) continue;
            PaintCell(c);
            var (cx, cy) = Center(c);
            minX = Math.Min(minX, (int)cx - HalfW); maxX = Math.Max(maxX, (int)cx + HalfW);
            minY = Math.Min(minY, (int)cy - HalfH); maxY = Math.Max(maxY, (int)cy + HalfH);
        }
        if (minX > maxX) return;
        minX = Math.Max(0, minX); minY = Math.Max(0, minY);
        maxX = Math.Min(_bw, maxX); maxY = Math.Min(_bh, maxY);
        var rect = new Int32Rect(minX, minY, maxX - minX, maxY - minY);
        if (rect.Width <= 0 || rect.Height <= 0) return;
        _bmp.WritePixels(rect, _px, _bw * 4, minX, minY);
        InvalidateVisual();
    }

    private (double X, double Y) Center(CellPos c)
    {
        var (dx, dy) = _map!.Geometry.ToScreen(c);
        return (dx * HalfW + HalfW, dy * HalfH + HalfH);
    }

    private void PaintCell(CellPos c)
    {
        var map = _map!;
        var tile = map.Tiles.TryGetValue(c, out var t) ? t : default;
        uint color = CellColor(map, c, tile);
        var (cx, cy) = Center(c);
        int icx = (int)cx, icy = (int)cy;
        for (int j = -HalfH; j < HalfH; j++)
        {
            int y = icy + j;
            if (y < 0 || y >= _bh) continue;
            double fy = Math.Abs(j + 0.5) / HalfH;
            int half = (int)Math.Round(HalfW * (1 - fy));
            for (int x = icx - half; x < icx + half; x++)
            {
                if (x < 0 || x >= _bw) continue;
                _px[y * _bw + x] = unchecked((int)color);
            }
        }
    }

    private uint CellColor(YrMap map, CellPos c, IsoTile tile)
    {
        byte ov = map.Overlay[c.OverlayIndex];
        if (ov >= FlatMapGenerator.OreFirst && ov <= FlatMapGenerator.OreLast)
            return Shade(0xC8A02A, 0.75 + map.OverlayData[c.OverlayIndex] / 44.0);
        if (ov >= FlatMapGenerator.GemFirst && ov <= FlatMapGenerator.GemLast)
            return Shade(0x3FB6E0, 0.75 + map.OverlayData[c.OverlayIndex] / 44.0);

        uint baseColor = _tiles.KindOf(tile.TileIndex) switch
        {
            TileKind.Water => 0x1F4E8C,
            TileKind.Shore => 0xB8A672,
            TileKind.Cliff => 0x6B5440,
            TileKind.Road => 0x8C7A5E,
            TileKind.Pavement => 0x6E7178,
            TileKind.Bridge => 0x9A8F80,
            TileKind.Rough => Ground(map.Theater, 0.8),
            TileKind.Other => Ground(map.Theater, 0.9),
            _ => Ground(map.Theater, 1.0),
        };
        if (ov != YrMap.NoOverlay) baseColor = 0x9A9A9A; // walls, fences, other overlays
        double light = 0.82 + Math.Min((int)tile.Level, 14) * 0.025;
        // subtle checker so the iso grid is readable
        if (((c.X + c.Y) & 1) == 0) light *= 0.97;
        return Shade(baseColor, light);
    }

    private static uint Ground(Theater t, double k) => Shade(t switch
    {
        Theater.Snow => 0xC9D3DC,
        Theater.Desert => 0xB89C62,
        Theater.Lunar => 0x7A7A80,
        Theater.Urban or Theater.NewUrban => 0x5E6B4A,
        _ => 0x4F7A34,
    }, k);

    private static uint Shade(uint rgb, double k)
    {
        uint r = (uint)Math.Clamp(((rgb >> 16) & 0xFF) * k, 0, 255);
        uint g = (uint)Math.Clamp(((rgb >> 8) & 0xFF) * k, 0, 255);
        uint b = (uint)Math.Clamp((rgb & 0xFF) * k, 0, 255);
        return 0xFF000000 | (r << 16) | (g << 8) | b;
    }

    // ---------- view transform ----------

    public void FitToView()
    {
        if (_bmp is null || ActualWidth <= 0 || ActualHeight <= 0) return;
        _scale = Math.Min(ActualWidth / _bw, ActualHeight / _bh) * 0.96;
        _ox = (ActualWidth - _bw * _scale) / 2;
        _oy = (ActualHeight - _bh * _scale) / 2;
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (sizeInfo.PreviousSize.Width < 1) FitToView();
    }

    private Point ToScreen(double bx, double by) => new(bx * _scale + _ox, by * _scale + _oy);

    private CellPos? CellAt(Point screen)
    {
        if (_map is null) return null;
        double bx = (screen.X - _ox) / _scale, by = (screen.Y - _oy) / _scale;
        int dx0 = (int)Math.Floor((bx - HalfW) / HalfW);
        int dy0 = (int)Math.Floor((by - HalfH) / HalfH);
        CellPos? best = null;
        double bestD = double.MaxValue;
        for (int dx = dx0; dx <= dx0 + 1; dx++)
        for (int dy = dy0; dy <= dy0 + 1; dy++)
        {
            if (((dx + dy) & 1) != 0) continue;
            double cx = dx * HalfW + HalfW, cy = dy * HalfH + HalfH;
            double d = Math.Abs(bx - cx) / HalfW + Math.Abs(by - cy) / HalfH;
            if (d < bestD)
            {
                var c = _map.Geometry.FromScreen(dx, dy);
                if (_map.Geometry.IsValid(c)) { bestD = d; best = c; }
            }
        }
        return bestD <= 1.2 ? best : null;
    }

    // ---------- rendering ----------

    private static readonly Typeface Face = new("Segoe UI Semibold");
    private static readonly Brush StartFill = Theme.B(Color.FromArgb(230, 215, 38, 61));
    private static readonly Pen StartPen = new(Brushes.White, 1.5);
    private static readonly Brush TreeFill = Theme.B(Color.FromRgb(0x1E, 0x4A, 0x1C));
    private static readonly Brush PropFill = Theme.B(Color.FromRgb(0x8A, 0x84, 0x78));
    private static readonly Brush BuildingFill = Theme.B(Color.FromArgb(200, 0xE0, 0x8A, 0x2E));
    private static readonly Brush TechFill = Theme.B(Color.FromArgb(220, 0x3B, 0xC9, 0xDB));
    private static readonly Brush VehicleFill = Theme.B(Color.FromRgb(0x5B, 0x8D, 0xEF));
    private static readonly Brush InfantryFill = Theme.B(Color.FromRgb(0xF0, 0xE0, 0x60));
    private static readonly Pen ThinDark = new(Theme.B(Color.FromArgb(160, 0, 0, 0)), 1);
    private static readonly Pen SelectPen = new(Brushes.White, 2) { DashStyle = DashStyles.Dash };
    private static readonly Pen HoverPen = new(Theme.B(Color.FromRgb(0x3B, 0xC9, 0xDB)), 1.5);

    /// <summary>IDs drawn in the tech colour (set by the window from the catalog).</summary>
    public HashSet<string> TechIds { get; } = new(StringComparer.OrdinalIgnoreCase);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Theme.B(Theme.Bg), null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (_map is null || _bmp is null)
        {
            var ft = new FormattedText("Generate a map (left panel) or open one with 📂 Open map…", CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, Face, 16, Theme.B(Theme.Dim), 1.0);
            dc.DrawText(ft, new Point((ActualWidth - ft.Width) / 2, (ActualHeight - ft.Height) / 2));
            return;
        }

        bool gfx = GraphicsMode && _gfx is not null && _gfxInfo is not null;
        if (gfx)
        {
            // full-res pixel → schematic pixel: x * HalfW/30, (y - TopMargin) * HalfH/15
            var r = _gfxInfo!;
            double sx = HalfW / 30.0 * r.Scale, sy = HalfH / 15.0 * r.Scale;
            double top = -r.TopMargin * (HalfH / 15.0);
            RenderOptions.SetBitmapScalingMode(this, _scale * sx < 1 ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
            dc.DrawImage(_gfx, new Rect(_ox, _oy + top * _scale, r.Width * sx * _scale, r.Height * sy * _scale));
        }
        else
        {
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            dc.DrawImage(_bmp, new Rect(_ox, _oy, _bw * _scale, _bh * _scale));
        }

        // playable-area outline
        var g = _map.Geometry;
        var ls = g.LocalSize;
        var tl = ToScreen(ls.X * 2 * HalfW + HalfW, ls.Y * 2 * HalfH + HalfH);
        var br = ToScreen((ls.X + ls.W) * 2 * HalfW + HalfW, (ls.Y + ls.H) * 2 * HalfH + HalfH);
        dc.DrawRectangle(null, new Pen(Theme.B(Color.FromArgb(90, 255, 255, 255)), 1) { DashStyle = DashStyles.Dash }, new Rect(tl, br));

        if (_territoryBmp is not null)
            dc.DrawImage(_territoryBmp, new Rect(_ox, _oy, _bw * _scale, _bh * _scale));

        double cellPx = HalfW * 2 * _scale;
        foreach (var o in _map.Objects)
            if (!gfx || o.Kind == ObjectKind.Vehicle && _gfxInfo!.UndrawnVehicles.Contains(o.Cell)) DrawObject(dc, o, cellPx); // keep a marker for vehicles without art

        if (Selected is { } sel && _map.Objects.Contains(sel))
        {
            var (scx, scy) = Center(sel.Cell);
            var sp = ToScreen(scx, scy);
            double rr = Math.Max(10, cellPx * Math.Max(sel.FootprintW, sel.FootprintH) * 0.9);
            dc.DrawEllipse(null, SelectPen, sp, rr * 1.4, rr);
        }

        for (int i = 0; i < _map.StartPositions.Count; i++)
        {
            var (cx, cy) = Center(_map.StartPositions[i]);
            var p = ToScreen(cx, cy);
            double r = Math.Max(9, cellPx * 0.9);
            if (i == SelectedStart) dc.DrawEllipse(null, SelectPen, p, r * 1.6, r * 1.6);
            dc.DrawEllipse(StartFill, StartPen, p, r, r);
            var ft = new FormattedText((i + 1).ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Face, Math.Max(11, r * 1.1), Brushes.White, 1.0);
            dc.DrawText(ft, new Point(p.X - ft.Width / 2, p.Y - ft.Height / 2));
        }

        if (PathPoints.Count > 0)
        {
            var pen = new Pen(Theme.B(Theme.Accent2), 2);
            Point? prev = null;
            foreach (var pt in PathPoints)
            {
                var (pcx, pcy) = Center(pt);
                var sp = ToScreen(pcx, pcy);
                if (prev is { } pv) dc.DrawLine(pen, pv, sp);
                dc.DrawEllipse(Theme.B(Theme.Accent2), null, sp, 4, 4);
                prev = sp;
            }
            if (_hover is { } hv && prev is { } last)
            {
                var (hcx, hcy) = Center(hv);
                dc.DrawLine(new Pen(Theme.B(Color.FromArgb(150, 59, 201, 219)), 1.5) { DashStyle = DashStyles.Dash }, last, ToScreen(hcx, hcy));
            }
        }

        for (int i = 0; i < Routes.Count; i++)
        {
            var route = Routes[i];
            if (route.Count < 2) continue;
            var pen = new Pen(Theme.B(PlayerColors[i % PlayerColors.Length]), Math.Max(2, cellPx * 0.18)) { DashStyle = DashStyles.Dot, DashCap = PenLineCap.Round };
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                var (x0, y0) = Center(route[0]);
                ctx.BeginFigure(ToScreen(x0, y0), false, false);
                foreach (var rc in route.Skip(1)) { var (rx, ry) = Center(rc); ctx.LineTo(ToScreen(rx, ry), true, true); }
            }
            dc.DrawGeometry(null, pen, geo);
        }

        foreach (var (mc, level) in IssueMarkers)
        {
            var (mx, my) = Center(mc);
            var mp = ToScreen(mx, my);
            var col = level == 0 ? Color.FromRgb(0xEF, 0x44, 0x44) : level == 1 ? Color.FromRgb(0xF5, 0x9E, 0x0B) : Color.FromRgb(0x3B, 0xC9, 0xDB);
            double r = Math.Max(8, cellPx * 0.8);
            dc.DrawEllipse(null, new Pen(Theme.B(col), 2.5), mp, r, r);
            var ft = new FormattedText("!", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, Math.Max(11, r), Theme.B(col), 1.0);
            dc.DrawText(ft, new Point(mp.X - ft.Width / 2, mp.Y - ft.Height / 2));
        }

        if (AreaSelection is { } area)
            DrawCellRect(dc, Math.Min(area.A.X, area.B.X), Math.Min(area.A.Y, area.B.Y), Math.Abs(area.A.X - area.B.X) + 1, Math.Abs(area.A.Y - area.B.Y) + 1);
        if (PastePreview is { } pv2 && _hover is { } ph)
            DrawCellRect(dc, ph.X, ph.Y, pv2.W, pv2.H);

        if (_hover is { } h)
        {
            int rad = ShowBrush ? Math.Max(0, BrushSize - 1) : 0;
            var (cx, cy) = Center(h);
            var p = ToScreen(cx, cy);
            double hw = HalfW * _scale * (2 * rad + 1), hh = HalfH * _scale * (2 * rad + 1);
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(p.X, p.Y - hh), false, true);
                ctx.LineTo(new Point(p.X + hw, p.Y), true, false);
                ctx.LineTo(new Point(p.X, p.Y + hh), true, false);
                ctx.LineTo(new Point(p.X - hw, p.Y), true, false);
            }
            dc.DrawGeometry(null, HoverPen, geo);
        }
    }

    private static readonly Pen AreaPen = new(Theme.B(Color.FromRgb(0x3B, 0xC9, 0xDB)), 2) { DashStyle = DashStyles.Dash };
    private static readonly Brush AreaFill = Theme.B(Color.FromArgb(40, 0x3B, 0xC9, 0xDB));

    /// <summary>Outlines cells X..X+W-1, Y..Y+H-1 (a diamond on screen).</summary>
    private void DrawCellRect(DrawingContext dc, int x0, int y0, int w, int h)
    {
        var g = _map!.Geometry;
        Point Corner(int x, int y, double ox, double oy)
        {
            var (dx, dy) = g.ToScreen(new CellPos(x, y));
            return ToScreen(dx * HalfW + HalfW + ox * HalfW, dy * HalfH + HalfH + oy * HalfH);
        }
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(Corner(x0, y0, 0, -1), true, true);
            ctx.LineTo(Corner(x0 + w - 1, y0, 1, 0), true, false);
            ctx.LineTo(Corner(x0 + w - 1, y0 + h - 1, 0, 1), true, false);
            ctx.LineTo(Corner(x0, y0 + h - 1, -1, 0), true, false);
        }
        dc.DrawGeometry(AreaFill, AreaPen, geo);
    }

    private void DrawObject(DrawingContext dc, MapObject o, double cellPx)
    {
        var (cx, cy) = Center(o.Cell);
        var p = ToScreen(cx, cy);
        switch (o.Kind)
        {
            case ObjectKind.Terrain:
                bool tree = o.Type.StartsWith("TREE", StringComparison.OrdinalIgnoreCase);
                double r = Math.Max(2.5, cellPx * (tree ? 0.38 : 0.28));
                dc.DrawEllipse(tree ? TreeFill : PropFill, ThinDark, p, r, r);
                break;
            case ObjectKind.Structure:
            {
                // footprint: cells X..X+W-1, Y..Y+H-1 → diamond spanning those corners
                var g = _map!.Geometry;
                Point Corner(int x, int y, double ox, double oy)
                {
                    var (dx, dy) = g.ToScreen(new CellPos(x, y));
                    return ToScreen(dx * HalfW + HalfW + ox * HalfW, dy * HalfH + HalfH + oy * HalfH);
                }
                int w = o.FootprintW, hgt = o.FootprintH;
                var top = Corner(o.Cell.X, o.Cell.Y, 0, -1);
                var right = Corner(o.Cell.X + w - 1, o.Cell.Y, 1, 0);
                var bottom = Corner(o.Cell.X + w - 1, o.Cell.Y + hgt - 1, 0, 1);
                var left = Corner(o.Cell.X, o.Cell.Y + hgt - 1, -1, 0);
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(top, true, true);
                    ctx.LineTo(right, true, false);
                    ctx.LineTo(bottom, true, false);
                    ctx.LineTo(left, true, false);
                }
                dc.DrawGeometry(TechIds.Contains(o.Type) ? TechFill : BuildingFill, ThinDark, geo);
                break;
            }
            case ObjectKind.Vehicle:
            {
                double s = Math.Max(3, cellPx * 0.35);
                dc.DrawRectangle(VehicleFill, ThinDark, new Rect(p.X - s, p.Y - s * 0.7, s * 2, s * 1.4));
                break;
            }
            case ObjectKind.Infantry:
                dc.DrawEllipse(InfantryFill, ThinDark, p, Math.Max(2, cellPx * 0.18), Math.Max(2, cellPx * 0.18));
                break;
        }
    }

    // ---------- input ----------

    private bool _stroking;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_bmp is null) return;
        var m = e.GetPosition(this);
        double f = e.Delta > 0 ? 1.2 : 1 / 1.2;
        double ns = Math.Clamp(_scale * f, 0.15, 12);
        _ox = m.X - (m.X - _ox) * (ns / _scale);
        _oy = m.Y - (m.Y - _oy) * (ns / _scale);
        _scale = ns;
        InvalidateVisual();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        var pos = e.GetPosition(this);
        if (e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            _panStart = pos;
            _panOrigin = (_ox, _oy);
            CaptureMouse();
            return;
        }
        if (e.ChangedButton == MouseButton.Left && CellAt(pos) is { } c)
        {
            _stroking = true;
            CaptureMouse();
            CellPressed?.Invoke(c, true);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        if (_panStart is { } ps)
        {
            _ox = _panOrigin.X + (pos.X - ps.X);
            _oy = _panOrigin.Y + (pos.Y - ps.Y);
            InvalidateVisual();
            return;
        }
        var c = CellAt(pos);
        if (c != _hover)
        {
            _hover = c;
            HoverChanged?.Invoke(c);
            if (_stroking && c is { } cc) CellPressed?.Invoke(cc, false);
            InvalidateVisual();
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (_panStart is not null && e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            _panStart = null;
            ReleaseMouseCapture();
            return;
        }
        if (_stroking && e.ChangedButton == MouseButton.Left)
        {
            _stroking = false;
            ReleaseMouseCapture();
            StrokeEnded?.Invoke();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_hover is not null && !_stroking) { _hover = null; HoverChanged?.Invoke(null); InvalidateVisual(); }
    }
}
