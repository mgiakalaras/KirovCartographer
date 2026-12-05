"""Independent inspector for RA2/YR maps: decodes IsoMapPack5 (LZO) and OverlayPack (Format80).
Usage: python3 -I inspect_map.py <map>"""
import sys, base64, struct, collections
import lzo


def read_ini(path):
    secs, cur = {}, None
    with open(path, encoding="latin-1") as f:
        for raw in f:
            line = raw.rstrip("\r\n")
            s = line.split(";", 1)[0].strip() if not line.startswith(";") else ""
            if not s:
                continue
            if s.startswith("[") and s.endswith("]"):
                cur = s[1:-1]
                secs.setdefault(cur, {"_order": []})
                continue
            if cur and "=" in s:
                k, v = s.split("=", 1)
                secs[cur][k.strip()] = v.strip()
                secs[cur]["_order"].append(k.strip())
    return secs


def pack_bytes(sec):
    return base64.b64decode("".join(sec[k] for k in sec["_order"]))


def blocks(data, decode):
    out, i = bytearray(), 0
    while i + 4 <= len(data):
        cin, cout = struct.unpack_from("<HH", data, i)
        i += 4
        out += decode(data[i:i + cin], cout)
        i += cin
    return bytes(out)


def lzo_dec(chunk, n):
    return lzo.decompress(chunk, False, n, algorithm="LZO1X")


def f80_dec(src, n):
    out, i = bytearray(), 0
    while i < len(src):
        c = src[i]; i += 1
        if c == 0x80:
            break
        if c & 0x80 == 0:  # short relative copy
            cnt = (c >> 4) + 3
            rel = ((c & 0x0F) << 8) | src[i]; i += 1
            for _ in range(cnt):
                out.append(out[-rel])
        elif c & 0x40 == 0:  # literal
            cnt = c & 0x3F
            out += src[i:i + cnt]; i += cnt
        elif c == 0xFE:
            cnt, val = struct.unpack_from("<HB", src, i); i += 3
            out += bytes([val]) * cnt
        elif c == 0xFF:
            cnt, pos = struct.unpack_from("<HH", src, i); i += 4
            for k in range(cnt):
                out.append(out[pos + k])
        else:
            cnt = (c & 0x3F) + 3
            pos, = struct.unpack_from("<H", src, i); i += 2
            for k in range(cnt):
                out.append(out[pos + k])
    assert len(out) == n, (len(out), n)
    return bytes(out)


def main(path):
    ini = read_ini(path)
    m = ini["Map"]
    _, _, w, h = map(int, m["Size"].split(","))
    print("Size", w, h, "LocalSize", m.get("LocalSize"), "Theater", m.get("Theater"))
    iso = blocks(pack_bytes(ini["IsoMapPack5"]), lzo_dec)
    n = len(iso) // 11
    print("IsoMapPack5 bytes", len(iso), "entries", n, "rem", len(iso) % 11, "expected (2W-1)*H =", (2 * w - 1) * h)
    tiles = collections.Counter(); levels = collections.Counter(); xs = []; ys = []
    bad = 0
    for k in range(n):
        x, y, tile, sub, lvl, ice = struct.unpack_from("<HHiBBB", iso, k * 11)
        tiles[tile] += 1; levels[lvl] += 1; xs.append(x); ys.append(y)
        # check cell is inside iso rectangle using OpenRA formula
        dx = x - y + w - 1; dy = x + y - w - 1
        if not (0 <= dx < 2 * w and 0 <= dy < 2 * h):
            bad += 1
    print("x range", min(xs), max(xs), "y range", min(ys), max(ys), "out-of-rect", bad)
    print("top tiles", tiles.most_common(6), "levels", sorted(levels.items())[:8])
    ov = blocks(pack_bytes(ini["OverlayPack"]), f80_dec)
    od = blocks(pack_bytes(ini["OverlayDataPack"]), f80_dec)
    oc = collections.Counter(b for b in ov if b != 0xFF)
    print("Overlay bytes", len(ov), len(od), "overlay types used", sorted(oc.items())[:25])
    print("Waypoints", {k: ini["Waypoints"][k] for k in ini.get("Waypoints", {"_order": []})["_order"][:8]})
    for s in ("Basic", "Header", "Lighting", "Preview"):
        if s in ini:
            print(f"[{s}]", {k: ini[s][k] for k in ini[s]["_order"]})


if __name__ == "__main__":
    main(sys.argv[1])
