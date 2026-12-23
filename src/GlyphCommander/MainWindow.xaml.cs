using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace GlyphCommander
{
    public partial class MainWindow : Window
    {
        private const int WmHotkey = 0x0312;
        private const int HotkeyToggleId = 0x4743;
        private const uint ModNoRepeat = 0x4000;
        private const uint ModAlt = 0x0001;
        private const uint ModControl = 0x0002;
        private const uint ModShift = 0x0004;
        private const uint ModWindows = 0x0008;

        private const string FileDialogFilter =
            "All Files (*.*)|*.*|" +
            "Text Files (*.txt;*.md;*.log;*.ini;*.cfg)|*.txt;*.md;*.log;*.ini;*.cfg|" +
            "C / C++ (*.c;*.h;*.cpp;*.hpp)|*.c;*.h;*.cpp;*.cc;*.cxx;*.hpp;*.hxx;*.hh|" +
            "C# (*.cs)|*.cs|" +
            "Java (*.java)|*.java|" +
            "JavaScript / TypeScript (*.js;*.jsx;*.ts;*.tsx)|*.js;*.jsx;*.mjs;*.cjs;*.ts;*.tsx|" +
            "Python (*.py)|*.py;*.pyw|" +
            "Lua (*.lua)|*.lua|" +
            "Go (*.go)|*.go|" +
            "SQL (*.sql)|*.sql|" +
            "Web (*.html;*.css;*.xml;*.json)|*.html;*.htm;*.css;*.xml;*.xaml;*.json;*.svg|" +
            "PowerShell (*.ps1)|*.ps1;*.psm1;*.psd1|" +
            "Windows Batch (*.bat;*.cmd)|*.bat;*.cmd";

        private readonly AppSettings _settings;
        private readonly List<DocumentTab> _tabs = new();
        private DocumentTab? _activeTab;

        private readonly DispatcherTimer _snapshotTimer;
        private readonly DispatcherTimer _diffTimer;
        private readonly DispatcherTimer _toastTimer;
        private readonly DispatcherTimer _titleBlinkTimer;

        private Forms.NotifyIcon? _trayIcon;
        private HwndSource? _hwndSource;
        private IntPtr _windowHandle;
        private bool _toggleHotkeyRegistered;
        private bool _hotkeyRegistrationFailed;

        private bool _suppressTextChanged;
        private bool _diffDirty;
        private DateTime _lastDiffUtc = DateTime.MinValue;

        private string? _lineClipboard;
        private int _nextUntitled = 1;

        private FindReplaceWindow? _findWindow;
        private string _lastSearch = string.Empty;
        private string _lastReplace = string.Empty;

        private bool _isWindowMaximized;
        private Rect _restoreBounds;

        private bool _allowExit;
        private bool _exiting;
        private bool _trayBalloonShown;
        private bool _capturingHotkey;
        private bool _externalCheckInProgress;
        private bool _suppressActivatedCheck = true;

        public MainWindow()
        {
            _settings = SettingsStore.Load();
            LanguageService.Initialize();

            InitializeComponent();

            try
            {
                Icon = BitmapFrame.Create(new Uri("pack://application:,,,/GlyphCommander.ico", UriKind.Absolute));
            }
            catch
            {
            }

            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0),
                ResizeBorderThickness = new Thickness(6),
                CaptionHeight = 0,
                UseAeroCaptionButtons = false
            });

            InitializeEditor();
            BuildFunctionBar();
            BuildEditorContextMenu();

            _snapshotTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _snapshotTimer.Tick += (_, _) => SaveSnapshotsForDirtyTabs();

            _diffTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _diffTimer.Tick += (_, _) => UpdatePendingDiff();

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _toastTimer.Tick += (_, _) =>
            {
                _toastTimer.Stop();
                ToastBorder.Visibility = Visibility.Collapsed;
            };

            _titleBlinkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };

            ThemeManager.Changed += ThemeManager_Changed;
            if (Application.Current != null)
            {
                Application.Current.SessionEnding += App_SessionEnding;
            }
        }

        private void InitializeEditor()
        {
            Editor.Options.EnableHyperlinks = false;
            Editor.Options.EnableEmailHyperlinks = false;
            Editor.Options.HighlightCurrentLine = true;
            Editor.Options.ConvertTabsToSpaces = false;
            Editor.Options.IndentationSize = 4;
            Editor.Options.EnableTextDragDrop = true;
            Editor.Options.AllowScrollBelowDocument = false;
            Editor.WordWrap = false;
            Editor.ShowLineNumbers = true;
            Editor.FontFamily = BiosUI.Font;

            Editor.TextArea.Caret.PositionChanged += (_, _) =>
            {
                if (_activeTab != null)
                {
                    UpdateCaretStatus();
                }
            };

            ApplyEditorTheme();
        }

        private void FocusEditor()
        {
            try
            {
                Editor.TextArea.Focus();
                Keyboard.Focus(Editor.TextArea);
            }
            catch
            {
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    Editor.TextArea.Focus();
                    Keyboard.Focus(Editor.TextArea);
                }
                catch
                {
                }
            }), DispatcherPriority.Input);
        }

        private void ApplyEditorTheme()
        {
            Editor.FontSize = _settings.FontSize;
            Editor.Background = Brushes.Transparent;
            Editor.Foreground = ThemeManager.TextPrimary;
            Editor.LineNumbersForeground = ThemeManager.TextSecondary;
            Editor.TextArea.SelectionBrush = ThemeManager.Accent;
            Editor.TextArea.SelectionForeground = ThemeManager.SelectionText;
            Editor.TextArea.Caret.CaretBrush = ThemeManager.Accent;
            Editor.TextArea.TextView.CurrentLineBackground = ThemeManager.CurrentLine;
        }

        private void BuildFunctionBar()
        {
            string[] labels =
            {
                "1 Help", "2 Save", "3 SaveAs", "4 Open", "5 Find", "6 Replace",
                "7 GoTo", "8 CutLine", "9 PasteLine", "10 NewTab", "11 CloseTab", "12 Settings"
            };

            string[] tooltips =
            {
                "F1 - Help", "F2 - Save", "F3 - Save As", "F4 - Open", "F5 - Find", "F6 - Replace",
                "F7 - Go To Line", "F8 - Cut current line", "F9 - Paste cut line below",
                "F10 - New tab", "F11 - Close tab", "F12 - Settings"
            };

            for (int i = 0; i < labels.Length; i++)
            {
                var button = new Button
                {
                    Content = labels[i],
                    Style = (Style)FindResource("FuncButtonStyle"),
                    Tag = (i + 1).ToString(),
                    ToolTip = tooltips[i],
                    Focusable = false
                };
                button.Click += FunctionButton_Click;
                FunctionBarPanel.Children.Add(button);
            }
        }

        private void BuildEditorContextMenu()
        {
            var menu = new ContextMenu();
            AddMenuItem(menu, "Undo", "Ctrl+Z", () => Editor.Undo());
            AddMenuItem(menu, "Redo", "Ctrl+Y", () => Editor.Redo());
            menu.Items.Add(CreateMenuSeparator());
            AddMenuItem(menu, "Cut", "Ctrl+X", () => Editor.Cut());
            AddMenuItem(menu, "Copy", "Ctrl+C", () => Editor.Copy());
            AddMenuItem(menu, "Paste", "Ctrl+V", () => Editor.Paste());
            AddMenuItem(menu, "Select All", "Ctrl+A", () => Editor.SelectAll());
            menu.Items.Add(CreateMenuSeparator());
            AddMenuItem(menu, "Toggle Line Comment", string.Empty, ToggleLineComment);
            AddMenuItem(menu, "Cut Line", "F8", CutLine);
            AddMenuItem(menu, "Paste Line", "F9", PasteLine);
            menu.Items.Add(CreateMenuSeparator());
            AddMenuItem(menu, "Find...", "F5", () => ShowFindReplace(false));
            AddMenuItem(menu, "Replace...", "F6", () => ShowFindReplace(true));
            AddMenuItem(menu, "Go To Line...", "F7", GoToLine);
            Editor.ContextMenu = menu;
        }

        private Separator CreateMenuSeparator()
        {
            return new Separator { Style = (Style)FindResource("BiosMenuSeparatorStyle") };
        }

        private static void AddMenuItem(ContextMenu menu, string header, string gesture, Action action)
        {
            var item = new MenuItem
            {
                Header = header,
                InputGestureText = gesture
            };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            InitializeTray();

            InitializeTabsAndFiles();

            _snapshotTimer.Start();
            _diffTimer.Start();

            if (_hotkeyRegistrationFailed)
            {
                ShowTrayBalloon("Hotkey unavailable",
                    "Could not register " + FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey) +
                    ". Open Settings (F12) to choose another hotkey.");
            }

            if (!Environment.GetCommandLineArgs().Any(arg =>
                    arg.Equals("--startup", StringComparison.OrdinalIgnoreCase)))
            {
                if (_activeTab != null)
                {
                    FocusEditor();
                }
            }
            else
            {
                Dispatcher.BeginInvoke(new Action(() => HideToTray(false)));
            }

            _suppressActivatedCheck = false;
        }

        private void InitializeTabsAndFiles()
        {
            int recovered = 0;
            foreach (DocumentTab recoveredTab in RecoveryService.LoadRecoveredTabs())
            {
                string snapshot = recoveredTab.Document.Text;
                string baseline = recoveredTab.SavedText;

                bool previous = _suppressTextChanged;
                _suppressTextChanged = true;
                try
                {
                    recoveredTab.Document.Text = baseline;
                    recoveredTab.Document.UndoStack.ClearAll();
                    recoveredTab.Document.UndoStack.MarkAsOriginalFile();
                    recoveredTab.Document.Text = snapshot;
                    recoveredTab.IsModified = true;
                }
                finally
                {
                    _suppressTextChanged = previous;
                }

                AttachTab(recoveredTab);
                recovered++;
            }

            if (recovered > 0)
            {
                SelectTab(_tabs[0]);
                ShowToast("Recovered " + recovered + " unsaved tab" + (recovered == 1 ? string.Empty : "s"));
            }

            var startupPaths = new List<string>();
            foreach (string arg in Environment.GetCommandLineArgs().Skip(1))
            {
                if (string.IsNullOrWhiteSpace(arg) || arg.StartsWith("--", StringComparison.Ordinal))
                {
                    continue;
                }

                startupPaths.Add(arg);
            }

            if (Application.Current is App app)
            {
                startupPaths.AddRange(app.TakePendingOpenPaths());
            }

            if (startupPaths.Count > 0)
            {
                OpenPaths(startupPaths);
            }

            if (_tabs.Count > 0)
            {
                if (_activeTab == null)
                {
                    SelectTab(_tabs[0]);
                }
            }
            else
            {
                NewTab();
            }
        }

        private void AttachTab(DocumentTab tab)
        {
            if (_tabs.Contains(tab))
            {
                return;
            }

            tab.Document.TextChanged += TabDocument_TextChanged;
            _tabs.Add(tab);
        }

        private DocumentTab CreateLoadedTab(string path, DocumentLoadResult result)
        {
            var tab = new DocumentTab
            {
                FilePath = path,
                Encoding = result.Encoding,
                LineEnding = result.LineEnding,
                SavedText = result.Text,
                LastWriteTimeUtc = result.LastWriteTimeUtc,
                LanguageSelection = "auto",
                IsModified = false
            };

            bool previous = _suppressTextChanged;
            _suppressTextChanged = true;
            try
            {
                tab.Document.Text = result.Text;
                tab.Document.UndoStack.ClearAll();
                tab.Document.UndoStack.MarkAsOriginalFile();
            }
            finally
            {
                _suppressTextChanged = previous;
            }

            AttachTab(tab);
            return tab;
        }

        private string NextUntitledName()
        {
            string name;
            do
            {
                name = "Untitled " + _nextUntitled++;
            }
            while (_tabs.Any(tab =>
                tab.FilePath == null &&
                string.Equals(tab.UntitledName, name, StringComparison.OrdinalIgnoreCase)));

            return name;
        }

        private DocumentTab CreateUntitledTab()
        {
            var tab = new DocumentTab
            {
                UntitledName = NextUntitledName(),
                SavedText = string.Empty,
                LanguageSelection = "auto",
                IsModified = false
            };

            bool previous = _suppressTextChanged;
            _suppressTextChanged = true;
            try
            {
                tab.Document.Text = string.Empty;
                tab.Document.UndoStack.ClearAll();
                tab.Document.UndoStack.MarkAsOriginalFile();
            }
            finally
            {
                _suppressTextChanged = previous;
            }

            AttachTab(tab);
            return tab;
        }

        private void NewTab()
        {
            DocumentTab tab = CreateUntitledTab();
            SelectTab(tab);
            FocusEditor();
        }

        private void SaveEditorState(DocumentTab tab)
        {
            try
            {
                tab.CaretOffset = Editor.CaretOffset;
                tab.SelectionStart = Editor.SelectionStart;
                tab.SelectionLength = Editor.SelectionLength;
                tab.VerticalOffset = Editor.VerticalOffset;
                tab.HorizontalOffset = Editor.HorizontalOffset;
            }
            catch
            {
            }
        }

        private void SelectTab(DocumentTab? tab)
        {
            if (tab == null || !_tabs.Contains(tab))
            {
                return;
            }

            if (ReferenceEquals(_activeTab, tab))
            {
                RefreshTabStrip();
                UpdateStatusBar();
                return;
            }

            if (_activeTab != null)
            {
                SaveEditorState(_activeTab);
            }

            _activeTab = tab;
            _diffDirty = false;
            Editor.Document = tab.Document;

            RefreshActiveSyntax();

            int length = tab.Document.TextLength;
            int caret = Math.Clamp(tab.CaretOffset, 0, length);
            if (tab.SelectionLength > 0)
            {
                int start = Math.Clamp(tab.SelectionStart, 0, length);
                int selectionLength = Math.Min(tab.SelectionLength, length - start);
                Editor.Select(start, selectionLength);
            }
            else
            {
                Editor.CaretOffset = caret;
            }

            Editor.ScrollToVerticalOffset(tab.VerticalOffset);
            Editor.ScrollToHorizontalOffset(tab.HorizontalOffset);

            UpdateDiffNow();
            RefreshTabStrip();
            UpdateStatusBar();
        }

        private bool ShouldHighlight(DocumentTab tab)
        {
            return _settings.SyntaxHighlighting &&
                   tab.Document.TextLength <= LanguageService.MaxHighlightLength;
        }

        private void RefreshActiveSyntax()
        {
            if (_activeTab == null)
            {
                return;
            }

            Editor.SyntaxHighlighting = null;
            if (ShouldHighlight(_activeTab))
            {
                Editor.SyntaxHighlighting = LanguageService.GetDefinition(_activeTab.EffectiveLanguageId);
            }
        }

        private void TabDocument_TextChanged(object? sender, EventArgs e)
        {
            if (_suppressTextChanged)
            {
                return;
            }

            DocumentTab? tab = _tabs.FirstOrDefault(t => ReferenceEquals(t.Document, sender));
            if (tab == null)
            {
                return;
            }

            bool modified;
            try
            {
                modified = !tab.Document.UndoStack.IsOriginalFile;
            }
            catch
            {
                modified = true;
            }

            if (modified != tab.IsModified)
            {
                tab.IsModified = modified;
                if (!modified)
                {
                    tab.IsRecovered = false;
                    RecoveryService.DeleteSnapshot(tab.Id);
                }

                RefreshTabStrip();
            }

            if (ReferenceEquals(tab, _activeTab))
            {
                _diffDirty = true;
                UpdateStatusBar();
            }
        }

        private void UpdatePendingDiff()
        {
            if (!_diffDirty || _activeTab == null)
            {
                return;
            }

            if (_activeTab.Document.TextLength > 1_000_000 &&
                (DateTime.UtcNow - _lastDiffUtc).TotalSeconds < 3.0)
            {
                return;
            }

            _diffDirty = false;
            UpdateDiffNow();
        }

        private void UpdateDiffNow()
        {
            if (_activeTab == null)
            {
                return;
            }

            DocumentTab tab = _activeTab;
            var (added, removed) = LineDiff.Compute(tab.SavedText, tab.Document.Text);
            tab.AddedLines = added;
            tab.RemovedLines = removed;
            _lastDiffUtc = DateTime.UtcNow;
            UpdateDiffText();
        }

        private void UpdateDiffText()
        {
            if (_activeTab == null)
            {
                return;
            }

            DiffAddedText.Text = "+" + _activeTab.AddedLines;
            DiffRemovedText.Text = "\u2212" + _activeTab.RemovedLines;
        }

        private void UpdateCaretStatus()
        {
            if (_activeTab == null)
            {
                return;
            }

            int line = 1;
            int column = 1;
            try
            {
                line = Editor.TextArea.Caret.Line;
                column = Editor.TextArea.Caret.Column;
            }
            catch
            {
            }

            CaretText.Text = "Ln " + line + ", Col " + column;
        }

        private void UpdateStatusBar()
        {
            if (_activeTab == null)
            {
                return;
            }

            DocumentTab tab = _activeTab;
            string path = tab.StatusPath;
            if (tab.IsModified)
            {
                path += " *";
            }

            if (tab.IsRecovered)
            {
                path += "  [recovered]";
            }

            StatusPathText.Text = path;
            StatusPathText.ToolTip = tab.StatusPath;
            UpdateCaretStatus();
            LinesText.Text = "Lines: " + tab.Document.LineCount;
            EncodingText.Text = tab.EncodingDisplayName;
            EolText.Text = tab.EolDisplayName;
            UpdateDiffText();
            UpdateLanguageButton();
        }

        private void UpdateLanguageButton()
        {
            if (_activeTab == null)
            {
                return;
            }

            string display = LanguageService.GetDisplayName(_activeTab.EffectiveLanguageId);
            LanguageButton.Content = "LANG: " + display + (_activeTab.HasExplicitLanguage ? " *" : string.Empty);
            LanguageButton.ToolTip = _activeTab.HasExplicitLanguage
                ? "Language: " + display + " (manual). Click to change."
                : "Language: " + display + " (auto-detected). Click to change.";
        }

        private void RefreshTabStrip()
        {
            TabStrip.Children.Clear();
            Border? activeBorder = null;

            foreach (DocumentTab tab in _tabs)
            {
                bool active = ReferenceEquals(tab, _activeTab);

                var border = new Border
                {
                    Background = active ? ThemeManager.Accent : ThemeManager.HeaderButton,
                    BorderBrush = ThemeManager.SubtleBorder,
                    BorderThickness = new Thickness(0, 0, 1, 0),
                    Padding = new Thickness(8, 3, 4, 3),
                    Margin = new Thickness(0, 3, 0, 0),
                    Cursor = Cursors.Hand,
                    Tag = tab,
                    ToolTip = tab.StatusPath,
                    ContextMenu = CreateTabContextMenu(tab)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var title = new TextBlock
                {
                    Text = tab.TabTitle,
                    Foreground = active ? ThemeManager.SelectionText : ThemeManager.TextPrimary,
                    FontFamily = BiosUI.Font,
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 190,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };

                var close = new Button
                {
                    Content = "\u00D7",
                    Style = (Style)FindResource("TabCloseButtonStyle"),
                    Foreground = active ? ThemeManager.SelectionText : ThemeManager.TextSecondary,
                    Tag = tab,
                    VerticalAlignment = VerticalAlignment.Center,
                    Focusable = false
                };
                close.Click += TabCloseButton_Click;

                Grid.SetColumn(title, 0);
                Grid.SetColumn(close, 1);
                grid.Children.Add(title);
                grid.Children.Add(close);

                border.Child = grid;
                border.MouseDown += TabBorder_MouseDown;

                if (active)
                {
                    activeBorder = border;
                }

                TabStrip.Children.Add(border);
            }

            if (activeBorder != null)
            {
                Border toBring = activeBorder;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        toBring.BringIntoView();
                    }
                    catch
                    {
                    }
                }), DispatcherPriority.Background);
            }
        }

        private ContextMenu CreateTabContextMenu(DocumentTab tab)
        {
            var menu = new ContextMenu();
            AddMenuItem(menu, "Save", "F2", () => SaveTab(tab));
            AddMenuItem(menu, "Save As...", "F3", () => SaveTabAs(tab));
            AddMenuItem(menu, "Save All", string.Empty, () => SaveAllDirtyTabs());
            menu.Items.Add(CreateMenuSeparator());
            AddMenuItem(menu, "Close Tab", "F11", () => CloseTabWithPrompt(tab));
            AddMenuItem(menu, "Close Other Tabs", string.Empty, () => CloseOtherTabs(tab));
            AddMenuItem(menu, "Close All Tabs", string.Empty, CloseAllTabs);
            return menu;
        }

        private static bool IsWithinButton(DependencyObject? source)
        {
            while (source != null)
            {
                if (source is Button)
                {
                    return true;
                }

                if (source is Visual || source is System.Windows.Media.Media3D.Visual3D)
                {
                    source = VisualTreeHelper.GetParent(source);
                }
                else
                {
                    source = LogicalTreeHelper.GetParent(source);
                }
            }

            return false;
        }

        private void TabBorder_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not Border border || border.Tag is not DocumentTab tab)
            {
                return;
            }

            if (e.ChangedButton == MouseButton.Middle)
            {
                e.Handled = true;
                CloseTabWithPrompt(tab);
                return;
            }

            if (e.ChangedButton == MouseButton.Left && !IsWithinButton(e.OriginalSource as DependencyObject))
            {
                SelectTab(tab);
                FocusEditor();
            }
        }

        private void TabCloseButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is DocumentTab tab)
            {
                e.Handled = true;
                CloseTabWithPrompt(tab);
            }
        }

        private void TabScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset - e.Delta);
            e.Handled = true;
        }

        private void NewTabButton_Click(object sender, RoutedEventArgs e)
        {
            NewTab();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
            {
                return;
            }

            if (IsWithinButton(e.OriginalSource as DependencyObject))
            {
                return;
            }

            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                return;
            }

            if (_isWindowMaximized)
            {
                RestoreForDrag(e);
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
                RestoreFromMaximize();
                return;
            }

            _restoreBounds = new Rect(Left, Top, ActualWidth, ActualHeight);
            Rect workArea = GetWorkAreaInDips();
            Left = workArea.Left;
            Top = workArea.Top;
            Width = workArea.Width;
            Height = workArea.Height;
            _isWindowMaximized = true;
            MaxButton.Content = "\u25A3";
        }

        private void RestoreFromMaximize()
        {
            if (_restoreBounds.Width >= MinWidth && _restoreBounds.Height >= MinHeight)
            {
                Left = _restoreBounds.Left;
                Top = _restoreBounds.Top;
                Width = _restoreBounds.Width;
                Height = _restoreBounds.Height;
            }

            _isWindowMaximized = false;
            MaxButton.Content = "\u25A1";
        }

        private void RestoreForDrag(MouseButtonEventArgs e)
        {
            if (_restoreBounds.Width < MinWidth || _restoreBounds.Height < MinHeight)
            {
                RestoreFromMaximize();
                return;
            }

            double ratio = ActualWidth > 0 ? e.GetPosition(this).X / ActualWidth : 0.5;
            Drawing.Point cursor = Forms.Cursor.Position;
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            double cursorX = cursor.X / dpi.DpiScaleX;
            double cursorY = cursor.Y / dpi.DpiScaleY;

            Left = cursorX - _restoreBounds.Width * ratio;
            Top = cursorY - 16;
            Width = _restoreBounds.Width;
            Height = _restoreBounds.Height;
            _isWindowMaximized = false;
            MaxButton.Content = "\u25A1";
        }

        private Rect GetWorkAreaInDips()
        {
            try
            {
                IntPtr handle = new WindowInteropHelper(this).Handle;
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

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            OpenSettings();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            HideToTray();
        }

        private void FunctionButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string action)
            {
                PerformAction(action);
            }
        }

        private void PerformAction(string action)
        {
            switch (action)
            {
                case "1":
                    ShowHelp();
                    break;
                case "2":
                    if (_activeTab != null)
                    {
                        SaveTab(_activeTab);
                    }
                    break;
                case "3":
                    if (_activeTab != null)
                    {
                        SaveTabAs(_activeTab);
                    }
                    break;
                case "4":
                    OpenFilesDialog();
                    break;
                case "5":
                    ShowFindReplace(false);
                    break;
                case "6":
                    ShowFindReplace(true);
                    break;
                case "7":
                    GoToLine();
                    break;
                case "8":
                    CutLine();
                    break;
                case "9":
                    PasteLine();
                    break;
                case "10":
                    NewTab();
                    break;
                case "11":
                    if (_activeTab != null)
                    {
                        CloseTabWithPrompt(_activeTab);
                    }
                    break;
                case "12":
                    OpenSettings();
                    break;
            }
        }

        private void ShowHelp()
        {
            string text =
                "GLYPH COMMANDER - HELP\n\n" +
                "FUNCTION KEYS\n" +
                "  F1   Help\n" +
                "  F2   Save\n" +
                "  F3   Save As\n" +
                "  F4   Open files\n" +
                "  F5   Find\n" +
                "  F6   Replace\n" +
                "  F7   Go to line\n" +
                "  F8   Cut current line\n" +
                "  F9   Paste cut line below\n" +
                "  F10  New tab\n" +
                "  F11  Close tab\n" +
                "  F12  Settings\n\n" +
                "EDITING\n" +
                "  Standard Ctrl+C, Ctrl+X, Ctrl+V, Ctrl+Z, Ctrl+Y and Ctrl+A work as usual.\n" +
                "  Right-click the editor for Undo, Redo, Cut, Copy, Paste, Select All,\n" +
                "  Toggle Line Comment, Cut Line, Paste Line, Find, Replace and Go To Line.\n" +
                "  In Find, press Enter for next match and Shift+Enter for previous match.\n" +
                "  The status bar shows +N -M line differences compared with the last save.\n" +
                "  Click LANG in the status bar to override auto-detected syntax language.\n\n" +
                "WINDOW AND TRAY\n" +
                "  X or Alt+F4 hides Glyph Commander to the tray without closing your tabs.\n" +
                "  Alt+G shows or hides the window globally; rebind it in Settings (F12).\n" +
                "  Quit Glyph Commander only from the tray icon menu (Exit).\n\n" +
                "FILES AND RECOVERY\n" +
                "  Files are opened as tabs in this window; up to 10 MB per file.\n" +
                "  Binary files and files over 10 MB are refused.\n" +
                "  Syntax highlighting is disabled for documents larger than 2 MB.\n" +
                "  Unsaved tabs are snapshotted every few seconds in\n" +
                "  %APPDATA%\\GlyphCommander\\recovery and restored after a crash or hard kill.\n\n" +
                "Use Save or Save As before closing a tab to write changes to disk.";

            BiosDialogs.Help(this, "HELP", text);
        }

        private void OpenFilesDialog()
        {
            var dialog = new OpenFileDialog
            {
                Title = "Open Files",
                Multiselect = true,
                Filter = FileDialogFilter,
                CheckFileExists = true
            };

            if (dialog.ShowDialog(this) == true)
            {
                OpenPaths(dialog.FileNames);
            }
        }

        private void OpenPaths(IEnumerable<string> paths)
        {
            bool anyOpened = false;
            DocumentTab? lastOpened = null;

            foreach (string raw in paths)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                string fullPath;
                try
                {
                    fullPath = Path.GetFullPath(raw);
                }
                catch
                {
                    continue;
                }

                DocumentTab? existing = _tabs.FirstOrDefault(tab =>
                {
                    if (string.IsNullOrEmpty(tab.FilePath))
                    {
                        return false;
                    }

                    try
                    {
                        return string.Equals(Path.GetFullPath(tab.FilePath), fullPath, StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                        return false;
                    }
                });

                if (existing != null)
                {
                    SelectTab(existing);
                    try
                    {
                        if (!existing.IsModified && File.Exists(fullPath) &&
                            existing.LastWriteTimeUtc != default &&
                            File.GetLastWriteTimeUtc(fullPath) != existing.LastWriteTimeUtc)
                        {
                            ReloadTabFromDisk(existing);
                        }
                    }
                    catch
                    {
                    }

                    lastOpened = existing;
                    anyOpened = true;
                    continue;
                }

                DocumentLoadResult result = DocumentIO.Load(fullPath);
                if (!result.Success)
                {
                    BiosDialogs.Error(this, "OPEN FAILED", result.Error ?? "Could not open file.");
                    continue;
                }

                DocumentTab tab = CreateLoadedTab(fullPath, result);
                SelectTab(tab);
                lastOpened = tab;
                anyOpened = true;
            }

            if (anyOpened && lastOpened != null)
            {
                SelectTab(lastOpened);
                FocusEditor();
            }
            else if (_tabs.Count == 0)
            {
                NewTab();
            }
        }

        private bool SaveTab(DocumentTab tab)
        {
            if (string.IsNullOrEmpty(tab.FilePath))
            {
                return SaveTabAs(tab);
            }

            string path = tab.FilePath;
            try
            {
                if (File.Exists(path) && tab.LastWriteTimeUtc != default)
                {
                    DateTime current = File.GetLastWriteTimeUtc(path);
                    if (current != tab.LastWriteTimeUtc)
                    {
                        bool overwrite = BiosDialogs.Confirm(
                            this,
                            "FILE CHANGED ON DISK",
                            "This file changed on disk since it was last loaded:\n" + path +
                            "\n\nOverwrite it with your version?",
                            danger: true,
                            okText: "Overwrite",
                            cancelText: "Cancel");
                        if (!overwrite)
                        {
                            return false;
                        }
                    }
                }
            }
            catch
            {
            }

            return WriteTabToPath(tab, path);
        }

        private bool SaveTabAs(DocumentTab tab)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save As",
                Filter = FileDialogFilter,
                FilterIndex = 1,
                AddExtension = true,
                OverwritePrompt = true
            };

            if (!string.IsNullOrEmpty(tab.FilePath))
            {
                try
                {
                    dialog.InitialDirectory = Path.GetDirectoryName(tab.FilePath);
                    dialog.FileName = Path.GetFileName(tab.FilePath);
                    string extension = Path.GetExtension(tab.FilePath);
                    if (!string.IsNullOrEmpty(extension))
                    {
                        dialog.DefaultExt = extension.TrimStart('.');
                    }
                }
                catch
                {
                }
            }
            else
            {
                dialog.FileName = tab.UntitledName + ".txt";
                dialog.DefaultExt = "txt";
            }

            if (dialog.ShowDialog(this) != true)
            {
                return false;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(dialog.FileName);
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "SAVE FAILED", ex.Message);
                return false;
            }

            DocumentTab? conflict = _tabs.FirstOrDefault(other =>
            {
                if (ReferenceEquals(other, tab) || string.IsNullOrEmpty(other.FilePath))
                {
                    return false;
                }

                try
                {
                    return string.Equals(Path.GetFullPath(other.FilePath), fullPath, StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            });

            if (conflict != null)
            {
                BiosDialogs.Error(this, "FILE ALREADY OPEN",
                    "That file is already open in another tab:\n" + fullPath);
                SelectTab(conflict);
                return false;
            }

            return WriteTabToPath(tab, fullPath);
        }

        private bool WriteTabToPath(DocumentTab tab, string path)
        {
            string text = tab.Document.Text;
            try
            {
                DocumentIO.Save(path, text, tab.Encoding);
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "SAVE FAILED", "Could not save file:\n" + ex.Message);
                return false;
            }

            tab.FilePath = path;
            tab.SavedText = text;
            tab.IsModified = false;
            tab.IsRecovered = false;
            tab.AddedLines = 0;
            tab.RemovedLines = 0;
            try
            {
                tab.Document.UndoStack.MarkAsOriginalFile();
            }
            catch
            {
            }

            try
            {
                tab.LastWriteTimeUtc = File.Exists(path)
                    ? File.GetLastWriteTimeUtc(path)
                    : DateTime.UtcNow;
            }
            catch
            {
                tab.LastWriteTimeUtc = DateTime.UtcNow;
            }

            RecoveryService.DeleteSnapshot(tab.Id);

            if (ReferenceEquals(tab, _activeTab))
            {
                _diffDirty = false;
                RefreshActiveSyntax();
                UpdateDiffText();
            }

            RefreshTabStrip();
            UpdateStatusBar();
            ShowToast("Saved " + tab.DisplayName);
            return true;
        }

        private bool SaveAllDirtyTabs()
        {
            foreach (DocumentTab tab in _tabs.Where(t => t.IsModified).ToList())
            {
                if (!SaveTab(tab))
                {
                    return false;
                }
            }

            return true;
        }

        private bool? PromptUnsaved(string title, string message, string saveLabel, string discardLabel)
        {
            var window = new BiosWindow(title, 700) { Owner = this };
            window.AddMessage(message);
            window.AddButton(saveLabel, true, isDefault: true);
            window.AddButton(discardLabel, false);
            window.AddButton("Cancel", null);
            window.ShowDialog();
            return window.Accepted;
        }

        private bool ConfirmCloseTab(DocumentTab tab)
        {
            if (!tab.IsModified)
            {
                RecoveryService.DeleteSnapshot(tab.Id);
                return true;
            }

            bool? choice = PromptUnsaved(
                "UNSAVED CHANGES",
                "Save changes to \"" + tab.DisplayName + "\" before closing?",
                "Save",
                "Discard");

            if (choice == true)
            {
                return SaveTab(tab);
            }

            if (choice == false)
            {
                RecoveryService.DeleteSnapshot(tab.Id);
                return true;
            }

            return false;
        }

        private bool CloseTabWithPrompt(DocumentTab tab)
        {
            if (!_tabs.Contains(tab))
            {
                return false;
            }

            if (!ConfirmCloseTab(tab))
            {
                return false;
            }

            bool wasActive = ReferenceEquals(tab, _activeTab);
            int index = _tabs.IndexOf(tab);

            _tabs.Remove(tab);
            tab.Document.TextChanged -= TabDocument_TextChanged;
            RecoveryService.DeleteSnapshot(tab.Id);

            if (wasActive)
            {
                _activeTab = null;
                if (_tabs.Count == 0)
                {
                    NewTab();
                }
                else
                {
                    int nextIndex = Math.Clamp(index, 0, _tabs.Count - 1);
                    SelectTab(_tabs[nextIndex]);
                    FocusEditor();
                }
            }
            else
            {
                RefreshTabStrip();
                UpdateStatusBar();
            }

            return true;
        }

        private void CloseOtherTabs(DocumentTab keep)
        {
            foreach (DocumentTab tab in _tabs.Where(t => !ReferenceEquals(t, keep)).ToList())
            {
                if (!CloseTabWithPrompt(tab))
                {
                    break;
                }
            }
        }

        private void CloseAllTabs()
        {
            foreach (DocumentTab tab in _tabs.ToList())
            {
                if (!CloseTabWithPrompt(tab))
                {
                    break;
                }
            }
        }

        private void ExitApplication()
        {
            if (_exiting)
            {
                return;
            }

            List<DocumentTab> dirty = _tabs.Where(t => t.IsModified).ToList();
            if (dirty.Count > 0)
            {
                if (!IsVisible || WindowState == WindowState.Minimized)
                {
                    ShowFromTray();
                }

                bool? choice;
                if (dirty.Count == 1)
                {
                    choice = PromptUnsaved(
                        "UNSAVED CHANGES",
                        "Save changes to \"" + dirty[0].DisplayName + "\" before quitting?",
                        "Save",
                        "Discard");
                }
                else
                {
                    choice = PromptUnsaved(
                        "UNSAVED CHANGES",
                        "There are " + dirty.Count + " tabs with unsaved changes.\n\nSave all changes before quitting?",
                        "Save All",
                        "Discard All");
                }

                if (choice == null)
                {
                    return;
                }

                if (choice == true)
                {
                    if (!SaveAllDirtyTabs())
                    {
                        return;
                    }
                }
                else
                {
                    foreach (DocumentTab tab in dirty)
                    {
                        RecoveryService.DeleteSnapshot(tab.Id);
                    }
                }
            }

            _allowExit = true;
            _exiting = true;
            Close();
        }

        private void App_SessionEnding(object sender, SessionEndingCancelEventArgs e)
        {
            if (_allowExit || _exiting)
            {
                return;
            }

            List<DocumentTab> dirty = _tabs.Where(t => t.IsModified).ToList();
            if (dirty.Count == 0)
            {
                _allowExit = true;
                return;
            }

            e.Cancel = true;

            if (!IsVisible || WindowState == WindowState.Minimized)
            {
                ShowFromTray();
            }

            bool? choice;
            if (dirty.Count == 1)
            {
                choice = PromptUnsaved(
                    "UNSAVED CHANGES",
                    "Windows is shutting down. Save changes to \"" + dirty[0].DisplayName + "\" before exiting?",
                    "Save",
                    "Discard");
            }
            else
            {
                choice = PromptUnsaved(
                    "UNSAVED CHANGES",
                    "Windows is shutting down. There are " + dirty.Count +
                    " tabs with unsaved changes.\n\nSave all changes before exiting?",
                    "Save All",
                    "Discard All");
            }

            if (choice == null)
            {
                return;
            }

            if (choice == true)
            {
                if (!SaveAllDirtyTabs())
                {
                    return;
                }
            }
            else
            {
                foreach (DocumentTab tab in dirty)
                {
                    RecoveryService.DeleteSnapshot(tab.Id);
                }
            }

            _allowExit = true;
            _exiting = true;
            Close();
        }

        private void SaveSnapshotsForDirtyTabs()
        {
            foreach (DocumentTab tab in _tabs.ToList())
            {
                if (tab.IsModified)
                {
                    RecoveryService.SaveSnapshot(tab);
                }
            }
        }

        private void HideToTray(bool showBalloon = true)
        {
            if (_trayIcon == null)
            {
                _allowExit = true;
                Close();
                return;
            }

            if (_capturingHotkey)
            {
                _capturingHotkey = false;
                UpdateHotkeyUi();
            }

            SettingsOverlay.Visibility = Visibility.Collapsed;
            CloseFindWindow();
            SaveSnapshotsForDirtyTabs();
            ShowInTaskbar = false;
            Hide();

            if (showBalloon && !_trayBalloonShown)
            {
                _trayBalloonShown = true;
                ShowTrayBalloon("Glyph Commander",
                    "Glyph Commander is still running in the tray. Press " +
                    FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey) +
                    " to show or hide. Use the tray menu to exit.");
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
            if (_activeTab != null)
            {
                FocusEditor();
            }
        }

        private void ToggleFromHotkey()
        {
            if (_exiting || _allowExit)
            {
                return;
            }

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

        public void HandleExternalOpen(List<string> paths)
        {
            if (paths == null || paths.Count == 0)
            {
                ShowFromTray();
                return;
            }

            ShowFromTray();
            OpenPaths(paths);
        }

        private void InitializeTray()
        {
            try
            {
                Drawing.Icon icon = LoadTrayIcon();
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("Show Glyph Commander", null, (_, _) => ShowFromTray());
                menu.Items.Add("New Tab", null, (_, _) =>
                {
                    ShowFromTray();
                    NewTab();
                });
                menu.Items.Add("Open...", null, (_, _) =>
                {
                    ShowFromTray();
                    OpenFilesDialog();
                });
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("Save All", null, (_, _) =>
                {
                    ShowFromTray();
                    SaveAllDirtyTabs();
                });
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("Exit", null, (_, _) => ExitApplication());

                _trayIcon = new Forms.NotifyIcon
                {
                    Icon = icon,
                    Text = "Glyph Commander",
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

        private void Window_SourceInitialized(object? sender, EventArgs e)
        {
            BiosUI.MakeSquareCorners(this);
            _windowHandle = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(_windowHandle);
            _hwndSource?.AddHook(WndProc);
            _hotkeyRegistrationFailed = !RegisterConfiguredHotkeys();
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

        private bool RegisterConfiguredHotkeys()
        {
            if (_windowHandle == IntPtr.Zero)
            {
                return false;
            }

            UnregisterCurrentHotkey();
            _toggleHotkeyRegistered = RegisterHotKey(
                _windowHandle,
                HotkeyToggleId,
                (uint)(_settings.ToggleHotkeyModifiers | ModNoRepeat),
                (uint)_settings.ToggleHotkeyKey);
            return _toggleHotkeyRegistered;
        }

        private void UnregisterCurrentHotkey()
        {
            if (_toggleHotkeyRegistered && _windowHandle != IntPtr.Zero)
            {
                UnregisterHotKey(_windowHandle, HotkeyToggleId);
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

        private static bool IsModifierKey(Key key)
        {
            return key is Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or
                Key.LeftCtrl or Key.RightCtrl or Key.LWin or Key.RWin or Key.System;
        }

        private static bool IsReservedHotkey(uint modifiers, int vk)
        {
            const uint alt = ModAlt;
            const uint shift = ModShift;
            if ((modifiers & alt) != 0)
            {
                if (vk == 0x73 || vk == 0x09 || vk == 0x1B || vk == 0x20)
                {
                    return true; // Alt+F4, Alt+Tab, Alt+Esc, Alt+Space
                }
            }

            if ((modifiers & shift) != 0 && vk == 0x79)
            {
                return true; // Shift+F10
            }

            return false;
        }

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

            if (Keyboard.Modifiers != ModifierKeys.None)
            {
                return;
            }

            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            string? action = key switch
            {
                Key.F1 => "1",
                Key.F2 => "2",
                Key.F3 => "3",
                Key.F4 => "4",
                Key.F5 => "5",
                Key.F6 => "6",
                Key.F7 => "7",
                Key.F8 => "8",
                Key.F9 => "9",
                Key.F10 => "10",
                Key.F11 => "11",
                Key.F12 => "12",
                _ => null
            };

            if (action != null)
            {
                e.Handled = true;
                PerformAction(action);
            }
        }

        private void HandleHotkeyCaptureKey(KeyEventArgs e)
        {
            e.Handled = true;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            ModifierKeys wpfModifiers = Keyboard.Modifiers;

            if (key == Key.Escape && wpfModifiers == ModifierKeys.None)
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

            if ((wpfModifiers & (ModifierKeys.Control | ModifierKeys.Windows)) != 0)
            {
                HotkeyStatusText.Text = "Ctrl and Windows keys are not allowed. Use Alt and/or Shift.";
                return;
            }

            uint mods = 0;
            if ((wpfModifiers & ModifierKeys.Alt) != 0)
            {
                mods |= ModAlt;
            }

            if ((wpfModifiers & ModifierKeys.Shift) != 0)
            {
                mods |= ModShift;
            }

            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk <= 0)
            {
                HotkeyStatusText.Text = "That key cannot be used. Try a letter, digit, or F-key.";
                return;
            }

            if (mods == 0)
            {
                HotkeyStatusText.Text = "Include Alt or Shift (F-keys alone are reserved for the editor shortcuts).";
                return;
            }

            if (IsReservedHotkey(mods, vk))
            {
                HotkeyStatusText.Text = "That combination is reserved by Windows. Try another.";
                return;
            }

            TryApplyHotkey((int)mods, vk);
        }

        private void TryApplyHotkey(int modifiers, int virtualKey)
        {
            int oldModifiers = _settings.ToggleHotkeyModifiers;
            int oldKey = _settings.ToggleHotkeyKey;

            UnregisterCurrentHotkey();
            _settings.ToggleHotkeyModifiers = modifiers;
            _settings.ToggleHotkeyKey = virtualKey;
            bool ok = RegisterConfiguredHotkeys();
            if (!ok)
            {
                _settings.ToggleHotkeyModifiers = oldModifiers;
                _settings.ToggleHotkeyKey = oldKey;
                RegisterConfiguredHotkeys();
                _capturingHotkey = false;
                UpdateHotkeyUi();
                HotkeyStatusText.Text = "That hotkey is already in use. Keeping " +
                    FormatHotkey(oldModifiers, oldKey) + ".";
                return;
            }

            SettingsStore.Save(_settings);
            _capturingHotkey = false;
            UpdateHotkeyUi();
            HotkeyStatusText.Text = "Global hotkey set to " +
                FormatHotkey(modifiers, virtualKey) + ".";
        }

        private void UpdateHotkeyUi()
        {
            if (_capturingHotkey)
            {
                HotkeyButton.Content = "PRESS KEYS... (ESC CANCELS)";
            }
            else
            {
                HotkeyButton.Content = "REBIND HOTKEY  [" +
                    FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey) + "]";
            }
        }

        private void OpenSettings()
        {
            CloseFindWindow();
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
            FocusEditor();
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
                    (active ? "> " : "  ") + p.DisplayName,
                    active,
                    () =>
                    {
                        ThemeManager.SetTheme(p.Id);
                        _settings.ThemeId = p.Id;
                        SettingsStore.Save(_settings);
                        RebuildSettingsOptions();
                    }));
            }

            OpacityOptionsPanel.Children.Clear();
            for (int step = 0; step < ThemeManager.OpacitySteps.Length; step++)
            {
                int s = step;
                bool active = _settings.OpacityStep == s;
                string label = (s * 20) + "%" + (s == 4 ? "  (default)" : string.Empty);
                OpacityOptionsPanel.Children.Add(MakeOptionButton(
                    (active ? "> " : "  ") + label,
                    active,
                    () =>
                    {
                        ThemeManager.SetOpacityStep(s);
                        _settings.OpacityStep = s;
                        SettingsStore.Save(_settings);
                        RebuildSettingsOptions();
                    }));
            }

            SyntaxOptionsPanel.Children.Clear();
            SyntaxOptionsPanel.Children.Add(MakeOptionButton(
                (_settings.SyntaxHighlighting ? "> " : "  ") + "ON",
                _settings.SyntaxHighlighting,
                () =>
                {
                    _settings.SyntaxHighlighting = true;
                    SettingsStore.Save(_settings);
                    RefreshActiveSyntax();
                    RebuildSettingsOptions();
                }));
            SyntaxOptionsPanel.Children.Add(MakeOptionButton(
                (!_settings.SyntaxHighlighting ? "> " : "  ") + "OFF",
                !_settings.SyntaxHighlighting,
                () =>
                {
                    _settings.SyntaxHighlighting = false;
                    SettingsStore.Save(_settings);
                    RefreshActiveSyntax();
                    RebuildSettingsOptions();
                }));

            FontSizeOptionsPanel.Children.Clear();
            int[] fontSizes = { 12, 14, 16, 18, 20, 24 };
            foreach (int size in fontSizes)
            {
                int s = size;
                bool active = _settings.FontSize == s;
                FontSizeOptionsPanel.Children.Add(MakeOptionButton(
                    (active ? "> " : "  ") + s.ToString(),
                    active,
                    () =>
                    {
                        _settings.FontSize = s;
                        Editor.FontSize = s;
                        SettingsStore.Save(_settings);
                        RebuildSettingsOptions();
                    }));
            }

            StartupOptionsPanel.Children.Clear();
            bool startupOn = StartupManager.IsEnabled();
            StartupOptionsPanel.Children.Add(MakeOptionButton(
                (startupOn ? "> " : "  ") + "ON",
                startupOn,
                () =>
                {
                    if (!StartupManager.SetEnabled(true))
                    {
                        BiosDialogs.Error(this, "STARTUP ERROR",
                            "Unable to update the Windows startup entry. Check your permissions and try again.");
                        return;
                    }

                    _settings.StartWithWindows = true;
                    SettingsStore.Save(_settings);
                    RebuildSettingsOptions();
                }));
            StartupOptionsPanel.Children.Add(MakeOptionButton(
                (!startupOn ? "> " : "  ") + "OFF",
                !startupOn,
                () =>
                {
                    if (!StartupManager.SetEnabled(false))
                    {
                        BiosDialogs.Error(this, "STARTUP ERROR",
                            "Unable to update the Windows startup entry. Check your permissions and try again.");
                        return;
                    }

                    _settings.StartWithWindows = false;
                    SettingsStore.Save(_settings);
                    RebuildSettingsOptions();
                }));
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
            LanguageService.ApplyTheme();
            ApplyEditorTheme();
            RefreshActiveSyntax();
            RefreshTabStrip();
            UpdateStatusBar();

            if (SettingsOverlay.Visibility == Visibility.Visible)
            {
                RebuildSettingsOptions();
            }

            CloseFindWindow();
        }

        private void LanguageButton_Click(object sender, RoutedEventArgs e)
        {
            if (_activeTab == null)
            {
                return;
            }

            DocumentTab tab = _activeTab;
            var menu = new ContextMenu
            {
                PlacementTarget = LanguageButton,
                Placement = PlacementMode.Top
            };

            string detected = LanguageService.GetDisplayName(LanguageService.DetectLanguageId(tab.FilePath));
            bool auto = !tab.HasExplicitLanguage;
            AddMenuItem(menu, (auto ? "> " : "  ") + "Auto (" + detected + ")", string.Empty, () =>
            {
                tab.LanguageSelection = "auto";
                ApplyLanguageChange(tab);
            });

            menu.Items.Add(CreateMenuSeparator());

            foreach (LanguageDefinition language in LanguageService.Languages)
            {
                LanguageDefinition lang = language;
                bool selected = tab.HasExplicitLanguage &&
                    string.Equals(tab.LanguageSelection, lang.Id, StringComparison.OrdinalIgnoreCase);
                AddMenuItem(menu, (selected ? "> " : "  ") + lang.DisplayName, string.Empty, () =>
                {
                    tab.LanguageSelection = lang.Id;
                    ApplyLanguageChange(tab);
                });
            }

            menu.IsOpen = true;
        }

        private void ApplyLanguageChange(DocumentTab tab)
        {
            if (ReferenceEquals(tab, _activeTab))
            {
                RefreshActiveSyntax();
            }

            UpdateLanguageButton();
            UpdateStatusBar();
            ShowToast("Language: " + LanguageService.GetDisplayName(tab.EffectiveLanguageId));
        }

        private void CutLine()
        {
            if (_activeTab == null)
            {
                return;
            }

            TextDocument doc = _activeTab.Document;
            if (doc.TextLength == 0)
            {
                return;
            }

            int offset = Math.Clamp(Editor.CaretOffset, 0, doc.TextLength);
            DocumentLine line = doc.GetLineByOffset(offset);
            if (line.TotalLength == 0)
            {
                return;
            }

            _lineClipboard = doc.GetText(line.Offset, line.Length);
            doc.Remove(line.Offset, line.TotalLength);
            ShowToast("Line cut");
        }

        private void PasteLine()
        {
            if (_activeTab == null || _lineClipboard == null)
            {
                ShowToast("No cut line to paste");
                return;
            }

            TextDocument doc = _activeTab.Document;
            int offset = Math.Clamp(Editor.CaretOffset, 0, doc.TextLength);
            DocumentLine line = doc.GetLineByOffset(offset);

            string eol = line.DelimiterLength > 0
                ? doc.GetText(line.EndOffset, line.DelimiterLength)
                : _activeTab.LineEnding;

            if (line.DelimiterLength > 0)
            {
                int insertAt = line.EndOffset + line.DelimiterLength;
                doc.Insert(insertAt, _lineClipboard + eol);
                Editor.CaretOffset = insertAt;
            }
            else
            {
                int insertAt = line.EndOffset;
                doc.Insert(insertAt, eol + _lineClipboard);
                Editor.CaretOffset = insertAt + eol.Length;
            }

            ShowToast("Line pasted");
        }

        private static bool TryGetCommentTokens(string? languageId, out string? linePrefix, out string? open, out string? close)
        {
            linePrefix = null;
            open = null;
            close = null;

            switch (languageId)
            {
                case "c":
                case "cpp":
                case "csharp":
                case "java":
                case "javascript":
                case "typescript":
                case "go":
                    linePrefix = "//";
                    return true;
                case "lua":
                case "sql":
                    linePrefix = "--";
                    return true;
                case "python":
                case "powershell":
                    linePrefix = "#";
                    return true;
                case "batch":
                    linePrefix = "REM ";
                    return true;
                case "ini":
                    linePrefix = ";";
                    return true;
                case "xml":
                case "html":
                case "markdown":
                    open = "<!--";
                    close = "-->";
                    return true;
                case "css":
                    open = "/*";
                    close = "*/";
                    return true;
                default:
                    return false;
            }
        }

        private void ToggleLineComment()
        {
            if (_activeTab == null)
            {
                return;
            }

            string langId = _activeTab.EffectiveLanguageId;
            if (!TryGetCommentTokens(langId, out string? linePrefix, out string? open, out string? close))
            {
                ShowToast("No comment syntax for " + LanguageService.GetDisplayName(langId));
                return;
            }

            TextDocument doc = _activeTab.Document;
            int selStart = Editor.SelectionStart;
            int selLength = Editor.SelectionLength;

            if (linePrefix != null)
            {
                int startLine;
                int endLine;

                if (selLength == 0)
                {
                    int offset = Math.Clamp(Editor.CaretOffset, 0, doc.TextLength);
                    startLine = endLine = doc.GetLineByOffset(offset).LineNumber;
                }
                else
                {
                    int startOffset = Math.Clamp(selStart, 0, doc.TextLength);
                    int endOffset = Math.Clamp(selStart + selLength - 1, 0, doc.TextLength);
                    startLine = doc.GetLineByOffset(startOffset).LineNumber;
                    endLine = doc.GetLineByOffset(endOffset).LineNumber;
                }

                bool allCommented = true;
                bool anyNonEmpty = false;
                for (int n = startLine; n <= endLine; n++)
                {
                    DocumentLine line = doc.GetLineByNumber(n);
                    string text = doc.GetText(line.Offset, line.Length);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        continue;
                    }

                    anyNonEmpty = true;
                    string trimmed = text.TrimStart();
                    if (!trimmed.StartsWith(linePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        allCommented = false;
                        break;
                    }
                }

                if (!anyNonEmpty)
                {
                    allCommented = false;
                }

                using (doc.RunUpdate())
                {
                    for (int n = endLine; n >= startLine; n--)
                    {
                        DocumentLine line = doc.GetLineByNumber(n);
                        string text = doc.GetText(line.Offset, line.Length);
                        string newText = text;

                        int indent = 0;
                        while (indent < text.Length && (text[indent] == ' ' || text[indent] == '\t'))
                        {
                            indent++;
                        }

                        if (allCommented)
                        {
                            if (string.IsNullOrWhiteSpace(text))
                            {
                                continue;
                            }

                            if (indent + linePrefix.Length <= text.Length &&
                                string.Equals(text.Substring(indent, linePrefix.Length), linePrefix,
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                int remove = linePrefix.Length;
                                if (indent + remove < text.Length && text[indent + remove] == ' ')
                                {
                                    remove++;
                                }

                                newText = text.Remove(indent, remove);
                            }
                        }
                        else
                        {
                            if (string.IsNullOrWhiteSpace(text) && startLine != endLine)
                            {
                                continue;
                            }

                            newText = text.Insert(indent, linePrefix);
                        }

                        if (!string.Equals(newText, text, StringComparison.Ordinal))
                        {
                            doc.Replace(line.Offset, line.Length, newText);
                        }
                    }
                }
            }
            else if (open != null && close != null)
            {
                int s;
                int e;
                if (selLength > 0)
                {
                    s = Math.Clamp(selStart, 0, doc.TextLength);
                    e = Math.Clamp(selStart + selLength, 0, doc.TextLength);
                }
                else
                {
                    int offset = Math.Clamp(Editor.CaretOffset, 0, doc.TextLength);
                    DocumentLine line = doc.GetLineByOffset(offset);
                    s = line.Offset;
                    e = line.EndOffset;
                }

                string selected = doc.GetText(s, e - s);
                string trimmedStart = selected.TrimStart();
                string trimmedEnd = selected.TrimEnd();
                int openIndex = selected.IndexOf(open, StringComparison.Ordinal);
                int closeIndex = selected.LastIndexOf(close, StringComparison.Ordinal);

                if (openIndex >= 0 && closeIndex > openIndex && trimmedStart.StartsWith(open, StringComparison.Ordinal) &&
                    trimmedEnd.EndsWith(close, StringComparison.Ordinal))
                {
                    using (doc.RunUpdate())
                    {
                        doc.Remove(closeIndex, close.Length);
                        doc.Remove(openIndex, open.Length);
                    }
                }
                else
                {
                    doc.Replace(s, e - s, open + selected + close);
                }
            }
        }

        private void CloseFindWindow()
        {
            if (_findWindow != null)
            {
                FindReplaceWindow window = _findWindow;
                _findWindow = null;
                try
                {
                    window.Close();
                }
                catch
                {
                }
            }
        }

        private void ShowFindReplace(bool replaceMode)
        {
            if (_activeTab == null)
            {
                return;
            }

            string initialSearch = Editor.SelectedText;
            if (string.IsNullOrEmpty(initialSearch) || initialSearch.Length > 200 ||
                initialSearch.Contains('\n') || initialSearch.Contains('\r'))
            {
                initialSearch = _lastSearch;
            }

            CloseFindWindow();

            var window = new FindReplaceWindow(this, replaceMode, initialSearch, _lastReplace);
            window.FindRequested = (search, matchCase, wholeWord, forward) =>
            {
                _lastSearch = search;
                return PerformFind(search, matchCase, wholeWord, forward);
            };
            window.ReplaceRequested = (search, replacement, matchCase, wholeWord) =>
            {
                _lastSearch = search;
                _lastReplace = replacement;
                PerformReplace(search, replacement, matchCase, wholeWord);
            };
            window.ReplaceAllRequested = (search, replacement, matchCase, wholeWord) =>
            {
                _lastSearch = search;
                _lastReplace = replacement;
                return PerformReplaceAll(search, replacement, matchCase, wholeWord);
            };
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_findWindow, window))
                {
                    _findWindow = null;
                }
            };
            _findWindow = window;
            window.Show();
        }

        private static bool IsWordCharacter(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_';
        }

        private static bool IsWholeWord(string text, int index, int length)
        {
            if (index > 0 && IsWordCharacter(text[index - 1]))
            {
                return false;
            }

            int after = index + length;
            if (after < text.Length && IsWordCharacter(text[after]))
            {
                return false;
            }

            return true;
        }

        private static int FindForward(string text, string term, int start, StringComparison comparison, bool wholeWord)
        {
            if (string.IsNullOrEmpty(term) || term.Length > text.Length)
            {
                return -1;
            }

            int pos = Math.Clamp(start, 0, text.Length);
            while (pos <= text.Length - term.Length)
            {
                int index = text.IndexOf(term, pos, comparison);
                if (index < 0)
                {
                    return -1;
                }

                if (!wholeWord || IsWholeWord(text, index, term.Length))
                {
                    return index;
                }

                pos = index + 1;
            }

            return -1;
        }

        private static int FindBackward(string text, string term, int maxStart, StringComparison comparison, bool wholeWord)
        {
            if (string.IsNullOrEmpty(term) || term.Length > text.Length || maxStart < 0)
            {
                return -1;
            }

            int start = Math.Min(maxStart, text.Length - term.Length);
            if (start < 0)
            {
                return -1;
            }

            while (start >= 0)
            {
                int index = text.LastIndexOf(term, start, comparison);
                if (index < 0)
                {
                    return -1;
                }

                if (!wholeWord || IsWholeWord(text, index, term.Length))
                {
                    return index;
                }

                start = index - 1;
            }

            return -1;
        }

        private bool PerformFind(string term, bool matchCase, bool wholeWord, bool forward)
        {
            if (_activeTab == null || string.IsNullOrEmpty(term))
            {
                return false;
            }

            string text = _activeTab.Document.Text;
            StringComparison comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            int selStart = Editor.SelectionStart;
            int selLength = Editor.SelectionLength;
            int index;

            if (forward)
            {
                int start = selLength > 0 ? selStart + selLength : Editor.CaretOffset;
                start = Math.Clamp(start, 0, text.Length);
                index = FindForward(text, term, start, comparison, wholeWord);
                if (index < 0 && start > 0)
                {
                    index = FindForward(text, term, 0, comparison, wholeWord);
                }
            }
            else
            {
                int start = selLength > 0 ? selStart : Editor.CaretOffset;
                index = FindBackward(text, term, start - 1, comparison, wholeWord);
                if (index < 0 && start < text.Length)
                {
                    index = FindBackward(text, term, text.Length - 1, comparison, wholeWord);
                }
            }

            if (index < 0)
            {
                return false;
            }

            Editor.Select(index, term.Length);
            DocumentLine line = _activeTab.Document.GetLineByOffset(index);
            Editor.ScrollTo(line.LineNumber, index - line.Offset + 1);
            return true;
        }

        private void PerformReplace(string search, string replacement, bool matchCase, bool wholeWord)
        {
            if (_activeTab == null || string.IsNullOrEmpty(search))
            {
                return;
            }

            TextDocument doc = _activeTab.Document;
            string text = doc.Text;
            StringComparison comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            int selStart = Editor.SelectionStart;
            int selLength = Editor.SelectionLength;

            if (selLength > 0 &&
                selLength == search.Length &&
                string.Equals(Editor.SelectedText, search, comparison) &&
                (!wholeWord || IsWholeWord(text, selStart, search.Length)))
            {
                doc.Replace(selStart, selLength, replacement);
                int newCaret = Math.Min(selStart + replacement.Length, doc.TextLength);
                Editor.Select(newCaret, 0);
                Editor.CaretOffset = newCaret;
                PerformFind(search, matchCase, wholeWord, true);
                return;
            }

            PerformFind(search, matchCase, wholeWord, true);
        }

        private int PerformReplaceAll(string search, string replacement, bool matchCase, bool wholeWord)
        {
            if (_activeTab == null || string.IsNullOrEmpty(search))
            {
                return 0;
            }

            TextDocument doc = _activeTab.Document;
            string text = doc.Text;
            StringComparison comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var indices = new List<int>();
            int pos = 0;

            while (pos <= text.Length - search.Length)
            {
                int index = FindForward(text, search, pos, comparison, wholeWord);
                if (index < 0)
                {
                    break;
                }

                indices.Add(index);
                pos = index + search.Length;
            }

            if (indices.Count == 0)
            {
                return 0;
            }

            using (doc.RunUpdate())
            {
                for (int i = indices.Count - 1; i >= 0; i--)
                {
                    doc.Replace(indices[i], search.Length, replacement);
                }
            }

            int first = Math.Min(indices[0], doc.TextLength);
            int selectLength = Math.Min(replacement.Length, doc.TextLength - first);
            Editor.Select(first, selectLength);
            DocumentLine line = doc.GetLineByOffset(first);
            Editor.ScrollTo(line.LineNumber, first - line.Offset + 1);
            ShowToast("Replaced " + indices.Count + " occurrence" + (indices.Count == 1 ? string.Empty : "s"));
            return indices.Count;
        }

        private void GoToLine()
        {
            if (_activeTab == null)
            {
                return;
            }

            TextDocument doc = _activeTab.Document;
            int maxLine = Math.Max(1, doc.LineCount);
            int currentLine = 1;
            try
            {
                currentLine = Editor.TextArea.Caret.Line;
            }
            catch
            {
            }

            while (true)
            {
                string? input = BiosDialogs.Prompt(
                    this,
                    "GO TO LINE",
                    "Line number (1 - " + maxLine + "):",
                    currentLine.ToString());

                if (input == null)
                {
                    return;
                }

                if (int.TryParse(input.Trim(), out int target))
                {
                    target = Math.Clamp(target, 1, maxLine);
                    DocumentLine line = doc.GetLineByNumber(target);
                    Editor.Select(line.Offset, 0);
                    Editor.CaretOffset = line.Offset;
                    Editor.ScrollTo(line.LineNumber, 1);
                    FocusEditor();
                    return;
                }

                BiosDialogs.Error(this, "GO TO LINE", "Please enter a valid line number.");
            }
        }

        private void ReloadTabFromDisk(DocumentTab tab)
        {
            if (string.IsNullOrEmpty(tab.FilePath))
            {
                return;
            }

            DocumentLoadResult result = DocumentIO.Load(tab.FilePath);
            if (!result.Success)
            {
                BiosDialogs.Error(this, "RELOAD FAILED", result.Error ?? "Could not reload file.");
                try
                {
                    if (File.Exists(tab.FilePath))
                    {
                        tab.LastWriteTimeUtc = File.GetLastWriteTimeUtc(tab.FilePath);
                    }
                }
                catch
                {
                }

                return;
            }

            bool previous = _suppressTextChanged;
            _suppressTextChanged = true;
            try
            {
                tab.Document.Text = result.Text;
                tab.Document.UndoStack.ClearAll();
                tab.Document.UndoStack.MarkAsOriginalFile();
            }
            finally
            {
                _suppressTextChanged = previous;
            }

            tab.Encoding = result.Encoding;
            tab.LineEnding = result.LineEnding;
            tab.SavedText = result.Text;
            tab.LastWriteTimeUtc = result.LastWriteTimeUtc;
            tab.IsModified = false;
            tab.IsRecovered = false;
            tab.AddedLines = 0;
            tab.RemovedLines = 0;
            RecoveryService.DeleteSnapshot(tab.Id);

            if (ReferenceEquals(tab, _activeTab))
            {
                _diffDirty = false;
                RefreshActiveSyntax();
                UpdateDiffText();
                UpdateStatusBar();
            }

            RefreshTabStrip();
            ShowToast("Reloaded " + tab.DisplayName);
        }

        private void Window_Activated(object? sender, EventArgs e)
        {
            if (_suppressActivatedCheck || _allowExit || _exiting || _externalCheckInProgress)
            {
                return;
            }

            _externalCheckInProgress = true;
            try
            {
                foreach (DocumentTab tab in _tabs.ToList())
                {
                    if (string.IsNullOrEmpty(tab.FilePath) || tab.LastWriteTimeUtc == default)
                    {
                        continue;
                    }

                    if (!File.Exists(tab.FilePath))
                    {
                        continue;
                    }

                    DateTime current;
                    try
                    {
                        current = File.GetLastWriteTimeUtc(tab.FilePath);
                    }
                    catch
                    {
                        continue;
                    }

                    if (current == tab.LastWriteTimeUtc)
                    {
                        continue;
                    }

                    bool reload = BiosDialogs.Confirm(
                        this,
                        "EXTERNAL CHANGE",
                        "File changed on disk:\n" + tab.StatusPath +
                        "\n\nReload the file and lose any unsaved changes?",
                        danger: false,
                        okText: "Reload",
                        cancelText: "Keep Mine");

                    if (reload)
                    {
                        ReloadTabFromDisk(tab);
                    }
                    else
                    {
                        tab.LastWriteTimeUtc = current;
                    }
                }
            }
            finally
            {
                _externalCheckInProgress = false;
            }
        }

        private void Window_PreviewDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
        }

        private void Window_PreviewDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                return;
            }

            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                e.Handled = true;
                OpenPaths(files);
            }
        }

        private void ShowToast(string message)
        {
            ToastText.Text = message;
            ToastBorder.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            if (!_allowExit && _trayIcon != null)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }

            if (!_allowExit)
            {
                _allowExit = true;
            }
        }

        private void Window_Closed(object? sender, EventArgs e)
        {
            _snapshotTimer.Stop();
            _diffTimer.Stop();
            _toastTimer.Stop();
            _titleBlinkTimer.Stop();

            ThemeManager.Changed -= ThemeManager_Changed;
            if (Application.Current != null)
            {
                Application.Current.SessionEnding -= App_SessionEnding;
            }

            CloseFindWindow();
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

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    }
}
