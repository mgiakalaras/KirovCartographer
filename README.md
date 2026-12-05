# Kirov Cartographer, by Nyx Systems

<img src="src/KirovCartographer.App/Assets/brand-logo.png" width="720" alt="Kirov Cartographer: Red Alert 2 / Yuri's Revenge map studio">

**Fair, ready-to-play random maps for Red Alert 2: Yuri's Revenge**, plus a map editor and "mods inside the map".
Maps work in the original game (CnCNet client, Ares/Phobos) and in **VERA20k**.

What makes it different:
- 🏆 **Proven fair.** Every map gets a balance report: for each player, the walking distance to the first ore field,
  the next expansion, the nearest tech building and the nearest enemy, the ore within reach and the room to build.
  **Tournament mode** only makes fair maps and refuses to save an unfair one.
- 🔗 **Map codes.** Every random map has a short code such as `KC1-4P-TEM-302189`. Paste it into Discord and a friend
  re-creates the identical map: no files to send.
- 🎮 **Game modes in one click**: Crate madness, Naval war, King of the Hill, Survive the storms, Night ops,
  No superweapons, Infantry only, Gold rush, Scorched earth.
- 🩺 **Map checker** in plain words: bases in the water, overlapping buildings, tanks stuck on cliffs, ore nobody can
  reach, gaps in the ground... Click a finding to jump to it.

## Get it
- **Portable**: download `KirovCartographer-<version>-win-x64-portable.zip` from Releases, unzip, run `KirovCartographer.exe`
  (no .NET install needed). Or the installer `KirovCartographer-<version>-setup.exe`.
- **From source** (Windows, .NET 10 SDK): double-click **start.bat**. It builds the app the first time, then opens it.
  **build.bat** rebuilds (errors go to `build.log`), **test.bat** runs the tests, **release.bat** makes the portable zip
  (and the installer when Inno Setup is installed).

Start-up: the app finds your game automatically (Steam, EA app/Origin, CD installs, CnCNet). If not, choose the folder in ⚙ Settings.
The short manual is in [docs/USER-GUIDE.md](docs/USER-GUIDE.md).

## Features
**Random maps** (⚡ Random page)
- 2-8 players, 32-200 cells, every climate. Every player gets the same layout rotated around the centre: start, ore fields
  with ore mines, expansions, centre gems, towns, tech buildings, coastline and high ground.
- Water: lakes, rivers, continent, islands, islands joined by land, with real shores and beaches.
- High ground: plateaus and two-tier mountains ringed by real cliffs, with or without ramps; gentle hills.
- Low wooden or concrete bridges with a repair hut, where water would cut players off and over every river.
- Roads between bases, towns and tech buildings. Towns in regional styles that fit the climate.
- Trees, civilians, cars, animals, optional dinosaurs and boats; time of day; random events written as map triggers
  (nukes, lightning and electric storms, Iron Curtain flashes, supply drops, day/night cycle).

**Check** (🏆 page): balance score, per-player table, territory and ore-route overlays, and the map checker.

**Editor** (✏ Edit page): select / move / replace objects, place any asset from your game, ore and gems, ground painting
with automatic transitions and shores, height, plateaus with cliffs, ramps, bridges, roads, **copy & paste areas**,
undo and **redo**. Real game graphics with 3D voxel vehicles, or a schematic view.

**Library**: every map in your install (custom, official, bonus, campaign, VERA20k). Open, fix, re-save.
Opening and saving keeps everything you don't edit exactly as it was (tested on 109 game maps).

**Mods inside the map** (🧩 page): crates, ore regrowth, your CnCNet presets, custom rules INI.

**Command line**: `KirovCartographer.Cli --help`. Make maps, re-create one from a code, or check a map:
```
KirovCartographer.Cli --code KC1-4P-TEM-302189 --game "C:\Games\Red Alert II" --out "C:\Games\Red Alert II\Maps\Custom"
KirovCartographer.Cli --players 2 --theater snow --mode navalwar --tournament --game "..."
KirovCartographer.Cli --check my_map.map --game "..."
```

Game files are only read, never changed.

## Project layout
```
src/KirovCartographer.Core    map format (INI, LZO/Format80, MIX + Blowfish), reader/writer, game catalog,
                              graphics renderer, generator, cliffs/roads/bridges, Analysis (balance, checker), mods
src/KirovCartographer.App     WPF desktop app (C#-only UI, Nyx dark theme)
src/KirovCartographer.Cli     command-line tool
tests/KirovCartographer.Tests dependency-free tests (game-data tests use KC_GAME_DIR or the app's game folder)
installer/                    Inno Setup script
tools/inspect_map.py          independent map decoder used to verify output
.github/workflows/build.yml   CI: build, tests, portable zip + installer; publishes a release for each new version
```
(The app was called Nyx MapForge before v0.9.)

## Roadmap
- ✅ 1.0: generator, editor, library, graphics, water, cliffs, bridges, roads, mods, events, balance report,
  Tournament mode, map codes, game modes, map checker, copy/paste, redo
- Next: official RA2 map names (CSF), engine targets (CnCNet + Ares/Phobos vs VERA20k), one-click skirmish test,
  remaster official maps, plain-words trigger editor

## License
GPL-3.0-or-later. Parts are ported from C&C World-Altering Editor by Rampastring and contributors; the icon is built
around artwork by Iakov Aizenberg. See [LICENSE](LICENSE), [NOTICE.md](NOTICE.md) and [CHANGELOG.md](CHANGELOG.md).
