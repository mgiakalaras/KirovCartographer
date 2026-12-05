namespace KirovCartographer.Core.Map;

/// <summary>
/// RA2 maps are isometric. A map of Size W x H holds (2W - 1) * H cells.
/// Two coordinate systems are used here:
///  - cell (X, Y): the game's own coordinates, stored in IsoMapPack5, waypoints and overlays;
///  - screen (Dx, Dy): a diamond grid where Dx runs 0..2W-2 left to right and Dy 0..2H-1 top to bottom,
///    with Dx + Dy always even. It is the natural space for "left/right/top/bottom of the map".
/// </summary>
public readonly record struct CellPos(int X, int Y)
{
    /// <summary>Waypoint number as stored in [Waypoints]: Y * 1000 + X.</summary>
    public int WaypointValue => Y * 1000 + X;

    /// <summary>Index into the 512 x 512 overlay layers.</summary>
    public int OverlayIndex => Y * 512 + X;

    public override string ToString() => $"({X},{Y})";
}

public sealed class MapGeometry
{
    public MapGeometry(int width, int height)
    {
        if (width < 16 || height < 16) throw new ArgumentOutOfRangeException(nameof(width), "Maps must be at least 16 x 16.");
        // the random generator makes up to 200 x 200; maps made elsewhere can be bigger, up to what fits the game's 512-cell grid
        if (width > 255 || height > 255) throw new ArgumentOutOfRangeException(nameof(width), "Maps larger than 255 x 255 are not supported by the game.");
        Width = width;
        Height = height;
    }

    public int Width { get; }
    public int Height { get; }

    public int CellCount => (2 * Width - 1) * Height;

    /// <summary>The playable (visible) rectangle, written as [Map] LocalSize. Standard editors leave 2 / 4 cells of border.</summary>
    public (int X, int Y, int W, int H) LocalSize => LocalSizeOverride ?? (2, 4, Width - 4, Height - 6);

    /// <summary>The visible area as stored in a loaded map (kept as-is on save).</summary>
    public (int X, int Y, int W, int H)? LocalSizeOverride { get; set; }

    public CellPos FromScreen(int dx, int dy)
    {
        if (((dx + dy) & 1) != 0) dx -= 1; // keep parity valid
        int x = (dx + dy) / 2 + 1;
        int y = (dy - dx) / 2 + Width;
        return new CellPos(x, y);
    }

    public (int Dx, int Dy) ToScreen(CellPos c) => (c.X - c.Y + Width - 1, c.X + c.Y - Width - 1);

    public bool IsValid(CellPos c)
    {
        var (dx, dy) = ToScreen(c);
        return dx >= 0 && dx <= 2 * Width - 2 && dy >= 0 && dy < 2 * Height;
    }

    /// <summary>True when the cell is inside the visible LocalSize rectangle, with an extra margin in cells.</summary>
    public bool IsPlayable(CellPos c, int margin = 0)
    {
        if (!IsValid(c)) return false;
        var (dx, dy) = ToScreen(c);
        var ls = LocalSize;
        double sx = dx / 2.0, sy = dy / 2.0; // screen units ~ one cell
        return sx >= ls.X + margin && sx <= ls.X + ls.W - margin
            && sy >= ls.Y + margin && sy <= ls.Y + ls.H - margin;
    }

    /// <summary>Picks the cell at a fraction (0..1) of the playable area: (0,0) top-left, (1,1) bottom-right.</summary>
    public CellPos AtFraction(double fx, double fy)
    {
        var ls = LocalSize;
        int dx = (int)Math.Round((ls.X + fx * ls.W) * 2);
        int dy = (int)Math.Round((ls.Y + fy * ls.H) * 2);
        return FromScreen(dx, dy);
    }

    /// <summary>Every cell of the map, in screen order (top row first).</summary>
    public IEnumerable<CellPos> AllCells()
    {
        for (int row = 0; row < Height; row++)
            for (int col = 0; col <= 2 * Width - 2; col++)
                yield return FromScreen(col, row * 2 + (col & 1));
    }
}
