using KirovCartographer.Core.Map;
using KirovCartographer.Core.Mods;

namespace KirovCartographer.Core.Generation;

/// <summary>
/// Everything that decides a random map: size, seed, terrain, objects, mods, world events and game mode.
/// It turns into a short shareable map code (e.g. <c>KC1-4P-TEM-302189</c>, plus a settings block when anything differs
/// from the defaults) that re-creates the identical map in the same version of Kirov Cartographer.
/// </summary>
public sealed record MapRecipe
{
    // ---- basics ----
    public int Players { get; init; } = 4;
    public Theater Theater { get; init; } = Theater.Temperate;
    public int Width { get; init; } = 96;
    public int Height { get; init; } = 96;
    public int Seed { get; init; } = 1;

    // ---- terrain ----
    public WaterMode Water { get; init; } = WaterMode.None;
    /// <summary>0..10 (shown as 0..100 %).</summary>
    public int WaterAmount { get; init; } = 5;
    public int Cliffs { get; init; } = 1;
    public int Mountains { get; init; }
    public int Hills { get; init; } = 1;
    public bool Ramps { get; init; } = true;
    public int Bridges { get; init; } = 1;
    /// <summary>0 by climate, 1 wooden, 2 concrete.</summary>
    public int BridgeStyle { get; init; }
    public int Roads { get; init; } = 1;
    public bool GroundVariety { get; init; } = true;

    // ---- resources and objects ----
    public bool CenterGems { get; init; } = true;
    public bool OreMines { get; init; } = true;
    public bool Trees { get; init; } = true;
    /// <summary>0..12 tree clusters per 1000 cells.</summary>
    public int TreeDensity { get; init; } = 4;
    public int TechPerPlayer { get; init; } = 1;
    public int TownsPerPlayer { get; init; } = 1;
    public bool Civilians { get; init; } = true;
    public bool Animals { get; init; } = true;
    public bool Dinosaurs { get; init; }
    public bool Boats { get; init; } = true;

    // ---- mods and world ----
    public CrateMode Crates { get; init; } = CrateMode.GameDefault;
    public OreMode Ore { get; init; } = OreMode.Normal;
    public TimeOfDay Time { get; init; } = TimeOfDay.KeepMapLighting;
    public int Nukes { get; init; }
    public int LightningStorms { get; init; }
    public int ElectricStorms { get; init; }
    public int LightningBolts { get; init; }
    public int IronCurtains { get; init; }
    public int SupplyDrops { get; init; }
    public bool DayNightCycle { get; init; }
    public int CycleMinutes { get; init; } = 8;
    public int EarliestMinute { get; init; } = 5;
    public int LatestMinute { get; init; } = 30;
    public bool AvoidBases { get; init; } = true;

    public GameMode Mode { get; init; } = GameMode.Standard;
    public bool Tournament { get; init; }

    public static readonly MapRecipe Default = new();

    /// <summary>The generator options this recipe asks for (assets, tiles and catalog lists are added by the caller).</summary>
    public void ApplyTo(FlatMapOptions o)
    {
        o.Players = Players; o.Theater = Theater; o.Width = Width; o.Height = Height; o.Seed = Seed;
        o.Water = Water; o.WaterAmount = WaterAmount / 10.0;
        o.Cliffs = Cliffs; o.Mountains = Mountains; o.Hills = Hills; o.Ramps = Ramps;
        o.Bridges = Bridges; o.BridgeType = BridgeStyle switch { 1 => LowBridgeType.Wooden, 2 => LowBridgeType.Concrete, _ => null };
        o.Roads = Roads; o.GroundVariety = o.TownPavement = GroundVariety;
        o.CenterGems = CenterGems; o.OreMines = OreMines; o.TreeClusters = TreeDensity;
        o.TechPerPlayer = TechPerPlayer; o.TownsPerPlayer = TownsPerPlayer;
    }

    // =====================================================================
    // map codes
    // =====================================================================

    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"; // Crockford base 32: no I, L, O, U
    private const int Version = 1;

