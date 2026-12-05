using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using KirovCartographer.Core.Generation;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Mix;
using KirovCartographer.Core.Mods;
using KirovCartographer.Core.Rules;

namespace KirovCartographer.App;

public enum SaveTarget { Original, CnCNet, Vera, Choose }

public sealed partial class MainWindow
{
    private bool _openedFromFile;

    // =====================================================================
    // Game data
    // =====================================================================

    private async Task LoadGameDataAsync(bool silent)
    {
        var dir = _gameDirBox.Text.Trim();
        if (!GameFileSystem.LooksLikeGameFolder(dir))
        {
            _catalogStatus.Text = "Game folder not found. Choose the folder that contains ra2md.mix.";
            _assetsStatus.Text = "Game data not loaded — set the game folder in Settings.";
            if (!silent) ShowPanel("Settings", toggle: false);
            return;
        }

        _catalogStatus.Text = "Loading game data…";
        try
        {
            var (fs, catalog) = await Task.Run(() =>
            {
                var f = GameFileSystem.Open(dir);
                return (f, GameCatalog.Load(f));
            });
            _fs?.Dispose();
            _fs = fs;
            _catalog = catalog;
            _tileCache.Clear();
            _latCache.Clear();
            _heightCache.Clear();
            _waterCache.Clear();
            _settings.GameDirectory = dir;
            _settings.Save();

            _view.TechIds.Clear();
            foreach (var a in catalog.Assets.Where(a => a.Category == AssetCategory.TechBuildings)) _view.TechIds.Add(a.Id);

            _categoryBox.Items.Clear();
            _categoryBox.Items.Add("All");
            foreach (var c in catalog.Assets.Select(a => a.Category).Distinct().OrderBy(c => c)) _categoryBox.Items.Add(c);
            _categoryBox.SelectedItem = "All";

            _presetList.Items.Clear();
            foreach (var p in MapMods.FindCnCNetPresets(dir)) _presetList.Items.Add(p);

            int trees = catalog.Assets.Count(a => a.Category == AssetCategory.Trees);
            _catalogStatus.Text = $"Loaded {catalog.Assets.Count} assets ({trees} trees/props by climate, " +
                                  $"{catalog.Assets.Count(a => a.Kind == ObjectKind.Structure)} buildings, " +
                                  $"{catalog.Assets.Count(a => a.Kind is ObjectKind.Vehicle or ObjectKind.Infantry)} units).";
            _assetsStatus.Text = $"{catalog.Assets.Count} assets from your game.";
            RefreshGameChecks();
            RefreshAssetList();

            _gfxCache.Clear();
            if (_map is not null)
            {
                FixFootprints(_map);
                _view.SetTileClassifier(TilesFor(_map.Theater));
                RequestRender();
            }
            SetStatus("Game data loaded from " + dir);
            _ = ScanLibraryAsync();
        }
        catch (Exception ex)
        {
            _catalogStatus.Text = "Could not read the game data: " + ex.Message;
        }
    }

