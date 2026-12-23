using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace ClipCommander
{
    public partial class MainWindow : Window
    {
        private const int WmHotkey = 0x0312;
        private const int WmClipboardUpdate = 0x031D;
        private const int HotkeyToggleId = 0x434C;
        private const int MaxTextChars = 200000;

        private readonly AppSettings _settings;
        private readonly ClipDataStore _store = new ClipDataStore();
        private readonly List<ClipEntry> _filtered = new List<ClipEntry>();
        private readonly Dictionary<string, BitmapSource?> _thumbCache =
            new Dictionary<string, BitmapSource?>(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer _deactivateGuard;
        private readonly DispatcherTimer _statusTimer;

        private Forms.NotifyIcon? _trayIcon;
        private Forms.ToolStripMenuItem? _pauseMenuItem;
        private HwndSource? _hwndSource;
        private IntPtr _windowHandle;
        private bool _toggleHotkeyRegistered;
        private bool _hotkeyRegistrationFailed;
        private bool _suppressDeactivate;
        private bool _capturingHotkey;
        private bool _modalOpen;
        private bool _exiting;
        private bool _capturePaused;
        private int _selectedIndex;
        private DateTime _suppressClipboardUntil = DateTime.MinValue;

        public MainWindow()
        {
            _settings = SettingsStore.Load();

            InitializeComponent();

            try
            {
                Icon = BitmapFrame.Create(new Uri("pack://application:,,,/ClipCommander.ico", UriKind.Absolute));
            }
            catch
            {
            }

            BiosUI.ApplyChrome(this);

            _deactivateGuard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _deactivateGuard.Tick += (_, _) =>
            {
                _deactivateGuard.Stop();
                _suppressDeactivate = false;
            };

            _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _statusTimer.Tick += (_, _) =>
            {
                _statusTimer.Stop();
                StatusText.Text = string.Empty;
            };

            _store.Load();
            _store.Prune(_settings.HistoryLimit, _settings.ImageStorageMB);
            _store.Save();

            ThemeManager.Changed += ThemeManager_Changed;
            BuildRootContextMenu();
            InitializeTray();

            EnsureHandle();
            _windowHandle = new WindowInteropHelper(this).Handle;
            BiosUI.MakeSquareCorners(this);
            NativeMethods.AddClipboardFormatListener(_windowHandle);
            _hwndSource = HwndSource.FromHwnd(_windowHandle);
            _hwndSource?.AddHook(WndProc);
            _hotkeyRegistrationFailed = !RegisterConfiguredHotkey();

            RenderList();
            UpdateCountText();

            if (_hotkeyRegistrationFailed)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ShowTrayBalloon("Hotkey unavailable",
                        "Could not register " + FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey) +
                        ". Open Settings to choose another hotkey.");
                }));
            }
        }

        private void EnsureHandle()
        {
            new WindowInteropHelper(this).EnsureHandle();
        }

        // ------------------------------------------------------------------
        // Show / hide
        // ------------------------------------------------------------------

        public void ShowPopup()
        {
            _suppressDeactivate = true;
            if (!IsVisible)
            {
                Show();
            }

            Topmost = true;
            ForceForeground();
            RenderList();
            FocusSearch();
            _deactivateGuard.Stop();
            _deactivateGuard.Start();
        }

        private void ForceForeground()
        {
            try
            {
                IntPtr foreground = NativeMethods.GetForegroundWindow();
                uint foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
                uint currentThread = NativeMethods.GetCurrentThreadId();
                bool attached = false;
                if (foregroundThread != 0 && foregroundThread != currentThread)
                {
                    attached = NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);
                }

                try
                {
                    Activate();
                    if (_windowHandle != IntPtr.Zero)
                    {
                        NativeMethods.SetForegroundWindow(_windowHandle);
                    }
                }
                finally
                {
                    if (attached)
                    {
                        NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
                    }
                }
            }
            catch
            {
            }
        }

        private void HidePopup()
        {
            if (_capturingHotkey)
            {
                _capturingHotkey = false;
                UpdateHotkeyUi();
            }

            SettingsOverlay.Visibility = Visibility.Collapsed;
            _deactivateGuard.Stop();
            _suppressDeactivate = false;
            Hide();
        }

        private void FocusSearch()
        {
            try
            {
                if (SettingsOverlay.Visibility == Visibility.Visible)
                {
                    return;
                }

                SearchBox.Focus();
                Keyboard.Focus(SearchBox);
                SearchBox.SelectAll();
            }
            catch
            {
            }
        }

        private void TogglePopup()
        {
            if (IsVisible)
            {
                HidePopup();
            }
            else
            {
                ShowPopup();
            }
        }

        private void Window_Deactivated(object? sender, EventArgs e)
        {
            if (_suppressDeactivate || _capturingHotkey || _modalOpen)
            {
                return;
            }

            HidePopup();
        }

        private void HideButton_Click(object sender, RoutedEventArgs e)
        {
            HidePopup();
        }

        // ------------------------------------------------------------------
        // Clipboard capture
        // ------------------------------------------------------------------

        private void CaptureClipboard()
        {
            if (_capturePaused)
            {
                return;
            }

            if (DateTime.UtcNow < _suppressClipboardUntil)
            {
                return;
            }

            ClipboardReadResult? read = ClipboardHelper.TryReadClipboard();
            if (read == null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(read.Text))
            {
                if (read.Text.Length > MaxTextChars)
                {
                    return;
                }

                AddTextEntry(read.Text);
            }
            else if (read.Image != null && _settings.ImageCapture)
            {
                AddImageEntry(read.Image);
            }
        }

        private void AddTextEntry(string text)
        {
            ClipEntry? existing = _store.Entries.FirstOrDefault(e => e.Kind == "text" && e.Text == text);
            if (existing != null)
            {
                existing.CopiedUtc = DateTime.UtcNow;
            }
            else
            {
                _store.Entries.Add(new ClipEntry
                {
                    Kind = "text",
                    Text = text,
                    CopiedUtc = DateTime.UtcNow
                });
            }

            FinishHistoryChange();
        }

        private void AddImageEntry(BitmapSource image)
        {
            try
            {
                string signature = ClipboardHelper.ComputeSignature(image);
                string fileName = signature + ".png";
                ClipEntry? existing = _store.Entries.FirstOrDefault(e =>
                    e.Kind == "image" && string.Equals(e.ImageFile, fileName, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    existing.CopiedUtc = DateTime.UtcNow;
                }
                else
                {
                    string path = ClipDataStore.GetImagePath(fileName);
                    if (!ClipboardHelper.SavePng(image, path, out int bytes) || bytes <= 0)
                    {
                        return;
                    }

                    _store.Entries.Add(new ClipEntry
                    {
                        Kind = "image",
                        ImageFile = fileName,
                        ImageWidth = image.PixelWidth,
                        ImageHeight = image.PixelHeight,
                        ImageBytes = bytes,
                        CopiedUtc = DateTime.UtcNow
                    });
                }

                FinishHistoryChange();
            }
            catch
            {
            }
        }

        private void FinishHistoryChange()
        {
            _store.Prune(_settings.HistoryLimit, _settings.ImageStorageMB);
            _store.Save();
            UpdateCountText();
            if (IsVisible)
            {
                RenderList();
            }
        }

        // ------------------------------------------------------------------
        // List rendering
        // ------------------------------------------------------------------

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _selectedIndex = 0;
            RenderList();
        }

        private void UpdateCountText()
        {
            int total = _store.Entries.Count;
            int pinned = _store.Entries.Count(e => e.Pinned);
            int images = _store.Entries.Count(e => e.Kind == "image");
            string text = total + " clip" + (total == 1 ? string.Empty : "s") +
                          "  ·  " + pinned + " pinned  ·  " + images + " image" + (images == 1 ? string.Empty : "s");
            if (_capturePaused)
            {
                text = "CAPTURE PAUSED  ·  " + text;
            }

            CountText.Text = text;
        }

        private List<ClipEntry> BuildFiltered()
        {
            string query = (SearchBox.Text ?? string.Empty).Trim();
            var result = new List<ClipEntry>();
            foreach (ClipEntry entry in _store.Entries)
            {
                if (entry.Kind == "text")
                {
                    if (query.Length == 0 || entry.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        result.Add(entry);
                    }
                }
                else if (entry.Kind == "image")
                {
                    if (query.Length == 0 || "image".IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        result.Add(entry);
                    }
                }
            }

            return result
                .OrderByDescending(e => e.Pinned)
                .ThenByDescending(e => e.CopiedUtc)
                .ToList();
        }

        private void RenderList()
        {
            SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;

            _filtered.Clear();
            _filtered.AddRange(BuildFiltered());
            if (_selectedIndex >= _filtered.Count)
            {
                _selectedIndex = Math.Max(0, _filtered.Count - 1);
            }

            ListPanel.Children.Clear();

            if (_filtered.Count == 0)
            {
                string message = string.IsNullOrWhiteSpace(SearchBox.Text)
                    ? "Clipboard history is empty. Copy some text or an image and it will appear here."
                    : "No clips match your search.";
                ListPanel.Children.Add(new TextBlock
                {
                    Text = message,
                    Foreground = ThemeManager.TextSecondary,
                    FontFamily = BiosUI.Font,
                    FontSize = 12,
                    FontWeight = FontWeights.Normal,
                    Margin = new Thickness(8, 12, 8, 8),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            Border? selectedRow = null;
            for (int i = 0; i < _filtered.Count; i++)
            {
                ClipEntry entry = _filtered[i];
                bool selected = i == _selectedIndex;
                Border row = CreateRow(entry, selected, i);
                if (selected)
                {
                    selectedRow = row;
                }

                ListPanel.Children.Add(row);
            }

            if (selectedRow != null)
            {
                Border toShow = selectedRow;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        toShow.BringIntoView();
                    }
                    catch
                    {
                    }
                }), DispatcherPriority.Background);
            }
        }

        private Border CreateRow(ClipEntry entry, bool selected, int index)
        {
            Brush foreground = selected ? ThemeManager.SelectionText : ThemeManager.TextPrimary;
            Brush secondary = selected ? ThemeManager.SelectionText : ThemeManager.TextSecondary;
            Brush background = selected ? ThemeManager.Accent : ThemeManager.TileFill;

            var row = new Border
            {
                Background = background,
                BorderBrush = ThemeManager.SubtleBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 2),
                Cursor = Cursors.Hand,
                Tag = entry,
                ContextMenu = CreateEntryContextMenu(entry),
                ToolTip = entry.Kind == "text" ? Truncate(entry.Text, 400) : "Image clip"
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var thumbBox = new Border
            {
                Width = 64,
                Height = 40,
                Background = selected ? Brushes.Transparent : ThemeManager.HeaderBackground,
                BorderBrush = selected ? ThemeManager.SelectionText : ThemeManager.SubtleBorder,
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center
            };

            if (entry.Kind == "image")
            {
                BitmapSource? thumb = GetThumb(entry.ImageFile);
                if (thumb != null)
                {
                    thumbBox.Child = new Image
                    {
                        Source = thumb,
                        Stretch = Stretch.Uniform,
                        Margin = new Thickness(2)
                    };
                }
                else
                {
                    thumbBox.Child = new TextBlock
                    {
                        Text = "IMG",
                        Foreground = foreground,
                        FontFamily = BiosUI.Font,
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }
            }
            else
            {
                thumbBox.Child = new TextBlock
                {
                    Text = "TXT",
                    Foreground = foreground,
                    FontFamily = BiosUI.Font,
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }

            Grid.SetColumn(thumbBox, 0);
            grid.Children.Add(thumbBox);

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            var preview = new TextBlock
            {
                Text = BuildPreview(entry),
                Foreground = foreground,
                FontFamily = BiosUI.Font,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            stack.Children.Add(preview);

            var meta = new TextBlock
            {
                Text = BuildMeta(entry),
                Foreground = secondary,
                FontFamily = BiosUI.Font,
                FontSize = 11,
                FontWeight = FontWeights.Normal,
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            stack.Children.Add(meta);

            Grid.SetColumn(stack, 1);
            grid.Children.Add(stack);
            row.Child = grid;

            row.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ChangedButton == MouseButton.Left)
                {
                    e.Handled = true;
                    CopyEntry(entry);
                }
            };

            return row;
        }

        private BitmapSource? GetThumb(string imageFile)
        {
            if (_thumbCache.TryGetValue(imageFile, out BitmapSource? cached))
            {
                return cached;
            }

            BitmapSource? thumb = ClipboardHelper.LoadBitmap(ClipDataStore.GetImagePath(imageFile), 128);
            _thumbCache[imageFile] = thumb;
            return thumb;
        }

        private static string BuildPreview(ClipEntry entry)
        {
            if (entry.Kind == "image")
            {
                return "Image  " + entry.ImageWidth + " × " + entry.ImageHeight;
            }

            string collapsed = Regex.Replace(entry.Text.Replace("\r", " ").Replace("\n", " \u21B5 "), @"\s+", " ").Trim();
            return Truncate(collapsed, 160);
        }

        private static string BuildMeta(ClipEntry entry)
        {
            DateTime local = entry.CopiedUtc.ToLocalTime();
            string time = local.Date == DateTime.Today
                ? local.ToString("HH:mm", CultureInfo.InvariantCulture)
                : local.ToString("MMM d HH:mm", CultureInfo.InvariantCulture);

            string meta = time;
            if (entry.Pinned)
            {
                meta += "  ·  PINNED";
            }

            if (entry.Kind == "image")
            {
                meta += "  ·  " + FormatBytes(entry.ImageBytes);
            }
            else
            {
                meta += "  ·  " + entry.Text.Length.ToString("N0", CultureInfo.InvariantCulture) + " chars";
            }

            return meta;
        }

        private static string FormatBytes(int bytes)
        {
            if (bytes < 1024)
            {
                return bytes + " B";
            }

            if (bytes < 1024 * 1024)
            {
                return (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
            }

            return (bytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
        }

        private static string Truncate(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max)
            {
                return text;
            }

            return text.Substring(0, max) + "…";
        }

        private ContextMenu CreateEntryContextMenu(ClipEntry entry)
        {
            var menu = new ContextMenu();
            AddMenuItem(menu, "Copy to clipboard", () => CopyEntry(entry));
            AddMenuItem(menu, entry.Pinned ? "Unpin" : "Pin to top", () => TogglePin(entry));
            menu.Items.Add(CreateMenuSeparator());
            AddMenuItem(menu, "Delete", () => DeleteEntry(entry));
            return menu;
        }

        private void AddMenuItem(ContextMenu menu, string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        private Separator CreateMenuSeparator()
        {
            return new Separator { Style = (Style)FindResource("BiosMenuSeparatorStyle") };
        }

        // ------------------------------------------------------------------
        // Entry actions
        // ------------------------------------------------------------------

        private void CopySelected()
        {
            if (_selectedIndex >= 0 && _selectedIndex < _filtered.Count)
            {
                CopyEntry(_filtered[_selectedIndex]);
            }
        }

        private void CopyEntry(ClipEntry entry)
        {
            bool ok;
            _suppressClipboardUntil = DateTime.UtcNow.AddMilliseconds(600);
            if (entry.Kind == "image")
            {
                BitmapSource? image = ClipboardHelper.LoadBitmap(ClipDataStore.GetImagePath(entry.ImageFile));
                if (image == null)
                {
                    ShowStatus("Image file is missing");
                    return;
                }

                ok = ClipboardHelper.TrySetImage(image);
            }
            else
            {
                ok = ClipboardHelper.TrySetText(entry.Text);
            }

            if (!ok)
            {
                ShowStatus("Could not access the clipboard");
                return;
            }

            entry.CopiedUtc = DateTime.UtcNow;
            _store.Save();
            HidePopup();
        }

        private void TogglePin(ClipEntry entry)
        {
            entry.Pinned = !entry.Pinned;
            entry.CopiedUtc = DateTime.UtcNow;
            _store.Save();
            RenderList();
            UpdateCountText();
            ShowStatus(entry.Pinned ? "Pinned" : "Unpinned");
            FocusSearch();
        }

        private void DeleteSelected()
        {
            if (_selectedIndex >= 0 && _selectedIndex < _filtered.Count)
            {
                DeleteEntry(_filtered[_selectedIndex]);
            }
        }

        private void DeleteEntry(ClipEntry entry)
        {
            int index = _store.Entries.IndexOf(entry);
            if (index < 0)
            {
                return;
            }

            _store.RemoveEntryAt(index);
            _store.Save();
            RenderList();
            UpdateCountText();
            ShowStatus("Deleted");
            FocusSearch();
        }

        private void ShowStatus(string message)
        {
            StatusText.Text = message;
            StatusText.Foreground = ThemeManager.Accent;
            _statusTimer.Stop();
            _statusTimer.Start();
        }

        // ------------------------------------------------------------------
        // Keyboard
        // ------------------------------------------------------------------

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_capturingHotkey)
            {
                HandleHotkeyCaptureKey(e);
                return;
            }

            if (SettingsOverlay.Visibility == Visibility.Visible)
            {
                if (e.Key == Key.Escape || e.Key == Key.F12)
                {
                    HideSettings();
                    e.Handled = true;
                }

                return;
            }

            if (e.Key == Key.Escape)
            {
                HidePopup();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.F12)
            {
                OpenSettings();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.F1)
            {
                ShowHelp();
                e.Handled = true;
                return;
            }

            if (!SearchBox.IsKeyboardFocusWithin)
            {
                return;
            }

            if (e.Key == Key.Down)
            {
                if (_filtered.Count > 0)
                {
                    _selectedIndex = Math.Min(_filtered.Count - 1, _selectedIndex + 1);
                    RenderList();
                }

                e.Handled = true;
            }
            else if (e.Key == Key.Up)
            {
                if (_filtered.Count > 0)
                {
                    _selectedIndex = Math.Max(0, _selectedIndex - 1);
                    RenderList();
                }

                e.Handled = true;
            }
            else if (e.Key == Key.PageDown)
            {
                if (_filtered.Count > 0)
                {
                    _selectedIndex = Math.Min(_filtered.Count - 1, _selectedIndex + 8);
                    RenderList();
                }

                e.Handled = true;
            }
            else if (e.Key == Key.PageUp)
            {
                if (_filtered.Count > 0)
                {
                    _selectedIndex = Math.Max(0, _selectedIndex - 8);
                    RenderList();
                }

                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                CopySelected();
                e.Handled = true;
            }
            else if (e.Key == Key.Delete)
            {
                DeleteSelected();
                e.Handled = true;
            }
        }

        private void ShowHelp()
        {
            _modalOpen = true;
            _suppressDeactivate = true;
            try
            {
                string text =
                    "CLIP COMMANDER - HELP\n\n" +
                    "Clip Commander remembers text and images you copy and keeps them in a\n" +
                    "searchable local history. Nothing leaves this computer.\n\n" +
                    "POPUP\n" +
                    "  Type to filter the history. Up / Down / PageUp / PageDown select a row.\n" +
                    "  Enter or click a row copies it back to the clipboard and hides the popup.\n" +
                    "  Delete removes the selected entry.\n" +
                    "  Right-click a row for Copy, Pin to top / Unpin, and Delete.\n" +
                    "  Pinned entries stay at the top and are never pruned.\n\n" +
                    "KEYBOARD\n" +
                    "  Esc       Hide Clip Commander\n" +
                    "  F12       Settings (theme, capture, image clips, history limits, hotkey, startup)\n" +
                    "  F1        This help\n\n" +
                    "CAPTURE\n" +
                    "  Text clips can be up to 200,000 characters. Images (if enabled) are stored as PNG.\n" +
                    "  Duplicate copies move the existing entry to the top instead of duplicating it.\n" +
                    "  Pause capture from the tray menu or Settings to ignore sensitive copies.\n" +
                    "  History limit and image storage cap are configurable; oldest unpinned entries\n" +
                    "  are pruned first.\n\n" +
                    "DATA\n" +
                    "  History: %APPDATA%\\ClipCommander\\history.json\n" +
                    "  Images:  %APPDATA%\\ClipCommander\\images\\\n\n" +
                    "Clip Commander stays hidden in the system tray. Press " +
                    FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey) +
                    " or use the tray icon to show or hide it. Use the tray menu to exit.";

                BiosDialogs.Help(this, "HELP", text);
            }
            finally
            {
                _modalOpen = false;
                _suppressDeactivate = false;
                if (IsVisible)
                {
                    Activate();
                    FocusSearch();
                }
            }
        }

        // ------------------------------------------------------------------
        // Settings overlay
        // ------------------------------------------------------------------

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            OpenSettings();
        }

        private void OpenSettings()
        {
            SettingsOverlay.Visibility = Visibility.Visible;
            _capturingHotkey = false;
            RebuildSettingsOptions();
            UpdateHotkeyUi();
            HotkeyStatusText.Text = "Current global hotkey: " +
                FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey) +
                (_hotkeyRegistrationFailed ? "  (not registered - already in use?)" : string.Empty);
        }

        private void HideSettings()
        {
            _capturingHotkey = false;
            SettingsOverlay.Visibility = Visibility.Collapsed;
            UpdateHotkeyUi();
            FocusSearch();
        }

        private void CloseSettings_Click(object sender, RoutedEventArgs e)
        {
            HideSettings();
        }

        private void SettingsOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (ReferenceEquals(e.OriginalSource, SettingsOverlay))
            {
                HideSettings();
                e.Handled = true;
            }
        }

        private void HotkeyButton_Click(object sender, RoutedEventArgs e)
        {
            _capturingHotkey = true;
            UpdateHotkeyUi();
            HotkeyStatusText.Text = "Press the new hotkey now (Alt and/or Shift + key). Esc cancels.";
        }

        private void ClearHistoryButton_Click(object sender, RoutedEventArgs e)
        {
            ClearHistoryWithConfirm();
        }

        private void ClearHistoryWithConfirm()
        {
            if (_store.Entries.Count == 0)
            {
                ShowStatus("History is already empty");
                return;
            }

            if (!ShowConfirm("CLEAR HISTORY", "Delete all clipboard history entries and stored images?", "Clear", "Cancel"))
            {
                return;
            }

            _store.ClearAll();
            _thumbCache.Clear();
            RenderList();
            UpdateCountText();
            ShowStatus("History cleared");
        }

        private void RebuildSettingsOptions()
        {
            ThemeOptionsPanel.Children.Clear();
            foreach (ThemePalette palette in ThemePalette.All)
            {
                ThemePalette p = palette;
                bool active = string.Equals(ThemeManager.Current.Id, p.Id, StringComparison.OrdinalIgnoreCase);
                ThemeOptionsPanel.Children.Add(MakeOptionButton(
                    (active ? "> " : "  ") + p.DisplayName, active, () =>
                    {
                        ThemeManager.SetTheme(p.Id);
                        _settings.ThemeId = p.Id;
                        SettingsStore.Save(_settings);
                        RebuildSettingsOptions();
                    }));
            }

            CaptureOptionsPanel.Children.Clear();
            CaptureOptionsPanel.Children.Add(MakeOptionButton(
                (!_capturePaused ? "> " : "  ") + "CAPTURE ON", !_capturePaused, () => SetCapturePaused(false)));
            CaptureOptionsPanel.Children.Add(MakeOptionButton(
                (_capturePaused ? "> " : "  ") + "OFF (PAUSED)", _capturePaused, () => SetCapturePaused(true)));

            ImageOptionsPanel.Children.Clear();
            ImageOptionsPanel.Children.Add(MakeOptionButton(
                (_settings.ImageCapture ? "> " : "  ") + "ON", _settings.ImageCapture, () =>
                {
                    _settings.ImageCapture = true;
                    SettingsStore.Save(_settings);
                    RebuildSettingsOptions();
                }));
            ImageOptionsPanel.Children.Add(MakeOptionButton(
                (!_settings.ImageCapture ? "> " : "  ") + "OFF", !_settings.ImageCapture, () =>
                {
                    _settings.ImageCapture = false;
                    SettingsStore.Save(_settings);
                    RebuildSettingsOptions();
                }));

            LimitOptionsPanel.Children.Clear();
            foreach (int limit in new[] { 50, 100, 200, 500, 1000 })
            {
                int value = limit;
                bool active = _settings.HistoryLimit == value;
                LimitOptionsPanel.Children.Add(MakeOptionButton(
                    (active ? "> " : "  ") + value.ToString(CultureInfo.InvariantCulture), active, () =>
                    {
                        _settings.HistoryLimit = value;
                        SettingsStore.Save(_settings);
                        _store.Prune(_settings.HistoryLimit, _settings.ImageStorageMB);
                        _store.Save();
                        RenderList();
                        UpdateCountText();
                        RebuildSettingsOptions();
                    }));
            }

            StorageOptionsPanel.Children.Clear();
            foreach (int mb in new[] { 25, 50, 100, 200 })
            {
                int value = mb;
                bool active = _settings.ImageStorageMB == value;
                StorageOptionsPanel.Children.Add(MakeOptionButton(
                    (active ? "> " : "  ") + value + " MB", active, () =>
                    {
                        _settings.ImageStorageMB = value;
                        SettingsStore.Save(_settings);
                        _store.Prune(_settings.HistoryLimit, _settings.ImageStorageMB);
                        _store.Save();
                        RenderList();
                        UpdateCountText();
                        RebuildSettingsOptions();
                    }));
            }

            StartupOptionsPanel.Children.Clear();
            bool startupOn = StartupManager.IsEnabled();
            StartupOptionsPanel.Children.Add(MakeOptionButton(
                (startupOn ? "> " : "  ") + "ON", startupOn, () =>
                {
                    if (!StartupManager.SetEnabled(true))
                    {
                        ShowError("STARTUP ERROR", "Unable to update the Windows startup entry. Check your permissions and try again.");
                        return;
                    }

                    _settings.StartWithWindows = true;
                    SettingsStore.Save(_settings);
                    RebuildSettingsOptions();
                }));
            StartupOptionsPanel.Children.Add(MakeOptionButton(
                (!startupOn ? "> " : "  ") + "OFF", !startupOn, () =>
                {
                    if (!StartupManager.SetEnabled(false))
                    {
                        ShowError("STARTUP ERROR", "Unable to update the Windows startup entry. Check your permissions and try again.");
                        return;
                    }

                    _settings.StartWithWindows = false;
                    SettingsStore.Save(_settings);
                    RebuildSettingsOptions();
                }));

            UpdateHotkeyUi();
        }

        private void SetCapturePaused(bool paused)
        {
            _capturePaused = paused;
            UpdatePauseMenu();
            UpdateCountText();
            if (SettingsOverlay.Visibility == Visibility.Visible)
            {
                RebuildSettingsOptions();
            }

            ShowStatus(_capturePaused ? "Capture paused" : "Capture resumed");
        }

        private static Button MakeOptionButton(string text, bool active, Action onClick)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)Application.Current.FindResource("OptionButtonStyle")
            };

            if (active)
            {
                button.Background = ThemeManager.Accent;
                button.Foreground = ThemeManager.SelectionText;
                button.BorderBrush = ThemeManager.Accent;
            }

            button.Click += (_, _) => onClick();
            return button;
        }

        private bool ShowConfirm(string title, string message, string okText, string cancelText)
        {
            _modalOpen = true;
            _suppressDeactivate = true;
            try
            {
                return BiosDialogs.Confirm(this, title, message, danger: false, okText: okText, cancelText: cancelText);
            }
            finally
            {
                _modalOpen = false;
                _suppressDeactivate = false;
                Activate();
                FocusSearch();
            }
        }

        private void ShowError(string title, string message)
        {
            _modalOpen = true;
            _suppressDeactivate = true;
            try
            {
                BiosDialogs.Error(this, title, message);
            }
            finally
            {
                _modalOpen = false;
                _suppressDeactivate = false;
                Activate();
            }
        }

        private void ThemeManager_Changed(object? sender, EventArgs e)
        {
            RenderList();
            if (SettingsOverlay.Visibility == Visibility.Visible)
            {
                RebuildSettingsOptions();
            }
        }

        // ------------------------------------------------------------------
        // Hotkey capture
        // ------------------------------------------------------------------

        private void HandleHotkeyCaptureKey(KeyEventArgs e)
        {
            e.Handled = true;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            ModifierKeys modifiers = Keyboard.Modifiers;

            if (key == Key.Escape && modifiers == ModifierKeys.None)
            {
                _capturingHotkey = false;
                UpdateHotkeyUi();
                HotkeyStatusText.Text = "Hotkey unchanged: " +
                    FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey);
                return;
            }

            if (IsModifierKey(key))
            {
                HotkeyStatusText.Text = "Press a non-modifier key with Alt and/or Shift...";
                return;
            }

            if ((modifiers & (ModifierKeys.Control | ModifierKeys.Windows)) != 0)
            {
                HotkeyStatusText.Text = "Ctrl and Windows keys are not allowed. Use Alt and/or Shift.";
                return;
            }

            uint mods = 0;
            if ((modifiers & ModifierKeys.Alt) != 0)
            {
                mods |= 0x0001;
            }

            if ((modifiers & ModifierKeys.Shift) != 0)
            {
                mods |= 0x0004;
            }

            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk <= 0)
            {
                HotkeyStatusText.Text = "That key cannot be used. Try a letter, digit, or F-key.";
                return;
            }

            if (mods == 0)
            {
                HotkeyStatusText.Text = "Include Alt or Shift.";
                return;
            }

            if ((mods & 0x0001) != 0 && (vk == 0x73 || vk == 0x09 || vk == 0x1B || vk == 0x20))
            {
                HotkeyStatusText.Text = "Alt+F4 / Alt+Tab / Alt+Esc / Alt+Space are reserved by Windows.";
                return;
            }

            bool ok = TryApplyHotkey((int)mods, vk);
            _capturingHotkey = false;
            UpdateHotkeyUi();
            HotkeyStatusText.Text = ok
                ? "Global hotkey set to " + FormatHotkey((int)mods, vk) + "."
                : "That hotkey is already in use. Keeping " +
                  FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey) + ".";
        }

        private static bool IsModifierKey(Key key)
        {
            return key is Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or
                Key.LeftCtrl or Key.RightCtrl or Key.LWin or Key.RWin or Key.System;
        }

        private void UpdateHotkeyUi()
        {
            if (HotkeyButton == null)
            {
                return;
            }

            HotkeyButton.Content = _capturingHotkey
                ? "PRESS KEYS... (ESC CANCELS)"
                : "REBIND HOTKEY  [" + FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey) + "]";
        }

        private bool TryApplyHotkey(int modifiers, int virtualKey)
        {
            int oldModifiers = _settings.ToggleHotkeyModifiers;
            int oldKey = _settings.ToggleHotkeyKey;

            _settings.ToggleHotkeyModifiers = modifiers;
            _settings.ToggleHotkeyKey = virtualKey;
            if (RegisterConfiguredHotkey())
            {
                SettingsStore.Save(_settings);
                BuildRootContextMenu();
                return true;
            }

            _settings.ToggleHotkeyModifiers = oldModifiers;
            _settings.ToggleHotkeyKey = oldKey;
            RegisterConfiguredHotkey();
            return false;
        }

        private bool RegisterConfiguredHotkey()
        {
            if (_windowHandle == IntPtr.Zero)
            {
                return false;
            }

            UnregisterCurrentHotkey();
            _toggleHotkeyRegistered = NativeMethods.RegisterHotKey(
                _windowHandle, HotkeyToggleId,
                (uint)(_settings.ToggleHotkeyModifiers | NativeMethods.ModNoRepeat),
                (uint)_settings.ToggleHotkeyKey);
            _hotkeyRegistrationFailed = !_toggleHotkeyRegistered;
            return _toggleHotkeyRegistered;
        }

        private void UnregisterCurrentHotkey()
        {
            if (_toggleHotkeyRegistered && _windowHandle != IntPtr.Zero)
            {
                NativeMethods.UnregisterHotKey(_windowHandle, HotkeyToggleId);
            }

            _toggleHotkeyRegistered = false;
        }

        private static string FormatHotkey(int modifiers, int virtualKey)
        {
            var parts = new List<string>();
            if ((modifiers & 0x0001) != 0)
            {
                parts.Add("Alt");
            }

            if ((modifiers & 0x0004) != 0)
            {
                parts.Add("Shift");
            }

            if ((modifiers & 0x0002) != 0)
            {
                parts.Add("Ctrl");
            }

            if ((modifiers & 0x0008) != 0)
            {
                parts.Add("Win");
            }

            parts.Add(KeyNameFromVirtualKey(virtualKey));
            return string.Join("+", parts);
        }

        private static string KeyNameFromVirtualKey(int vk)
        {
            if (vk >= 0x30 && vk <= 0x39)
            {
                return ((char)vk).ToString();
            }

            if (vk >= 0x41 && vk <= 0x5A)
            {
                return ((char)vk).ToString();
            }

            if (vk >= 0x70 && vk <= 0x87)
            {
                return "F" + (vk - 0x6F);
            }

            try
            {
                return KeyInterop.KeyFromVirtualKey(vk).ToString();
            }
            catch
            {
                return "Key" + vk;
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmHotkey && wParam.ToInt32() == HotkeyToggleId && !_capturingHotkey)
            {
                TogglePopup();
                handled = true;
            }
            else if (msg == WmClipboardUpdate)
            {
                CaptureClipboard();
                handled = true;
            }

            return IntPtr.Zero;
        }

        // ------------------------------------------------------------------
        // Tray / context menu / lifecycle
        // ------------------------------------------------------------------

        private void BuildRootContextMenu()
        {
            var menu = new ContextMenu();
            AddMenuItem(menu, "Settings...", OpenSettings);
            AddMenuItem(menu, "Hide", HidePopup);
            menu.Items.Add(CreateMenuSeparator());
            AddMenuItem(menu, "Exit Clip Commander", ExitApplication);
            RootBorder.ContextMenu = menu;
        }

        private void InitializeTray()
        {
            try
            {
                Drawing.Icon icon = LoadTrayIcon();
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("Show Clipboard History", null, (_, _) => ShowPopup());
                menu.Items.Add(new Forms.ToolStripSeparator());
                _pauseMenuItem = new Forms.ToolStripMenuItem("Pause Capture");
                _pauseMenuItem.Click += (_, _) => SetCapturePaused(!_capturePaused);
                menu.Items.Add(_pauseMenuItem);
                menu.Items.Add("Settings...", null, (_, _) =>
                {
                    ShowPopup();
                    OpenSettings();
                });
                menu.Items.Add("Clear History", null, (_, _) =>
                {
                    ShowPopup();
                    ClearHistoryWithConfirm();
                });
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("Exit", null, (_, _) => ExitApplication());

                _trayIcon = new Forms.NotifyIcon
                {
                    Icon = icon,
                    Text = "Clip Commander",
                    ContextMenuStrip = menu,
                    Visible = true
                };
                _trayIcon.DoubleClick += (_, _) => ShowPopup();
                UpdatePauseMenu();
            }
            catch
            {
                _trayIcon = null;
            }
        }

        private void UpdatePauseMenu()
        {
            if (_pauseMenuItem == null)
            {
                return;
            }

            _pauseMenuItem.Text = _capturePaused ? "Resume Capture" : "Pause Capture";
            _pauseMenuItem.Checked = _capturePaused;
        }

        private static Drawing.Icon LoadTrayIcon()
        {
            try
            {
                string path = StartupManager.ExecutablePath;
                if (File.Exists(path))
                {
                    Drawing.Icon? icon = Drawing.Icon.ExtractAssociatedIcon(path);
                    if (icon != null)
                    {
                        return icon;
                    }
                }
            }
            catch
            {
            }

            return Drawing.SystemIcons.Application;
        }

        private void ShowTrayBalloon(string title, string text)
        {
            if (_trayIcon == null)
            {
                return;
            }

            try
            {
                _trayIcon.ShowBalloonTip(3500, title, text, Forms.ToolTipIcon.Info);
            }
            catch
            {
            }
        }

        private void ExitApplication()
        {
            _exiting = true;
            Application.Current.Shutdown();
        }

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            if (!_exiting)
            {
                e.Cancel = true;
                HidePopup();
            }
        }

        private void Window_Closed(object? sender, EventArgs e)
        {
            _deactivateGuard.Stop();
            _statusTimer.Stop();
            ThemeManager.Changed -= ThemeManager_Changed;
            _store.Save();

            if (_windowHandle != IntPtr.Zero)
            {
                NativeMethods.RemoveClipboardFormatListener(_windowHandle);
            }

            UnregisterCurrentHotkey();
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
        }
    }
}
