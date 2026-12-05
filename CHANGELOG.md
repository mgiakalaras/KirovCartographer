# Changelog

All notable changes. Versions follow [semantic versioning](https://semver.org/).

## [Unreleased]
### Changed
- Rivers now come from the seed. Five layouts: inlets (rivers come in from the edge and the middle stays dry), moat
  (water around the middle with land crossings), wheel (moat plus rivers to the edge), pinwheel (curved arms) and
  spokes, each with its own bends, branches, crossings and middle (open land, a lake, or a lake with an island).
  Before, every river map for the same number of players looked the same. The status bar names the layout.
- Balance report: "Ore near the base" allows 1.5x the normal difference (like "Room to build"), because single cells of
  water or cliff on the diamond grid change what a harvester reaches.
- Tech buildings are placed all-or-nothing: every player gets the building at the same distance, or it moves elsewhere.
### Fixed
- Maps up to 255 x 255 open (some custom maps are bigger than 200 x 200).
- build.bat runs only the quick tests; test.bat runs the full set.

## [1.0.0] - 2026-12-05
### Added
- **Balance report** (🏆 Check page): per-player walking distances to the first ore field, next expansion, nearest
  tech building and nearest enemy, ore within reach, room to build and land routes; a 0-100 score; territory and
  ore-route overlays on the map.
- **Tournament mode**: keeps generating until the map is fair (strict 5 %, normal 10 % or relaxed 15 %) and refuses to
  save an unfair map.
- **Map codes** (`KC1-4P-TEM-302189`): the seed and every setting in a short code with a check digit; paste one to
  re-create the identical map. The command line accepts them too.
- **Game modes**: Crate madness, Naval war, King of the Hill, Survive the storms, Night ops, No superweapons,
  Infantry only, Gold rush, Scorched earth.
- **Map checker**: start positions in water or on cliffs, bases too close or cramped, overlapping buildings, units in
  the water or on cliff rock, ships on land, unreachable ore, slope gaps, players cut off; click to jump to the cell.
- **Copy & paste** of map areas (ground, height, ore and objects) and **Redo** (Ctrl+Y).
- Command line: `--code`, `--mode`, `--tournament`, `--game` (real terrain and assets), `--check`.
- Tests project (`test.bat`), `release.bat` (portable zip + installer), GitHub Actions build and release.
### Changed
- Source folders, projects and namespaces renamed from NyxMapForge to KirovCartographer.
- One shared version and credits file (`Directory.Build.props`).
- Default map names "Kirov Random" / "Kirov map".
### Fixed
- Saving a reloaded map now writes default house sections in the same place, so saving twice gives an identical file.
- A map with its own [Houses] but no [SpecialFlags] now gets the default flags.

## [0.11.0] - 2026-12-05
- Ore mines (TIBTRE) in every ore field; regional town styles per climate; London tower placeholder art detected
  and excluded; new app icon and logo.

## [0.10.0]
- Roads (generator and editor), bridges with repair huts (generator and editor).

## [0.9.0]
- Renamed to **Kirov Cartographer**; cliffs, plateaus, two-tier mountains, ramps and hills; Height, Plateau and Ramp
  tools; reorganised pages (Library, Random, Edit, Mods, Settings); Settings page that finds the game automatically.

## [0.8.0]
- Water brush with automatic shores; ground painting with transitions (LAT); voxel vehicles.

## [0.5.0 - 0.7.0]
- Real game graphics (ported from World-Altering Editor), map library, select/move/replace, overlays, water, islands,
  towns, tech buildings, life, time of day and random events.

## [0.1.0 - 0.4.0] (as Nyx MapForge)
- Map writer, flat random generator, desktop editor, game assets, mods inside the map, opening existing maps.