    private void BrowseGameDir()
    {
        var dlg = new OpenFolderDialog { Title = "Choose your Red Alert 2 / Yuri's Revenge folder" };
        if (Directory.Exists(_gameDirBox.Text)) dlg.InitialDirectory = _gameDirBox.Text;
        if (dlg.ShowDialog(this) != true) return;
        if (!GameFileSystem.LooksLikeGameFolder(dlg.FolderName))
        {
            MessageBox.Show(this, "That folder does not contain the game files (ra2.mix and ra2md.mix).\n\n" +
                                  "Choose the Red Alert 2 / Yuri's Revenge folder itself — for Steam usually\n" +
                                  "…\\steamapps\\common\\Command & Conquer Red Alert II", "Kirov Cartographer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _gameDirBox.Text = dlg.FolderName;
        _ = LoadGameDataAsync(silent: false);
    }

    private TileClassifier TilesFor(Theater t)
    {
        if (_fs is null) return TileClassifier.Empty;
        if (!_tileCache.TryGetValue(t, out var c))
        {
            try { c = TileClassifier.Load(_fs, t); } catch { c = TileClassifier.Empty; }
            _tileCache[t] = c;
        }
        return c;
    }

    private void RefreshAssetList()
    {
        if (_assetList is null) return;
        _assetList.Items.Clear();
        if (_catalog is null) return;
        var q = _searchBox.Text.Trim();
        var theater = _map?.Theater ?? (Theater)_theaterBox.SelectedItem;
        IEnumerable<GameAsset> items = _catalog.Assets.Where(a => _catalog.AvailableIn(a, theater));
        if (_categoryBox.SelectedItem is AssetCategory cat) items = items.Where(a => a.Category == cat);
        if (q.Length > 0)
            items = items.Where(a => a.Id.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        foreach (var a in items.OrderBy(a => a.Category).ThenBy(a => a.Name)) _assetList.Items.Add(a);
    }

    private void FixFootprints(YrMap map)
    {
        if (_catalog is null) return;
        foreach (var o in map.Objects.Where(o => o.Kind == ObjectKind.Structure))
        {
            var (w, h) = _catalog.FootprintOf(o.Type);
            o.FootprintW = w; o.FootprintH = h;
        }
    }

    // =====================================================================
    // Generate / open / save
    // =====================================================================

    private void Generate(bool fromCode = false)
    {
        if (!ConfirmDiscard()) return;
        if (!int.TryParse(_widthBox.Text, out int w) || !int.TryParse(_heightBox.Text, out int h) || w < 32 || h < 32 || w > 200 || h > 200)
        {
            MessageBox.Show(this, "Width and height must be numbers from 32 to 200.", "Kirov Cartographer", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!fromCode && (_keepSeedCheck.IsChecked != true || !int.TryParse(_seedBox.Text, out _)))
            _seedBox.Text = _rng.Next(1, 999999).ToString();

        var recipe = RecipeFromUi();
        Mouse.OverrideCursor = Cursors.Wait;
        YrMap map; string notes; Core.Analysis.BalanceReport? report; int tries, seed;
        try { (map, notes, report, tries, seed) = GenerateFrom(recipe, fromCode); }
        finally { Mouse.OverrideCursor = null; }

        recipe = recipe with { Seed = seed };
        _seedBox.Text = seed.ToString();
        _codeBox.Text = (recipe with { Tournament = false }).ToCode(); // the seed is already the fair one
        SetMap(map, path: null);
        ApplyTimeOfDay(preview: false);
        MarkDirty();
        report ??= AnalyzeQuietly(map);
        if (report is not null) ShowBalance(report, showOverlay: false);

        string balance = report is null ? "" : report.Fair ? $" Balance {report.Score}/100 (fair)." : $" Balance {report.Score}/100 — see 🏆 Check.";
        string tourney = recipe.Tournament && !fromCode
            ? (report?.Fair == true ? $" Tournament mode: fair map found after {tries} {(tries == 1 ? "try" : "tries")}." : $" Tournament mode: no fully fair layout in {tries} tries; this is the fairest one.")
            : "";
        SetStatus($"Generated {map.Name} — seed {seed}.{balance}{tourney} {notes}" +
                  (_catalog is null ? " (Trees, buildings and water need the game data: set the game folder in Settings.)" : ""));
    }

    private void OpenMap()
    {
        if (!ConfirmDiscard()) return;
        var dlg = new OpenFileDialog
        {
            Title = "Open a Red Alert 2 / Yuri's Revenge map",
            Filter = "RA2/YR maps (*.map;*.yrm;*.mpr;*.mmx;*.yro)|*.map;*.yrm;*.mpr|All files (*.*)|*.*",
        };
        var start = !string.IsNullOrEmpty(_settings.LastOpenDirectory) ? _settings.LastOpenDirectory
                  : Path.Combine(_settings.GameDirectory, "Maps", "Custom");
        if (Directory.Exists(start)) dlg.InitialDirectory = start;
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            var map = MapReader.ReadFile(dlg.FileName);
            if (string.IsNullOrWhiteSpace(map.Name) || map.Name == "map") map.Name = Path.GetFileNameWithoutExtension(dlg.FileName);
            FixFootprints(map);
            SetMap(map, dlg.FileName);
            _openedFromFile = true;
            _settings.LastOpenDirectory = Path.GetDirectoryName(dlg.FileName) ?? "";
            _settings.Save();
            SetStatus($"Opened {Path.GetFileName(dlg.FileName)}.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not open the map:\n" + ex.Message, "Kirov Cartographer", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SetMap(YrMap map, string? path)
    {
        _openedFromFile = false;
        _openedEntry = null;
        _selected = null; _selectedStart = -1; _view.Selected = null; _view.SelectedStart = -1;
        _propsPanel.Visibility = Visibility.Collapsed;
        _map = map;
        _mapPath = path;
        _dirty = false;
        _undo.Clear();
        _redo.Clear();
        _pasting = false;
        InvalidateCheck();
        _baseLighting = map.OriginalLighting;
        ApplyTimeOfDay(preview: false);
        _view.SetMap(map, TilesFor(map.Theater));
        _view.SetRendered(null);
        RequestRender();
        _nameBox.Text = StripPlayerPrefix(map.Name);
        RefreshAssetList();
        UpdateMapInfo();
    }

    private static string StripPlayerPrefix(string name) =>
        name.StartsWith('[') && name.IndexOf(']') is int i and > 0 ? name[(i + 1)..].Trim() : name;

    private void ApplyModsAndName(YrMap map)
    {
        _mods.Crates = (CrateMode)_cratesBox.SelectedIndex;
        _mods.Ore = (OreMode)_oreBox.SelectedIndex;
        _mods.Presets.Clear();
        foreach (IniPreset p in _presetList.SelectedItems) _mods.Presets.Add(p);
        _mods.CustomIni = string.Join('\n', _customIni.Text.Split('\n').Where(l => !l.TrimStart().StartsWith(';')));
        _mods.Mode = SelectedMode;

        bool fromFile = _openedFromFile && _mods.Crates == CrateMode.GameDefault && _mods.Ore == OreMode.Normal && _mods.Mode == GameMode.Standard
                        && _mods.Presets.Count == 0 && string.IsNullOrWhiteSpace(_mods.CustomIni);
        if (!fromFile) _mods.ApplyTo(map); // keep a loaded map's own rules unless the user picked mods

        ApplyTimeOfDay(preview: false);
        ApplyEvents(map);

        var baseName = string.IsNullOrWhiteSpace(_nameBox.Text) ? "Kirov map" : _nameBox.Text.Trim();
        map.Name = map.IsMultiplayer ? $"[{map.StartPositions.Count}] {baseName}" : baseName;
    }

    private void SaveTo(SaveTarget target)
    {
        if (_map is null) { SetStatus("Nothing to save yet — generate or open a map first."); return; }
        if (_map.StartPositions.Count < 2)
        {
            MessageBox.Show(this, "A multiplayer map needs at least 2 start positions.", "Kirov Cartographer", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!PassesTournament()) return;
        ApplyModsAndName(_map);
        string fileName = SafeFileName(StripPlayerPrefix(_map.Name)) + ".map";
        if (target == SaveTarget.Original)
        {
            bool writable = _mapPath is not null && _openedEntry?.ReadOnly != true && File.Exists(_mapPath)
                            && !_mapPath.Contains(Path.Combine("Maps", "Yuri's Revenge"), StringComparison.OrdinalIgnoreCase);
            target = writable ? SaveTarget.Original : SaveTarget.CnCNet;
        }
        string? path = target switch
        {
            SaveTarget.Original => _mapPath,
            SaveTarget.CnCNet => Directory.Exists(_settings.GameDirectory) ? Path.Combine(_settings.GameDirectory, "Maps", "Custom", fileName) : null,
            SaveTarget.Vera => Directory.Exists(_settings.VeraMapsDirectory) ? Path.Combine(_settings.VeraMapsDirectory, fileName) : null,
            _ => null,
        };

        if (path is null)
        {
            if (target != SaveTarget.Choose)
                SetStatus(target == SaveTarget.CnCNet ? "Game folder not set — choose where to save." : "VERA20k Maps folder not found — choose where to save.");
            var dlg = new SaveFileDialog { Title = "Save map", Filter = "Map (*.map)|*.map|YR map (*.yrm)|*.yrm", FileName = fileName };
            if (_mapPath is not null) dlg.InitialDirectory = Path.GetDirectoryName(_mapPath);
            if (dlg.ShowDialog(this) != true) return;
            path = dlg.FileName;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path) && !string.Equals(path, _mapPath, StringComparison.OrdinalIgnoreCase))
            {
                if (MessageBox.Show(this, $"{Path.GetFileName(path)} already exists there. Replace it?", "Kirov Cartographer",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            }
            if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
            MapWriter.WriteFile(_map, path);
            _mapPath = path;
            _dirty = false;
            UpdateMapInfo();
            SetStatus($"Saved {_map.Name} → {path}");
        }
        catch (UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Windows blocked writing to:\n" + path +
                                  "\n\nThe Steam folder is under Program Files. Run Kirov Cartographer as administrator, or use 'Save as…'.",
                "Kirov Cartographer", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not save the map:\n" + ex.Message, "Kirov Cartographer", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string SafeFileName(string name)
    {
        var chars = name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        var s = new string(chars).Trim('_');
        while (s.Contains("__")) s = s.Replace("__", "_");
        return s.Length == 0 ? "kirov_map" : s;
    }

    private bool ConfirmDiscard()
    {
        if (!_dirty || _map is null) return true;
        return MessageBox.Show(this, "The current map has unsaved changes. Discard them?", "Kirov Cartographer",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmDiscard()) e.Cancel = true;
        else { _settings.GameDirectory = _gameDirBox.Text.Trim(); _settings.Save(); _fs?.Dispose(); }
    }

    private void UpdateMapInfo()
    {
        if (_map is null) { _mapInfo.Text = ""; return; }
        var g = _map.Geometry;
        int ore = 0, gems = 0;
        foreach (var c in g.AllCells())
        {
            byte o = _map.Overlay[c.OverlayIndex];
            if (o >= FlatMapGenerator.OreFirst && o <= FlatMapGenerator.OreLast) ore++;
            else if (o >= FlatMapGenerator.GemFirst && o <= FlatMapGenerator.GemLast) gems++;
        }
        _mapInfo.Text =
            $"{_map.Name} · {g.Width}×{g.Height} · {_map.Theater} · {_map.StartPositions.Count} starts · " +
            $"ore {ore} · gems {gems} · {_map.Objects.Count} objects" + (_dirty ? " · ● unsaved" : _mapPath is null ? " · not saved yet" : "");
        _mapInfo.ToolTip = _mapPath ?? "Not saved yet";
    }

    // =====================================================================
    // Editing
    // =====================================================================

    private sealed record Snapshot(byte[] Overlay, byte[] OverlayData, List<MapObject> Objects, List<CellPos> Starts, Dictionary<CellPos, IsoTile> Tiles);

    private void PushUndo()
    {
        if (_map is null) return;
        _undo.Push(Capture());
        _redo.Clear();
        if (_undo.Count > 40)
        {
            var keep = _undo.Take(40).Reverse().ToList();
            _undo.Clear();
            foreach (var s in keep) _undo.Push(s);
        }
    }

    private static MapObject Clone(MapObject o) => new(o.Kind, o.Type, o.Cell, o.Owner)
    {
        Fields = (string[])o.Fields.Clone(), FootprintW = o.FootprintW, FootprintH = o.FootprintH,
    };

    private void Undo()
    {
        if (_map is null || _undo.Count == 0) { SetStatus("Nothing to undo."); return; }
        _redo.Push(Capture());
        Restore(_undo.Pop());
        SetStatus("Undone (Ctrl+Y redoes).");
    }

    private void OnCellPressed(CellPos cell, bool first)
    {
        if (_map is null) return;
        var g = _map.Geometry;

        if (_pasting) { if (first) { PasteAt(cell); _pasteStroke = true; } return; }
        if (_pasteStroke) return; // the rest of the click that pasted
        if (_tool == EditTool.CopyArea) { CopyAreaPressed(cell, first); return; }
        if (_tool == EditTool.Select) { SelectToolPressed(cell, first); return; }
        if (_tool == EditTool.Plateau) { if (first) PlateauClick(cell); return; }
        if (_tool == EditTool.Ramp) { if (first) RampClick(cell); return; }
        if (_tool == EditTool.Bridge) { if (first) BridgeClick(cell); return; }
        if (_tool == EditTool.Road) { if (first) RoadClick(cell); return; }
        if (first) PushUndo();

        switch (_tool)
        {
            case EditTool.Ore:
            case EditTool.Gems:
            case EditTool.EraseOverlay:
            {
                var changed = new List<CellPos>();
                int r = _view.BrushSize - 1;
                for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Math.Sqrt(dx * dx + dy * dy) > r + 0.4) continue;
                    var c = new CellPos(cell.X + dx, cell.Y + dy);
                    if (!g.IsValid(c)) continue;
                    if (_tool == EditTool.EraseOverlay) _map.ClearOverlay(c);
                    else if (_tool == EditTool.Ore)
                        _map.SetOverlay(c, (byte)_rng.Next(FlatMapGenerator.OreFirst, FlatMapGenerator.OreLast + 1), (byte)_rng.Next(6, 12));
                    else
                        _map.SetOverlay(c, (byte)_rng.Next(FlatMapGenerator.GemFirst, FlatMapGenerator.GemLast + 1), (byte)_rng.Next(6, 12));
                    changed.Add(c);
                }
                _view.RedrawCells(changed);
                MarkDirty();
                break;
            }

            case EditTool.Starts:
                if (first)
                {
                    _dragStart = NearestStart(cell, maxDist: 4);
                    if (_dragStart < 0)
                    {
                        if (_map.StartPositions.Count >= 8) { SetStatus("A map can have at most 8 start positions."); break; }
                        _map.StartPositions.Add(cell);
                        _dragStart = _map.StartPositions.Count - 1;
                        SetStatus($"Added start {_dragStart + 1}.");
                    }
                }
                if (_dragStart >= 0) { _map.StartPositions[_dragStart] = cell; MarkDirty(); _view.InvalidateVisual(); }
                break;

            case EditTool.Place:
                PlaceAsset(cell, first);
                break;

            case EditTool.Delete:
                DeleteAt(cell);
                break;

            case EditTool.Ground:
                PaintGround(cell);
                break;

            case EditTool.Height:
                PaintHeight(cell, first);
                break;
        }
    }

    private void OnStrokeEnded()
    {
        if (_pasteStroke) { _pasteStroke = false; return; }
        if (_tool == EditTool.CopyArea && _view.AreaSelection is not null && !_pasting) CopySelection();
        _dragStart = -1;
        _heightTarget = -1;
        EndGroundStroke();
        UpdateMapInfo();
    }

    private int NearestStart(CellPos c, int maxDist)
    {
        int best = -1, bestD = int.MaxValue;
        for (int i = 0; i < _map!.StartPositions.Count; i++)
        {
            var s = _map.StartPositions[i];
            int d = Math.Abs(s.X - c.X) + Math.Abs(s.Y - c.Y);
            if (d <= maxDist && d < bestD) { best = i; bestD = d; }
        }
        return best;
    }

    private void PlaceAsset(CellPos cell, bool first)
    {
        if (_map is null) return;
        if (_assetList.SelectedItem is not GameAsset a) { SelectTool(EditTool.Place); return; }
        if (a.Kind == ObjectKind.Overlay)
        {
            var changed = new List<CellPos>();
            int r = _view.BrushSize - 1;
            for (int dx = -r; dx <= r; dx++)
            for (int dy = -r; dy <= r; dy++)
            {
                if (Math.Sqrt(dx * dx + dy * dy) > r + 0.4) continue;
                var c = new CellPos(cell.X + dx, cell.Y + dy);
                if (!_map.Geometry.IsValid(c) || _map.Objects.Any(o => o.Kind is ObjectKind.Structure && o.Covers(c))) continue;
                _map.SetOverlay(c, (byte)a.OverlayIndex, 0);
                changed.Add(c);
            }
            _view.RedrawCells(changed);
            MarkDirty();
            return;
        }
        if (a.Kind != ObjectKind.Terrain && !first) return; // buildings/units: one per click; trees can be painted

        var foot = new List<CellPos>();
        for (int x = 0; x < a.FootW; x++)
            for (int y = 0; y < a.FootH; y++)
                foot.Add(new CellPos(cell.X + x, cell.Y + y));

        if (foot.Any(c => !_map.Geometry.IsValid(c))) { SetStatus("Doesn't fit there (map edge)."); return; }
        bool blocked = a.Kind switch
        {
            ObjectKind.Infantry => _map.Objects.Count(o => o.Cell == cell && o.Kind == ObjectKind.Infantry) >= 3
                                   || _map.Objects.Any(o => o.Kind is ObjectKind.Structure or ObjectKind.Terrain or ObjectKind.Vehicle && o.Covers(cell)),
            _ => foot.Any(c => _map.Objects.Any(o => o.Covers(c))),
        };
        if (blocked) { if (first) SetStatus("That cell is already occupied."); return; }

        var owner = (string)_ownerBox.SelectedItem;
        var obj = new MapObject(a.Kind, a.Id, cell, owner) { FootprintW = a.FootW, FootprintH = a.FootH };
        if (a.Kind == ObjectKind.Infantry)
            obj.Fields[5] = _map.Objects.Count(o => o.Cell == cell && o.Kind == ObjectKind.Infantry) switch { 0 => "0", 1 => "2", _ => "3" };
        _map.Objects.Add(obj);
        MarkDirty();
        _view.InvalidateVisual();
        SetStatus($"Placed {a.Display} at {cell}.");
    }

    private void DeleteAt(CellPos cell)
    {
        if (_map is null) return;
        int s = NearestStart(cell, maxDist: 1);
        if (s >= 0)
        {
            if (_map.StartPositions.Count <= 2) { SetStatus("A map needs at least 2 start positions."); return; }
            _map.StartPositions.RemoveAt(s);
            SetStatus($"Removed start {s + 1}.");
        }
        else if (_map.ObjectAt(cell) is { } o)
        {
            _map.Objects.Remove(o);
            if (o == _selected) Select(null);
            SetStatus($"Deleted {o.Type}.");
        }
        else if (_map.Overlay[cell.OverlayIndex] != YrMap.NoOverlay)
        {
            var name = _catalog?.OverlayName(_map.Overlay[cell.OverlayIndex]) ?? "overlay";
            _map.ClearOverlay(cell);
            _view.RedrawCells(new[] { cell });
            SetStatus($"Removed {name}.");
        }
        else return;
        MarkDirty();
        _view.InvalidateVisual();
    }

    private void OnHover(CellPos? cell)
    {
        _hoverText.Text = cell is { } c ? DescribeCell(c, toStatus: false) : "";
    }

    private string DescribeCell(CellPos c, bool toStatus)
    {
        if (_map is null) return "";
        var parts = new List<string> { $"cell {c.X},{c.Y}" };
        if (_map.Tiles.TryGetValue(c, out var t))
        {
            var kind = TilesFor(_map.Theater).KindOf(t.TileIndex);
            parts.Add($"tile {t.TileIndex} ({kind}) h{t.Level}");
        }
        byte ov = _map.Overlay[c.OverlayIndex];
        if (ov >= FlatMapGenerator.OreFirst && ov <= FlatMapGenerator.OreLast) parts.Add($"ore ×{_map.OverlayData[c.OverlayIndex]}");
        else if (ov >= FlatMapGenerator.GemFirst && ov <= FlatMapGenerator.GemLast) parts.Add($"gems ×{_map.OverlayData[c.OverlayIndex]}");
        else if (ov != YrMap.NoOverlay) parts.Add("overlay " + (_catalog?.OverlayName(ov) ?? $"#{ov}"));
        if (_map.ObjectAt(c) is { } o)
        {
            var name = _catalog?.Find(o.Type)?.Name;
            parts.Add($"{o.Kind}: {(name is null || name == o.Type ? o.Type : $"{name} ({o.Type})")}" + (o.Kind == ObjectKind.Terrain ? "" : $" [{o.Owner}]"));
        }
        int s = NearestStart(c, 0);
        if (s >= 0) parts.Add($"start {s + 1}");
        var text = string.Join("  ·  ", parts);
        if (toStatus) SetStatus(text);
        return text;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        if (PlateauKey(e.Key)) { e.Handled = true; return; }
        if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { Undo(); e.Handled = true; return; }
        if (e.Key == Key.Y && Keyboard.Modifiers == ModifierKeys.Control || e.Key == Key.Z && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) { Redo(); e.Handled = true; return; }
        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) { CopySelection(); e.Handled = true; return; }
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control) { StartPaste(); e.Handled = true; return; }
        if (e.Key == Key.Escape && _pasting) { CancelPaste(); e.Handled = true; return; }
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { SaveTo(SaveTarget.Original); e.Handled = true; return; }
        if (e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; return; }
        if (e.Key == Key.Escape) { Select(null); e.Handled = true; return; }
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        EditTool? t = e.Key switch
        {
            Key.V or Key.I => EditTool.Select, Key.O => EditTool.Ore, Key.G => EditTool.Gems, Key.E => EditTool.EraseOverlay,
            Key.S => EditTool.Starts, Key.P => EditTool.Place, Key.D => EditTool.Delete, Key.T => EditTool.Ground,
            Key.H => EditTool.Height, Key.C => EditTool.Plateau, Key.R => EditTool.Ramp, Key.B => EditTool.Bridge, Key.W => EditTool.Road,
            Key.A => EditTool.CopyArea, _ => null,
        };
        if (t is { } tool) { SelectTool(tool); e.Handled = true; }
        else if (e.Key == Key.F) { _view.FitToView(); e.Handled = true; }
        else if (e.Key >= Key.D1 && e.Key <= Key.D6) { _brushBox.SelectedItem = e.Key - Key.D0; e.Handled = true; }
    }
}