    private static readonly (Theater T, string Code)[] TheaterCodes =
    {
        (Theater.Temperate, "TEM"), (Theater.Snow, "SNO"), (Theater.Urban, "URB"),
        (Theater.NewUrban, "NEW"), (Theater.Desert, "DES"), (Theater.Lunar, "LUN"),
    };

    /// <summary>The shareable code, e.g. KC1-4P-TEM-302189 or KC1-4P-TEM-302189-8D3KQ-0ZA1T-…</summary>
    public string ToCode()
    {
        var head = $"KC{Version}-{Players}P-{TheaterCodes.First(t => t.T == Theater).Code}-{Seed}";
        if (this with { Players = Default.Players, Theater = Default.Theater, Seed = Default.Seed } == Default) return head;

        var w = new BitWriter();
        WriteSettings(w);
        var bytes = w.ToBytes();
        var data = bytes.Append(Crc8(bytes)).ToArray();
        var text = ToBase32(data);
        var groups = Enumerable.Range(0, (text.Length + 4) / 5).Select(i => text.Substring(i * 5, Math.Min(5, text.Length - i * 5)));
        return head + "-" + string.Join("-", groups);
    }

    /// <summary>Reads a map code. Spaces, lower case and the easily confused letters O/I/L are forgiven.</summary>
    public static bool TryParse(string? code, out MapRecipe recipe, out string error)
    {
        recipe = Default; error = "";
        if (string.IsNullOrWhiteSpace(code)) { error = "Paste a map code first."; return false; }
        var parts = code.Trim().ToUpperInvariant().Replace(" ", "").Split('-', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 3; i < parts.Length; i++) parts[i] = parts[i].Replace('O', '0').Replace('I', '1').Replace('L', '1');
        if (parts.Length < 4 || !parts[0].StartsWith("KC")) { error = "That doesn't look like a Kirov Cartographer map code (KC1-4P-TEM-…)."; return false; }
        if (parts[0] != $"KC{Version}") { error = $"This code was made by a different version of Kirov Cartographer ({parts[0]})."; return false; }
        if (!parts[1].EndsWith('P') || !int.TryParse(parts[1][..^1], out int players) || players < 2 || players > 8) { error = "The player count in the code is not valid."; return false; }
        var th = TheaterCodes.FirstOrDefault(t => t.Code == parts[2]);
        if (th.Code is null) { error = $"Unknown climate '{parts[2]}' in the code."; return false; }
        if (!int.TryParse(parts[3], out int seed) || seed < 0 || seed > 0xFFFFFF) { error = "The seed in the code is not valid."; return false; }

        var r = Default;
        if (parts.Length > 4)
        {
            var text = string.Concat(parts.Skip(4));
            byte[] data;
            try { data = FromBase32(text); }
            catch (FormatException) { error = "The code contains characters that don't belong in a map code — check for typos."; return false; }
            if (data.Length < 2 || Crc8(data[..^1]) != data[^1]) { error = "The code is incomplete or has a typo (its check digit doesn't match)."; return false; }
            try { r = ReadSettings(new BitReader(data[..^1])); }
            catch (Exception) { error = "The code is incomplete or has a typo."; return false; }
        }
        recipe = r with { Players = players, Theater = th.T, Seed = seed };
        return true;
    }

