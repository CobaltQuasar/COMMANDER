using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CalcCommander
{
    public partial class MainWindow : Window
    {
        private const int WmHotkey = 0x0312;
        private const int HotkeyToggleId = 0x4343;

        private readonly AppSettings _settings;
        private readonly List<TapeEntry> _tape = new List<TapeEntry>();
        private readonly DispatcherTimer _deactivateGuard;
        private readonly DispatcherTimer _statusTimer;

        private Forms.NotifyIcon? _trayIcon;
        private HwndSource? _hwndSource;
        private IntPtr _windowHandle;
        private bool _toggleHotkeyRegistered;
        private bool _hotkeyRegistrationFailed;
        private bool _suppressDeactivate;
        private bool _capturingHotkey;
        private bool _modalOpen;
        private bool _exiting;
        private bool _loadingExpression;
        private int _historyIndex = -1;
        private string _currentResultText = string.Empty;

        public MainWindow()
        {
            _settings = SettingsStore.Load();

            InitializeComponent();

            try
            {
                Icon = BitmapFrame.Create(new Uri("pack://application:,,,/CalcCommander.ico", UriKind.Absolute));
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

            if (_settings.PersistTape)
            {
                _tape.AddRange(SettingsStore.LoadTape().Take(SettingsStore.MaxTapeEntries));
            }

            ThemeManager.Changed += ThemeManager_Changed;
            BuildRootContextMenu();
            RenderTape();
            InitializeTray();

            EnsureHandle();
            _windowHandle = new WindowInteropHelper(this).Handle;
            BiosUI.MakeSquareCorners(this);
            _hwndSource = HwndSource.FromHwnd(_windowHandle);
            _hwndSource?.AddHook(WndProc);
            _hotkeyRegistrationFailed = !RegisterConfiguredHotkey();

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
        // Show / hide popup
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
            FocusInput();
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

        private void FocusInput()
        {
            try
            {
                if (SettingsOverlay.Visibility == Visibility.Visible)
                {
                    return;
                }

                ExprBox.Focus();
                Keyboard.Focus(ExprBox);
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
        // Expression input, preview, tape
        // ------------------------------------------------------------------

        private void ExprBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loadingExpression)
            {
                _historyIndex = -1;
            }

            UpdatePreview(silentOnError: true);
        }

        private void UpdatePreview(bool silentOnError)
        {
            string text = ExprBox.Text;
            if (string.IsNullOrWhiteSpace(text))
            {
                PreviewText.Text = string.Empty;
                PreviewText.Foreground = ThemeManager.Accent;
                _currentResultText = string.Empty;
                return;
            }

            EvalResult result = CalculatorEngine.Evaluate(text);
            if (result.Ok)
            {
                _currentResultText = CalculatorEngine.FormatNumber(result.Value);
                PreviewText.Text = "= " + _currentResultText;
                PreviewText.Foreground = ThemeManager.Accent;
            }
            else
            {
                _currentResultText = string.Empty;
                PreviewText.Text = silentOnError ? string.Empty : result.Error;
                PreviewText.Foreground = silentOnError ? ThemeManager.Accent : ThemeManager.Error;
            }
        }

        private void CommitExpression()
        {
            string expression = ExprBox.Text.Trim();
            if (expression.Length == 0)
            {
                return;
            }

            EvalResult result = CalculatorEngine.Evaluate(expression);
            if (!result.Ok)
            {
                _currentResultText = string.Empty;
                PreviewText.Text = result.Error;
                PreviewText.Foreground = ThemeManager.Error;
                return;
            }

            string display = CalculatorEngine.FormatNumber(result.Value);
            _currentResultText = display;
            PreviewText.Text = "= " + display;
            PreviewText.Foreground = ThemeManager.Accent;

            var entry = new TapeEntry { Expression = expression, Result = display };
            _tape.Insert(0, entry);
            while (_tape.Count > SettingsStore.MaxTapeEntries)
            {
                _tape.RemoveAt(_tape.Count - 1);
            }

            SaveTape();
            RenderTape();
            ShowStatus("Added to tape");

            ExprBox.SelectAll();
            FocusInput();
        }

        private void SaveTape()
        {
            if (_settings.PersistTape)
            {
                SettingsStore.SaveTape(_tape);
            }
        }

        private void RenderTape()
        {
            TapePanel.Children.Clear();

            if (_tape.Count == 0)
            {
                TapePanel.Children.Add(new TextBlock
                {
                    Text = "No calculations yet. Type an expression and press Enter.",
                    Foreground = ThemeManager.TextSecondary,
                    FontFamily = BiosUI.Font,
                    FontSize = 12,
                    FontWeight = FontWeights.Normal,
                    Margin = new Thickness(4, 10, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            foreach (TapeEntry entry in _tape)
            {
                TapeEntry captured = entry;
                var row = new Border
                {
                    Background = ThemeManager.TileFill,
                    BorderBrush = ThemeManager.SubtleBorder,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8, 5, 8, 5),
                    Margin = new Thickness(0, 0, 0, 2),
                    Cursor = Cursors.Hand,
                    ToolTip = captured.Expression + " = " + captured.Result,
                    ContextMenu = CreateTapeContextMenu(captured)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var expr = new TextBlock
                {
                    Text = captured.Expression,
                    Foreground = ThemeManager.TextPrimary,
                    FontFamily = BiosUI.Font,
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(expr, 0);
                grid.Children.Add(expr);

                var res = new TextBlock
                {
                    Text = "= " + captured.Result,
                    Foreground = ThemeManager.Accent,
                    FontFamily = BiosUI.Font,
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0, 0, 0)
                };
                Grid.SetColumn(res, 1);
                grid.Children.Add(res);

                row.Child = grid;
                row.MouseLeftButtonDown += (_, e) =>
                {
                    if (e.ChangedButton == MouseButton.Left)
                    {
                        LoadExpression(captured.Expression);
                        e.Handled = true;
                    }
                };
                TapePanel.Children.Add(row);
            }
        }

        private ContextMenu CreateTapeContextMenu(TapeEntry entry)
        {
            var menu = new ContextMenu();
            AddMenuItem(menu, "Reuse expression", () => LoadExpression(entry.Expression));
            AddMenuItem(menu, "Copy result", () => CopyText(entry.Result));
            menu.Items.Add(CreateMenuSeparator());
            AddMenuItem(menu, "Delete entry", () =>
            {
                _tape.Remove(entry);
                SaveTape();
                RenderTape();
            });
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

        private void LoadExpression(string expression)
        {
            _loadingExpression = true;
            try
            {
                ExprBox.Text = expression;
                ExprBox.CaretIndex = expression.Length;
            }
            finally
            {
                _loadingExpression = false;
            }

            UpdatePreview(silentOnError: true);
            _historyIndex = -1;
            FocusInput();
        }

        private void NavigateHistory(int direction)
        {
            if (_tape.Count == 0)
            {
                return;
            }

            if (direction < 0)
            {
                if (_historyIndex < 0)
                {
                    _historyIndex = 0;
                }
                else if (_historyIndex < _tape.Count - 1)
                {
                    _historyIndex++;
                }
                else
                {
                    return;
                }
            }
            else
            {
                if (_historyIndex < 0)
                {
                    return;
                }

                if (_historyIndex == _tape.Count - 1)
                {
                    _historyIndex = -1;
                    _loadingExpression = true;
                    try
                    {
                        ExprBox.Text = string.Empty;
                    }
                    finally
                    {
                        _loadingExpression = false;
                    }

                    UpdatePreview(silentOnError: true);
                    return;
                }

                _historyIndex++;
            }

            string expression = _tape[_historyIndex].Expression;
            _loadingExpression = true;
            try
            {
                ExprBox.Text = expression;
                ExprBox.CaretIndex = expression.Length;
            }
            finally
            {
                _loadingExpression = false;
            }

            UpdatePreview(silentOnError: true);
        }

        private void CopyResult_Click(object sender, RoutedEventArgs e)
        {
            CopyResult();
        }

        private void CopyResult()
        {
            string text = _currentResultText;
            if (string.IsNullOrEmpty(text))
            {
                EvalResult result = CalculatorEngine.Evaluate(ExprBox.Text);
                if (result.Ok)
                {
                    text = CalculatorEngine.FormatNumber(result.Value);
                }
            }

            if (string.IsNullOrEmpty(text))
            {
                ShowStatus("Nothing to copy");
                return;
            }

            if (CopyText(text))
            {
                ShowStatus("Copied " + text);
            }
        }

        private static bool CopyText(string text)
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    Clipboard.SetText(text);
                    return true;
                }
                catch (COMException)
                {
                    System.Threading.Thread.Sleep(25);
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        private void ClearTape_Click(object sender, RoutedEventArgs e)
        {
            ClearTapeWithConfirm();
        }

        private void ClearTapeWithConfirm()
        {
            if (_tape.Count == 0)
            {
                ShowStatus("Tape is already empty");
                return;
            }

            if (!ShowConfirm("CLEAR TAPE", "Clear all tape entries?", "Clear", "Cancel"))
            {
                return;
            }

            _tape.Clear();
            SettingsStore.DeleteTapeFile();
            RenderTape();
            ShowStatus("Tape cleared");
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
                FocusInput();
            }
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

            if (e.Key == Key.Enter)
            {
                if (ExprBox.IsKeyboardFocusWithin)
                {
                    CommitExpression();
                    e.Handled = true;
                }

                return;
            }

            if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (ExprBox.IsKeyboardFocusWithin && ExprBox.SelectionLength > 0)
                {
                    return; // let the text box copy the selected text
                }

                CopyResult();
                e.Handled = true;
                return;
            }

            if (ExprBox.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (e.Key == Key.Up)
                {
                    NavigateHistory(-1);
                    e.Handled = true;
                }
                else if (e.Key == Key.Down)
                {
                    NavigateHistory(1);
                    e.Handled = true;
                }
            }
        }

        private void ShowHelp()
        {
            _modalOpen = true;
            _suppressDeactivate = true;
            try
            {
                string text =
                    "CALC COMMANDER - HELP\n\n" +
                    "Type an expression and press Enter. The result is added to the tape below.\n\n" +
                    "OPERATORS\n" +
                    "  +  -  *  /  ^ (power)  and parentheses. x, X, and the symbols\n" +
                    "  multiplication/division signs are accepted as * and /.\n" +
                    "  Thousands separators (commas) are ignored.\n\n" +
                    "CONSTANTS AND FUNCTIONS\n" +
                    "  pi, e\n" +
                    "  sqrt(x), abs(x), round(x), floor(x), ceil(x)\n" +
                    "  ln(x), log(x) (base 10), sin(x), cos(x), tan(x) (radians)\n\n" +
                    "KEYBOARD\n" +
                    "  Enter     Evaluate the expression and add it to the tape\n" +
                    "  Ctrl+C    Copy the current result (or selected input text)\n" +
                    "  Up / Down Recall previous / next tape expression\n" +
                    "  Esc       Hide Calc Commander\n" +
                    "  F12       Settings (theme, tape history, hotkey, Start with Windows)\n" +
                    "  F1        This help\n\n" +
                    "TAPE\n" +
                    "  Click a tape row to reuse its expression. Right-click a row to reuse,\n" +
                    "  copy the result, or delete the entry. The last 50 entries are kept.\n\n" +
                    "Calc Commander stays hidden in the system tray. Press " +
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
                    FocusInput();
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
            FocusInput();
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

            TapeOptionsPanel.Children.Clear();
            TapeOptionsPanel.Children.Add(MakeOptionButton(
                (_settings.PersistTape ? "> " : "  ") + "PERSIST ON", _settings.PersistTape, () =>
                {
                    _settings.PersistTape = true;
                    SettingsStore.Save(_settings);
                    SaveTape();
                    RebuildSettingsOptions();
                }));
            TapeOptionsPanel.Children.Add(MakeOptionButton(
                (!_settings.PersistTape ? "> " : "  ") + "OFF", !_settings.PersistTape, () =>
                {
                    _settings.PersistTape = false;
                    SettingsStore.Save(_settings);
                    RebuildSettingsOptions();
                }));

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

        private void ThemeManager_Changed(object? sender, EventArgs e)
        {
            RenderTape();
            UpdatePreview(silentOnError: true);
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
            AddMenuItem(menu, "Exit Calc Commander", ExitApplication);
            RootBorder.ContextMenu = menu;
        }

        private void InitializeTray()
        {
            try
            {
                Drawing.Icon icon = LoadTrayIcon();
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("Show Calculator", null, (_, _) => ShowPopup());
                menu.Items.Add("Settings...", null, (_, _) =>
                {
                    ShowPopup();
                    OpenSettings();
                });
                menu.Items.Add("Clear Tape", null, (_, _) =>
                {
                    ShowPopup();
                    ClearTapeWithConfirm();
                });
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("Exit", null, (_, _) => ExitApplication());

                _trayIcon = new Forms.NotifyIcon
                {
                    Icon = icon,
                    Text = "Calc Commander",
                    ContextMenuStrip = menu,
                    Visible = true
                };
                _trayIcon.DoubleClick += (_, _) => ShowPopup();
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
