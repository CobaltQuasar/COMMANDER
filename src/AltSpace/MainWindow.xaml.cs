using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Rectangle = System.Windows.Shapes.Rectangle;
using AltSpace.Interop;
using AltSpace.Models;
using AltSpace.Services;

namespace AltSpace;

public partial class MainWindow : Window
{
    private const int HotKeyId = 0x9000;

    private const int TileSize = 118;
    private const int TileMargin = 8;
    private const int CellSize = TileSize + TileMargin * 2;

    private static readonly byte[] OpacitySteps = { 0, 51, 102, 153, 204, 255 };

    private static readonly Brush FaintCellBrush = Frozen(60, 0xFF, 0xFF, 0xFF);
    private static readonly Brush TargetCellBrush = Frozen(220, 0x00, 0x78, 0xD7);

    private HwndSource? _source;
    private readonly List<TileItem> _items = new();
    private readonly Dictionary<string, Button> _themeButtons = new();
    private AppSettings _settings = new();
    private ThemePalette _palette = ThemePalette.All[0];
    private bool _suppressOpacity = true;
    private bool _isShowing;

    private int _columns = 1;
    private int _rows = 1;
    private Border[,] _cellBorders = new Border[0, 0];

    private TileItem? _dragItem;
    private FrameworkElement? _dragVisual;
    private Point _dragStart;
    private bool _dragging;
    private int _targetCol = -1;
    private int _targetRow = -1;
    private Rectangle? _ghost;

    public MainWindow()
    {
        InitializeComponent();

        _settings = SettingsStore.Load();
        _palette = ThemePalette.Get(_settings.ThemeId);

        ApplyResources();
        BuildThemeButtons();
        UpdateThemeSelection();
        SetOpacitySlider();
        ApplyOpacity();
        _suppressOpacity = false;

        LoadTiles();

        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        _source = HwndSource.FromHwnd(hwnd);
        _source.AddHook(WndProc);
        NativeMethods.RegisterHotKey(hwnd, HotKeyId, NativeMethods.MOD_ALT, NativeMethods.VK_SPACE);
    }

    private static SolidColorBrush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush SolidWithAlpha(Color color, byte alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private void ApplyResources()
    {
        var p = _palette;
        Resources["HeaderBrush"] = Solid(p.HeaderBackground);
        Resources["TileFillBrush"] = Solid(p.TileFill);
        Resources["TileHoverBrush"] = Solid(p.TileHoverFill);
        Resources["TileTextBrush"] = Solid(p.TextPrimary);
        Resources["TextPrimaryBrush"] = Solid(p.TextPrimary);
        Resources["TextSecondaryBrush"] = Solid(p.TextSecondary);
        Resources["AccentBrush"] = Solid(p.Accent);
        Resources["StatusBrush"] = Solid(p.Status);
        Resources["HeaderButtonBrush"] = Solid(p.HeaderButton);
        Resources["HeaderButtonBorderBrush"] = Solid(p.HeaderButtonBorder);
        Resources["HeaderButtonHoverBrush"] = Solid(p.HeaderButtonHover);
    }

    private void ApplyOpacity()
    {
        var step = Math.Clamp(_settings.OpacityStep, 0, OpacitySteps.Length - 1);
        Background = SolidWithAlpha(_palette.WindowBackground, OpacitySteps[step]);

        if (OpacityLabel != null)
        {
            OpacityLabel.Text = $"{step * 20}%";
        }
    }

    private void SetOpacitySlider()
    {
        _suppressOpacity = true;
        OpacitySlider.Value = Math.Clamp(_settings.OpacityStep, 0, OpacitySteps.Length - 1);
        _suppressOpacity = false;
    }

    private void BuildThemeButtons()
    {
        _themeButtons.Clear();
        ThemeButtonsPanel.Children.Clear();

        foreach (var p in ThemePalette.All)
        {
            var swatch = new Border
            {
                Width = 26,
                Height = 16,
                Background = Solid(p.WindowBackground),
                BorderBrush = Solid(p.Accent),
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            var name = new TextBlock
            {
                Text = p.DisplayName,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(swatch);
            content.Children.Add(name);

            var button = new Button
            {
                Content = content,
                Tag = p.Id,
                Style = (Style)FindResource("ThemeButtonStyle"),
                Margin = new Thickness(0, 0, 8, 8)
            };
            button.Click += ThemeButton_Click;

            _themeButtons[p.Id] = button;
            ThemeButtonsPanel.Children.Add(button);
        }
    }

    private void UpdateThemeSelection()
    {
        var accent = Solid(_palette.Accent);
        var normal = Solid(_palette.HeaderButtonBorder);

        foreach (var pair in _themeButtons)
        {
            var active = pair.Key == _settings.ThemeId;
            pair.Value.BorderBrush = active ? accent : normal;
            pair.Value.BorderThickness = new Thickness(active ? 2 : 1);
        }
    }

    private void SelectTheme(string id)
    {
        _settings.ThemeId = id;
        _palette = ThemePalette.Get(id);
        ApplyResources();
        ApplyOpacity();
        UpdateThemeSelection();
        SaveSettings();
    }

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            SelectTheme(id);
        }
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressOpacity)
        {
            return;
        }

        _settings.OpacityStep = (int)Math.Round(e.NewValue);
        ApplyOpacity();
        SaveSettings();
    }