    private void WriteSettings(BitWriter w)
    {
        w.Write(Width - 32, 8); w.Write(Height - 32, 8);
        w.Write((int)Water, 3); w.Write(WaterAmount, 4);
        w.Write(Cliffs, 2); w.Write(Mountains, 2); w.Write(Hills, 2); w.Write(Ramps);
        w.Write(Bridges, 2); w.Write(BridgeStyle, 2); w.Write(Roads, 2); w.Write(GroundVariety);
        w.Write(CenterGems); w.Write(OreMines); w.Write(Trees); w.Write(TreeDensity, 4);
        w.Write(TechPerPlayer, 2); w.Write(TownsPerPlayer, 2);
        w.Write(Civilians); w.Write(Animals); w.Write(Dinosaurs); w.Write(Boats);
        w.Write((int)Crates, 3); w.Write((int)Ore, 2); w.Write((int)Time, 4);
        w.Write(Nukes, 3); w.Write(LightningStorms, 3); w.Write(ElectricStorms, 2); w.Write(LightningBolts, 3);
        w.Write(IronCurtains, 2); w.Write(SupplyDrops, 4);
        w.Write(DayNightCycle); w.Write(CycleMinutes, 5); w.Write(EarliestMinute, 8); w.Write(LatestMinute, 8); w.Write(AvoidBases);
        w.Write((int)Mode, 4); w.Write(Tournament);
    }

    private static MapRecipe ReadSettings(BitReader r) => new()
    {
        Width = r.Read(8) + 32, Height = r.Read(8) + 32,
        Water = (WaterMode)r.Read(3), WaterAmount = r.Read(4),
        Cliffs = r.Read(2), Mountains = r.Read(2), Hills = r.Read(2), Ramps = r.Flag(),
        Bridges = r.Read(2), BridgeStyle = r.Read(2), Roads = r.Read(2), GroundVariety = r.Flag(),
        CenterGems = r.Flag(), OreMines = r.Flag(), Trees = r.Flag(), TreeDensity = r.Read(4),
        TechPerPlayer = r.Read(2), TownsPerPlayer = r.Read(2),
        Civilians = r.Flag(), Animals = r.Flag(), Dinosaurs = r.Flag(), Boats = r.Flag(),
        Crates = (CrateMode)r.Read(3), Ore = (OreMode)r.Read(2), Time = (TimeOfDay)r.Read(4),
        Nukes = r.Read(3), LightningStorms = r.Read(3), ElectricStorms = r.Read(2), LightningBolts = r.Read(3),
        IronCurtains = r.Read(2), SupplyDrops = r.Read(4),
        DayNightCycle = r.Flag(), CycleMinutes = r.Read(5), EarliestMinute = r.Read(8), LatestMinute = r.Read(8), AvoidBases = r.Flag(),
        Mode = (GameMode)r.Read(4), Tournament = r.Flag(),
    };

    private static byte Crc8(IEnumerable<byte> data)
    {
        byte crc = 0;
        foreach (var b in data)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++) crc = (byte)((crc & 0x80) != 0 ? (crc << 1) ^ 0x07 : crc << 1);
        }
        return crc;
    }

    private static string ToBase32(byte[] data)
    {
        var sb = new System.Text.StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    private static byte[] FromBase32(string text)
    {
        var list = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var ch in text)
        {
            int v = Alphabet.IndexOf(ch);
            if (v < 0) throw new FormatException();
            buffer = (buffer << 5) | v; bits += 5;
            if (bits >= 8) { list.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
        }
        return list.ToArray();
    }

    private sealed class BitWriter
    {
        private readonly List<bool> _bits = new();
        public void Write(bool b) => _bits.Add(b);
        public void Write(int value, int count)
        {
            int max = (1 << count) - 1;
            value = Math.Clamp(value, 0, max);
            for (int i = count - 1; i >= 0; i--) _bits.Add(((value >> i) & 1) != 0);
        }
        public byte[] ToBytes()
        {
            var bytes = new byte[(_bits.Count + 7) / 8];
            for (int i = 0; i < _bits.Count; i++) if (_bits[i]) bytes[i / 8] |= (byte)(0x80 >> (i % 8));
            return bytes;
        }
    }

    private sealed class BitReader(byte[] data)
    {
        private int _pos;
        public bool Flag()
        {
            if (_pos >= data.Length * 8) throw new EndOfStreamException();
            bool b = (data[_pos / 8] & (0x80 >> (_pos % 8))) != 0;
            _pos++;
            return b;
        }
        public int Read(int count) { int v = 0; for (int i = 0; i < count; i++) v = (v << 1) | (Flag() ? 1 : 0); return v; }
    }
}
