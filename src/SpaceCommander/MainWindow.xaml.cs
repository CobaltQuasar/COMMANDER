using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;

namespace SpaceCommander
{
    public partial class MainWindow : Window
    {
        private const int HotkeyToggleId = 0x5343;
        private const int WmHotkey = 0x0312;
        private const int ModAlt = 0x0001;
        private const int ModControl = 0x0002;
        private const int ModShift = 0x0004;
        private const int ModNoRepeat = 0x4000;
        private const string DefaultHotkeyHint =
            "Click the hotkey button, then press a key combination (Alt/Ctrl/Shift + key, or an F-key). Esc cancels. Delete clears.";

        private readonly PaneState _left = new();
        private readonly PaneState _right = new();
        private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly DispatcherTimer _typeTimer = new() { Interval = TimeSpan.FromMilliseconds(1000) };
        private readonly StringBuilder _typeBuffer = new();
        private readonly Dictionary<string, Button> _themeButtons = new();
        private AppSettings _settings = new();
        private Forms.NotifyIcon? _trayIcon;
        private HwndSource? _hwndSource;
        private IntPtr _windowHandle;
        private bool _toggleHotkeyRegistered;
        private bool _hotkeyRegistrationFailed;
        private bool _capturingHotkey;
        private bool _allowExit;
        private bool _trayBalloonShown;
        private bool _leftActive = true;
        private bool _isWindowMaximized;
        private Rect _restoreBounds;

        public MainWindow()
        {
            InitializeComponent();

            _settings = SettingsStore.Load();
            _left.ShowHiddenFiles = _settings.ShowHiddenFiles;
            _right.ShowHiddenFiles = _settings.ShowHiddenFiles;

            LeftPane.DataContext = _left;
            RightPane.DataContext = _right;

            LeftPane.Activated += (_, _) => SetActivePane(true);
            RightPane.Activated += (_, _) => SetActivePane(false);
            LeftPane.ItemActivated += (_, _) => ActivateCurrent();
            RightPane.ItemActivated += (_, _) => ActivateCurrent();
            LeftPane.ActionRequested += Pane_ActionRequested;
            RightPane.ActionRequested += Pane_ActionRequested;

            _left.IsActive = true;
            _right.IsActive = false;

            BuildAppearanceControls();
            UpdateSettingsControls();
            ThemeManager.Changed += ThemeManager_Changed;
            InitializeTray();

            _typeTimer.Tick += TypeTimer_Tick;
            _clockTimer.Tick += (_, _) => UpdateHeader();
            _clockTimer.Start();

            Loaded += MainWindow_Loaded;

            if (Application.Current != null)
            {
                Application.Current.SessionEnding += (_, _) =>
                {
                    _allowExit = true;
                    SaveLastFolders();
                };
            }
        }

        private PaneState ActiveState => _leftActive ? _left : _right;

        private PaneState OtherState => _leftActive ? _right : _left;

        private PaneControl ActivePaneControl => _leftActive ? LeftPane : RightPane;

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            string leftPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (_settings.RememberLastFolders &&
                !string.IsNullOrWhiteSpace(_settings.LastLeftPath) &&
                Directory.Exists(_settings.LastLeftPath))
            {
                leftPath = _settings.LastLeftPath;
            }

            if (string.IsNullOrEmpty(leftPath) || !Directory.Exists(leftPath))
            {
                leftPath = "C:\\";
            }

            string rightPath = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            if (_settings.RememberLastFolders &&
                !string.IsNullOrWhiteSpace(_settings.LastRightPath) &&
                Directory.Exists(_settings.LastRightPath))
            {
                rightPath = _settings.LastRightPath;
            }

            if (!Directory.Exists(rightPath))
            {
                rightPath = "C:\\";
            }

            NavigateTo(_left, leftPath, selectFirst: true);
            NavigateTo(_right, rightPath, selectFirst: true);

            SetActivePane(true);
            LeftPane.FocusList();
            UpdateHeader();

            bool startHidden = Environment.GetCommandLineArgs()
                .Any(arg => arg.Equals("--startup", StringComparison.OrdinalIgnoreCase));

            if (_hotkeyRegistrationFailed)
            {
                ShowTrayBalloon("Hotkey unavailable",
                    "The global show/hide hotkey could not be registered. You can change it in Settings (F12).");
            }

            if (startHidden)
            {
                Dispatcher.BeginInvoke(new Action(() => HideToTray(false)));
            }
        }

        private void Window_SourceInitialized(object? sender, EventArgs e)
        {
            BiosUI.MakeSquareCorners(this);

            _windowHandle = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(_windowHandle);
            _hwndSource?.AddHook(WndProc);
            _hotkeyRegistrationFailed = !RegisterConfiguredHotkeys();
        }

