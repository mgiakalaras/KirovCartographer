using KirovCartographer.Core.Graphics;
using KirovCartographer.Core.Map;

namespace KirovCartographer.Core.Cliffs;

public enum RoadKind { Dirt, Paved }

/// <summary>
/// Roads made of the game's road pieces, laid along a list of points by World-Altering Editor's connected-tile planner
/// (the same one that builds cliffs), with the Yuri's Revenge road definitions from the CnCNet distribution of WAE.
/// </summary>
public sealed class RoadBuilder
{
    private readonly TheaterGraphics _gfx;
    private readonly ConnectedTileType _type;

    private RoadBuilder(TheaterGraphics gfx, ConnectedTileType type) { _gfx = gfx; _type = type; }

    public string Name => _type.Name;

    /// <summary>The road set for this climate and kind, or null when the climate has none.</summary>
    public static RoadBuilder? For(TheaterGraphics gfx, Theater theater, RoadKind kind)
    {
        var sections = (theater, kind) switch
        {
            (Theater.Snow, RoadKind.Dirt) => new[] { "SnowDirtRoads", "DirtRoads" },
            (Theater.Urban or Theater.NewUrban, RoadKind.Dirt) => new[] { "SmallPavedRoads", "DirtRoads" },
            (_, RoadKind.Dirt) => new[] { "DirtRoads" },
            (Theater.Urban or Theater.NewUrban, RoadKind.Paved) => new[] { "SmallPavedRoads", "PavedRoads" },
            _ => new[] { "PavedRoads", "DirtRoads" },
        };
        foreach (var s in sections)
            if (CliffBuilder.LoadType(gfx, s) is { } t) return new RoadBuilder(gfx, t);
        return null;
    }

    /// <summary>
    /// Lays a road through <paramref name="points"/> (cell coordinates). Only cells for which <paramref name="canUse"/>
    /// is true are used. Returns the road cells, or null when no road fits along those points.
    /// </summary>
    public HashSet<CellPos>? Lay(YrMap map, IReadOnlyList<CellPos> points, int seed, Func<CellPos, bool> canUse)
    {
        var g = map.Geometry;
        if (points.Count < 2) return null;
        var verts = new List<Point2D>();
        foreach (var p in points)
            if (verts.Count == 0 || verts[^1] != new Point2D(p.X, p.Y)) verts.Add(new Point2D(p.X, p.Y));
        if (verts.Count < 2) return null;
        bool Valid(Point2D p) { var c = new CellPos(p.X, p.Y); return g.IsValid(c) && canUse(c); }
        int level = map.Tiles[points[0]].Level;

        foreach (var side in new[] { ConnectedTileSide.Front, ConnectedTileSide.Back })
        {
            ConnectedTilePlanResult result;
            try { result = ConnectedTilePlanner.Plan(_type, verts, side, seed, false, false, Valid); }
            catch { continue; }
            if (!result.Success) continue;

            var rng = new Random(seed);
            var cells = new Dictionary<CellPos, IsoTile>();
            foreach (var pl in result.Plan.Placements)
            {
                var (start, _) = _gfx.SetRange(_gfx.SetByName(pl.Tile.TileSetName));
                int tileIndex = start + pl.Tile.IndicesInTileSet[rng.Next(pl.Tile.IndicesInTileSet.Count)];
                var tmp = _gfx.GetTile(tileIndex, 0);
                if (tmp is null) continue;
                for (int i = 0; i < tmp.Cells.Length; i++)
                {
                    if (tmp.Cells[i] is not { } tc) continue;
                    var c = new CellPos(pl.Location.X + i % tmp.CellsX, pl.Location.Y + i / tmp.CellsX);
                    cells[c] = new IsoTile { TileIndex = tileIndex, SubTile = (byte)i, Level = (byte)Math.Min(14, level + tc.Height) };
                }
            }
            if (cells.Count == 0 || cells.Keys.Any(c => !g.IsValid(c) || !canUse(c))) continue;
            foreach (var (c, t) in cells) map.Tiles[c] = t;
            return cells.Keys.ToHashSet();
        }
        return null;
    }
}