    private void SaveSettings() => SettingsStore.Save(_settings);

    private void ShowSettings()
    {
        SetOpacitySlider();
        UpdateThemeSelection();
        SettingsOverlay.Visibility = Visibility.Visible;
    }

    private void HideSettings() => SettingsOverlay.Visibility = Visibility.Collapsed;

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (SettingsOverlay.Visibility == Visibility.Visible)
        {
            HideSettings();
        }
        else
        {
            ShowSettings();
        }
    }

    private void CloseSettings_Click(object sender, RoutedEventArgs e) => HideSettings();

    private void SettingsOverlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, SettingsOverlay))
        {
            HideSettings();
        }
    }

    private void KillApp_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    private void Window_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible)
        {
            HideSettings();
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotKeyId)
        {
            ToggleVisibility();
            handled = true;
        }

        return IntPtr.Zero;
    }

    public void ToggleVisibility()
    {
        if (IsVisible)
        {
            Hide();
        }
        else
        {
            ShowLauncher();
        }
    }

    public void ShowLauncher()
    {
        SetWorkAreaBounds();
        _isShowing = true;
        Show();
        Activate();
        Focus();
        UpdateLayout();
        EnsureGrid();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        timer.Tick += (_, _) =>
        {
            _isShowing = false;
            timer.Stop();
        };
        timer.Start();
    }

    public void Shutdown()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.UnregisterHotKey(hwnd, HotKeyId);
            _source?.RemoveHook(WndProc);
        }
        catch
        {
        }

        Close();
    }

    private void SetWorkAreaBounds()
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Left;
        Top = wa.Top;
        Width = wa.Width;
        Height = wa.Height;
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => EnsureGrid();

    private void EnsureGrid()
    {
        if (TileHost.ActualWidth < 1)
        {
            UpdateLayout();
        }

        BuildGrid();
        NormalizePlacement();
        RefreshTiles();
    }

    private void BuildGrid()
    {
        var w = TileHost.ActualWidth;
        var h = TileHost.ActualHeight;
        if (w < 1 || h < 1)
        {
            return;
        }

        _columns = Math.Max(1, (int)Math.Floor(w / CellSize));
        _rows = Math.Max(1, (int)Math.Floor(h / CellSize));

        TileGrid.ColumnDefinitions.Clear();
        TileGrid.RowDefinitions.Clear();
        for (var i = 0; i < _columns; i++)
        {
            TileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CellSize) });
        }

        for (var i = 0; i < _rows; i++)
        {
            TileGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CellSize) });
        }

        TileGrid.Width = _columns * CellSize;
        TileGrid.Height = _rows * CellSize;

        BuildOverlayCells();
    }

    private void BuildOverlayCells()
    {
        OverlayGrid.Children.Clear();
        OverlayGrid.ColumnDefinitions.Clear();
        OverlayGrid.RowDefinitions.Clear();
        OverlayGrid.Width = _columns * CellSize;
        OverlayGrid.Height = _rows * CellSize;

        for (var c = 0; c < _columns; c++)
        {
            OverlayGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CellSize) });
        }

        for (var r = 0; r < _rows; r++)
        {
            OverlayGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CellSize) });
        }

        _cellBorders = new Border[_columns, _rows];
        for (var r = 0; r < _rows; r++)
        {
            for (var c = 0; c < _columns; c++)
            {
                var border = new Border
                {
                    Background = Brushes.Transparent,
                    BorderBrush = FaintCellBrush,
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(4),
                    CornerRadius = new CornerRadius(2),
                    Visibility = Visibility.Collapsed
                };
                Grid.SetColumn(border, c);
                Grid.SetRow(border, r);
                _cellBorders[c, r] = border;
                OverlayGrid.Children.Add(border);
            }
        }
    }

    private void RefreshTiles()
    {
        var template = (DataTemplate)FindResource(new DataTemplateKey(typeof(TileItem)));

        TileGrid.Children.Clear();
        foreach (var t in _items)
        {
            var ctrl = new ContentControl { Content = t, ContentTemplate = template };
            Grid.SetColumn(ctrl, t.Column);
            Grid.SetRow(ctrl, t.Row);
            TileGrid.Children.Add(ctrl);
        }
    }

    private void NormalizePlacement()
    {
        var used = new HashSet<(int, int)>();
        var unplaced = new List<TileItem>();

        foreach (var t in _items)
        {
            if (t.Column >= 0 && t.Row >= 0 && t.Column < _columns && t.Row < _rows &&
                used.Add((t.Column, t.Row)))
            {
                continue;
            }

            unplaced.Add(t);
        }

        foreach (var t in unplaced)
        {
            var cell = FindFreeCell(used);
            if (cell == null)
            {
                break;
            }

            t.Column = cell.Value.c;
            t.Row = cell.Value.r;
            used.Add(cell.Value);
        }
    }

    private (int c, int r)? FindFreeCell()
    {
        var used = new HashSet<(int, int)>(_items.Select(t => (t.Column, t.Row)));
        return FindFreeCell(used);
    }

    private (int c, int r)? FindFreeCell(HashSet<(int, int)> used)
    {
        for (var r = 0; r < _rows; r++)
        {
            for (var c = 0; c < _columns; c++)
            {
                if (!used.Contains((c, r)))
                {
                    return (c, r);
                }
            }
        }

        return null;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (SettingsOverlay.Visibility == Visibility.Visible)
            {
                HideSettings();
            }
            else
            {
                Hide();
            }

            e.Handled = true;
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_isShowing)
        {
            return;
        }

        Hide();
    }

    private void Window_DragEnter(object sender, DragEventArgs e) => HandleDragOver(e);

    private void Window_DragOver(object sender, DragEventArgs e) => HandleDragOver(e);

    private void HandleDragOver(DragEventArgs e)
    {
        e.Effects = HasDroppableFiles(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null)
            {
                foreach (var f in files)
                {
                    AddTile(f);
                }
            }
        }
    }

    private bool HasDroppableFiles(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return false;
        }

        var files = e.Data.GetData(DataFormats.FileDrop) as string[];
        return files != null && files.Any(IsSupportedFile);
    }

    private static bool IsSupportedFile(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".exe" || ext == ".lnk";
    }

    private ImageSource ResolveIcon(string path)
    {
        var icon = IconExtractor.Extract(path);
        if (icon == null || IconExtractor.IsBlank(icon))
        {
            return (ImageSource)FindResource("DefaultIcon");
        }

        return icon;
    }

    private void AddTileButton_Click(object sender, RoutedEventArgs e) => BrowseForTiles();

    private void BrowseForTiles()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Add tiles",
            Filter = "Programs and shortcuts (*.exe;*.lnk)|*.exe;*.lnk|All files (*.*)|*.*",
            Multiselect = true
        };

        if (dlg.ShowDialog() == true)
        {
            foreach (var f in dlg.FileNames)
            {
                AddTile(f);
            }
        }
    }

    private void AddTile(string path)
    {
        try
        {
            string target = path;
            string args = "";
            string workDir = "";

            if (ShortcutResolver.IsShortcut(path))
            {
                var info = ShortcutResolver.Resolve(path);
                if (info != null)
                {
                    target = info.TargetPath;
                    args = info.Arguments;
                    workDir = info.WorkingDirectory;
                }
            }

            var name = Path.GetFileNameWithoutExtension(path);

            EnsureGrid();
            var cell = FindFreeCell();
            if (cell == null)
            {
                ShowStatus("No free grid space — remove a tile first.");
                return;
            }

            var item = new TileItem
            {
                Name = name,
                Path = target,
                Arguments = args,
                WorkingDirectory = workDir,
                Icon = ResolveIcon(target),
                Column = cell.Value.c,
                Row = cell.Value.r
            };

            _items.Add(item);
            SaveTiles();
            RefreshTiles();
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message);
        }
    }

    private void RemoveTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.DataContext is TileItem tile)
        {
            _items.Remove(tile);
            SaveTiles();
            RefreshTiles();
        }
    }

    private void LaunchTile(TileItem tile)
    {
        try
        {
            var psi = new ProcessStartInfo(tile.Path) { UseShellExecute = true };
            if (!string.IsNullOrWhiteSpace(tile.Arguments))
            {
                psi.Arguments = tile.Arguments;
            }

            if (!string.IsNullOrWhiteSpace(tile.WorkingDirectory))
            {
                psi.WorkingDirectory = tile.WorkingDirectory;
            }

            Process.Start(psi);
        }
        catch (Exception ex)
        {
            ShowStatus($"Could not launch \"{tile.Name}\": {ex.Message}");
        }
    }

    private void Tile_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not TileItem tile)
        {
            return;
        }

        _dragItem = tile;
        _dragVisual = fe;
        _dragStart = e.GetPosition(TileHost);
        _dragging = false;
        fe.CaptureMouse();
        e.Handled = true;
    }

    private void Tile_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragItem == null || _dragVisual == null)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            ResetDrag();
            return;
        }

        var pos = e.GetPosition(TileHost);

        if (!_dragging)
        {
            if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            _dragging = true;
            BeginDragVisual(_dragVisual);
        }

        MoveGhost(pos);

        if (TryGetCell(pos, out var c, out var r))
        {
            if (c != _targetCol || r != _targetRow)
            {
                SetTargetCell(c, r);
            }
        }
        else if (_targetCol != -1)
        {
            SetTargetCell(-1, -1);
        }
    }

    private void Tile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragItem == null)
        {
            return;
        }

        var tile = _dragItem;
        var wasDragging = _dragging;
        var targetCol = _targetCol;
        var targetRow = _targetRow;

        ResetDrag();

        if (wasDragging)
        {
            if (targetCol >= 0 && targetRow >= 0 && targetCol < _columns && targetRow < _rows)
            {
                MoveTile(tile, targetCol, targetRow);
            }
        }
        else
        {
            Hide();
            LaunchTile(tile);
        }

        e.Handled = true;
    }

    private void ResetDrag()
    {
        if (_dragVisual != null)
        {
            _dragVisual.ReleaseMouseCapture();
            _dragVisual = null;
        }

        _dragItem = null;
        _dragging = false;
        EndDragVisual();
    }

    private void BeginDragVisual(FrameworkElement visual)
    {
        ShowOverlay();

        var width = Math.Max(1, (int)Math.Ceiling(visual.ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(visual.ActualHeight));
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        if (_ghost == null)
        {
            _ghost = new Rectangle
            {
                Width = width,
                Height = height,
                IsHitTestVisible = false,
                Opacity = 0.9,
                RadiusX = 2,
                RadiusY = 2
            };
            GhostCanvas.Children.Add(_ghost);
        }
        else
        {
            _ghost.Width = width;
            _ghost.Height = height;
        }

        _ghost.Fill = new ImageBrush(rtb) { Stretch = Stretch.None };
        _ghost.Visibility = Visibility.Visible;
    }

    private void MoveGhost(Point pos)
    {
        if (_ghost == null)
        {
            return;
        }

        Canvas.SetLeft(_ghost, pos.X - _ghost.Width / 2);
        Canvas.SetTop(_ghost, pos.Y - _ghost.Height / 2);
    }

    private void EndDragVisual()
    {
        HideOverlay();
        if (_ghost != null)
        {
            _ghost.Visibility = Visibility.Collapsed;
        }

        _targetCol = -1;
        _targetRow = -1;
    }

    private void ShowOverlay()
    {
        for (var r = 0; r < _rows; r++)
        {
            for (var c = 0; c < _columns; c++)
            {
                var b = _cellBorders[c, r];
                b.BorderBrush = FaintCellBrush;
                b.BorderThickness = new Thickness(1);
                b.Visibility = Visibility.Visible;
            }
        }
    }

    private void HideOverlay()
    {
        for (var r = 0; r < _rows; r++)
        {
            for (var c = 0; c < _columns; c++)
            {
                _cellBorders[c, r].Visibility = Visibility.Collapsed;
            }
        }
    }

    private void SetTargetCell(int c, int r)
    {
        if (_targetCol >= 0 && _targetRow >= 0 && _targetCol < _columns && _targetRow < _rows)
        {
            var prev = _cellBorders[_targetCol, _targetRow];
            prev.BorderBrush = FaintCellBrush;
            prev.BorderThickness = new Thickness(1);
        }

        _targetCol = c;
        _targetRow = r;

        if (c >= 0 && r >= 0 && c < _columns && r < _rows)
        {
            var cur = _cellBorders[c, r];
            cur.BorderBrush = TargetCellBrush;
            cur.BorderThickness = new Thickness(2);
        }
    }

    private bool TryGetCell(Point p, out int c, out int r)
    {
        var offsetX = (TileHost.ActualWidth - _columns * CellSize) / 2;
        var offsetY = (TileHost.ActualHeight - _rows * CellSize) / 2;
        c = (int)Math.Floor((p.X - offsetX) / CellSize);
        r = (int)Math.Floor((p.Y - offsetY) / CellSize);
        return c >= 0 && c < _columns && r >= 0 && r < _rows;
    }

    private void MoveTile(TileItem item, int c, int r)
    {
        var other = _items.FirstOrDefault(t => t != item && t.Column == c && t.Row == r);
        if (other != null)
        {
            other.Column = item.Column;
            other.Row = item.Row;
        }

        item.Column = c;
        item.Row = r;
        SaveTiles();
        RefreshTiles();
    }

    private void LoadTiles()
    {
        foreach (var d in TileStore.Load())
        {
            _items.Add(TileItem.FromData(d, ResolveIcon(d.Path)));
        }
    }

    private void SaveTiles()
    {
        TileStore.Save(_items.Select(t => t.ToData()).ToList());
    }

    private void ShowStatus(string message)
    {
        StatusText.Text = message;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) =>
        {
            StatusText.Text = "";
            timer.Stop();
        };
        timer.Start();
    }
}
