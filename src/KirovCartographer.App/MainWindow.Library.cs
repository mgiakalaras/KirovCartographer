using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KirovCartographer.Core.Map;
using KirovCartographer.Core.Maps;

namespace KirovCartographer.App;

/// <summary>Library tab: every map from the game install (loose and packed), searchable, with previews.</summary>
public sealed partial class MainWindow
{
    private List<MapEntry> _library = new();
    private ListBox _libraryList = null!;
    private TextBox _librarySearch = null!;
    private ComboBox _libraryCategory = null!;
    private Image _libraryPreview = null!;
    private TextBlock _libraryInfo = null!, _libraryStatus = null!;
    private MapEntry? _openedEntry;

    private FrameworkElement BuildLibraryPanel()
    {
        var p = new DockPanel { Margin = new Thickness(12, 0, 12, 12) };
        var top = new StackPanel();
        _libraryStatus = Note("Set the game folder in Settings to list your maps.");
        top.Children.Add(_libraryStatus);

        _libraryCategory = Combo(new object[] { "All" }, "All");
        _libraryCategory.SelectionChanged += (_, _) => RefreshLibraryList();
        top.Children.Add(Field("Category", _libraryCategory));

        _librarySearch = new TextBox();
        _librarySearch.TextChanged += (_, _) => RefreshLibraryList();
        top.Children.Add(Field("Search", _librarySearch));
        DockPanel.SetDock(top, Dock.Top);
        p.Children.Add(top);

        var bottom = new StackPanel();
        _libraryPreview = new Image { Height = 150, Stretch = Stretch.Uniform, Margin = new Thickness(0, 6, 0, 4) };
        RenderOptions.SetBitmapScalingMode(_libraryPreview, BitmapScalingMode.HighQuality);
        bottom.Children.Add(_libraryPreview);
        _libraryInfo = Note("");
        bottom.Children.Add(_libraryInfo);
        var open = Btn("📂 Open in editor", (_, _) => OpenLibrarySelection());
        if (FindResourceSafe("AccentButton") is Style accent) open.Style = accent;
        open.Margin = new Thickness(0, 4, 0, 0);
        bottom.Children.Add(open);
        DockPanel.SetDock(bottom, Dock.Bottom);
        p.Children.Add(bottom);

        _libraryList = new ListBox { DisplayMemberPath = "Display", Margin = new Thickness(0, 4, 0, 0) };
        ScrollViewer.SetHorizontalScrollBarVisibility(_libraryList, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(_libraryList, true);
        _libraryList.SelectionChanged += (_, _) => ShowLibrarySelection();
        _libraryList.MouseDoubleClick += (_, _) => OpenLibrarySelection();
        p.Children.Add(_libraryList);
        return p;
    }

    private async Task ScanLibraryAsync()
    {
        var gameDir = _settings.GameDirectory;
        var vera = _settings.VeraMapsDirectory;
        var fs = _fs;
        _libraryStatus.Text = "Scanning maps…";
        try
        {
            _library = await Task.Run(() => MapLibrary.Scan(gameDir, vera, fs));
            _libraryCategory.Items.Clear();
            _libraryCategory.Items.Add("All");
            foreach (var c in _library.Select(e => e.Category).Distinct()) _libraryCategory.Items.Add(c);
            _libraryCategory.SelectedItem = "All";
            _libraryStatus.Text = $"{_library.Count} maps found. Packed game maps are read-only: saving makes your own copy.";
            RefreshLibraryList();
        }
        catch (Exception ex)
        {
            _libraryStatus.Text = "Could not scan maps: " + ex.Message;
        }
    }

    private void RefreshLibraryList()
    {
        if (_libraryList is null) return;
        var q = _librarySearch.Text.Trim();
        IEnumerable<MapEntry> items = _library;
        if (_libraryCategory.SelectedItem is string cat && cat != "All") items = items.Where(e => e.Category == cat);
        if (q.Length > 0)
            items = items.Where(e => e.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || e.FileName.Contains(q, StringComparison.OrdinalIgnoreCase));
        _libraryList.ItemsSource = items.OrderBy(e => e.Kind).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void ShowLibrarySelection()
    {
        if (_libraryList.SelectedItem is not MapEntry e) { _libraryPreview.Source = null; _libraryInfo.Text = ""; return; }
        _libraryInfo.Text = $"{e.Display}\n{e.Category}{(e.ReadOnly ? " · read-only" : "")}\n{e.Location}";
        _libraryPreview.Source = null;
        if (e.PreviewPng is not null)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 600;
                bmp.UriSource = new Uri(e.PreviewPng);
                bmp.EndInit();
                bmp.Freeze();
                _libraryPreview.Source = bmp;
            }
            catch { /* preview is optional */ }
        }
    }

    private void OpenLibrarySelection()
    {
        if (_libraryList.SelectedItem is not MapEntry e) return;
        if (!ConfirmDiscard()) return;
        try
        {
            var map = MapReader.Read(e.LoadText());
            if (string.IsNullOrWhiteSpace(map.Name) || map.Name == "map") map.Name = e.Name;
            FixFootprints(map);
            SetMap(map, e.LoosePath);
            _openedFromFile = true;
            _openedEntry = e;
            SetStatus($"Opened {e.Display} ({e.Location})." + (e.ReadOnly ? " This map is packed in the game files: use Save to CnCNet / Save as to keep your edits." : ""));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open {e.Display}:\n{ex.Message}", "Kirov Cartographer", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
