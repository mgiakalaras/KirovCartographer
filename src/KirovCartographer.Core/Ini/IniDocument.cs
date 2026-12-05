using System.Text;

namespace KirovCartographer.Core.Ini;

/// <summary>Ordered INI document. Keeps section and key order, which RA2 map files rely on for readability.</summary>
public sealed class IniDocument
{
    private readonly List<IniSection> _sections = new();

    public IReadOnlyList<IniSection> Sections => _sections;

    public IniSection this[string name] => GetOrAdd(name);

    public IniSection GetOrAdd(string name)
    {
        var s = Find(name);
        if (s is not null) return s;
        s = new IniSection(name);
        _sections.Add(s);
        return s;
    }

    public IniSection? Find(string name) =>
        _sections.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    public bool Remove(string name)
    {
        var s = Find(name);
        return s is not null && _sections.Remove(s);
    }

    /// <summary>Writes with CRLF line endings, like the original editors.</summary>
    public string Serialize()
    {
        var sb = new StringBuilder();
        foreach (var s in _sections)
        {
            sb.Append('[').Append(s.Name).Append("]\r\n");
            foreach (var (k, v) in s.Entries)
                sb.Append(k).Append('=').Append(v).Append("\r\n");
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    public static IniDocument Parse(string text)
    {
        var doc = new IniDocument();
        IniSection? cur = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var semi = line.IndexOf(';');
            if (semi >= 0) line = line[..semi];
            line = line.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                cur = doc.GetOrAdd(line[1..^1].Trim());
                continue;
            }
            var eq = line.IndexOf('=');
            if (cur is null || eq <= 0) continue;
            cur.Set(line[..eq].Trim(), line[(eq + 1)..].Trim());
        }
        return doc;
    }
}

public sealed class IniSection
{
    private readonly List<KeyValuePair<string, string>> _entries = new();

    public IniSection(string name) => Name = name;

    public string Name { get; }

    public IReadOnlyList<KeyValuePair<string, string>> Entries => _entries;

    public string? Get(string key) =>
        _entries.FirstOrDefault(e => string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    public IniSection Set(string key, string value)
    {
        var i = _entries.FindIndex(e => string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase));
        var kv = new KeyValuePair<string, string>(key, value);
        if (i >= 0) _entries[i] = kv; else _entries.Add(kv);
        return this;
    }

    public IniSection Set(string key, int value) => Set(key, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public IniSection Set(string key, bool value) => Set(key, value ? "yes" : "no");

    public void Clear() => _entries.Clear();
}
