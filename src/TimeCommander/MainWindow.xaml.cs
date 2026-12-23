using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace TimeCommander
{
    public partial class MainWindow : Window
    {
        private const int HotkeyToggleId = 0x5443;
        private const int HotkeyTodayId = 0x5444;
        private const int WmHotkey = 0x0312;
        private const int ModAlt = 0x0001;
        private const int ModControl = 0x0002;
        private const int ModShift = 0x0004;
        private const int ModNoRepeat = 0x4000;
        private const string DefaultHotkeyHint =
            "Click a hotkey button, then press a key combination (Alt/Ctrl/Shift + key, or an F-key). Esc cancels. Delete clears.";

        private static readonly CultureInfo UsCulture = CultureInfo.GetCultureInfo("en-US");

        private readonly AppSettings _settings;
        private AppData _data;
        private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly Dictionary<string, Button> _themeButtons = new();
        private readonly Queue<AlarmNotification> _alarmQueue = new();
        private Forms.NotifyIcon? _trayIcon;
        private HwndSource? _hwndSource;
        private IntPtr _windowHandle;
        private bool _toggleHotkeyRegistered;
        private bool _todayHotkeyRegistered;
        private bool _hotkeyRegistrationFailed;
        private HotkeyTarget _capturingHotkey;
        private bool _alarmShowing;
        private bool _allowExit;
        private bool _trayBalloonShown;
        private bool _isWindowMaximized;
        private bool _convertingOsMaximize;
        private Rect _restoreBounds;
        private DateOnly _lastToday = DateOnly.FromDateTime(DateTime.Today);
        private int _lastUpcomingMinute = -1;
        private DateOnly _lastUpcomingDate = DateOnly.MinValue;
        private string _nextAlarmFullText = "No upcoming alarms or events.";

        private enum HotkeyTarget
        {
            None,
            Toggle,
            Today
        }

        public MainWindow()
        {
            InitializeComponent();

            _settings = SettingsStore.Load();
            _data = DataStore.Load();
            if (_data.Snoozes.RemoveAll(snooze => snooze.Due <= DateTime.Now) > 0)
            {
                DataStore.Save(_data);
            }

            SoundService.VolumePercent = _settings.AlarmVolume;
            SoundService.EnsureAlarmsFolder();

            BuildThemeButtons();
            UpdateSettingsControls();
            UpdateClockDisplay();
            ThemeManager.Changed += ThemeManager_Changed;
            InitializeTray();

            _clockTimer.Tick += ClockTimer_Tick;
            Loaded += MainWindow_Loaded;
            StateChanged += Window_StateChanged;

            if (Application.Current != null)
            {
                Application.Current.SessionEnding += (_, _) => _allowExit = true;
            }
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
            Calendar.FocusCalendar();
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshCalendarEvents();
            RefreshUpcomingList(resetScroll: true);
            UpdateClock();
            UpdateNextAlarmText();
            _clockTimer.Start();

            bool startHidden = Environment.GetCommandLineArgs()
                .Any(arg => arg.Equals("--startup", StringComparison.OrdinalIgnoreCase));

            if (_hotkeyRegistrationFailed)
            {
                ShowTrayBalloon("Hotkey unavailable",
                    "One or more global hotkeys could not be registered. You can change them in Settings (F12).");
            }

            if (startHidden)
            {
                Dispatcher.BeginInvoke(new Action(() => HideToTray(false)));
            }
            else
            {
                Calendar.FocusCalendar();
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

            _clockTimer.Stop();
            SoundService.Stop();
            ThemeManager.Changed -= ThemeManager_Changed;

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

        // ---------------------------------------------------------------------
        // Keyboard / hotkeys
        // ---------------------------------------------------------------------

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;

            if (AppearanceOverlay.Visibility == Visibility.Visible)
            {
                if (_capturingHotkey != HotkeyTarget.None)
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

                return;
            }

            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;

            if (key == Key.F12)
            {
                ShowAppearance();
                e.Handled = true;
                return;
            }

            if (ctrl && key == Key.T)
            {
                ThemeManager.CycleTheme();
                SaveThemeSetting();
                UpdateThemeSelection();
                e.Handled = true;
                return;
            }

            if (key == Key.F1)
            {
                ShowHelp();
                e.Handled = true;
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmHotkey)
            {
                int id = wParam.ToInt32();
                if (id == HotkeyToggleId)
                {
                    ToggleFromHotkey();
                    handled = true;
                }
                else if (id == HotkeyTodayId)
                {
                    ShowTodayFromHotkey();
                    handled = true;
                }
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

        private void ShowTodayFromHotkey()
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground != _windowHandle && IsForegroundFromThisProcess())
            {
                return;
            }

            ShowFromTray();
            Calendar.GoToToday();
            Calendar.FocusCalendar();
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

            if (_settings.TodayHotkeyKey > 0)
            {
                if (IsHotkeyUsable(_settings.TodayHotkeyModifiers, _settings.TodayHotkeyKey))
                {
                    _todayHotkeyRegistered = RegisterHotKey(
                        _windowHandle,
                        HotkeyTodayId,
                        (uint)(_settings.TodayHotkeyModifiers | ModNoRepeat),
                        (uint)_settings.TodayHotkeyKey);
                    allOk &= _todayHotkeyRegistered;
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
            if (_windowHandle != IntPtr.Zero)
            {
                if (_toggleHotkeyRegistered)
                {
                    UnregisterHotKey(_windowHandle, HotkeyToggleId);
                }

                if (_todayHotkeyRegistered)
                {
                    UnregisterHotKey(_windowHandle, HotkeyTodayId);
                }
            }

            _toggleHotkeyRegistered = false;
            _todayHotkeyRegistered = false;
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

        private void ToggleHotkeyButton_Click(object sender, RoutedEventArgs e)
        {
            StartHotkeyCapture(HotkeyTarget.Toggle);
        }

        private void TodayHotkeyButton_Click(object sender, RoutedEventArgs e)
        {
            StartHotkeyCapture(HotkeyTarget.Today);
        }

        private void StartHotkeyCapture(HotkeyTarget target)
        {
            UnregisterConfiguredHotkeys();
            _capturingHotkey = target;
            UpdateSettingsControls();
            HotkeyHintText.Text = target == HotkeyTarget.Toggle
                ? "Press the new SHOW / HIDE key combination. Delete clears it. Esc cancels."
                : "Press the new GO TO TODAY key combination. Delete clears it. Esc cancels.";
            HotkeyHintText.Foreground = ThemeManager.Accent;
        }

        private void CancelHotkeyCapture()
        {
            if (_capturingHotkey == HotkeyTarget.None)
            {
                return;
            }

            _capturingHotkey = HotkeyTarget.None;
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
                if (_capturingHotkey == HotkeyTarget.Toggle)
                {
                    _settings.ToggleHotkeyModifiers = 0;
                    _settings.ToggleHotkeyKey = 0;
                }
                else if (_capturingHotkey == HotkeyTarget.Today)
                {
                    _settings.TodayHotkeyModifiers = 0;
                    _settings.TodayHotkeyKey = 0;
                }

                _capturingHotkey = HotkeyTarget.None;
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

            int oldToggleMods = _settings.ToggleHotkeyModifiers;
            int oldToggleKey = _settings.ToggleHotkeyKey;
            int oldTodayMods = _settings.TodayHotkeyModifiers;
            int oldTodayKey = _settings.TodayHotkeyKey;

            if (_capturingHotkey == HotkeyTarget.Toggle)
            {
                _settings.ToggleHotkeyModifiers = modifierBits;
                _settings.ToggleHotkeyKey = virtualKey;
            }
            else
            {
                _settings.TodayHotkeyModifiers = modifierBits;
                _settings.TodayHotkeyKey = virtualKey;
            }

            _hotkeyRegistrationFailed = !RegisterConfiguredHotkeys();
            if (_hotkeyRegistrationFailed)
            {
                _settings.ToggleHotkeyModifiers = oldToggleMods;
                _settings.ToggleHotkeyKey = oldToggleKey;
                _settings.TodayHotkeyModifiers = oldTodayMods;
                _settings.TodayHotkeyKey = oldTodayKey;
                _hotkeyRegistrationFailed = !RegisterConfiguredHotkeys();
                ShowHotkeyHint("That key combination is already in use by Windows or another app. Try another.", true);
                return;
            }

            _capturingHotkey = HotkeyTarget.None;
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
                HotkeyHintText.Text = "One or more hotkeys could not be registered. Choose a different combination.";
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

        // ---------------------------------------------------------------------
        // Header / window commands
        // ---------------------------------------------------------------------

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

            if (WindowState != WindowState.Normal)
            {
                WindowState = WindowState.Normal;
            }

            _restoreBounds = new Rect(Left, Top, ActualWidth, ActualHeight);
            Rect workArea = GetWorkAreaInDips();
            Left = workArea.Left;
            Top = workArea.Top;
            Width = workArea.Width;
            Height = workArea.Height;
            _isWindowMaximized = true;
        }

        private void Window_StateChanged(object? sender, EventArgs e)
        {
            if (WindowState != WindowState.Maximized || _convertingOsMaximize)
            {
                return;
            }

            _convertingOsMaximize = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _convertingOsMaximize = false;
                if (WindowState != WindowState.Maximized)
                {
                    return;
                }

                WindowState = WindowState.Normal;
                if (!_isWindowMaximized)
                {
                    ToggleMaximize();
                }
            }), DispatcherPriority.Background);
        }

        private Rect GetWorkAreaInDips()
        {
            try
            {
                IntPtr handle = _windowHandle != IntPtr.Zero
                    ? _windowHandle
                    : new WindowInteropHelper(this).Handle;

                if (handle != IntPtr.Zero)
                {
                    Drawing.Rectangle area = Forms.Screen.FromHandle(handle).WorkingArea;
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
                _allowExit = true;
                Close();
                return;
            }

            HideToTray();
        }

        // ---------------------------------------------------------------------
        // Tray
        // ---------------------------------------------------------------------

        private void InitializeTray()
        {
            try
            {
                Drawing.Icon icon = LoadTrayIcon();
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("Open Time Commander", null, (_, _) => ShowFromTray());
                menu.Items.Add("Show Next Alarm", null, (_, _) => ShowNextAlarmFromTray());
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("Exit", null, (_, _) => ExitApplication());

                _trayIcon = new Forms.NotifyIcon
                {
                    Icon = icon,
                    Text = "Time Commander",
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
                var resource = Application.GetResourceStream(new Uri("pack://application:,,,/TimeCommander.ico"));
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

        private void ShowNextAlarmFromTray()
        {
            ShowFromTray();
            BiosWindow.Info(this, "NEXT ALARM", _nextAlarmFullText);
        }

        private void HideToTray(bool showBalloon = true)
        {
            if (_trayIcon == null)
            {
                _allowExit = true;
                Close();
                return;
            }

            ShowInTaskbar = false;
            Hide();

            if (showBalloon && !_trayBalloonShown)
            {
                _trayBalloonShown = true;
                ShowTrayBalloon("Time Commander", "Time Commander is still running. Your alarms remain active.");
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
                _trayIcon.ShowBalloonTip(3000);
            }
            catch
            {
            }
        }

        private void ExitApplication()
        {
            _allowExit = true;
            _clockTimer.Stop();
            SoundService.Stop();
            Application.Current.Shutdown();
        }

        // ---------------------------------------------------------------------
        // Clock / scheduler
        // ---------------------------------------------------------------------

        private void ClockTimer_Tick(object? sender, EventArgs e)
        {
            DateTime now = DateTime.Now;
            UpdateClock();
            CheckAlarms(now);

            DateOnly today = DateOnly.FromDateTime(now);
            if (today != _lastToday)
            {
                _lastToday = today;
                Calendar.RefreshToday();
            }

            if (now.Minute != _lastUpcomingMinute || today != _lastUpcomingDate)
            {
                RefreshUpcomingList(resetScroll: false);
                UpdateNextAlarmText();
                _lastUpcomingMinute = now.Minute;
                _lastUpcomingDate = today;
            }
        }

        private void UpdateClock()
        {
            DateTime now = DateTime.Now;
            string format;
            if (_settings.Use24Hour)
            {
                format = _settings.ShowSeconds ? "HH:mm:ss" : "HH:mm";
            }
            else
            {
                format = _settings.ShowSeconds ? "h:mm:ss tt" : "h:mm tt";
            }

            TimeText.Text = now.ToString(format, UsCulture);
            DateText.Text = now.ToString("dddd, MMMM d, yyyy", UsCulture);
        }

        private void UpdateClockDisplay()
        {
            Clock.ShowSecondHand = _settings.ShowSecondHand;
            TimeText.Visibility = _settings.ClockView == "analog" ? Visibility.Collapsed : Visibility.Visible;
            Clock.Visibility = _settings.ClockView == "digital" ? Visibility.Collapsed : Visibility.Visible;
        }

        private void CheckAlarms(DateTime now)
        {
            bool changed = false;
            DateOnly today = DateOnly.FromDateTime(now);

            foreach (AlarmEvent entry in _data.AlarmEvents)
            {
                if (!entry.Ring || entry.AllDay || entry.LastFiredDate == today)
                {
                    continue;
                }

                if (!AlarmSchedule.OccursOn(entry, today))
                {
                    continue;
                }

                if (entry.Time.Hour != now.Hour || entry.Time.Minute != now.Minute)
                {
                    continue;
                }

                entry.LastFiredDate = today;
                changed = true;
                _alarmQueue.Enqueue(new AlarmNotification
                {
                    Label = entry.DisplayTitle,
                    Detail = entry.Repeat == RepeatMode.Once
                        ? $"One-time alarm • {entry.DisplayTime}"
                        : $"{entry.ScheduleSummary} • {entry.DisplayTime}",
                    SoundId = entry.SoundId,
                    CustomSoundPath = entry.CustomSoundPath,
                    Kind = entry.Repeat == RepeatMode.Once ? AlarmKind.Event : AlarmKind.Alarm
                });
            }

            for (int i = _data.Snoozes.Count - 1; i >= 0; i--)
            {
                if (_data.Snoozes[i].Due <= now)
                {
                    _alarmQueue.Enqueue(_data.Snoozes[i].ToNotification());
                    _data.Snoozes.RemoveAt(i);
                    changed = true;
                }
            }

            if (changed)
            {
                DataStore.Save(_data);
            }

            ShowNextAlarm();
        }

        private void ShowNextAlarm()
        {
            if (_alarmShowing || _alarmQueue.Count == 0)
            {
                return;
            }

            _alarmShowing = true;
            AlarmNotification notification = _alarmQueue.Dequeue();
            var alarmWindow = new AlarmWindow(notification, _settings.SnoozeMinutes, _settings.AutoStopMinutes);
            alarmWindow.ShowDialog();

            if (alarmWindow.Action == AlarmAction.Snooze)
            {
                _data.Snoozes.Add(new SnoozeRecord
                {
                    Due = DateTime.Now.AddMinutes(_settings.SnoozeMinutes),
                    Label = notification.Label,
                    Detail = notification.Detail,
                    SoundId = notification.SoundId,
                    CustomSoundPath = notification.CustomSoundPath,
                    Kind = notification.Kind
                });
                DataStore.Save(_data);
            }

            _alarmShowing = false;
            RefreshUpcomingList(resetScroll: false);
            UpdateNextAlarmText();
            Dispatcher.BeginInvoke(new Action(ShowNextAlarm), DispatcherPriority.Background);
        }

        private void UpdateNextAlarmText()
        {
            DateTime now = DateTime.Now;
            DateTime? next = null;
            string label = "";

            foreach (AlarmEvent entry in _data.AlarmEvents)
            {
                if (!entry.Ring || entry.AllDay)
                {
                    continue;
                }

                DateTime? candidate = AlarmSchedule.NextOccurrence(entry, now);
                if (candidate == null)
                {
                    continue;
                }

                if (next == null || candidate.Value < next.Value)
                {
                    next = candidate;
                    label = entry.DisplayTitle;
                }
            }

            foreach (SnoozeRecord snooze in _data.Snoozes)
            {
                if (snooze.Due > now && (next == null || snooze.Due < next.Value))
                {
                    next = snooze.Due;
                    label = "Snooze: " + snooze.Label;
                }
            }

            if (next == null)
            {
                NextAlarmText.Text = "NO UPCOMING ALARMS";
                _nextAlarmFullText = "No upcoming alarms or events.";
            }
            else
            {
                NextAlarmText.Text = $"NEXT: {next.Value.ToString("ddd h:mm tt", UsCulture)}  {label}";
                _nextAlarmFullText =
                    $"Next alarm/event:\n\n{next.Value.ToString("dddd, MMMM d, yyyy  h:mm tt", UsCulture)}\n{label}";
            }

            if (_trayIcon != null)
            {
                string tooltip = next == null
                    ? "Time Commander - No upcoming alarms"
                    : $"Time Commander - Next: {next.Value.ToString("ddd h:mm tt", UsCulture)} {label}";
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

        // ---------------------------------------------------------------------
        // Upcoming / calendar / editors
        // ---------------------------------------------------------------------

        private void RefreshAllData(bool resetScroll = true)
        {
            Calendar.SetAlarmEvents(_data.AlarmEvents);
            RefreshUpcomingList(resetScroll);
            UpdateNextAlarmText();
            _lastUpcomingMinute = DateTime.Now.Minute;
            _lastUpcomingDate = DateOnly.FromDateTime(DateTime.Now);
        }

        private void RefreshCalendarEvents()
        {
            Calendar.SetAlarmEvents(_data.AlarmEvents);
        }

        private void RefreshUpcomingList(bool resetScroll)
        {
            double offset = resetScroll ? 0 : UpcomingScroll.VerticalOffset;

            List<(AlarmEvent Entry, DateTime When)> occurrences =
                AlarmSchedule.BuildUpcoming(_data.AlarmEvents, DateTime.Now, 21, 3660);

            var rows = new List<UpcomingOccurrence>(occurrences.Count);
            foreach ((AlarmEvent entry, DateTime when) in occurrences)
            {
                string whenText = entry.AllDay
                    ? when.ToString("ddd M/d/yyyy", UsCulture) + "  ALL DAY"
                    : when.ToString("ddd M/d/yyyy  h:mm tt", UsCulture);
                string category = entry.Category == EventCategory.General
                    ? ""
                    : $"[{entry.Category}] ";
                string muteText = entry.AllDay ? "EVENT" : (entry.Ring ? "MUTE" : "UNMUTE");

                rows.Add(new UpcomingOccurrence
                {
                    EventId = entry.Id,
                    WhenText = whenText,
                    Title = entry.DisplayTitle,
                    MetaText = $"{category}{entry.ScheduleSummary}  •  {entry.StatusText}",
                    MuteText = muteText,
                    CategoryBrush = ThemeManager.GetCategoryBrush(entry.Category),
                    IsMuted = !entry.Ring,
                    CanMute = !entry.AllDay
                });
            }

            UpcomingItems.ItemsSource = null;
            UpcomingItems.ItemsSource = rows;
            UpcomingEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (resetScroll)
            {
                UpcomingScroll.ScrollToTop();
            }
            else
            {
                UpcomingScroll.ScrollToVerticalOffset(offset);
            }
        }

        private AlarmEvent? FindEvent(Guid id)
        {
            return _data.AlarmEvents.FirstOrDefault(item => item.Id == id);
        }

        private void AddAlarm_Click(object sender, RoutedEventArgs e)
        {
            DateTime nextHour = DateTime.Now.AddHours(1);
            var entry = new AlarmEvent
            {
                Title = "Alarm",
                Date = DateOnly.FromDateTime(DateTime.Today),
                Time = new TimeOnly(nextHour.Hour, 0),
                AllDay = false,
                Category = EventCategory.General,
                Repeat = RepeatMode.Weekly,
                Interval = 1,
                Days = WeekdayFlags.All,
                EndDate = null,
                Ring = true,
                SoundId = SoundCatalog.DefaultId
            };

            AlarmEventEditorDialog.Show(this, _data, entry, isNew: true);
            RefreshAllData();
        }

        private void EditUpcoming_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: UpcomingOccurrence row })
            {
                AlarmEvent? entry = FindEvent(row.EventId);
                if (entry == null)
                {
                    return;
                }

                AlarmEventEditorDialog.Show(this, _data, entry, isNew: false);
                RefreshAllData();
            }
        }

        private void MuteUpcoming_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: UpcomingOccurrence row })
            {
                AlarmEvent? entry = FindEvent(row.EventId);
                if (entry == null || entry.AllDay)
                {
                    return;
                }

                entry.Ring = !entry.Ring;
                DataStore.Save(_data);
                RefreshAllData(resetScroll: false);
                UpdateNextAlarmText();
            }
        }

        private void Calendar_DayActivated(object? sender, DateOnly date)
        {
            bool changed = DayEventsWindow.Show(this, _data, date);
            if (changed)
            {
                RefreshAllData(resetScroll: true);
            }

            Calendar.FocusCalendar();
        }

        private void Calendar_GoToDateRequested(object? sender, EventArgs e)
        {
            string? input = BiosWindow.Prompt(
                this,
                "GO TO DATE",
                "Enter a date (MM/DD/YYYY):",
                DateTimeParsing.FormatDate(Calendar.SelectedDate),
                520);

            if (input == null)
            {
                Calendar.FocusCalendar();
                return;
            }

            if (!DateTimeParsing.TryParseDate(input, out DateOnly date))
            {
                BiosWindow.Error(this, "GO TO DATE", "Date must be in MM/DD/YYYY format.");
                Calendar.FocusCalendar();
                return;
            }

            Calendar.GoToDate(date);
            Calendar.FocusCalendar();
        }

        // ---------------------------------------------------------------------
        // Settings & appearance
        // ---------------------------------------------------------------------

        private void BuildThemeButtons()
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

            UpdateThemeSelection();
        }

        private void UpdateThemeSelection()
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

        private void ThemeChoice_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string id })
            {
                ThemeManager.SetTheme(id);
                SaveThemeSetting();
                UpdateThemeSelection();
            }
        }

        private void SaveThemeSetting()
        {
            _settings.ThemeId = ThemeManager.Current.Id;
            SettingsStore.Save(_settings);
        }

        private void ThemeManager_Changed(object? sender, EventArgs e)
        {
            UpdateThemeSelection();
            UpdateSettingsControls();
            Calendar.RefreshTheme();
            RefreshUpcomingList(resetScroll: false);
        }

        private void UpdateSettingsControls()
        {
            ToggleHotkeyButton.Content = _capturingHotkey == HotkeyTarget.Toggle
                ? "PRESS KEYS..."
                : "SHOW / HIDE: " + FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey);
            TodayHotkeyButton.Content = _capturingHotkey == HotkeyTarget.Today
                ? "PRESS KEYS..."
                : "GO TO TODAY: " + FormatHotkey(_settings.TodayHotkeyModifiers, _settings.TodayHotkeyKey);

            SnoozeButton.Content = $"SNOOZE: {_settings.SnoozeMinutes} MIN";
            VolumeButton.Content = $"ALARM VOLUME: {_settings.AlarmVolume}%";
            AutoStopButton.Content = "AUTO-STOP SOUND: " +
                                     (_settings.AutoStopMinutes == 0 ? "NEVER" : _settings.AutoStopMinutes + " MIN");

            TimeFormatButton.Content = "TIME: " + (_settings.Use24Hour ? "24-HOUR" : "12-HOUR");
            ShowSecondsButton.Content = "SECONDS: " + (_settings.ShowSeconds ? "ON" : "OFF");
            SecondHandButton.Content = "SECOND HAND: " + (_settings.ShowSecondHand ? "ON" : "OFF");
            ClockViewButton.Content = "CLOCK VIEW: " + _settings.ClockView.ToUpperInvariant();
            UpdateStartupButton();
        }

        private void SnoozeButton_Click(object sender, RoutedEventArgs e)
        {
            int[] options = { 5, 10, 15, 30 };
            int index = Array.IndexOf(options, _settings.SnoozeMinutes);
            _settings.SnoozeMinutes = options[(index + 1 + options.Length) % options.Length];
            SettingsStore.Save(_settings);
            UpdateSettingsControls();
        }

        private void VolumeButton_Click(object sender, RoutedEventArgs e)
        {
            int[] options = { 25, 50, 75, 100 };
            int index = Array.IndexOf(options, _settings.AlarmVolume);
            _settings.AlarmVolume = options[(index + 1 + options.Length) % options.Length];
            SoundService.VolumePercent = _settings.AlarmVolume;
            SettingsStore.Save(_settings);
            UpdateSettingsControls();
        }

        private void AutoStopButton_Click(object sender, RoutedEventArgs e)
        {
            int[] options = { 1, 2, 5, 0 };
            int index = Array.IndexOf(options, _settings.AutoStopMinutes);
            _settings.AutoStopMinutes = options[(index + 1 + options.Length) % options.Length];
            SettingsStore.Save(_settings);
            UpdateSettingsControls();
        }

        private void TimeFormatButton_Click(object sender, RoutedEventArgs e)
        {
            _settings.Use24Hour = !_settings.Use24Hour;
            SettingsStore.Save(_settings);
            UpdateClock();
            UpdateSettingsControls();
        }

        private void ShowSecondsButton_Click(object sender, RoutedEventArgs e)
        {
            _settings.ShowSeconds = !_settings.ShowSeconds;
            SettingsStore.Save(_settings);
            UpdateClock();
            UpdateSettingsControls();
        }

        private void SecondHandButton_Click(object sender, RoutedEventArgs e)
        {
            _settings.ShowSecondHand = !_settings.ShowSecondHand;
            SettingsStore.Save(_settings);
            UpdateClockDisplay();
            UpdateSettingsControls();
        }

        private void ClockViewButton_Click(object sender, RoutedEventArgs e)
        {
            _settings.ClockView = _settings.ClockView switch
            {
                "both" => "digital",
                "digital" => "analog",
                _ => "both"
            };
            SettingsStore.Save(_settings);
            UpdateClockDisplay();
            UpdateSettingsControls();
        }

        private void UpdateStartupButton()
        {
            bool enabled = StartupManager.IsEnabled();
            StartWithWindowsButton.Content = "START WITH WINDOWS: " + (enabled ? "ON" : "OFF");
        }

        private void StartWithWindowsButton_Click(object sender, RoutedEventArgs e)
        {
            bool enable = !StartupManager.IsEnabled();
            if (!StartupManager.SetEnabled(enable))
            {
                BiosWindow.Error(this, "STARTUP ERROR",
                    "Unable to update the Windows startup entry. Check your permissions and try again.");
                return;
            }

            _settings.StartWithWindows = enable;
            SettingsStore.Save(_settings);
            UpdateStartupButton();
        }

        private void ExportBackupButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export Time Commander Backup",
                Filter = "Time Commander backup (*.json)|*.json|All files (*.*)|*.*",
                FileName = $"TimeCommander-backup-{DateTime.Now:yyyyMMdd-HHmm}.json",
                DefaultExt = ".json"
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            DataStore.Save(_data);
            if (DataStore.ExportBackup(dialog.FileName))
            {
                BiosWindow.Info(this, "EXPORT BACKUP", $"Backup saved:\n{dialog.FileName}");
            }
            else
            {
                BiosWindow.Error(this, "EXPORT ERROR", "Unable to write the backup file.");
            }
        }

        private void ImportBackupButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import Time Commander Backup",
                Filter = "Time Commander backup (*.json)|*.json|All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            bool confirmed = BiosWindow.Confirm(this, "IMPORT BACKUP",
                $"Import this backup?\n\n{dialog.FileName}\n\nThis replaces all current events and alarms.",
                danger: true, okText: "Import", cancelText: "Cancel");
            if (!confirmed)
            {
                return;
            }

            AppData? imported = DataStore.ImportBackup(dialog.FileName);
            if (imported == null)
            {
                BiosWindow.Error(this, "IMPORT ERROR", "The selected file is not a valid Time Commander backup.");
                return;
            }

            imported.Snoozes.RemoveAll(snooze => snooze.Due <= DateTime.Now);
            _data = imported;
            DataStore.Save(_data);
            RefreshAllData(resetScroll: true);
            BiosWindow.Info(this, "IMPORT BACKUP",
                $"Backup imported. {_data.AlarmEvents.Count} event(s)/alarm(s) loaded.");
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
            if (_capturingHotkey != HotkeyTarget.None)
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
            UpdateThemeSelection();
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
            if (_capturingHotkey != HotkeyTarget.None)
            {
                CancelHotkeyCapture();
            }

            AppearanceOverlay.Visibility = Visibility.Collapsed;
            Calendar.FocusCalendar();
        }

        // ---------------------------------------------------------------------
        // Help
        // ---------------------------------------------------------------------

        private void ShowHelp()
        {
            string toggleHotkey = FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey);
            string todayHotkey = FormatHotkey(_settings.TodayHotkeyModifiers, _settings.TodayHotkeyKey);

            string help =
                "TIME COMMANDER  -  KEYBOARD REFERENCE\n" +
                "======================================\n\n" +
                "CALENDAR\n" +
                "  Left / Right ....... Previous / next day\n" +
                "  Up / Down .......... Previous / next week\n" +
                "  PageUp / PageDown .. Previous / next month\n" +
                "  Home / End ......... First / last day of month\n" +
                "  T .................. Jump to today\n" +
                "  G or GO button ..... Go to a specific date\n" +
                "  Enter or Space ..... Open selected day\n" +
                "  Mouse .............. Click a day; double-click to open\n" +
                "  Roman numerals ..... Number of events/alarms that day\n\n" +
                "UPCOMING LIST\n" +
                "  Shows the next 21 occurrences of alarms and events.\n" +
                "  EDIT ............... Change title, date, repeat, end date, sound, ring\n" +
                "  MUTE / UNMUTE ...... Toggle ringing for that entry\n" +
                "  + ADD .............. Create a new alarm/event\n\n" +
                "ALARMS & EVENTS\n" +
                "  One time / Weekly / Monthly / Yearly repeats\n" +
                "  Weekly: choose any weekdays, interval, start date, optional end date\n" +
                "  End date has quick +1WK / +2WK / +3WK / +4WK buttons\n" +
                "  All-day events are calendar entries and never ring\n\n" +
                "APPLICATION\n" +
                "  " + toggleHotkey.PadRight(18) + " Show / hide Time Commander (global)\n" +
                "  " + todayHotkey.PadRight(18) + " Show Time Commander at today\n" +
                "  F12 or SETTINGS .... Settings & appearance\n" +
                "  Ctrl+T ............. Cycle themes\n" +
                "  F1 ................. This help\n" +
                "  Close (X) .......... Hide to system tray; alarms keep running\n" +
                "  Tray menu -> Exit .. Quit Time Commander\n\n" +
                "Custom alarm audio: place .mp3, .wav, .wma, or .m4a files in the Alarms folder next to the exe.";

            var window = new BiosWindow("HELP - TIME COMMANDER", 880) { Owner = this };
            window.AddMessage(help);
            window.AddButton("Close", null, isDefault: true);
            window.ShowDialog();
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
