// Small stand-ins for the World-Altering Editor helper types used by the connected-tile planner
// (Point2D, Direction, Helpers, the Rampastring INI API). Adapted from WAE, GPL-3.0:
// https://github.com/CnCNet/WorldAlteringEditor
using System.Globalization;
using KirovCartographer.Core.Ini;

namespace KirovCartographer.Core.Cliffs;

public struct Point2D : IEquatable<Point2D>
{
    public int X;
    public int Y;
    public Point2D(int x, int y) { X = x; Y = y; }
    public static Point2D operator +(Point2D a, Point2D b) => new(a.X + b.X, a.Y + b.Y);
    public static Point2D operator -(Point2D a, Point2D b) => new(a.X - b.X, a.Y - b.Y);
    public static Point2D operator -(Point2D p) => new(-p.X, -p.Y);
    public static bool operator ==(Point2D a, Point2D b) => a.X == b.X && a.Y == b.Y;
    public static bool operator !=(Point2D a, Point2D b) => !(a == b);
    public bool Equals(Point2D o) => this == o;
    public override bool Equals(object? obj) => obj is Point2D p && p == this;
    public override int GetHashCode() => Y * 1000 + X;
    public override string ToString() => X + ", " + Y;
    public static Point2D Zero => new(0, 0);
    public bool IsInStraightLineWith(Point2D o) => X == o.X || Y == o.Y || Math.Abs(o.X - X) == Math.Abs(o.Y - Y);
    public static Point2D FromString(string s)
    {
        var p = s.Split(',');
        if (p.Length != 2) throw new ArgumentException("Point2D.FromString: Invalid source string " + s);
        return new Point2D(int.Parse(p[0].Trim(), CultureInfo.InvariantCulture), int.Parse(p[1].Trim(), CultureInfo.InvariantCulture));
    }
    public static float Distance(Point2D a, Point2D b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

/// <summary>Visual directions (as the player sees them); "north" points to the screen's top-right.</summary>
public enum Direction { NE = 0, E = 1, SE = 2, S = 3, SW = 4, W = 5, NW = 6, N = 7, Count = 8 }

public static class Helpers
{
    private static readonly Point2D[] VisualDirectionTable =
    {
        new(0, -1), new(1, -1), new(1, 0), new(1, 1), new(0, 1), new(-1, 1), new(-1, 0), new(-1, -1)
    };

    public static Point2D VisualDirectionToPoint(Direction direction) => VisualDirectionTable[(int)direction];

    public static List<Direction> GetDirectionsInMask(byte mask)
    {
        var list = new List<Direction>();
        for (int d = 0; d < (int)Direction.Count; d++)
            if ((mask & (byte)(0b10000000 >> d)) > 0) list.Add((Direction)d);
        return list;
    }

    public static T GetRandomElementIndexHelper<T>(T t) => t;
}

public sealed class INIConfigException : Exception
{
    public INIConfigException(string message) : base(message) { }
}

/// <summary>The part of Rampastring's IniSection API the planner uses, over our own INI reader.</summary>
public sealed class WaeIniSection
{
    private readonly IniSection _s;
    public WaeIniSection(IniSection s) => _s = s;
    public string SectionName => _s.Name;
    public IReadOnlyList<KeyValuePair<string, string>> Keys => _s.Entries;
    public bool KeyExists(string key) => _s.Get(key) is not null;
    public string? GetStringValue(string key, string? def) => _s.Get(key) ?? def;
    public int GetIntValue(string key, int def) => int.TryParse(_s.Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;
    public bool GetBooleanValue(string key, bool def)
    {
        var v = _s.Get(key);
        if (string.IsNullOrEmpty(v)) return def;
        return "yt1".Contains(char.ToLowerInvariant(v[0]));
    }
    public List<T> GetListValue<T>(string key, char sep, Func<string, T> conv)
    {
        var v = _s.Get(key);
        if (string.IsNullOrWhiteSpace(v)) return new List<T>();
        return v.Split(sep, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(conv).ToList();
    }
}

public sealed class WaeIniFile
{
    private readonly IniDocument _d;
    public WaeIniFile(IniDocument d) => _d = d;
    public WaeIniSection? GetSection(string name) => _d.Find(name) is { } s ? new WaeIniSection(s) : null;
    public IEnumerable<string> GetSections() => _d.Sections.Select(s => s.Name);
}
