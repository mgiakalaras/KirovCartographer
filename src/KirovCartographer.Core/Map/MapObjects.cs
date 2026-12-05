namespace KirovCartographer.Core.Map;

public enum ObjectKind
{
    Terrain,   // trees, rocks, lamp posts... ([Terrain] cell=TYPE)
    Structure, // buildings ([Structures])
    Vehicle,   // [Units]
    Infantry,  // [Infantry]
    Overlay,   // walls, fences, ore... (stored per cell in OverlayPack, never as a MapObject)
}

/// <summary>
/// A placed object. Structures, vehicles and infantry keep the full CSV line of the map file
/// in <see cref="Fields"/>, so values we do not edit (tags, veterancy...) survive a load/save.
/// </summary>
public sealed class MapObject
{
    public MapObject(ObjectKind kind, string type, CellPos cell, string owner = "Neutral")
    {
        Kind = kind;
        Type = type;
        Cell = cell;
        Owner = owner;
        Fields = kind switch
        {
            // Owner,Type,HP,X,Y,Facing,Tag,AISellable,AIRebuildable,Powered,Upgrades,SpotLight,Up1,Up2,Up3,AIRepairable,Nominal
            // (facing 0 and not AI-sellable, as on Westwood's own maps)
            ObjectKind.Structure => new[] { owner, type, "256", "0", "0", "0", "None", "0", "0", "1", "0", "0", "None", "None", "None", "0", "0" },
            // Owner,Type,HP,X,Y,Facing,Mission,Tag,Veterancy,Group,OnBridge,FollowsIndex,AutocreateNo,AutocreateYes
            ObjectKind.Vehicle => new[] { owner, type, "256", "0", "0", "64", "Guard", "None", "0", "-1", "0", "-1", "1", "0" },
            // Owner,Type,HP,X,Y,SubCell,Mission,Facing,Tag,Veterancy,Group,OnBridge,AutocreateNo,AutocreateYes
            ObjectKind.Infantry => new[] { owner, type, "256", "0", "0", "0", "Guard", "64", "None", "0", "-1", "0", "1", "0" },
            _ => Array.Empty<string>(),
        };
    }

    public ObjectKind Kind { get; }
    public string Type { get; }
    public CellPos Cell { get; set; }
    public string Owner { get; set; }
    public string[] Fields { get; set; }

    /// <summary>Building footprint in cells (from artmd Foundation=), 1x1 for everything else.</summary>
    public int FootprintW { get; set; } = 1;
    public int FootprintH { get; set; } = 1;

    public string ToCsv()
    {
        var f = (string[])Fields.Clone();
        f[0] = Owner;
        f[1] = Type;
        f[3] = Cell.X.ToString();
        f[4] = Cell.Y.ToString();
        return string.Join(',', f);
    }

    public static MapObject? FromCsv(ObjectKind kind, string csv)
    {
        var f = csv.Split(',');
        if (f.Length < 5 || !int.TryParse(f[3], out int x) || !int.TryParse(f[4], out int y)) return null;
        return new MapObject(kind, f[1].Trim(), new CellPos(x, y), f[0].Trim()) { Fields = f };
    }

    public bool Covers(CellPos c) =>
        c.X >= Cell.X && c.X < Cell.X + FootprintW && c.Y >= Cell.Y && c.Y < Cell.Y + FootprintH;
}