        private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_allowExit && _trayIcon != null)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }

            SaveLastFolders();
            ThemeManager.Changed -= ThemeManager_Changed;
            _clockTimer.Stop();
            _typeTimer.Stop();

            UnregisterConfiguredHotkeys();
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

        private void ThemeManager_Changed(object? sender, EventArgs e)
        {
            _left.RefreshThemeVisuals();
            _right.RefreshThemeVisuals();
            UpdateAppearanceSelection();
            UpdateSettingsControls();
            UpdateHeader();
        }

        private void BuildAppearanceControls()
        {
            ThemeButtonsPanel.Children.Clear();
            _themeButtons.Clear();

            foreach (ThemePalette palette in ThemePalette.All)
            {
                var swatch = new Border
                {
                    Width = 26,
                    Height = 16,
                    Background = new SolidColorBrush(palette.WindowBackground),
                    BorderBrush = new SolidColorBrush(palette.Accent),
                    BorderThickness = new Thickness(2),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };

                var name = new TextBlock
                {
                    Text = palette.DisplayName,
                    VerticalAlignment = VerticalAlignment.Center
                };
                name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(swatch);
                content.Children.Add(name);

                var button = new Button
                {
                    Content = content,
                    Tag = palette.Id,
                    Style = (Style)FindResource("ThemeChoiceButtonStyle")
                };
                button.Click += ThemeChoice_Click;

                _themeButtons[palette.Id] = button;
                ThemeButtonsPanel.Children.Add(button);
            }

            UpdateAppearanceSelection();
        }

        private void UpdateAppearanceSelection()
        {
            Brush accent = ThemeManager.Accent;
            Brush subtle = ThemeManager.SubtleBorder;

            foreach (KeyValuePair<string, Button> pair in _themeButtons)
            {
                bool active = pair.Key == ThemeManager.Current.Id;
                pair.Value.BorderBrush = active ? accent : subtle;
                pair.Value.BorderThickness = new Thickness(active ? 2 : 1);
            }
        }

        private void SelectTheme(string id)
        {
            ThemeManager.SetTheme(id);
            SaveThemeSettings();
            UpdateAppearanceSelection();
        }

        private void SaveThemeSettings()
        {
            _settings.ThemeId = ThemeManager.Current.Id;
            SettingsStore.Save(_settings);
        }

        private void ThemeChoice_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string id })
            {
                SelectTheme(id);
            }
        }

        private void ThemeButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleAppearance();
        }

        private void CloseAppearance_Click(object sender, RoutedEventArgs e)
        {
            HideAppearance();
        }

        private void AppearanceOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_capturingHotkey)
            {
                CancelHotkeyCapture();
                return;
            }

            if (ReferenceEquals(e.OriginalSource, AppearanceOverlay))
            {
                HideAppearance();
            }
        }

        private void ToggleAppearance()
        {
            if (AppearanceOverlay.Visibility == Visibility.Visible)
            {
                HideAppearance();
            }
            else
            {
                ShowAppearance();
            }
        }

        private void ShowAppearance()
        {
            UpdateAppearanceSelection();
            UpdateSettingsControls();
            ShowDefaultHotkeyHint();
            AppearanceOverlay.Visibility = Visibility.Visible;

            if (_themeButtons.TryGetValue(ThemeManager.Current.Id, out Button? selected))
            {
                selected.Focus();
            }
        }

        private void HideAppearance()
        {
            if (_capturingHotkey)
            {
                CancelHotkeyCapture();
            }

            AppearanceOverlay.Visibility = Visibility.Collapsed;
            ActivePaneControl.FocusList();
        }

        private void UpdateSettingsControls()
        {
            ToggleHotkeyButton.Content = _capturingHotkey
                ? "PRESS KEYS..."
                : "SHOW / HIDE: " + FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey);
            StartWithWindowsButton.Content = "START WITH WINDOWS: " + (StartupManager.IsEnabled() ? "ON" : "OFF");
            ShowHiddenButton.Content = "SHOW HIDDEN & SYSTEM FILES: " + (_settings.ShowHiddenFiles ? "ON" : "OFF");
            RememberFoldersButton.Content = "REMEMBER LAST FOLDERS: " + (_settings.RememberLastFolders ? "ON" : "OFF");

            if (_trayIcon != null)
            {
                string tooltip = "Space Commander - " + FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey) + " to show/hide";
                if (tooltip.Length > 63)
                {
                    tooltip = tooltip[..63];
                }

                try
                {
                    _trayIcon.Text = tooltip;
                }
                catch
                {
                }
            }
        }

        private void StartWithWindowsButton_Click(object sender, RoutedEventArgs e)
        {
            bool enable = !StartupManager.IsEnabled();
            if (!StartupManager.SetEnabled(enable))
            {
                BiosDialogs.Error(this, "STARTUP ERROR",
                    "Unable to update the Windows startup entry. Check your permissions and try again.");
                return;
            }

            _settings.StartWithWindows = enable;
            SettingsStore.Save(_settings);
            UpdateSettingsControls();
        }

        private void ShowHiddenButton_Click(object sender, RoutedEventArgs e)
        {
            _settings.ShowHiddenFiles = !_settings.ShowHiddenFiles;
            _left.ShowHiddenFiles = _settings.ShowHiddenFiles;
            _right.ShowHiddenFiles = _settings.ShowHiddenFiles;
            SettingsStore.Save(_settings);
            ApplyHiddenFileSetting();
            UpdateSettingsControls();
        }

        private void ApplyHiddenFileSetting()
        {
            foreach (PaneState state in new[] { _left, _right })
            {
                if (string.IsNullOrEmpty(state.Path))
                {
                    continue;
                }

                string? keep = state.Current?.Name;
                try
                {
                    state.Load(state.Path, keep);
                    PaneFor(state).SetSelection(state.ActiveIndex);
                }
                catch
                {
                }
            }

            UpdateHeader();
        }

        private void RememberFoldersButton_Click(object sender, RoutedEventArgs e)
        {
            _settings.RememberLastFolders = !_settings.RememberLastFolders;
            if (_settings.RememberLastFolders)
            {
                SaveLastFolders();
            }
            else
            {
                _settings.LastLeftPath = null;
                _settings.LastRightPath = null;
                SettingsStore.Save(_settings);
            }

            UpdateSettingsControls();
        }

        private void SaveLastFolders()
        {
            if (!_settings.RememberLastFolders)
            {
                return;
            }

            if (!string.IsNullOrEmpty(_left.Path))
            {
                _settings.LastLeftPath = _left.Path;
            }

            if (!string.IsNullOrEmpty(_right.Path))
            {
                _settings.LastRightPath = _right.Path;
            }

            SettingsStore.Save(_settings);
        }

        private void ToggleHotkeyButton_Click(object sender, RoutedEventArgs e)
        {
            StartHotkeyCapture();
        }

        private void StartHotkeyCapture()
        {
            UnregisterConfiguredHotkeys();
            _capturingHotkey = true;
            UpdateSettingsControls();
            HotkeyHintText.Text = "Press the new SHOW / HIDE key combination. Delete clears it. Esc cancels.";
            HotkeyHintText.Foreground = ThemeManager.Accent;
        }

        private void CancelHotkeyCapture()
        {
            if (!_capturingHotkey)
            {
                return;
            }

            _capturingHotkey = false;
            _hotkeyRegistrationFailed = !RegisterConfiguredHotkeys();
            UpdateSettingsControls();
            ShowDefaultHotkeyHint();
        }

        private void HandleHotkeyCapture(KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;

            if (key == Key.Escape)
            {
                CancelHotkeyCapture();
                return;
            }

            if (key is Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl or
                Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            {
                return;
            }

            ModifierKeys modifiers = Keyboard.Modifiers;
            if ((modifiers & ModifierKeys.Windows) != 0)
            {
                ShowHotkeyHint("Windows-key combinations are not supported. Use Alt, Ctrl or Shift.", true);
                return;
            }

            int modifierBits = 0;
            if ((modifiers & ModifierKeys.Alt) != 0)
            {
                modifierBits |= ModAlt;
            }

            if ((modifiers & ModifierKeys.Control) != 0)
            {
                modifierBits |= ModControl;
            }

            if ((modifiers & ModifierKeys.Shift) != 0)
            {
                modifierBits |= ModShift;
            }

            if ((key == Key.Delete || key == Key.Back) && modifierBits == 0)
            {
                _settings.ToggleHotkeyModifiers = 0;
                _settings.ToggleHotkeyKey = 0;
                _capturingHotkey = false;
                _hotkeyRegistrationFailed = !RegisterConfiguredHotkeys();
                SettingsStore.Save(_settings);
                UpdateSettingsControls();
                ShowDefaultHotkeyHint();
                return;
            }

            int virtualKey = KeyInterop.VirtualKeyFromKey(key);
            bool isFunctionKey = virtualKey >= 0x70 && virtualKey <= 0x87;
            if (modifierBits == 0 && !isFunctionKey)
            {
                ShowHotkeyHint("Use Alt/Ctrl/Shift + a key, or a function key. Delete clears. Esc cancels.", true);
                return;
            }

            int oldModifiers = _settings.ToggleHotkeyModifiers;
            int oldKey = _settings.ToggleHotkeyKey;
            _settings.ToggleHotkeyModifiers = modifierBits;
            _settings.ToggleHotkeyKey = virtualKey;

            _hotkeyRegistrationFailed = !RegisterConfiguredHotkeys();
            if (_hotkeyRegistrationFailed)
            {
                _settings.ToggleHotkeyModifiers = oldModifiers;
                _settings.ToggleHotkeyKey = oldKey;
                _hotkeyRegistrationFailed = !RegisterConfiguredHotkeys();
                ShowHotkeyHint("That key combination is already in use by Windows or another app. Try another.", true);
                return;
            }

            _capturingHotkey = false;
            SettingsStore.Save(_settings);
            UpdateSettingsControls();
            ShowDefaultHotkeyHint();
        }

        private void ShowHotkeyHint(string message, bool error)
        {
            HotkeyHintText.Text = message;
            HotkeyHintText.Foreground = error ? ThemeManager.Status : ThemeManager.TextSecondary;
        }

        private void ShowDefaultHotkeyHint()
        {
            if (_hotkeyRegistrationFailed)
            {
                HotkeyHintText.Text = "The hotkey could not be registered. Choose a different combination.";
                HotkeyHintText.Foreground = ThemeManager.Status;
            }
            else
            {
                HotkeyHintText.Text = DefaultHotkeyHint;
                HotkeyHintText.Foreground = ThemeManager.TextSecondary;
            }
        }

        private static string FormatHotkey(int modifiers, int virtualKey)
        {
            if (virtualKey <= 0)
            {
                return "NONE";
            }

            var parts = new List<string>();
            if ((modifiers & ModControl) != 0)
            {
                parts.Add("CTRL");
            }

            if ((modifiers & ModAlt) != 0)
            {
                parts.Add("ALT");
            }

            if ((modifiers & ModShift) != 0)
            {
                parts.Add("SHIFT");
            }

            Key key = KeyInterop.KeyFromVirtualKey(virtualKey);
            string name;
            if (key >= Key.A && key <= Key.Z)
            {
                name = key.ToString();
            }
            else if (key >= Key.D0 && key <= Key.D9)
            {
                name = ((char)('0' + (key - Key.D0))).ToString();
            }
            else if (key >= Key.NumPad0 && key <= Key.NumPad9)
            {
                name = "NUM" + (key - Key.NumPad0);
            }
            else
            {
                name = key.ToString().ToUpperInvariant();
            }

            parts.Add(name);
            return string.Join("+", parts);
        }

        private static bool IsHotkeyUsable(int modifiers, int virtualKey)
        {
            if (virtualKey <= 0 || modifiers < 0 || (modifiers & ~0x0007) != 0)
            {
                return false;
            }

            bool isFunctionKey = virtualKey >= 0x70 && virtualKey <= 0x87;
            return modifiers != 0 || isFunctionKey;
        }

        private bool RegisterConfiguredHotkeys()
        {
            if (_windowHandle == IntPtr.Zero)
            {
                return true;
            }

            UnregisterConfiguredHotkeys();
            bool allOk = true;

            if (_settings.ToggleHotkeyKey > 0)
            {
                if (IsHotkeyUsable(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey))
                {
                    _toggleHotkeyRegistered = RegisterHotKey(
                        _windowHandle,
                        HotkeyToggleId,
                        (uint)(_settings.ToggleHotkeyModifiers | ModNoRepeat),
                        (uint)_settings.ToggleHotkeyKey);
                    allOk &= _toggleHotkeyRegistered;
                }
                else
                {
                    allOk = false;
                }
            }

            return allOk;
        }

        private void UnregisterConfiguredHotkeys()
        {
            if (_windowHandle != IntPtr.Zero && _toggleHotkeyRegistered)
            {
                UnregisterHotKey(_windowHandle, HotkeyToggleId);
            }

            _toggleHotkeyRegistered = false;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmHotkey && wParam.ToInt32() == HotkeyToggleId)
            {
                ToggleFromHotkey();
                handled = true;
            }

            return IntPtr.Zero;
        }

        private void ToggleFromHotkey()
        {
            IntPtr foreground = GetForegroundWindow();
            if (IsVisible && WindowState != WindowState.Minimized && foreground == _windowHandle)
            {
                HideToTray(false);
                return;
            }

            if (foreground != _windowHandle && IsForegroundFromThisProcess())
            {
                return;
            }

            ShowFromTray();
        }

        private static bool IsForegroundFromThisProcess()
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero)
            {
                return false;
            }

            GetWindowThreadProcessId(foreground, out uint processId);
            return processId == (uint)Environment.ProcessId;
        }

        public void ShowFromTray()
        {
            if (!IsVisible)
            {
                Show();
            }

            ShowInTaskbar = true;
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();
            ActivePaneControl.FocusList();
            UpdateHeader();
        }

        private void InitializeTray()
        {
            try
            {
                Drawing.Icon icon = LoadTrayIcon();
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("Open Space Commander", null, (_, _) => ShowFromTray());
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("Exit", null, (_, _) => ExitApplication());

                _trayIcon = new Forms.NotifyIcon
                {
                    Icon = icon,
                    Text = "Space Commander",
                    ContextMenuStrip = menu,
                    Visible = true
                };
                _trayIcon.DoubleClick += (_, _) => ShowFromTray();
            }
            catch
            {
                _trayIcon = null;
            }
        }

        private static Drawing.Icon LoadTrayIcon()
        {
            try
            {
                string path = StartupManager.ExecutablePath;
                if (File.Exists(path))
                {
                    Drawing.Icon? associated = Drawing.Icon.ExtractAssociatedIcon(path);
                    if (associated != null)
                    {
                        return associated;
                    }
                }
            }
            catch
            {
            }

            try
            {
                var resource = Application.GetResourceStream(new Uri("pack://application:,,,/SpaceCommander.ico"));
                if (resource != null)
                {
                    using Stream stream = resource.Stream;
                    return new Drawing.Icon(stream, 16, 16);
                }
            }
            catch
            {
            }

            return Drawing.SystemIcons.Application;
        }

        private void HideToTray(bool showBalloon = true)
        {
            if (_trayIcon == null)
            {
                _allowExit = true;
                Close();
                return;
            }

            SaveLastFolders();
            ShowInTaskbar = false;
            Hide();

            if (showBalloon && !_trayBalloonShown)
            {
                _trayBalloonShown = true;
                ShowTrayBalloon("Space Commander",
                    "Space Commander is still running in the system tray. Press " +
                    FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey) +
                    " to show or hide. Use the tray menu to exit.");
            }
        }

        private void ShowTrayBalloon(string title, string text)
        {
            if (_trayIcon == null)
            {
                return;
            }

            try
            {
                _trayIcon.BalloonTipTitle = title;
                _trayIcon.BalloonTipText = text;
                _trayIcon.ShowBalloonTip(3500);
            }
            catch
            {
            }
        }

        private void ExitApplication()
        {
            _allowExit = true;
            SaveLastFolders();
            _clockTimer.Stop();
            Application.Current.Shutdown();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

            if (AppearanceOverlay.Visibility == Visibility.Visible)
            {
                if (_capturingHotkey)
                {
                    HandleHotkeyCapture(e);
                    e.Handled = true;
                    return;
                }

                if (key == Key.Escape || key == Key.F12)
                {
                    HideAppearance();
                    e.Handled = true;
                }
                else if (key == Key.F10)
                {
                    ExitApplication();
                    e.Handled = true;
                }

                return;
            }

            if (key == Key.F12)
            {
                ResetTypeAhead();
                ShowAppearance();
                e.Handled = true;
                return;
            }

            if (ctrl && key == Key.T)
            {
                ResetTypeAhead();
                ThemeManager.CycleTheme();
                SaveThemeSettings();
                UpdateAppearanceSelection();
                e.Handled = true;
                return;
            }

            if (ctrl && key == Key.G)
            {
                ResetTypeAhead();
                ShowGoToFolder();
                e.Handled = true;
                return;
            }

            if (alt && key == Key.Left)
            {
                ResetTypeAhead();
                NavigateHistory(-1);
                e.Handled = true;
                return;
            }

            if (alt && key == Key.Right)
            {
                ResetTypeAhead();
                NavigateHistory(1);
                e.Handled = true;
                return;
            }

            if (alt && key == Key.F1)
            {
                ResetTypeAhead();
                ShowJump(true);
                e.Handled = true;
                return;
            }

            if (alt && key == Key.F2)
            {
                ResetTypeAhead();
                ShowJump(false);
                e.Handled = true;
                return;
            }

            if (ctrl && key == Key.R)
            {
                ResetTypeAhead();
                ReloadActive();
                e.Handled = true;
                return;
            }

            if (ctrl || alt)
            {
                return;
            }

            switch (key)
            {
                case Key.Tab:
                    ResetTypeAhead();
                    SetActivePane(!_leftActive);
                    ActivePaneControl.FocusList();
                    e.Handled = true;
                    return;

                case Key.Up:
                    ResetTypeAhead();
                    MoveCursor(-1);
                    e.Handled = true;
                    return;

                case Key.Down:
                    ResetTypeAhead();
                    MoveCursor(1);
                    e.Handled = true;
                    return;

                case Key.PageUp:
                    ResetTypeAhead();
                    MoveCursor(-ActivePaneControl.PageSize);
                    e.Handled = true;
                    return;

                case Key.PageDown:
                    ResetTypeAhead();
                    MoveCursor(ActivePaneControl.PageSize);
                    e.Handled = true;
                    return;

                case Key.Home:
                    ResetTypeAhead();
                    SelectIndex(0);
                    e.Handled = true;
                    return;

                case Key.End:
                    ResetTypeAhead();
                    SelectIndex(ActiveState.Entries.Count - 1);
                    e.Handled = true;
                    return;

                case Key.Enter:
                    ResetTypeAhead();
                    ActivateCurrent();
                    e.Handled = true;
                    return;

                case Key.Back:
                    ResetTypeAhead();
                    GoParent();
                    e.Handled = true;
                    return;

                case Key.Space:
                case Key.Insert:
                    ResetTypeAhead();
                    ToggleMarkAndAdvance();
                    e.Handled = true;
                    return;

                case Key.Escape:
                    ResetTypeAhead();
                    e.Handled = true;
                    return;

                case Key.F1:
                    ResetTypeAhead();
                    ShowHelp();
                    e.Handled = true;
                    return;

                case Key.F2:
                    ResetTypeAhead();
                    RenameCurrent();
                    e.Handled = true;
                    return;

                case Key.F3:
                    ResetTypeAhead();
                    ViewCurrent();
                    e.Handled = true;
                    return;

                case Key.F4:
                    ResetTypeAhead();
                    EditCurrent();
                    e.Handled = true;
                    return;

                case Key.F5:
                    ResetTypeAhead();
                    CopyOrMove(move: false);
                    e.Handled = true;
                    return;

                case Key.F6:
                    ResetTypeAhead();
                    CopyOrMove(move: true);
                    e.Handled = true;
                    return;

                case Key.F7:
                    ResetTypeAhead();
                    MakeDirectory();
                    e.Handled = true;
                    return;

                case Key.F8:
                    ResetTypeAhead();
                    DeleteCurrent();
                    e.Handled = true;
                    return;

                case Key.F9:
                    ResetTypeAhead();
                    SwapPanes();
                    e.Handled = true;
                    return;

                case Key.Apps:
                    ResetTypeAhead();
                    ActivePaneControl.OpenContextMenu();
                    e.Handled = true;
                    return;

                case Key.F10:
                    ResetTypeAhead();
                    if (shift)
                    {
                        ActivePaneControl.OpenContextMenu();
                    }
                    else
                    {
                        ExitApplication();
                    }

                    e.Handled = true;
                    return;
            }

            if (key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
                or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            {
                return;
            }

            if (TryGetTypeChar(key, out char typed))
            {
                HandleTypeAhead(typed);
                e.Handled = true;
                return;
            }

            ResetTypeAhead();
        }

        private void SetActivePane(bool left)
        {
            _leftActive = left;
            _left.IsActive = left;
            _right.IsActive = !left;
            UpdateHeader();
        }

        private void UpdateHeader()
        {
            PaneState state = ActiveState;
            StatusText.Text = state.HeaderStatus;
            HeaderCenter.Text = _leftActive ? "[ LEFT PANE ACTIVE ]" : "[ RIGHT PANE ACTIVE ]";
            ClockText.Text = DateTime.Now.ToString("yyyy-MM-dd  HH:mm:ss");
        }

        private PaneControl PaneFor(PaneState state) => ReferenceEquals(state, _left) ? LeftPane : RightPane;

        private bool NavigateTo(PaneState state, string path, string? selectName = null, bool selectFirst = false)
        {
            try
            {
                state.Load(path, selectName, selectFirst);
                state.RecordHistory(state.Path);
                PaneFor(state).SetSelection(state.ActiveIndex);
                UpdateHeader();
                return true;
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "FOLDER ERROR", $"Unable to open:\n{path}\n\n{ex.Message}");
                return false;
            }
        }

        private void NavigateHistory(int delta)
        {
            PaneState state = ActiveState;
            int targetIndex = state.HistoryIndex + delta;
            if (targetIndex < 0 || targetIndex >= state.History.Count)
            {
                return;
            }

            string path = state.History[targetIndex];
            if (!Directory.Exists(path))
            {
                BiosDialogs.Error(this, "HISTORY", $"This folder no longer exists:\n{path}");
                return;
            }

            try
            {
                state.Load(path, selectFirst: true);
                state.SetHistoryIndex(targetIndex);
                PaneFor(state).SetSelection(state.ActiveIndex);
                UpdateHeader();
                ActivePaneControl.FocusList();
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "HISTORY", $"Unable to open:\n{path}\n\n{ex.Message}");
            }
        }

        private void ShowGoToFolder()
        {
            PaneState state = ActiveState;
            string? input = BiosDialogs.Prompt(
                this,
                "GO TO FOLDER",
                "Enter the folder path:",
                state.Path,
                760);

            if (input == null)
            {
                ActivePaneControl.FocusList();
                return;
            }

            string path = input.Trim().Trim('"');
            if (path.Length == 0)
            {
                ActivePaneControl.FocusList();
                return;
            }

            try
            {
                path = Environment.ExpandEnvironmentVariables(path);
                path = Path.GetFullPath(path);
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "GO TO FOLDER", $"Invalid folder path:\n{input}\n\n{ex.Message}");
                ActivePaneControl.FocusList();
                return;
            }

            if (!Directory.Exists(path))
            {
                BiosDialogs.Error(this, "GO TO FOLDER", $"Folder not found:\n{path}");
                ActivePaneControl.FocusList();
                return;
            }

            NavigateTo(state, path, selectFirst: true);
            ActivePaneControl.FocusList();
        }

        private void ReloadActive()
        {
            PaneState state = ActiveState;
            if (string.IsNullOrEmpty(state.Path))
            {
                return;
            }

            try
            {
                state.Load(state.Path, state.Current?.Name);
                PaneFor(state).SetSelection(state.ActiveIndex);
                UpdateHeader();
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "REFRESH ERROR", $"{state.Path}\n\n{ex.Message}");
            }
        }

        private void SelectIndex(int index)
        {
            PaneState state = ActiveState;
            if (state.Entries.Count == 0)
            {
                return;
            }

            state.ActiveIndex = index;
            ActivePaneControl.SetSelection(state.ActiveIndex);
        }

        private void MoveCursor(int delta)
        {
            PaneState state = ActiveState;
            if (state.Entries.Count == 0)
            {
                return;
            }

            SelectIndex(state.ActiveIndex + delta);
        }

        private void ToggleMarkAndAdvance()
        {
            PaneState state = ActiveState;
            FileEntry? entry = state.Current;
            if (entry == null || entry.IsParent)
            {
                return;
            }

            state.ToggleMark(entry);
            if (state.ActiveIndex < state.Entries.Count - 1)
            {
                MoveCursor(1);
            }
        }

        private void ActivateCurrent()
        {
            PaneState state = ActiveState;
            FileEntry? entry = state.Current;
            if (entry == null)
            {
                return;
            }

            if (entry.IsParent)
            {
                GoParent();
                return;
            }

            if (entry.IsDirectory)
            {
                NavigateTo(state, entry.FullPath, selectFirst: true);
                ActivePaneControl.FocusList();
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(entry.FullPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "OPEN ERROR", $"{entry.FullPath}\n\n{ex.Message}");
            }
        }

        private void GoParent()
        {
            PaneState state = ActiveState;
            string current = state.Path;
            if (string.IsNullOrEmpty(current))
            {
                return;
            }

            string? parent = null;
            try
            {
                parent = Directory.GetParent(current)?.FullName;
            }
            catch
            {
                parent = null;
            }

            if (string.IsNullOrEmpty(parent))
            {
                string? root = Path.GetPathRoot(current);
                if (string.IsNullOrEmpty(root) || string.Equals(root, current, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                parent = root;
            }

            string childName = Path.GetFileName(Path.TrimEndingDirectorySeparator(current));
            NavigateTo(state, parent, selectName: childName);
            ActivePaneControl.FocusList();
        }

        private void HandleTypeAhead(char typed)
        {
            _typeBuffer.Append(typed);
            _typeTimer.Stop();
            _typeTimer.Start();

            PaneState state = ActiveState;
            if (state.Entries.Count == 0)
            {
                return;
            }

            string prefix = _typeBuffer.ToString();
            int start;
            if (prefix.Length == 1)
            {
                start = (state.ActiveIndex + 1) % state.Entries.Count;
            }
            else
            {
                start = state.ActiveIndex;
                if (start < 0 || start >= state.Entries.Count ||
                    !state.Entries[start].Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    start = 0;
                }
            }

            for (int offset = 0; offset < state.Entries.Count; offset++)
            {
                int index = (start + offset) % state.Entries.Count;
                FileEntry entry = state.Entries[index];
                if (!entry.IsParent && entry.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    SelectIndex(index);
                    return;
                }
            }
        }

        private void TypeTimer_Tick(object? sender, EventArgs e)
        {
            _typeTimer.Stop();
            _typeBuffer.Clear();
        }

        private void ResetTypeAhead()
        {
            _typeTimer.Stop();
            _typeBuffer.Clear();
        }

        private static bool TryGetTypeChar(Key key, out char typed)
        {
            if (key >= Key.A && key <= Key.Z)
            {
                typed = (char)('a' + (key - Key.A));
                return true;
            }

            if (key >= Key.D0 && key <= Key.D9)
            {
                typed = (char)('0' + (key - Key.D0));
                return true;
            }

            if (key >= Key.NumPad0 && key <= Key.NumPad9)
            {
                typed = (char)('0' + (key - Key.NumPad0));
                return true;
            }

            typed = '\0';
            return false;
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            while (source != null && source is not Button)
            {
                source = VisualTreeHelper.GetParent(source);
            }

            if (source is Button)
            {
                return;
            }

            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                return;
            }

            try
            {
                DragMove();
            }
            catch
            {
            }
        }

        private void ToggleMaximize()
        {
            if (_isWindowMaximized)
            {
                if (_restoreBounds.Width >= MinWidth && _restoreBounds.Height >= MinHeight)
                {
                    Left = _restoreBounds.Left;
                    Top = _restoreBounds.Top;
                    Width = _restoreBounds.Width;
                    Height = _restoreBounds.Height;
                }

                _isWindowMaximized = false;
                return;
            }

            _restoreBounds = new Rect(Left, Top, ActualWidth, ActualHeight);
            Rect workArea = GetWorkAreaInDips();
            Left = workArea.Left;
            Top = workArea.Top;
            Width = workArea.Width;
            Height = workArea.Height;
            _isWindowMaximized = true;
        }

        private Rect GetWorkAreaInDips()
        {
            try
            {
                IntPtr handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                if (handle != IntPtr.Zero)
                {
                    System.Drawing.Rectangle area = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
                    DpiScale dpi = VisualTreeHelper.GetDpi(this);
                    return new Rect(
                        area.Left / dpi.DpiScaleX,
                        area.Top / dpi.DpiScaleY,
                        area.Width / dpi.DpiScaleX,
                        area.Height / dpi.DpiScaleY);
                }
            }
            catch
            {
            }

            return SystemParameters.WorkArea;
        }

        private void MinButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void MaxButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleMaximize();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            if (_trayIcon == null)
            {
                ExitApplication();
                return;
            }

            HideToTray();
        }

        private void FunctionButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string action)
            {
                return;
            }

            switch (action)
            {
                case "1":
                    ShowHelp();
                    break;
                case "2":
                    RenameCurrent();
                    break;
                case "3":
                    ViewCurrent();
                    break;
                case "4":
                    EditCurrent();
                    break;
                case "5":
                    CopyOrMove(move: false);
                    break;
                case "6":
                    CopyOrMove(move: true);
                    break;
                case "7":
                    MakeDirectory();
                    break;
                case "8":
                    DeleteCurrent();
                    break;
                case "9":
                    SwapPanes();
                    break;
                case "10":
                    ExitApplication();
                    break;
            }
        }

        private void Pane_ActionRequested(object? sender, PaneAction action)
        {
            if (ReferenceEquals(sender, LeftPane))
            {
                SetActivePane(true);
            }
            else if (ReferenceEquals(sender, RightPane))
            {
                SetActivePane(false);
            }

            switch (action)
            {
                case PaneAction.Open:
                    ActivateCurrent();
                    break;
                case PaneAction.View:
                    ViewCurrent();
                    break;
                case PaneAction.Edit:
                    EditCurrent();
                    break;
                case PaneAction.OpenContaining:
                    OpenContainingInExplorer();
                    break;
                case PaneAction.OpenExplorer:
                    OpenDirectoryInExplorer();
                    break;
                case PaneAction.OpenTerminal:
                    OpenTerminalHere();
                    break;
                case PaneAction.CopyPath:
                    CopyCurrentPath();
                    break;
                case PaneAction.Rename:
                    RenameCurrent();
                    break;
                case PaneAction.Delete:
                    DeleteCurrent();
                    break;
                case PaneAction.NewFolder:
                    MakeDirectory();
                    break;
                case PaneAction.Properties:
                    ShowProperties();
                    break;
            }

            ActivePaneControl.FocusList();
        }

        private void OpenContainingInExplorer()
        {
            PaneState state = ActiveState;
            FileEntry? entry = state.Current;
            if (string.IsNullOrEmpty(state.Path))
            {
                return;
            }

            try
            {
                if (entry != null && !entry.IsParent && (File.Exists(entry.FullPath) || Directory.Exists(entry.FullPath)))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"/select,\"{entry.FullPath}\"",
                        UseShellExecute = true
                    });
                }
                else
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"\"{state.Path}\"",
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "OPEN IN EXPLORER", ex.Message);
            }
        }

        private void OpenDirectoryInExplorer()
        {
            string path = ActiveState.Path;
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{path}\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "OPEN IN EXPLORER", ex.Message);
            }
        }

        private void OpenTerminalHere()
        {
            string path = ActiveState.Path;
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "wt.exe",
                    Arguments = $"-d \"{path}\"",
                    UseShellExecute = true
                });
                return;
            }
            catch
            {
            }

            try
            {
                string escaped = path.Replace("'", "''");
                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoExit -Command \"Set-Location -LiteralPath '{escaped}'\"",
                    WorkingDirectory = path,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "OPEN TERMINAL", ex.Message);
            }
        }

        private void CopyCurrentPath()
        {
            PaneState state = ActiveState;
            FileEntry? entry = state.Current;
            if (entry == null)
            {
                return;
            }

            string text = entry.IsParent ? state.Path : entry.FullPath;
            try
            {
                Clipboard.SetText(text);
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "COPY PATH", ex.Message);
            }
        }

        private void ShowProperties()
        {
            PaneState state = ActiveState;
            FileEntry? entry = state.Current;
            if (entry == null)
            {
                return;
            }

            string path = entry.IsParent ? state.Path : entry.FullPath;
            try
            {
                bool isDirectory = Directory.Exists(path);
                string type = isDirectory ? "Folder" : "File";
                string size;
                if (isDirectory)
                {
                    size = "<DIR>";
                }
                else
                {
                    long length = new FileInfo(path).Length;
                    size = $"{length:N0} bytes ({FileEntry.FormatSize(length)})";
                }

                DateTime created = isDirectory ? Directory.GetCreationTime(path) : File.GetCreationTime(path);
                DateTime modified = isDirectory ? Directory.GetLastWriteTime(path) : File.GetLastWriteTime(path);
                DateTime accessed = isDirectory ? Directory.GetLastAccessTime(path) : File.GetLastAccessTime(path);
                FileAttributes attributes = File.GetAttributes(path);

                string message =
                    $"Name:        {System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path))}\n" +
                    $"Path:        {path}\n" +
                    $"Type:        {type}\n" +
                    $"Size:        {size}\n" +
                    $"Created:     {created:yyyy-MM-dd HH:mm:ss}\n" +
                    $"Modified:    {modified:yyyy-MM-dd HH:mm:ss}\n" +
                    $"Accessed:    {accessed:yyyy-MM-dd HH:mm:ss}\n" +
                    $"Attributes:  {FormatAttributes(attributes)}";

                BiosDialogs.Info(this, "PROPERTIES", message);
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "PROPERTIES", ex.Message);
            }
        }

        private static string FormatAttributes(FileAttributes attributes)
        {
            var parts = new List<string>();
            if ((attributes & FileAttributes.Directory) != 0)
            {
                parts.Add("DIR");
            }

            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                parts.Add("R");
            }

            if ((attributes & FileAttributes.Hidden) != 0)
            {
                parts.Add("H");
            }

            if ((attributes & FileAttributes.System) != 0)
            {
                parts.Add("S");
            }

            if ((attributes & FileAttributes.Archive) != 0 && (attributes & FileAttributes.Directory) == 0)
            {
                parts.Add("A");
            }

            return parts.Count == 0 ? "-" : string.Join(" ", parts);
        }

        private void ShowHelp()
        {
            string help =
                "SPACE COMMANDER  -  KEYBOARD REFERENCE\n" +
                "======================================\n\n" +
                "NAVIGATION\n" +
                "  Tab .............. Switch active pane (Left / Right)\n" +
                "  Up / Down ........ Move cursor one row\n" +
                "  PageUp / PageDown  Move one screen\n" +
                "  Home / End ....... First / last item\n" +
                "  Enter ............ Open folder, or run/open file\n" +
                "  Backspace ........ Go to parent folder\n" +
                "  Alt+Left / Alt+Right  Back / Forward folder history\n" +
                "  Ctrl+G ........... Go to folder path\n" +
                "  Type letters ..... Jump to next matching name\n" +
                "  Esc .............. Clear type-ahead\n" +
                "  Shift+F10 / Menu key  Open right-click context menu\n\n" +
                "SELECTION\n" +
                "  Insert or Space .. Mark item and move down\n" +
                "  Marked items are the source for Copy / Move / Delete.\n" +
                "  With nothing marked, the highlighted item is used.\n\n" +
                "PANES\n" +
                "  Alt+F1 ........... Drive / quick-jump for LEFT pane\n" +
                "  Alt+F2 ........... Drive / quick-jump for RIGHT pane\n" +
                "  Ctrl+R ........... Refresh active pane\n" +
                "  F9 ............... Swap pane directories\n\n" +
                "SETTINGS & TRAY\n" +
                "  " + FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey).PadRight(18) +
                " Global show / hide Space Commander\n" +
                "  F12 or SETTINGS .. Open / close settings\n" +
                "  Ctrl+T ........... Cycle theme: Dark, Dark Blue, BIOS Blue, Light\n" +
                "  Close (X) ........ Hide to system tray; F10 or tray Exit quits\n" +
                "  Themes: Dark, Dark Blue, BIOS Blue, Light\n\n" +
                "CONTEXT MENU\n" +
                "  Right-click a row for Open, View, Edit, Explorer, Terminal, Copy path,\n" +
                "  Rename, Delete, New Folder and Properties.\n\n" +
                "FUNCTION KEYS\n" +
                "  F1  Help       F2  Rename    F3  View     F4  Edit\n" +
                "  F5  Copy       F6  Move      F7  MkDir    F8  Delete\n" +
                "  F9  Swap       F10 Quit\n\n" +
                "COLORS\n" +
                "  Primary text = folders     Green = executables\n" +
                "  Magenta = archives         Status color = marked items\n" +
                "  Accent bar = active cursor / active pane";

            BiosDialogs.Help(this, "HELP - KEYBOARD REFERENCE", help);
        }

        private void RenameCurrent()
        {
            PaneState state = ActiveState;
            FileEntry? entry = state.Current;
            if (entry == null || entry.IsParent)
            {
                BiosDialogs.Info(this, "RENAME", "Select a file or folder to rename.");
                return;
            }

            string? input = BiosDialogs.Prompt(this, "RENAME",
                $"Rename:\n{entry.Name}\n\nNew name:", entry.Name, 700);

            if (input == null)
            {
                return;
            }

            string newName = input.Trim();
            string? validation = ValidateName(newName);
            if (validation != null)
            {
                BiosDialogs.Error(this, "RENAME", validation);
                return;
            }

            string directory = Path.GetDirectoryName(entry.FullPath) ?? state.Path;
            string destination = Path.Combine(directory, newName);
            if (string.Equals(entry.FullPath, destination, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (File.Exists(destination) || Directory.Exists(destination))
            {
                BiosDialogs.Error(this, "RENAME", $"An item named \"{newName}\" already exists here.");
                return;
            }

            try
            {
                if (entry.IsDirectory)
                {
                    Directory.Move(entry.FullPath, destination);
                }
                else
                {
                    File.Move(entry.FullPath, destination);
                }
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "RENAME ERROR", $"{entry.Name}\n\n{ex.Message}");
                return;
            }

            if (entry.IsDirectory)
            {
                foreach (PaneState pane in new[] { _left, _right })
                {
                    if (!string.IsNullOrEmpty(pane.Path) && SameDirectory(pane.Path, entry.FullPath))
                    {
                        NavigateTo(pane, destination, selectFirst: true);
                    }
                }
            }

            RefreshAffected(directory, newName);
        }

        private void ViewCurrent()
        {
            PaneState state = ActiveState;
            FileEntry? entry = state.Current;
            if (entry == null || entry.IsParent)
            {
                BiosDialogs.Info(this, "VIEW", "Select a file to view.");
                return;
            }

            if (entry.IsDirectory)
            {
                BiosDialogs.Info(this, "VIEW", "Folders cannot be viewed.\nSelect a file.");
                return;
            }

            var viewer = new ViewWindow(this, entry.FullPath);
            viewer.ShowDialog();
            ActivePaneControl.FocusList();
        }

        private void EditCurrent()
        {
            PaneState state = ActiveState;
            FileEntry? entry = state.Current;
            if (entry == null || entry.IsParent)
            {
                BiosDialogs.Info(this, "EDIT", "Select a file to edit.");
                return;
            }

            if (entry.IsDirectory)
            {
                BiosDialogs.Info(this, "EDIT", "Folders cannot be edited.\nSelect a file.");
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "notepad.exe",
                    Arguments = "\"" + entry.FullPath + "\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "EDIT ERROR", $"{entry.FullPath}\n\n{ex.Message}");
            }
        }

        private void CopyOrMove(bool move)
        {
            PaneState sourceState = ActiveState;
            PaneState destinationState = OtherState;
            string sourceDirectory = sourceState.Path;
            string destinationDirectory = destinationState.Path;

            List<FileEntry> items = sourceState.GetOperableItems();
            if (items.Count == 0)
            {
                BiosDialogs.Info(this, move ? "MOVE" : "COPY",
                    "Select a file or folder (or mark several) first.");
                return;
            }

            if (string.IsNullOrEmpty(sourceDirectory) || string.IsNullOrEmpty(destinationDirectory) ||
                !Directory.Exists(destinationDirectory))
            {
                BiosDialogs.Error(this, move ? "MOVE" : "COPY",
                    "The opposite pane does not contain a valid destination folder.");
                return;
            }

            if (SameDirectory(sourceDirectory, destinationDirectory))
            {
                BiosDialogs.Error(this, move ? "MOVE" : "COPY",
                    "Source and destination are the same directory.");
                return;
            }

            string verb = move ? "Move" : "Copy";
            string past = move ? "moved" : "copied";

            var nameList = new StringBuilder();
            foreach (FileEntry item in items.Take(12))
            {
                nameList.Append("  ").Append(item.Name).Append('\n');
            }

            if (items.Count > 12)
            {
                nameList.Append($"  ... and {items.Count - 12} more\n");
            }

            string message =
                $"{verb} {items.Count} item(s)?\n\n" +
                $"From: {sourceDirectory}\n" +
                $"To:   {destinationDirectory}\n\n" +
                nameList;

            if (!BiosDialogs.Confirm(this, move ? "MOVE" : "COPY", message, false, verb, "Cancel"))
            {
                return;
            }

            var errors = new List<string>();
            int completed = 0;

            foreach (FileEntry item in items)
            {
                if (!File.Exists(item.FullPath) && !Directory.Exists(item.FullPath))
                {
                    errors.Add($"{item.Name}: no longer exists");
                    continue;
                }

                string destination = Path.Combine(destinationDirectory, item.Name);
                if (IsSameOrChild(destination, item.FullPath))
                {
                    errors.Add($"{item.Name}: cannot place a folder inside itself");
                    continue;
                }

                if (File.Exists(destination) || Directory.Exists(destination))
                {
                    bool overwrite = BiosDialogs.Confirm(this, "OVERWRITE",
                        $"Destination already exists:\n\n{destination}\n\nOverwrite this item?",
                        true, "Overwrite", "Skip");

                    if (!overwrite)
                    {
                        continue;
                    }

                    try
                    {
                        DeletePermanent(destination);
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{item.Name}: could not replace destination ({ex.Message})");
                        continue;
                    }
                }

                try
                {
                    if (move)
                    {
                        if (item.IsDirectory)
                        {
                            try
                            {
                                Directory.Move(item.FullPath, destination);
                            }
                            catch (IOException)
                            {
                                CopyDirectory(item.FullPath, destination);
                                Directory.Delete(item.FullPath, true);
                            }
                        }
                        else
                        {
                            File.Move(item.FullPath, destination);
                        }
                    }
                    else
                    {
                        if (item.IsDirectory)
                        {
                            CopyDirectory(item.FullPath, destination);
                        }
                        else
                        {
                            File.Copy(item.FullPath, destination, true);
                        }
                    }

                    completed++;
                }
                catch (Exception ex)
                {
                    errors.Add($"{item.Name}: {ex.Message}");
                }
            }

            RefreshAffected(sourceDirectory);
            RefreshAffected(destinationDirectory);

            if (errors.Count > 0)
            {
                string details = string.Join("\n", errors.Take(10));
                if (errors.Count > 10)
                {
                    details += $"\n... and {errors.Count - 10} more error(s)";
                }

                BiosDialogs.Error(this, move ? "MOVE COMPLETE" : "COPY COMPLETE",
                    $"{completed} item(s) {past}.\n\n{details}");
            }
        }

        private void DeleteCurrent()
        {
            PaneState state = ActiveState;
            List<FileEntry> items = state.GetOperableItems();
            if (items.Count == 0)
            {
                BiosDialogs.Info(this, "DELETE", "Select a file or folder (or mark several) first.");
                return;
            }

            var nameList = new StringBuilder();
            foreach (FileEntry item in items.Take(12))
            {
                nameList.Append("  ").Append(item.Name).Append('\n');
            }

            if (items.Count > 12)
            {
                nameList.Append($"  ... and {items.Count - 12} more\n");
            }

            string message =
                $"Move {items.Count} item(s) to the Recycle Bin?\n\n" +
                nameList +
                "\nItems can be restored from the Windows Recycle Bin.";

            if (!BiosDialogs.Confirm(this, "DELETE", message, true, "Delete", "Cancel"))
            {
                return;
            }

            var errors = new List<string>();
            int completed = 0;

            foreach (FileEntry item in items)
            {
                try
                {
                    if (Directory.Exists(item.FullPath))
                    {
                        FileSystem.DeleteDirectory(item.FullPath,
                            UIOption.OnlyErrorDialogs,
                            RecycleOption.SendToRecycleBin,
                            UICancelOption.DoNothing);
                        completed++;
                    }
                    else if (File.Exists(item.FullPath))
                    {
                        FileSystem.DeleteFile(item.FullPath,
                            UIOption.OnlyErrorDialogs,
                            RecycleOption.SendToRecycleBin,
                            UICancelOption.DoNothing);
                        completed++;
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"{item.Name}: {ex.Message}");
                }
            }

            RefreshAffected(state.Path);

            if (errors.Count > 0)
            {
                string details = string.Join("\n", errors.Take(10));
                if (errors.Count > 10)
                {
                    details += $"\n... and {errors.Count - 10} more error(s)";
                }

                BiosDialogs.Error(this, "DELETE COMPLETE",
                    $"{completed} item(s) sent to the Recycle Bin.\n\n{details}");
            }
        }

        private void MakeDirectory()
        {
            PaneState state = ActiveState;
            if (string.IsNullOrEmpty(state.Path))
            {
                return;
            }

            string? input = BiosDialogs.Prompt(this, "MAKE DIRECTORY",
                $"Create a new folder in:\n{state.Path}\n\nFolder name:", "New Folder", 740);

            if (input == null)
            {
                return;
            }

            string name = input.Trim();
            string? validation = ValidateName(name);
            if (validation != null)
            {
                BiosDialogs.Error(this, "MAKE DIRECTORY", validation);
                return;
            }

            string destination = Path.Combine(state.Path, name);
            if (File.Exists(destination) || Directory.Exists(destination))
            {
                BiosDialogs.Error(this, "MAKE DIRECTORY", $"\"{name}\" already exists here.");
                return;
            }

            try
            {
                Directory.CreateDirectory(destination);
                RefreshAffected(state.Path, name);
                ActivePaneControl.FocusList();
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "MAKE DIRECTORY ERROR", $"{destination}\n\n{ex.Message}");
            }
        }

        private void SwapPanes()
        {
            if (string.IsNullOrEmpty(_left.Path) || string.IsNullOrEmpty(_right.Path))
            {
                return;
            }

            string leftPath = _left.Path;
            string rightPath = _right.Path;
            if (!Directory.Exists(leftPath) || !Directory.Exists(rightPath))
            {
                BiosDialogs.Error(this, "SWAP", "One of the pane folders no longer exists.");
                return;
            }

            try
            {
                _left.Load(rightPath, selectFirst: true);
                _right.Load(leftPath, selectFirst: true);
                _left.RecordHistory(_left.Path);
                _right.RecordHistory(_right.Path);
                LeftPane.SetSelection(_left.ActiveIndex);
                RightPane.SetSelection(_right.ActiveIndex);
                UpdateHeader();
                ActivePaneControl.FocusList();
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "SWAP ERROR", ex.Message);
            }
        }

        private void ShowJump(bool left)
        {
            SetActivePane(left);
            var dialog = new JumpWindow(this,
                left ? "DRIVE / QUICK JUMP  -  LEFT PANE" : "DRIVE / QUICK JUMP  -  RIGHT PANE",
                BuildJumpTargets());

            if (dialog.ShowDialog() == true && !string.IsNullOrEmpty(dialog.SelectedPath))
            {
                NavigateTo(ActiveState, dialog.SelectedPath, selectFirst: true);
            }

            ActivePaneControl.FocusList();
        }

        private List<JumpTarget> BuildJumpTargets()
        {
            var targets = new List<JumpTarget>();

            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady)
                    {
                        continue;
                    }

                    string free = FileEntry.FormatSize(drive.AvailableFreeSpace);
                    string label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                        ? string.Empty
                        : $"  [{drive.VolumeLabel}]";

                    string display = $"{drive.Name,-8} {drive.DriveType,-9} {free,10} free{label}";
                    targets.Add(new JumpTarget(drive.Name, drive.RootDirectory.FullName, display));
                }
                catch
                {
                    // Skip unavailable drives.
                }
            }

            AddSpecialTarget(targets, "Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddSpecialTarget(targets, "Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));

            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(userProfile))
            {
                AddSpecialTarget(targets, "Downloads", Path.Combine(userProfile, "Downloads"));
            }

            return targets;
        }

        private static void AddSpecialTarget(List<JumpTarget> targets, string name, string path)
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
            {
                targets.Add(new JumpTarget(name, path, $"{name,-12} {path}"));
            }
        }

        private void RefreshAffected(string directory, string? selectName = null)
        {
            foreach (PaneState state in new[] { _left, _right })
            {
                if (string.IsNullOrEmpty(state.Path) || !SameDirectory(state.Path, directory))
                {
                    continue;
                }

                string? keep = selectName ?? state.Current?.Name;
                try
                {
                    state.Load(state.Path, keep);
                    PaneFor(state).SetSelection(state.ActiveIndex);
                }
                catch
                {
                    // Ignore refresh failures; the pane keeps its previous listing.
                }
            }

            UpdateHeader();
        }

        private static string? ValidateName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "Name cannot be empty.";
            }

            if (name == "." || name == "..")
            {
                return "That name is reserved.";
            }

            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return "The name contains characters that are not allowed.";
            }

            if (name.EndsWith(" ", StringComparison.Ordinal) || name.EndsWith(".", StringComparison.Ordinal))
            {
                return "The name cannot end with a space or a period.";
            }

            return null;
        }

        private static bool SameDirectory(string first, string second)
        {
            try
            {
                return string.Equals(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)),
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsSameOrChild(string candidate, string parent)
        {
            try
            {
                string normalizedCandidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
                string normalizedParent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));

                if (string.Equals(normalizedCandidate, normalizedParent, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                return normalizedCandidate.StartsWith(
                    normalizedParent + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);

            foreach (string file in Directory.EnumerateFiles(source))
            {
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
            }

            foreach (string directory in Directory.EnumerateDirectories(source))
            {
                CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
            }
        }

        private static void DeletePermanent(string path)
        {
            if (Directory.Exists(path))
            {
                foreach (string file in Directory.EnumerateFiles(path, "*", System.IO.SearchOption.AllDirectories))
                {
                    try
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                    }
                    catch
                    {
                    }
                }

                Directory.Delete(path, true);
            }
            else if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    }
}
