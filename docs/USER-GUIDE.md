# Kirov Cartographer: user guide

## 1. First start
1. Run `KirovCartographer.exe` (or `start.bat` from the source folder).
2. The app looks for Red Alert 2 / Yuri's Revenge. If ⚙ **Settings** opens, click **Find automatically**, or **Browse…** to
   the folder that contains `ra2md.mix`.
3. Optional: set your **VERA20k** folder in Settings if you play there.

## 2. Make a random map (⚡ Random)
1. Pick a **Game mode** (or keep Standard). The options below change to fit it; you can still change any of them.
2. Set players, climate and size, then the terrain (water, plateaus, mountains, hills, bridges, roads) and objects.
3. Tick **🏆 Tournament mode** if the map must be fair for competitive play.
4. Click **⚡ Generate map**. Each click makes a new layout; tick *Keep this seed* to re-make the same one.
5. Save with **💾 Save ▾ → Save to CnCNet** (game `Maps\Custom`) or **Save to VERA20k**. Restart the CnCNet client and find
   the map in Skirmish or a lobby.

## 3. Share a map with a code
- After generating, the **Map code** box shows a code like `KC1-4P-TEM-302189`. Click 📋 to copy it.
- To make a friend's map: paste their code in the box and click **⤵ Make**.
- The code holds the seed and every setting on the Random page, but not the map name, custom INI or hand edits.
  Codes match between copies of the same version of Kirov Cartographer that have the game data loaded.

## 4. Is it fair? (🏆 Check)
- Click **🏆 Check this map**. The score (0-100) and the lines below it show, for every player:
  first ore field, next expansion, nearest tech building, nearest enemy (walking distance in cells), ore within reach
  (credits) and room to build. A red ✖ names the player who is behind and by how much.
- **Show on the map**: territory (who gets to each cell first; white = contested) and each base's route to its ore.
- **Map checker**: problems (⛔), warnings (⚠) and tips (💡). Click one to jump to it.
- Tournament mode refuses to save a map that isn't fair: fix the red lines, or turn it off on the Random page.

## 5. Edit (✏ Edit)
| Tool | Key | What it does |
|---|---|---|
| Select | V | click to select, drag to move, Delete removes; the right panel edits owner, health, facing |
| Place | P | place the asset picked in the list (trees, walls and overlays can be painted) |
| Delete | D | delete an object or a start position |
| Starts | S | drag a start position, click empty ground to add one |
| Ore / Gems / Erase | O / G / E | paint or remove resources (brush 1-6) |
| Ground | T | grass, rough, sand, pavement, or water/land with automatic shores |
| Height | H | raise, lower or flatten with smooth slopes |
| Plateau | C | click an outline: raised with real cliffs and a ramp |
| Ramp | R | click a cliff edge to cut a ramp |
| Bridge | B | click one bank, then the other |
| Road | W | click points, Enter lays the road |
| Copy area | A | drag over an area; **Ctrl+V** then a click pastes it (Esc cancels) |

**Ctrl+Z** undo · **Ctrl+Y** redo · **Ctrl+S** save · **F** fit the map · wheel zoom · right-drag pan.

## 6. Mods inside the map (🧩 Mods)
Crates, ore regrowth, CnCNet presets from your install and custom rules (INI). They are written into the map file and
only apply while that map is played. Crates still need **Crates** turned on in the lobby.

## 7. Command line
`KirovCartographer.Cli --help` lists everything. With `--game` it uses your game's terrain and assets like the app.

## 8. Troubleshooting
- *Black screenshot in game*: use the game's own screenshot key or a capture tool in window mode.
- *Map not in the lobby*: restart the CnCNet client after saving; the map needs at least 2 start positions.
- *Windows blocked saving*: the Steam folder is under Program Files; run as administrator or use **Save as…**.
