using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace KryptCommander
{
    public partial class MainWindow : Window
    {
        private const int WmHotkey = 0x0312;
        private const int HotkeyToggleId = 0x4B43;
        private const string CrypticGlyphs = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%&*?=+-_";

        private sealed class TierUnlockResult
        {
            public byte[] Key = Array.Empty<byte>();
            public Dictionary<string, NotePayload> Notes = new Dictionary<string, NotePayload>();
        }

        private sealed class UniqueOpenResult
        {
            public byte[] Key = Array.Empty<byte>();
            public NotePayload? Payload;
        }

        private sealed class UniqueSaveResult
        {
            public byte[] Key = Array.Empty<byte>();
            public string Salt = string.Empty;
            public int Iterations;
            public string Nonce = string.Empty;
            public string Cipher = string.Empty;
            public string Tag = string.Empty;
        }

        private sealed class TierSetupResult
        {
            public TierHeader Header = new TierHeader();
            public byte[] Dek = Array.Empty<byte>();
            public string RecoveryKey = string.Empty;
        }

        private sealed class HeaderRewrapResult
        {
            public TierHeader Header = new TierHeader();
            public string RecoveryKey = string.Empty;
        }

        private readonly AppSettings _settings;
        private readonly VaultStore _store = new VaultStore();
        private readonly Dictionary<string, NotePayload> _plainByNoteId = new Dictionary<string, NotePayload>();
        private readonly Dictionary<string, string> _lockedPreview = new Dictionary<string, string>();
        private readonly List<NoteRecord> _filtered = new List<NoteRecord>();
        private readonly DispatcherTimer _deactivateGuard;
        private readonly DispatcherTimer _statusTimer;
        private readonly DispatcherTimer _graceTimer;
        private readonly DispatcherTimer _beepTimer;

        private Forms.NotifyIcon? _trayIcon;
        private Forms.ToolStripMenuItem? _lockMenuItem;
        private HwndSource? _hwndSource;
        private IntPtr _windowHandle;
        private bool _toggleHotkeyRegistered;
        private bool _hotkeyRegistrationFailed;
        private bool _suppressDeactivate;
        private bool _capturingHotkey;
        private bool _modalOpen;
        private bool _exiting;
        private bool _busy;
        private DateTime _lockDeadlineUtc = DateTime.MinValue;

        private byte[]? _keyDek;
        private byte[]? _masterDek;

        private string _clipboardSecret = string.Empty;
        private string _clipboardOriginTier = string.Empty;
        private bool _clipboardOwned;

        private int _selectedIndex;

        // Editor state
        private bool _editorOpen;
        private bool _editorIsNew;
        private string? _editingNoteId;
        private string _editingOriginalTier = Tiers.Open;
        private string _pendingTier = Tiers.Open;
        private bool _editorDirty;
        private bool _loadingEditor;
        private bool _syncingPassword;
        private byte[]? _editorUniqueKey;
        private string _editorUniqueSalt = string.Empty;
        private int _editorUniqueIterations;
        private string? _pendingUniquePassword;
        private bool _editorHasSavedOnce;

        public MainWindow()
        {
            _settings = SettingsStore.Load();

            InitializeComponent();

            try
            {
                Icon = BitmapFrame.Create(new Uri("pack://application:,,,/KryptCommander.ico", UriKind.Absolute));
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

            _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _statusTimer.Tick += (_, _) =>
            {
                _statusTimer.Stop();
                if (!_editorOpen)
                {
                    StatusText.Text = string.Empty;
                }

                EditorStatusText.Text = string.Empty;
            };

            _graceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _graceTimer.Tick += (_, _) => CheckGraceDeadline();

            _beepTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _beepTimer.Tick += (_, _) => BeepTick();

            _store.Load();

            ThemeManager.Changed += ThemeManager_Changed;
            BuildRootContextMenu();
            InitializeTray();

            EnsureHandle();
            _windowHandle = new WindowInteropHelper(this).Handle;
            BiosUI.MakeSquareCorners(this);

            try
            {
                // Exclude the vault window from screen capture / screen sharing where supported.
                NativeMethods.SetWindowDisplayAffinity(_windowHandle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
            }
            catch
            {
            }

            _hwndSource = HwndSource.FromHwnd(_windowHandle);
            _hwndSource?.AddHook(WndProc);
            _hotkeyRegistrationFailed = !RegisterConfiguredHotkey();

            try
            {
                Microsoft.Win32.SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;
                Microsoft.Win32.SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
            }
            catch
            {
            }

            RenderList();
            UpdateCountText();
            UpdateLockUi();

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
        // Popup lifecycle / lock grace / sounds
        // ------------------------------------------------------------------

        public void ShowPopup()
        {
            CancelGraceLock();
            _suppressDeactivate = true;
            if (!IsVisible)
            {
                Show();
            }

            Topmost = true;
            ForceForeground();
            RefreshAllUi();
            if (SettingsOverlay.Visibility != Visibility.Visible)
            {
                if (_editorOpen)
                {
                    FocusEditorFirstField();
                }
                else
                {
                    FocusSearch();
                }
            }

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
            BeginGraceLock();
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

        private void BeginGraceLock()
        {
            _graceTimer.Stop();
            _beepTimer.Stop();
            _lockDeadlineUtc = DateTime.MinValue;

            if (!KeyUnlocked && !MasterUnlocked)
            {
                StopBeepAndSound();
                return;
            }

            _lockDeadlineUtc = DateTime.UtcNow.AddSeconds(_settings.GracePeriodSeconds);
            _graceTimer.Start();

            if (_clipboardOwned)
            {
                _beepTimer.Start();
            }
        }

        private void CancelGraceLock()
        {
            _graceTimer.Stop();
            _beepTimer.Stop();
            _lockDeadlineUtc = DateTime.MinValue;
            SoundService.Stop();
        }

        private void StopBeepAndSound()
        {
            _beepTimer.Stop();
            SoundService.Stop();
        }

        private void CheckGraceDeadline()
        {
            if (IsVisible || _lockDeadlineUtc == DateTime.MinValue)
            {
                _graceTimer.Stop();
                return;
            }

            if (DateTime.UtcNow < _lockDeadlineUtc)
            {
                return;
            }

            _graceTimer.Stop();
            _beepTimer.Stop();
            _lockDeadlineUtc = DateTime.MinValue;
            ExpireGraceLock();
        }

        private void BeepTick()
        {
            if (IsVisible || _lockDeadlineUtc == DateTime.MinValue || !_clipboardOwned)
            {
                _beepTimer.Stop();
                return;
            }

            if (!ClipboardStillHoldsOwnedSecret())
            {
                _clipboardOwned = false;
                _beepTimer.Stop();
                return;
            }

            if (KeyUnlocked || MasterUnlocked)
            {
                SoundService.PlayBeep();
            }
            else
            {
                _beepTimer.Stop();
            }
        }

        private void ExpireGraceLock()
        {
            StopBeepAndSound();
            bool hadDirty = _editorOpen && _editorDirty;
            if (_editorOpen)
            {
                CloseEditorInternal();
            }

            ClearOwnedClipboard();
            LockAllSilent();
            if (hadDirty)
            {
                SoundService.PlayDirtyDiscard();
            }
        }

        private void OnSystemLock()
        {
            if (_exiting)
            {
                return;
            }

            StopBeepAndSound();
            _lockDeadlineUtc = DateTime.MinValue;
            _graceTimer.Stop();
            _beepTimer.Stop();

            bool hadDirty = _editorOpen && _editorDirty;
            if (_editorOpen)
            {
                CloseEditorInternal();
            }

            ClearOwnedClipboard();
            LockAllSilent();
            if (hadDirty)
            {
                SoundService.PlayDirtyDiscard();
            }
        }

        private void SystemEvents_SessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock)
            {
                Dispatcher.BeginInvoke(new Action(OnSystemLock));
            }
        }

        private void SystemEvents_PowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
            {
                Dispatcher.BeginInvoke(new Action(OnSystemLock));
            }
        }

        private void Window_Deactivated(object? sender, EventArgs e)
        {
            if (_suppressDeactivate || _capturingHotkey || _modalOpen || _busy)
            {
                return;
            }

            HidePopup();
        }

        private bool KeyUnlocked => _keyDek != null;

        private bool MasterUnlocked => _masterDek != null;

        private void LockAllSilent()
        {
            if (_keyDek != null)
            {
                CryptographicOperations.ZeroMemory(_keyDek);
                _keyDek = null;
            }

            if (_masterDek != null)
            {
                CryptographicOperations.ZeroMemory(_masterDek);
                _masterDek = null;
            }

            _plainByNoteId.Clear();
            _lockedPreview.Clear();
            StopBeepAndSound();
            UpdateLockUi();
            UpdateCountText();
            if (!_editorOpen)
            {
                RenderList();
            }

            if (SettingsOverlay.Visibility == Visibility.Visible)
            {
                RebuildSettingsOptions();
            }
        }

        private async Task LockAllAsync()
        {
            if (_busy)
            {
                return;
            }

            if (_editorOpen)
            {
                if (_editorDirty)
                {
                    string action = PromptSaveDirty();
                    if (action == "cancel")
                    {
                        return;
                    }

                    if (action == "save")
                    {
                        bool saved = await SaveEditorAsync();
                        if (!saved)
                        {
                            return;
                        }
                    }
                }

                CloseEditorInternal();
            }

            ClearOwnedClipboard();
            CancelGraceLock();
            LockAllSilent();
            ShowStatus("Locked");
            if (SettingsOverlay.Visibility == Visibility.Visible)
            {
                RebuildSettingsOptions();
            }
        }

        // ------------------------------------------------------------------
        // Clipboard handling
        // ------------------------------------------------------------------

        private bool ClipboardStillHoldsOwnedSecret()
        {
            if (!_clipboardOwned || string.IsNullOrEmpty(_clipboardSecret))
            {
                return false;
            }

            try
            {
                return Clipboard.ContainsText(TextDataFormat.UnicodeText) &&
                       string.Equals(Clipboard.GetText(TextDataFormat.UnicodeText), _clipboardSecret, StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }

        private void CopySecret(string text, string originTier)
        {
            if (string.IsNullOrEmpty(text))
            {
                ShowEditorStatus("Nothing to copy");
                return;
            }

            bool ok = SetClipboardSecret(text);
            if (!ok)
            {
                ShowEditorStatus("Could not access the clipboard");
                return;
            }

            _clipboardSecret = text;
            _clipboardOriginTier = originTier;
            _clipboardOwned = true;
            ShowEditorStatus("Copied — clipboard clears when the vault locks");
        }

        private static bool SetClipboardSecret(string text)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    var data = new DataObject();
                    data.SetData(DataFormats.UnicodeText, text);
                    try
                    {
                        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4]));
                        data.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));
                        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 1, 0, 0, 0 }));
                    }
                    catch
                    {
                    }

                    Clipboard.SetDataObject(data, true);
                    return true;
                }
                catch (COMException)
                {
                    System.Threading.Thread.Sleep(25);
                }
                catch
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
            }

            return false;
        }

        private void ClearOwnedClipboard()
        {
            if (_clipboardOwned)
            {
                if (ClipboardStillHoldsOwnedSecret())
                {
                    try
                    {
                        Clipboard.Clear();
                    }
                    catch
                    {
                    }
                }

                _clipboardOwned = false;
                _clipboardSecret = string.Empty;
                _clipboardOriginTier = string.Empty;
            }

            _beepTimer.Stop();
        }

        // ------------------------------------------------------------------
        // Crypto helpers (background work)
        // ------------------------------------------------------------------

        private async Task<T> RunBusyAsync<T>(string message, Func<T> work)
        {
            _busy = true;
            BusyText.Text = message;
            BusyOverlay.Visibility = Visibility.Visible;
            await Dispatcher.Yield(DispatcherPriority.Render);
            var sw = Stopwatch.StartNew();
            try
            {
                T result = await Task.Run(work);
                int remaining = 600 - (int)sw.ElapsedMilliseconds;
                if (remaining > 0)
                {
                    await Task.Delay(remaining);
                }

                return result;
            }
            finally
            {
                BusyOverlay.Visibility = Visibility.Collapsed;
                _busy = false;
            }
        }

        private TierUnlockResult? UnlockTierCore(string tier, string password)
        {
            TierHeader header = tier == Tiers.Key ? _store.Data.KeyTier : _store.Data.MasterTier;
            byte[]? dek = CryptoService.UnwrapTierKey(header, password, tier);
            if (dek == null)
            {
                return null;
            }

            var result = new TierUnlockResult { Key = dek };
            foreach (NoteRecord note in _store.Data.Notes)
            {
                if (note.Tier == tier)
                {
                    NotePayload? payload = CryptoService.DecryptPayload(dek, note);
                    if (payload != null)
                    {
                        result.Notes[note.Id] = payload;
                    }
                }
            }

            return result;
        }

        private void ApplyTierUnlock(string tier, TierUnlockResult result)
        {
            if (tier == Tiers.Key)
            {
                if (_keyDek != null)
                {
                    CryptographicOperations.ZeroMemory(_keyDek);
                }

                _keyDek = result.Key;
            }
            else
            {
                if (_masterDek != null)
                {
                    CryptographicOperations.ZeroMemory(_masterDek);
                }

                _masterDek = result.Key;
            }

            foreach (KeyValuePair<string, NotePayload> pair in result.Notes)
            {
                _plainByNoteId[pair.Key] = pair.Value;
                _lockedPreview.Remove(pair.Key);
            }

            UpdateLockUi();
            if (!_editorOpen)
            {
                RenderList();
            }
        }

        private UniqueOpenResult? UnlockUniqueCore(NoteRecord note, string password)
        {
            try
            {
                byte[] salt = Convert.FromBase64String(note.Salt);
                int iterations = note.Iterations > 0 ? note.Iterations : CryptoService.KdfIterations;
                byte[] key = CryptoService.DeriveKey(password, salt, iterations);
                NotePayload? payload = CryptoService.DecryptPayload(key, note);
                if (payload == null)
                {
                    CryptographicOperations.ZeroMemory(key);
                    return null;
                }

                return new UniqueOpenResult { Key = key, Payload = payload };
            }
            catch
            {
                return null;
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
            int total = _store.Data.Notes.Count;
            string masterState = _store.Data.MasterTier.Configured ? (MasterUnlocked ? "UNLOCKED" : "LOCKED") : "NOT SET";
            string keyState = _store.Data.KeyTier.Configured ? (KeyUnlocked ? "UNLOCKED" : "LOCKED") : "NOT SET";
            CountText.Text = total + " note" + (total == 1 ? string.Empty : "s") +
                             "  ·  MASTER: " + masterState + "  ·  KEY: " + keyState;
        }

        private void UpdateLockUi()
        {
            LockAllButton.Visibility = (KeyUnlocked || MasterUnlocked) ? Visibility.Visible : Visibility.Collapsed;
            if (_lockMenuItem != null)
            {
                _lockMenuItem.Enabled = KeyUnlocked || MasterUnlocked;
            }

            UpdateCountText();
        }

        private List<NoteRecord> BuildFiltered()
        {
            string query = (SearchBox.Text ?? string.Empty).Trim();
            var result = new List<NoteRecord>();
            foreach (NoteRecord note in _store.Data.Notes)
            {
                if (MatchesSearch(note, query))
                {
                    result.Add(note);
                }
            }

            return result.OrderByDescending(n => n.UpdatedUtc).ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static bool MatchesSearch(NoteRecord note, string query)
        {
            if (query.Length == 0)
            {
                return true;
            }

            if (note.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            // Searchable URL only exists for OPEN notes; secured URLs are encrypted.
            return note.Tier == Tiers.Open && note.Url.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void RenderList()
        {
            if (!IsLoaded)
            {
                return;
            }

            SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;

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
                    ? "No notes yet. Press NEW NOTE to create one."
                    : "No notes match that name or open-note URL.";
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
                NoteRecord note = _filtered[i];
                bool selected = i == _selectedIndex;
                Border row = CreateNoteRow(note, selected);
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

        private Border CreateNoteRow(NoteRecord note, bool selected)
        {
            Brush foreground = selected ? ThemeManager.SelectionText : ThemeManager.TextPrimary;
            Brush secondary = selected ? ThemeManager.SelectionText : ThemeManager.TextSecondary;
            Brush background = selected ? ThemeManager.Accent : ThemeManager.TileFill;

            var row = new Border
            {
                Background = background,
                BorderBrush = ThemeManager.SubtleBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 2),
                Cursor = Cursors.Hand,
                Tag = note,
                ContextMenu = CreateNoteContextMenu(note)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(note.Name) ? "(unnamed)" : note.Name,
                Foreground = foreground,
                FontFamily = BiosUI.Font,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            stack.Children.Add(new TextBlock
            {
                Text = BuildRowPreview(note),
                Foreground = secondary,
                FontFamily = BiosUI.Font,
                FontSize = 12,
                FontWeight = note.Tier == Tiers.Open ? FontWeights.Normal : FontWeights.Bold,
                Margin = new Thickness(0, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            Grid.SetColumn(stack, 0);
            grid.Children.Add(stack);

            Brush badgeBrush = selected ? ThemeManager.SelectionText : TierBadgeBrush(note.Tier);
            var badge = new TextBlock
            {
                Text = "[" + Tiers.DisplayName(note.Tier) + "]",
                Foreground = badgeBrush,
                FontFamily = BiosUI.Font,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            Grid.SetColumn(badge, 1);
            grid.Children.Add(badge);

            row.Child = grid;
            row.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ChangedButton == MouseButton.Left && !_busy)
                {
                    e.Handled = true;
                    _ = OpenNoteAsync(note);
                }
            };
            return row;
        }

        private static Brush TierBadgeBrush(string tier)
        {
            switch (tier)
            {
                case Tiers.Key:
                    return ThemeManager.Status;
                case Tiers.Master:
                    return ThemeManager.Accent;
                case Tiers.Unique:
                    return ThemeManager.SyntaxKeyword;
                default:
                    return ThemeManager.TextSecondary;
            }
        }

        private string BuildRowPreview(NoteRecord note)
        {
            if (note.Tier == Tiers.Open)
            {
                string notes = CollapseWhitespace(note.Notes);
                string snippet = Truncate(notes, 70);
                if (!string.IsNullOrEmpty(note.Url))
                {
                    return string.IsNullOrEmpty(snippet) ? note.Url : note.Url + "  ·  " + snippet;
                }

                return string.IsNullOrEmpty(snippet) ? "Open note (plaintext)" : snippet;
            }

            if ((note.Tier == Tiers.Key || note.Tier == Tiers.Master) && _plainByNoteId.TryGetValue(note.Id, out NotePayload? payload))
            {
                string text = !string.IsNullOrEmpty(payload.Url) ? payload.Url
                    : !string.IsNullOrEmpty(payload.Username) ? payload.Username
                    : !string.IsNullOrEmpty(payload.Notes) ? Truncate(CollapseWhitespace(payload.Notes), 70)
                    : "Decrypted note";
                return text;
            }

            return GetLockedPreview(note);
        }

        private string GetLockedPreview(NoteRecord note)
        {
            if (_lockedPreview.TryGetValue(note.Id, out string? existing))
            {
                return existing;
            }

            var sb = new StringBuilder(36);
            for (int i = 0; i < 36; i++)
            {
                sb.Append(CrypticGlyphs[RandomNumberGenerator.GetInt32(CrypticGlyphs.Length)]);
            }

            string value = sb.ToString();
            _lockedPreview[note.Id] = value;
            return value;
        }

        private static string CollapseWhitespace(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            return System.Text.RegularExpressions.Regex.Replace(text.Replace("\r", " ").Replace("\n", " \u21B5 "), @"\s+", " ").Trim();
        }

        private static string Truncate(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max)
            {
                return text;
            }

            return text.Substring(0, max) + "…";
        }

        private ContextMenu CreateNoteContextMenu(NoteRecord note)
        {
            var menu = new ContextMenu();
            AddMenuItem(menu, "Open", () => _ = OpenNoteAsync(note));
            AddMenuItem(menu, "Delete", () => DeleteNoteWithConfirm(note));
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

        private void ShowStatus(string message)
        {
            StatusText.Text = message;
            StatusText.Foreground = ThemeManager.Accent;
            _statusTimer.Stop();
            _statusTimer.Start();
        }

        private void ShowEditorStatus(string message, bool error = false)
        {
            EditorStatusText.Text = message;
            EditorStatusText.Foreground = error ? ThemeManager.Error : ThemeManager.Accent;
            _statusTimer.Stop();
            _statusTimer.Start();
        }

        // ------------------------------------------------------------------
        // Opening / unlocking notes
        // ------------------------------------------------------------------

        private void OpenSelected()
        {
            if (_selectedIndex >= 0 && _selectedIndex < _filtered.Count)
            {
                _ = OpenNoteAsync(_filtered[_selectedIndex]);
            }
        }

        private async Task OpenNoteAsync(NoteRecord note)
        {
            if (_busy || _editorOpen)
            {
                return;
            }

            try
            {
                if (note.Tier == Tiers.Open)
                {
                    var payload = new NotePayload { Url = note.Url, Username = string.Empty, Password = string.Empty, Notes = note.Notes };
                    OpenEditor(note, payload, Tiers.Open, null, string.Empty, 0);
                    return;
                }

                if (note.Tier == Tiers.Key)
                {
                    if (!KeyUnlocked)
                    {
                        if (!_store.Data.KeyTier.Configured)
                        {
                            ShowErrorInfo("KEY TIER NOT SET", "The KEY tier is not configured.");
                            return;
                        }

                        string? pin = PromptPassword("UNLOCK KEY TIER", "Enter the 4-digit KEY code to unlock KEY notes.", false, out _);
                        if (pin == null)
                        {
                            return;
                        }

                        TierUnlockResult? result = await RunBusyAsync("Decrypting...", () => UnlockTierCore(Tiers.Key, pin));
                        if (result == null)
                        {
                            ShowErrorInfo("WRONG KEY CODE", "That KEY code could not decrypt the vault.");
                            return;
                        }

                        ApplyTierUnlock(Tiers.Key, result);
                        ShowStatus("KEY tier unlocked");
                    }

                    if (!_plainByNoteId.TryGetValue(note.Id, out NotePayload? payload))
                    {
                        ShowErrorInfo("DECRYPT FAILED", "This note could not be decrypted.");
                        return;
                    }

                    OpenEditor(note, payload, Tiers.Key, null, string.Empty, 0);
                    return;
                }

                if (note.Tier == Tiers.Master)
                {
                    if (!MasterUnlocked)
                    {
                        if (!_store.Data.MasterTier.Configured)
                        {
                            ShowErrorInfo("MASTER TIER NOT SET", "The MASTER tier is not configured.");
                            return;
                        }

                        if (!await UnlockMasterInteractiveAsync())
                        {
                            return;
                        }
                    }

                    if (!_plainByNoteId.TryGetValue(note.Id, out NotePayload? payload))
                    {
                        ShowErrorInfo("DECRYPT FAILED", "This note could not be decrypted.");
                        return;
                    }

                    OpenEditor(note, payload, Tiers.Master, null, string.Empty, 0);
                    return;
                }

                // UNIQUE
                string? uniquePassword = PromptPassword("UNLOCK UNIQUE NOTE",
                    "Enter the password for \"" + note.Name + "\".", false, out _);
                if (uniquePassword == null)
                {
                    return;
                }

                UniqueOpenResult? uniqueResult = await RunBusyAsync("Decrypting...", () => UnlockUniqueCore(note, uniquePassword));
                if (uniqueResult == null || uniqueResult.Payload == null)
                {
                    if (uniqueResult != null)
                    {
                        CryptographicOperations.ZeroMemory(uniqueResult.Key);
                    }

                    ShowErrorInfo("WRONG PASSWORD", "That password could not decrypt this note.");
                    return;
                }

                NotePayload uniquePayload = uniqueResult.Payload;
                OpenEditor(note, uniquePayload, Tiers.Unique, uniqueResult.Key, note.Salt, note.Iterations);
            }
            catch (Exception ex)
            {
                ShowErrorInfo("OPEN FAILED", ex.Message);
            }
        }

        private async Task<bool> UnlockMasterInteractiveAsync()
        {
            string? password = PromptPassword("UNLOCK MASTER TIER",
                "Enter the master password to unlock MASTER notes.", true, out bool recoveryChosen);
            if (recoveryChosen)
            {
                return await RecoverMasterAsync();
            }

            if (password == null)
            {
                return false;
            }

            TierUnlockResult? result = await RunBusyAsync("Decrypting...", () => UnlockTierCore(Tiers.Master, password));
            if (result == null)
            {
                ShowErrorInfo("WRONG MASTER PASSWORD", "That master password could not decrypt the vault.");
                return false;
            }

            ApplyTierUnlock(Tiers.Master, result);
            ShowStatus("MASTER tier unlocked");
            return true;
        }

        private async Task<bool> RecoverMasterAsync()
        {
            TierHeader header = _store.Data.MasterTier;
            if (!header.Configured || string.IsNullOrEmpty(header.RecoveryCipher))
            {
                ShowErrorInfo("NO RECOVERY KEY", "No master recovery key is configured.");
                return false;
            }

            string? recoveryInput = PromptText("RECOVER MASTER TIER",
                "Enter your MASTER recovery key (hyphens and spaces are ignored).", string.Empty);
            if (recoveryInput == null)
            {
                return false;
            }

            byte[]? dek = await RunBusyAsync("Decrypting...", () => CryptoService.UnwrapWithRecoveryKey(header, recoveryInput));
            if (dek == null)
            {
                ShowErrorInfo("INVALID RECOVERY KEY", "That recovery key does not match this vault.");
                return false;
            }

            string? newPassword = PromptNewPassword("SET NEW MASTER PASSWORD",
                "Recovery key accepted. Choose a new master password for the MASTER tier.", PasswordPolicy.Strong);
            if (newPassword == null)
            {
                CryptographicOperations.ZeroMemory(dek);
                return false;
            }

            HeaderRewrapResult? rewrap = await RunBusyAsync("Encrypting...", () =>
            {
                var newHeader = CloneMasterHeader(header);
                CryptoService.RewrapTierKey(newHeader, dek, newPassword, Tiers.Master);
                return new HeaderRewrapResult { Header = newHeader };
            });

            if (rewrap == null)
            {
                CryptographicOperations.ZeroMemory(dek);
                return false;
            }

            TierUnlockResult? result = await RunBusyAsync("Decrypting...", () =>
            {
                var unlock = new TierUnlockResult { Key = dek };
                foreach (NoteRecord note in _store.Data.Notes)
                {
                    if (note.Tier == Tiers.Master)
                    {
                        NotePayload? payload = CryptoService.DecryptPayload(dek, note);
                        if (payload != null)
                        {
                            unlock.Notes[note.Id] = payload;
                        }
                    }
                }

                return unlock;
            });

            _store.Data.MasterTier = rewrap.Header;
            _store.Save();
            if (result != null)
            {
                ApplyTierUnlock(Tiers.Master, result);
            }

            ShowStatus("MASTER tier recovered");
            return true;
        }

        private static TierHeader CloneMasterHeader(TierHeader source)
        {
            return new TierHeader
            {
                Configured = source.Configured,
                Salt = source.Salt,
                Iterations = source.Iterations,
                Nonce = source.Nonce,
                Cipher = source.Cipher,
                Tag = source.Tag,
                RecoverySalt = source.RecoverySalt,
                RecoveryIterations = source.RecoveryIterations,
                RecoveryNonce = source.RecoveryNonce,
                RecoveryCipher = source.RecoveryCipher,
                RecoveryTag = source.RecoveryTag
            };
        }

        // ------------------------------------------------------------------
        // Editor
        // ------------------------------------------------------------------

        private void NewNoteButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _editorOpen)
            {
                return;
            }

            OpenNewEditor();
        }

        private void OpenNewEditor()
        {
            string id = Guid.NewGuid().ToString("N");
            var payload = new NotePayload();
            OpenEditor(null, payload, Tiers.Open, null, string.Empty, 0, id);
        }

        private void OpenEditor(NoteRecord? note, NotePayload payload, string tier, byte[]? uniqueKey,
            string uniqueSalt, int uniqueIterations, string? explicitId = null)
        {
            _loadingEditor = true;
            try
            {
                _editorOpen = true;
                _editorIsNew = note == null;
                _editingNoteId = note?.Id ?? explicitId ?? Guid.NewGuid().ToString("N");
                _editingOriginalTier = tier;
                _pendingTier = tier;
                _editorDirty = false;
                _editorHasSavedOnce = note != null;
                _editorUniqueKey = uniqueKey;
                _editorUniqueSalt = uniqueSalt;
                _editorUniqueIterations = uniqueIterations;
                _pendingUniquePassword = null;

                NameBox.Text = note?.Name ?? string.Empty;
                UrlBox.Text = payload.Url;
                UsernameBox.Text = payload.Username;
                SetEditorPassword(payload.Password);
                NotesBox.Text = payload.Notes;
                ShowPwdButton.Content = "SHOW";
                PwdBox.Visibility = Visibility.Visible;
                PwdPlainBox.Visibility = Visibility.Collapsed;

                _plainByNoteId[_editingNoteId] = payload;

                if (tier == Tiers.Unique && note != null)
                {
                    _lockedPreview.Remove(note.Id);
                }

                DeleteNoteButton.Visibility = _editorIsNew ? Visibility.Collapsed : Visibility.Visible;
                EditorStatusText.Text = string.Empty;
                EditorRoot.Visibility = Visibility.Visible;
                ListRoot.Visibility = Visibility.Collapsed;
                UpdateTierUi();
            }
            finally
            {
                _loadingEditor = false;
            }

            FocusEditorFirstField();
        }

        private void FocusEditorFirstField()
        {
            try
            {
                Keyboard.Focus(NameBox);
                NameBox.Focus();
                if (NameBox.Text.Length == 0)
                {
                    NameBox.SelectAll();
                }
            }
            catch
            {
            }
        }

        private void FocusSearch()
        {
            try
            {
                if (SettingsOverlay.Visibility == Visibility.Visible || _editorOpen)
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

        private void CloseEditorInternal()
        {
            if (!_editorOpen)
            {
                return;
            }

            if (_editingNoteId != null)
            {
                NoteRecord? record = _store.Data.Notes.FirstOrDefault(n => n.Id == _editingNoteId);
                // KEY/MASTER decrypted payloads stay cached while their tier is unlocked;
                // OPEN and UNIQUE payloads live only for the editor session.
                if (record == null || record.Tier == Tiers.Open || record.Tier == Tiers.Unique)
                {
                    _plainByNoteId.Remove(_editingNoteId);
                }

                if (record != null && record.Tier == Tiers.Unique)
                {
                    _lockedPreview.Remove(record.Id);
                }
            }

            if (_editorUniqueKey != null)
            {
                CryptographicOperations.ZeroMemory(_editorUniqueKey);
                _editorUniqueKey = null;
            }

            _pendingUniquePassword = null;
            _editorOpen = false;
            _editorDirty = false;
            _editingNoteId = null;
            _editorIsNew = false;
            _pendingTier = Tiers.Open;

            _loadingEditor = true;
            try
            {
                NameBox.Text = string.Empty;
                UrlBox.Text = string.Empty;
                UsernameBox.Text = string.Empty;
                PwdBox.Clear();
                PwdPlainBox.Text = string.Empty;
                NotesBox.Text = string.Empty;
            }
            finally
            {
                _loadingEditor = false;
            }

            EditorRoot.Visibility = Visibility.Collapsed;
            ListRoot.Visibility = Visibility.Visible;
            EditorStatusText.Text = string.Empty;
            RenderList();
            UpdateCountText();
            UpdateLockUi();
            FocusSearch();
        }

        private void SetEditorPassword(string value)
        {
            bool oldSyncing = _syncingPassword;
            _syncingPassword = true;
            try
            {
                PwdBox.Password = value;
                PwdPlainBox.Text = value;
            }
            finally
            {
                _syncingPassword = oldSyncing;
            }
        }

        private string GetEditorPassword()
        {
            return PwdPlainBox.Visibility == Visibility.Visible ? PwdPlainBox.Text : PwdBox.Password;
        }

        private void EditorField_Changed(object sender, TextChangedEventArgs e)
        {
            MarkEditorDirty();
        }

        private void PwdBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_syncingPassword)
            {
                return;
            }

            _syncingPassword = true;
            try
            {
                PwdPlainBox.Text = PwdBox.Password;
            }
            finally
            {
                _syncingPassword = false;
            }

            MarkEditorDirty();
        }

        private void PwdPlainBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_syncingPassword)
            {
                return;
            }

            _syncingPassword = true;
            try
            {
                PwdBox.Password = PwdPlainBox.Text;
            }
            finally
            {
                _syncingPassword = false;
            }

            MarkEditorDirty();
        }

        private void MarkEditorDirty()
        {
            if (_loadingEditor || !_editorOpen)
            {
                return;
            }

            _editorDirty = true;
        }

        private void TierButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || !_editorOpen || sender is not Button button || button.Tag is not string tier)
            {
                return;
            }

            tier = Tiers.Normalize(tier);
            if (tier == _pendingTier)
            {
                return;
            }

            if (tier == Tiers.Unique)
            {
                bool haveKey = _editorUniqueKey != null && _pendingUniquePassword == null;
                bool havePending = _pendingUniquePassword != null;
                if (!haveKey && !havePending)
                {
                    string? newPassword = PromptNewPassword("UNIQUE NOTE PASSWORD",
                        "Choose a password for this UNIQUE note. It is asked every time the note is opened and cannot be recovered.",
                        PasswordPolicy.Strong);
                    if (newPassword == null)
                    {
                        return;
                    }

                    _pendingUniquePassword = newPassword;
                    _editorUniqueSalt = Convert.ToBase64String(CryptoService.RandomBytes(CryptoService.SaltSize));
                    _editorUniqueIterations = CryptoService.KdfIterations;
                }
            }

            _pendingTier = tier;
            MarkEditorDirty();
            UpdateTierUi();
        }

        private void ChangeUniquePwdButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || !_editorOpen)
            {
                return;
            }

            string? newPassword = PromptNewPassword("CHANGE UNIQUE NOTE PASSWORD",
                "Choose a new password for this UNIQUE note. The change takes effect when you save.", PasswordPolicy.Strong);
            if (newPassword == null)
            {
                return;
            }

            _pendingUniquePassword = newPassword;
            _editorUniqueSalt = Convert.ToBase64String(CryptoService.RandomBytes(CryptoService.SaltSize));
            _editorUniqueIterations = CryptoService.KdfIterations;
            _editorDirty = true;
            UpdateTierUi();
            ShowEditorStatus("Unique password will change on save");
        }

        private void UpdateTierUi()
        {
            if (OpenTierButton == null)
            {
                return;
            }

            UpdateTierButton(OpenTierButton, _pendingTier == Tiers.Open);
            UpdateTierButton(KeyTierButton, _pendingTier == Tiers.Key);
            UpdateTierButton(MasterTierButton, _pendingTier == Tiers.Master);
            UpdateTierButton(UniqueTierButton, _pendingTier == Tiers.Unique);

            SecureFieldsPanel.Visibility = Tiers.IsSecured(_pendingTier) ? Visibility.Visible : Visibility.Collapsed;
            ChangeUniquePwdButton.Visibility = _pendingTier == Tiers.Unique ? Visibility.Visible : Visibility.Collapsed;

            switch (_pendingTier)
            {
                case Tiers.Key:
                    TierWarningText.Text = "KEY: 4-digit code (10,000 combinations) — weak against offline guessing. No recovery.";
                    TierWarningText.Foreground = ThemeManager.Status;
                    break;
                case Tiers.Master:
                    TierWarningText.Text = "MASTER: strong password required (8+ chars, upper/lower/digit/symbol). Recovery key recovers MASTER notes only.";
                    TierWarningText.Foreground = ThemeManager.TextSecondary;
                    break;
                case Tiers.Unique:
                    TierWarningText.Text = "UNIQUE: this note has its own password, asked every time it is opened. No recovery.";
                    TierWarningText.Foreground = ThemeManager.TextSecondary;
                    break;
                default:
                    TierWarningText.Text = _editingOriginalTier != Tiers.Open
                        ? "OPEN: plaintext. Saving will store only Name, URL, and Notes; username and password will be discarded."
                        : "OPEN: stored as plaintext (Name, URL, Notes). Username/email and password are unavailable.";
                    TierWarningText.Foreground = _editingOriginalTier != Tiers.Open ? ThemeManager.Status : ThemeManager.TextSecondary;
                    break;
            }

            if (_pendingTier == Tiers.Unique)
            {
                UniqueInfoText.Text = _pendingUniquePassword != null
                    ? "New unique password will be applied on save."
                    : "Unique password is unlocked for this editing session.";
            }
            else
            {
                UniqueInfoText.Text = string.Empty;
            }
        }

        private static void UpdateTierButton(Button button, bool active)
        {
            if (active)
            {
                button.Background = ThemeManager.Accent;
                button.Foreground = ThemeManager.SelectionText;
                button.BorderBrush = ThemeManager.Accent;
            }
            else
            {
                button.Background = ThemeManager.HeaderButton;
                button.Foreground = ThemeManager.TextPrimary;
                button.BorderBrush = ThemeManager.HeaderButtonBorder;
            }
        }

        private void ShowPwdButton_Click(object sender, RoutedEventArgs e)
        {
            if (PwdPlainBox.Visibility == Visibility.Visible)
            {
                PwdPlainBox.Visibility = Visibility.Collapsed;
                PwdBox.Visibility = Visibility.Visible;
                ShowPwdButton.Content = "SHOW";
            }
            else
            {
                PwdPlainBox.Text = PwdBox.Password;
                PwdBox.Visibility = Visibility.Collapsed;
                PwdPlainBox.Visibility = Visibility.Visible;
                ShowPwdButton.Content = "HIDE";
            }
        }

        private void CopyUserButton_Click(object sender, RoutedEventArgs e)
        {
            CopySecret(UsernameBox.Text, _pendingTier);
        }

        private void CopyPwdButton_Click(object sender, RoutedEventArgs e)
        {
            CopySecret(GetEditorPassword(), _pendingTier);
        }

        private void GenPwdButton_Click(object sender, RoutedEventArgs e)
        {
            string generated = GeneratePassword(24);
            SetEditorPassword(generated);
            if (PwdPlainBox.Visibility != Visibility.Visible)
            {
                PwdBox.Password = generated;
            }

            MarkEditorDirty();
            ShowEditorStatus("Generated a 24-character password — press SAVE to store it");
        }

        private static string GeneratePassword(int length)
        {
            const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
            const string lower = "abcdefghijkmnopqrstuvwxyz";
            const string digits = "23456789";
            const string symbols = "!@#$%^&*()-_=+[]{};:,.?/";
            string all = upper + lower + digits + symbols;
            var chars = new List<char>(length);
            chars.Add(upper[RandomNumberGenerator.GetInt32(upper.Length)]);
            chars.Add(lower[RandomNumberGenerator.GetInt32(lower.Length)]);
            chars.Add(digits[RandomNumberGenerator.GetInt32(digits.Length)]);
            chars.Add(symbols[RandomNumberGenerator.GetInt32(symbols.Length)]);
            while (chars.Count < length)
            {
                chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
            }

            for (int i = chars.Count - 1; i > 0; i--)
            {
                int j = RandomNumberGenerator.GetInt32(i + 1);
                (chars[i], chars[j]) = (chars[j], chars[i]);
            }

            return new string(chars.ToArray());
        }

        private async void BackButton_Click(object sender, RoutedEventArgs e)
        {
            await BackAsync();
        }

        private async Task BackAsync()
        {
            if (_busy || !_editorOpen)
            {
                return;
            }

            if (_editorDirty)
            {
                string action = PromptSaveDirty();
                if (action == "cancel")
                {
                    return;
                }

                if (action == "save")
                {
                    bool saved = await SaveEditorAsync();
                    if (!saved)
                    {
                        return;
                    }
                }
            }

            CloseEditorInternal();
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            await SaveEditorAsync();
        }

        private string PromptSaveDirty()
        {
            _modalOpen = true;
            _suppressDeactivate = true;
            try
            {
                string name = string.IsNullOrWhiteSpace(NameBox.Text) ? "(unnamed)" : NameBox.Text.Trim();
                return KryptDialogs.AskSaveDirty(this, name);
            }
            finally
            {
                _modalOpen = false;
                _suppressDeactivate = false;
                Activate();
            }
        }

        private async Task<bool> SaveEditorAsync()
        {
            if (_busy || !_editorOpen || _editingNoteId == null)
            {
                return false;
            }

            string name = NameBox.Text.Trim();
            if (name.Length == 0)
            {
                ShowEditorStatus("Name is required", error: true);
                NameBox.Focus();
                return false;
            }

            string noteId = _editingNoteId;
            string pendingTier = _pendingTier;
            string originalTier = _editingOriginalTier;
            NotePayload payload = new NotePayload
            {
                Url = UrlBox.Text,
                Username = UsernameBox.Text,
                Password = GetEditorPassword(),
                Notes = NotesBox.Text
            };

            try
            {
                if (pendingTier == Tiers.Open)
                {
                    if (originalTier != Tiers.Open)
                    {
                        bool confirm = ConfirmDanger("MAKE NOTE OPEN?",
                            "This note will be stored as PLAINTEXT (Name, URL, Notes). Username and password will be discarded.\n\nContinue?",
                            "Make Open", "Cancel");
                        if (!confirm)
                        {
                            return false;
                        }
                    }

                    NoteRecord record = GetOrCreateRecord(noteId);
                    record.Name = name;
                    record.Tier = Tiers.Open;
                    record.Url = payload.Url;
                    record.Notes = payload.Notes;
                    record.Salt = string.Empty;
                    record.Iterations = 0;
                    record.Nonce = string.Empty;
                    record.Cipher = string.Empty;
                    record.Tag = string.Empty;
                    record.UpdatedUtc = DateTime.UtcNow;
                    AfterRecordSaved(record, payload, Tiers.Open);
                    _store.Save();
                    OnSaveCompleted(record, originalTier);
                    return true;
                }

                if (pendingTier == Tiers.Key || pendingTier == Tiers.Master)
                {
                    byte[]? tierKey = pendingTier == Tiers.Key ? _keyDek : _masterDek;
                    if (tierKey == null)
                    {
                        bool unlocked = pendingTier == Tiers.Key
                            ? await EnsureKeyTierUnlockedAsync()
                            : await EnsureMasterTierUnlockedAsync();
                        if (!unlocked)
                        {
                            return false;
                        }

                        tierKey = pendingTier == Tiers.Key ? _keyDek : _masterDek;
                    }

                    if (tierKey == null)
                    {
                        return false;
                    }

                    byte[] keyForTask = tierKey;
                    var enc = await RunBusyAsync("Encrypting...", () => CryptoService.EncryptPayload(keyForTask, payload, pendingTier, noteId));
                    NoteRecord record = GetOrCreateRecord(noteId);
                    record.Name = name;
                    record.Tier = pendingTier;
                    record.Url = string.Empty;
                    record.Notes = string.Empty;
                    record.Salt = string.Empty;
                    record.Iterations = 0;
                    record.Nonce = enc.Nonce;
                    record.Cipher = enc.Cipher;
                    record.Tag = enc.Tag;
                    record.UpdatedUtc = DateTime.UtcNow;
                    AfterRecordSaved(record, payload, pendingTier);
                    _store.Save();
                    OnSaveCompleted(record, originalTier);
                    return true;
                }

                // UNIQUE
                if (_pendingUniquePassword != null)
                {
                    string password = _pendingUniquePassword;
                    string saltB64 = _editorUniqueSalt;
                    int iterations = _editorUniqueIterations > 0 ? _editorUniqueIterations : CryptoService.KdfIterations;
                    UniqueSaveResult? result = await RunBusyAsync("Encrypting...", () =>
                    {
                        byte[] salt = Convert.FromBase64String(saltB64);
                        byte[] key = CryptoService.DeriveKey(password, salt, iterations);
                        try
                        {
                            var enc = CryptoService.EncryptPayload(key, payload, Tiers.Unique, noteId);
                            return new UniqueSaveResult
                            {
                                Key = key,
                                Salt = saltB64,
                                Iterations = iterations,
                                Nonce = enc.Nonce,
                                Cipher = enc.Cipher,
                                Tag = enc.Tag
                            };
                        }
                        catch
                        {
                            CryptographicOperations.ZeroMemory(key);
                            throw;
                        }
                    });

                    if (result == null)
                    {
                        return false;
                    }

                    if (_editorUniqueKey != null)
                    {
                        CryptographicOperations.ZeroMemory(_editorUniqueKey);
                    }

                    _editorUniqueKey = result.Key;
                    _editorUniqueSalt = result.Salt;
                    _editorUniqueIterations = result.Iterations;
                    _pendingUniquePassword = null;

                    NoteRecord record = GetOrCreateRecord(noteId);
                    record.Name = name;
                    record.Tier = Tiers.Unique;
                    record.Url = string.Empty;
                    record.Notes = string.Empty;
                    record.Salt = result.Salt;
                    record.Iterations = result.Iterations;
                    record.Nonce = result.Nonce;
                    record.Cipher = result.Cipher;
                    record.Tag = result.Tag;
                    record.UpdatedUtc = DateTime.UtcNow;
                    AfterRecordSaved(record, payload, Tiers.Unique);
                    _store.Save();
                    OnSaveCompleted(record, originalTier);
                    return true;
                }

                if (_editorUniqueKey == null)
                {
                    ShowEditorStatus("Unique password is not set", error: true);
                    return false;
                }

                byte[] uniqueKey = _editorUniqueKey;
                var uniqueEnc = await RunBusyAsync("Encrypting...", () => CryptoService.EncryptPayload(uniqueKey, payload, Tiers.Unique, noteId));
                NoteRecord uniqueRecord = GetOrCreateRecord(noteId);
                uniqueRecord.Name = name;
                uniqueRecord.Tier = Tiers.Unique;
                uniqueRecord.Url = string.Empty;
                uniqueRecord.Notes = string.Empty;
                uniqueRecord.Salt = _editorUniqueSalt;
                uniqueRecord.Iterations = _editorUniqueIterations > 0 ? _editorUniqueIterations : CryptoService.KdfIterations;
                uniqueRecord.Nonce = uniqueEnc.Nonce;
                uniqueRecord.Cipher = uniqueEnc.Cipher;
                uniqueRecord.Tag = uniqueEnc.Tag;
                uniqueRecord.UpdatedUtc = DateTime.UtcNow;
                AfterRecordSaved(uniqueRecord, payload, Tiers.Unique);
                _store.Save();
                OnSaveCompleted(uniqueRecord, originalTier);
                return true;
            }
            catch (Exception ex)
            {
                ShowErrorInfo("SAVE FAILED", ex.Message);
                return false;
            }
        }

        private NoteRecord GetOrCreateRecord(string noteId)
        {
            NoteRecord? record = _store.Data.Notes.FirstOrDefault(n => n.Id == noteId);
            if (record == null)
            {
                record = new NoteRecord { Id = noteId, CreatedUtc = DateTime.UtcNow };
                _store.Data.Notes.Add(record);
            }

            return record;
        }

        private void AfterRecordSaved(NoteRecord record, NotePayload payload, string tier)
        {
            if (tier == Tiers.Open)
            {
                _plainByNoteId.Remove(record.Id);
            }
            else
            {
                _plainByNoteId[record.Id] = payload;
                _lockedPreview.Remove(record.Id);
            }
        }

        private void OnSaveCompleted(NoteRecord record, string originalTier)
        {
            _editorDirty = false;
            _editorIsNew = false;
            _editingOriginalTier = record.Tier;
            _pendingTier = record.Tier;
            if (record.Tier != Tiers.Unique)
            {
                _pendingUniquePassword = null;
            }

            DeleteNoteButton.Visibility = Visibility.Visible;
            if (originalTier == Tiers.Unique && record.Tier != Tiers.Unique && _editorUniqueKey != null)
            {
                CryptographicOperations.ZeroMemory(_editorUniqueKey);
                _editorUniqueKey = null;
            }

            UpdateTierUi();
            UpdateLockUi();
            UpdateCountText();
            ShowEditorStatus(record.Tier == Tiers.Open ? "Saved (plaintext)" : "Saved (encrypted)");
            if (SettingsOverlay.Visibility == Visibility.Visible)
            {
                RebuildSettingsOptions();
            }
        }

        private async Task<bool> EnsureKeyTierUnlockedAsync()
        {
            if (_keyDek != null)
            {
                return true;
            }

            TierHeader header = _store.Data.KeyTier;
            if (!header.Configured)
            {
                string? pin = PromptNewPassword("SET KEY CODE",
                    "Choose a 4-digit KEY code for the KEY tier. It cannot be recovered.", PasswordPolicy.KeyPin);
                if (pin == null)
                {
                    return false;
                }

                TierSetupResult? setup = await RunBusyAsync("Encrypting...", () =>
                {
                    TierHeader h = CryptoService.CreateTierKey(pin, Tiers.Key, out byte[] d);
                    return new TierSetupResult { Header = h, Dek = d };
                });
                if (setup == null)
                {
                    return false;
                }

                _store.Data.KeyTier = setup.Header;
                _keyDek = setup.Dek;
                _store.Save();
                ShowStatus("KEY code set; KEY tier unlocked");
                UpdateLockUi();
                if (SettingsOverlay.Visibility == Visibility.Visible)
                {
                    RebuildSettingsOptions();
                }

                return true;
            }

            string? existingPin = PromptPassword("UNLOCK KEY TIER", "Enter the 4-digit KEY code to unlock the KEY tier.", false, out _);
            if (existingPin == null)
            {
                return false;
            }

            TierUnlockResult? result = await RunBusyAsync("Decrypting...", () => UnlockTierCore(Tiers.Key, existingPin));
            if (result == null)
            {
                ShowErrorInfo("WRONG KEY CODE", "That KEY code could not decrypt the vault.");
                return false;
            }

            ApplyTierUnlock(Tiers.Key, result);
            return true;
        }

        private async Task<bool> EnsureMasterTierUnlockedAsync()
        {
            if (_masterDek != null)
            {
                return true;
            }

            TierHeader header = _store.Data.MasterTier;
            if (!header.Configured)
            {
                string? password = PromptNewPassword("SET MASTER PASSWORD",
                    "Choose a strong master password for the MASTER tier. A recovery key will be generated for it.",
                    PasswordPolicy.Strong);
                if (password == null)
                {
                    return false;
                }

                string recoveryKey = CryptoService.GenerateRecoveryKey();
                TierSetupResult? setup = await RunBusyAsync("Encrypting...", () =>
                {
                    TierHeader h = CryptoService.CreateTierKey(password, Tiers.Master, out byte[] d);
                    CryptoService.AttachRecovery(h, d, recoveryKey);
                    return new TierSetupResult { Header = h, Dek = d, RecoveryKey = recoveryKey };
                });
                if (setup == null)
                {
                    return false;
                }

                _store.Data.MasterTier = setup.Header;
                _masterDek = setup.Dek;
                _store.Save();
                ShowRecoveryKeyDialog(setup.RecoveryKey);
                ShowStatus("Master password set; MASTER tier unlocked");
                UpdateLockUi();
                if (SettingsOverlay.Visibility == Visibility.Visible)
                {
                    RebuildSettingsOptions();
                }

                return true;
            }

            return await UnlockMasterInteractiveAsync();
        }

        private async void DeleteNoteButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || !_editorOpen || _editingNoteId == null)
            {
                return;
            }

            NoteRecord? record = _store.Data.Notes.FirstOrDefault(n => n.Id == _editingNoteId);
            if (record == null)
            {
                CloseEditorInternal();
                return;
            }

            if (!ConfirmDanger("DELETE NOTE", "Delete \"" + record.Name + "\" permanently?", "Delete", "Cancel"))
            {
                return;
            }

            CloseEditorInternal();
            _store.Data.Notes.Remove(record);
            _plainByNoteId.Remove(record.Id);
            _lockedPreview.Remove(record.Id);
            _store.Save();
            RenderList();
            UpdateCountText();
            ShowStatus("Note deleted");
            FocusSearch();
        }

        private void DeleteNoteWithConfirm(NoteRecord note)
        {
            if (_modalOpen)
            {
                return;
            }

            if (!ConfirmDanger("DELETE NOTE", "Delete \"" + note.Name + "\" permanently?", "Delete", "Cancel"))
            {
                return;
            }

            _store.Data.Notes.Remove(note);
            _plainByNoteId.Remove(note.Id);
            _lockedPreview.Remove(note.Id);
            _store.Save();
            RenderList();
            UpdateCountText();
            ShowStatus("Note deleted");
        }

        // ------------------------------------------------------------------
        // Modal helpers
        // ------------------------------------------------------------------

        private string? PromptPassword(string title, string message, bool offerRecovery, out bool recoveryChosen)
        {
            _modalOpen = true;
            _suppressDeactivate = true;
            try
            {
                return KryptDialogs.AskPassword(this, title, message, offerRecovery, out recoveryChosen);
            }
            finally
            {
                _modalOpen = false;
                _suppressDeactivate = false;
                Activate();
            }
        }

        private string? PromptNewPassword(string title, string message, PasswordPolicy policy)
        {
            _modalOpen = true;
            _suppressDeactivate = true;
            try
            {
                return KryptDialogs.AskNewPassword(this, title, message, policy);
            }
            finally
            {
                _modalOpen = false;
                _suppressDeactivate = false;
                Activate();
            }
        }

        private string? PromptText(string title, string message, string initial)
        {
            _modalOpen = true;
            _suppressDeactivate = true;
            try
            {
                return KryptDialogs.AskText(this, title, message, initial);
            }
            finally
            {
                _modalOpen = false;
                _suppressDeactivate = false;
                Activate();
            }
        }

        private void ShowRecoveryKeyDialog(string recoveryKey)
        {
            _modalOpen = true;
            _suppressDeactivate = true;
            try
            {
                KryptDialogs.ShowRecoveryKey(this, recoveryKey);
            }
            finally
            {
                _modalOpen = false;
                _suppressDeactivate = false;
                Activate();
            }
        }

        private bool ConfirmDanger(string title, string message, string okText, string cancelText)
        {
            _modalOpen = true;
            _suppressDeactivate = true;
            try
            {
                return BiosDialogs.Confirm(this, title, message, danger: true, okText: okText, cancelText: cancelText);
            }
            finally
            {
                _modalOpen = false;
                _suppressDeactivate = false;
                Activate();
            }
        }

        private void ShowErrorInfo(string title, string message, bool error = true)
        {
            _modalOpen = true;
            _suppressDeactivate = true;
            try
            {
                if (error)
                {
                    BiosDialogs.Error(this, title, message);
                }
                else
                {
                    BiosDialogs.Info(this, title, message);
                }
            }
            finally
            {
                _modalOpen = false;
                _suppressDeactivate = false;
                Activate();
            }
        }

        // ------------------------------------------------------------------
        // Master / KEY password management from settings
        // ------------------------------------------------------------------

        private async Task SetOrChangeMasterAsync()
        {
            if (_busy)
            {
                return;
            }

            try
            {
                TierHeader header = _store.Data.MasterTier;
                if (!header.Configured)
                {
                    string? password = PromptNewPassword("SET MASTER PASSWORD",
                        "Choose a strong master password for the MASTER tier. A recovery key will be generated and shown once.",
                        PasswordPolicy.Strong);
                    if (password == null)
                    {
                        return;
                    }

                    string recoveryKey = CryptoService.GenerateRecoveryKey();
                    TierSetupResult? setup = await RunBusyAsync("Encrypting...", () =>
                    {
                        TierHeader h = CryptoService.CreateTierKey(password, Tiers.Master, out byte[] d);
                        CryptoService.AttachRecovery(h, d, recoveryKey);
                        return new TierSetupResult { Header = h, Dek = d, RecoveryKey = recoveryKey };
                    });
                    if (setup == null)
                    {
                        return;
                    }

                    _store.Data.MasterTier = setup.Header;
                    if (_masterDek != null)
                    {
                        CryptographicOperations.ZeroMemory(_masterDek);
                    }

                    _masterDek = setup.Dek;
                    _store.Save();
                    RebuildSettingsOptions();
                    ShowRecoveryKeyDialog(setup.RecoveryKey);
                    ShowStatus("Master password set; MASTER tier unlocked");
                    UpdateLockUi();
                    RenderList();
                    return;
                }

                string? current = PromptPassword("CHANGE MASTER PASSWORD", "Enter the current master password.", false, out _);
                if (current == null)
                {
                    return;
                }

                byte[]? verified = await RunBusyAsync("Decrypting...", () => CryptoService.UnwrapTierKey(header, current, Tiers.Master));
                if (verified == null)
                {
                    ShowErrorInfo("WRONG MASTER PASSWORD", "The current master password is incorrect.");
                    return;
                }

                string? newPassword = PromptNewPassword("CHANGE MASTER PASSWORD",
                    "Choose the new master password. MASTER notes will be re-wrapped with it; the recovery key remains valid.",
                    PasswordPolicy.Strong);
                if (newPassword == null)
                {
                    CryptographicOperations.ZeroMemory(verified);
                    return;
                }

                TierHeader clone = CloneMasterHeader(header);
                HeaderRewrapResult? rewrap = await RunBusyAsync("Encrypting...", () =>
                {
                    CryptoService.RewrapTierKey(clone, verified, newPassword, Tiers.Master);
                    return new HeaderRewrapResult { Header = clone };
                });

                CryptographicOperations.ZeroMemory(verified);
                if (rewrap == null)
                {
                    return;
                }

                _store.Data.MasterTier = rewrap.Header;
                _store.Save();
                RebuildSettingsOptions();
                ShowStatus("Master password changed");
                if (SettingsOverlay.Visibility == Visibility.Visible)
                {
                    HotkeyStatusText.Text = "Master password changed. Existing recovery key remains valid.";
                }
            }
            catch (Exception ex)
            {
                ShowErrorInfo("MASTER PASSWORD ERROR", ex.Message);
            }
        }

        private async Task RegenerateRecoveryAsync()
        {
            if (_busy)
            {
                return;
            }

            try
            {
                TierHeader header = _store.Data.MasterTier;
                if (!header.Configured)
                {
                    return;
                }

                string? current = PromptPassword("REGENERATE RECOVERY KEY",
                    "Enter the current master password to replace the recovery key.", false, out _);
                if (current == null)
                {
                    return;
                }

                byte[]? verified = await RunBusyAsync("Decrypting...", () => CryptoService.UnwrapTierKey(header, current, Tiers.Master));
                if (verified == null)
                {
                    ShowErrorInfo("WRONG MASTER PASSWORD", "The current master password is incorrect.");
                    return;
                }

                string newKey = CryptoService.GenerateRecoveryKey();
                HeaderRewrapResult? result = await RunBusyAsync("Encrypting...", () =>
                {
                    TierHeader clone = CloneMasterHeader(header);
                    CryptoService.AttachRecovery(clone, verified, newKey);
                    return new HeaderRewrapResult { Header = clone, RecoveryKey = newKey };
                });

                CryptographicOperations.ZeroMemory(verified);
                if (result == null)
                {
                    return;
                }

                _store.Data.MasterTier = result.Header;
                _store.Save();
                RebuildSettingsOptions();
                ShowRecoveryKeyDialog(result.RecoveryKey);
                ShowStatus("Recovery key regenerated");
            }
            catch (Exception ex)
            {
                ShowErrorInfo("RECOVERY KEY ERROR", ex.Message);
            }
        }

        private async Task SetOrChangeKeyAsync()
        {
            if (_busy)
            {
                return;
            }

            try
            {
                TierHeader header = _store.Data.KeyTier;
                if (!header.Configured)
                {
                    string? pin = PromptNewPassword("SET KEY CODE",
                        "Choose a 4-digit KEY code for the KEY tier. It cannot be recovered.", PasswordPolicy.KeyPin);
                    if (pin == null)
                    {
                        return;
                    }

                    TierSetupResult? setup = await RunBusyAsync("Encrypting...", () =>
                    {
                        TierHeader h = CryptoService.CreateTierKey(pin, Tiers.Key, out byte[] d);
                        return new TierSetupResult { Header = h, Dek = d };
                    });
                    if (setup == null)
                    {
                        return;
                    }

                    _store.Data.KeyTier = setup.Header;
                    if (_keyDek != null)
                    {
                        CryptographicOperations.ZeroMemory(_keyDek);
                    }

                    _keyDek = setup.Dek;
                    _store.Save();
                    RebuildSettingsOptions();
                    UpdateLockUi();
                    RenderList();
                    ShowStatus("KEY code set; KEY tier unlocked");
                    return;
                }

                string? current = PromptPassword("CHANGE KEY CODE", "Enter the current 4-digit KEY code.", false, out _);
                if (current == null)
                {
                    return;
                }

                byte[]? verified = await RunBusyAsync("Decrypting...", () => CryptoService.UnwrapTierKey(header, current, Tiers.Key));
                if (verified == null)
                {
                    ShowErrorInfo("WRONG KEY CODE", "The current KEY code is incorrect.");
                    return;
                }

                string? newPin = PromptNewPassword("CHANGE KEY CODE", "Choose the new 4-digit KEY code.", PasswordPolicy.KeyPin);
                if (newPin == null)
                {
                    CryptographicOperations.ZeroMemory(verified);
                    return;
                }

                TierHeader clone = new TierHeader();
                HeaderRewrapResult? rewrap = await RunBusyAsync("Encrypting...", () =>
                {
                    CryptoService.RewrapTierKey(clone, verified, newPin, Tiers.Key);
                    return new HeaderRewrapResult { Header = clone };
                });

                CryptographicOperations.ZeroMemory(verified);
                if (rewrap == null)
                {
                    return;
                }

                _store.Data.KeyTier = rewrap.Header;
                _store.Save();
                RebuildSettingsOptions();
                ShowStatus("KEY code changed");
                if (SettingsOverlay.Visibility == Visibility.Visible)
                {
                    HotkeyStatusText.Text = "KEY code changed.";
                }
            }
            catch (Exception ex)
            {
                ShowErrorInfo("KEY CODE ERROR", ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // Keyboard
        // ------------------------------------------------------------------

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_busy)
            {
                e.Handled = true;
                return;
            }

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

            if (e.Key == Key.F1)
            {
                ShowHelp();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.F12)
            {
                OpenSettings();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                _ = LockAllAsync();
                return;
            }

            if (_editorOpen)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    _ = BackAsync();
                }
                else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    e.Handled = true;
                    _ = SaveEditorAsync();
                }

                return;
            }

            if (e.Key == Key.Escape)
            {
                HidePopup();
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
                OpenSelected();
                e.Handled = true;
            }
            else if (e.Key == Key.Delete)
            {
                if (_selectedIndex >= 0 && _selectedIndex < _filtered.Count)
                {
                    DeleteNoteWithConfirm(_filtered[_selectedIndex]);
                }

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
                    "KRYPT COMMANDER - HELP\n\n" +
                    "A local-only secure notes and password vault. AES-256-GCM encryption with\n" +
                    "PBKDF2-HMAC-SHA256 key derivation. Nothing leaves this computer.\n\n" +
                    "TIERS\n" +
                    "  OPEN    No encryption. Name, URL, Notes only; stored as plaintext.\n" +
                    "  KEY     Protected by a 4-digit code. Weak against offline guessing. No recovery.\n" +
                    "  MASTER  Protected by a strong master password (8+ chars, upper, lower,\n" +
                    "          digit, symbol). Recovery key can recover MASTER notes.\n" +
                    "  UNIQUE  Protected by its own per-note password, asked every time the note\n" +
                    "          is opened. No recovery.\n\n" +
                    "  All notes have an unencrypted NAME so you can identify them. Secured URLs,\n" +
                    "  usernames/emails, passwords, and notes are encrypted. Locked secured notes\n" +
                    "  show random cryptic previews.\n\n" +
                    "UNLOCKING AND LOCKING\n" +
                    "  Opening a KEY note asks for the KEY code once; opening a MASTER note asks\n" +
                    "  for the master password once. That tier stays unlocked while visible and\n" +
                    "  for the lock grace period after the popup is hidden (" +
                    SettingsStore.FormatGrace(_settings.GracePeriodSeconds) + ").\n" +
                    "  Keyboard: Ctrl+L locks everything now. Esc hides. Windows lock/suspend locks\n" +
                    "  immediately. Locked tiers wipe decrypted data from memory.\n" +
                    "  UNIQUE notes ask for their own password every time they are opened.\n\n" +
                    "GRACE PERIOD, DIRTY DATA, SOUNDS\n" +
                    "  If the grace period expires while a note has unsaved changes, the dirty\n" +
                    "  changes are discarded (the original encrypted note is untouched) and a\n" +
                    "  distinct Necron-style discard sound plays.\n" +
                    "  While hidden with a copied secret still on the clipboard, a harsh warning\n" +
                    "  beep plays once per second until you return, copy something else, or the\n" +
                    "  vault locks. The clipboard is cleared when the vault locks.\n\n" +
                    "SEARCH\n" +
                    "  Search matches note NAMES for all notes and URLs of OPEN notes only\n" +
                    "  (secured URLs are encrypted).\n\n" +
                    "EDITOR\n" +
                    "  Save re-encrypts secured notes with a fresh nonce (and fresh key/salt when\n" +
                    "  a UNIQUE password changes). Tier and password changes are available for\n" +
                    "  every note. Downgrading to OPEN requires confirmation.\n" +
                    "  COPY copies username/password; GENERATE creates a 24-character password.\n\n" +
                    "RECOVERY\n" +
                    "  Only MASTER notes can be recovered, using the recovery key shown when the\n" +
                    "  master password was created. KEY and UNIQUE notes have no recovery.\n" +
                    "  The recovery key can be regenerated in Settings (F12) with the current\n" +
                    "  master password.\n\n" +
                    "SYSTEM\n" +
                    "  Alt+X (rebindable) shows/hides Krypt Commander. Use the tray menu to exit.\n" +
                    "  F12 Settings; F1 this help.";

                BiosDialogs.Help(this, "HELP", text);
            }
            finally
            {
                _modalOpen = false;
                _suppressDeactivate = false;
                Activate();
            }
        }

        // ------------------------------------------------------------------
        // Window commands
        // ------------------------------------------------------------------

        private void HideButton_Click(object sender, RoutedEventArgs e)
        {
            if (_editorOpen && _editorDirty && !_busy)
            {
                // Hiding is allowed; dirty state stays in memory until the grace timer expires.
            }

            HidePopup();
        }

        private async void LockAllButton_Click(object sender, RoutedEventArgs e)
        {
            await LockAllAsync();
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            OpenSettings();
        }

        // ------------------------------------------------------------------
        // Settings overlay
        // ------------------------------------------------------------------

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
            if (_editorOpen)
            {
                FocusEditorFirstField();
            }
            else
            {
                FocusSearch();
            }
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

            GraceOptionsPanel.Children.Clear();
            foreach (int seconds in SettingsStore.GraceChoices)
            {
                int value = seconds;
                bool active = _settings.GracePeriodSeconds == value;
                GraceOptionsPanel.Children.Add(MakeOptionButton(
                    (active ? "> " : "  ") + SettingsStore.FormatGrace(value), active, () =>
                    {
                        _settings.GracePeriodSeconds = value;
                        SettingsStore.Save(_settings);
                        RebuildSettingsOptions();
                    }));
            }

            MasterStatusText.Text = _store.Data.MasterTier.Configured
                ? "Status: configured. MASTER tier is " + (MasterUnlocked ? "UNLOCKED." : "LOCKED.") +
                  (string.IsNullOrEmpty(_store.Data.MasterTier.RecoveryCipher) ? " No recovery key." : " Recovery key is set.")
                : "Status: not configured yet. Setting it up generates a recovery key shown once.";

            MasterActionsPanel.Children.Clear();
            if (!_store.Data.MasterTier.Configured)
            {
                MasterActionsPanel.Children.Add(MakeActionButton("SET MASTER PASSWORD", () => _ = SetOrChangeMasterAsync()));
            }
            else
            {
                MasterActionsPanel.Children.Add(MakeActionButton("CHANGE MASTER PASSWORD", () => _ = SetOrChangeMasterAsync()));
                MasterActionsPanel.Children.Add(MakeActionButton("REGENERATE RECOVERY KEY", () => _ = RegenerateRecoveryAsync()));
            }

            KeyStatusText.Text = _store.Data.KeyTier.Configured
                ? "Status: configured. KEY tier is " + (KeyUnlocked ? "UNLOCKED." : "LOCKED.") + " No recovery."
                : "Status: not configured yet.";

            KeyActionsPanel.Children.Clear();
            KeyActionsPanel.Children.Add(MakeActionButton(
                _store.Data.KeyTier.Configured ? "CHANGE KEY CODE" : "SET KEY CODE",
                () => _ = SetOrChangeKeyAsync()));

            StartupOptionsPanel.Children.Clear();
            bool startupOn = StartupManager.IsEnabled();
            StartupOptionsPanel.Children.Add(MakeOptionButton(
                (startupOn ? "> " : "  ") + "ON", startupOn, () =>
                {
                    if (!StartupManager.SetEnabled(true))
                    {
                        ShowErrorInfo("STARTUP ERROR", "Unable to update the Windows startup entry. Check your permissions and try again.");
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
                        ShowErrorInfo("STARTUP ERROR", "Unable to update the Windows startup entry. Check your permissions and try again.");
                        return;
                    }

                    _settings.StartWithWindows = false;
                    SettingsStore.Save(_settings);
                    RebuildSettingsOptions();
                }));

            UpdateHotkeyUi();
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

        private static Button MakeActionButton(string text, Action onClick)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)Application.Current.FindResource("SmallButtonStyle"),
                Height = 24,
                Padding = new Thickness(10, 2, 10, 2),
                Margin = new Thickness(0, 0, 6, 6)
            };
            button.Click += (_, _) => onClick();
            return button;
        }

        private void ThemeManager_Changed(object? sender, EventArgs e)
        {
            if (_editorOpen)
            {
                UpdateTierUi();
            }
            else
            {
                RenderList();
            }

            UpdateLockUi();
            if (SettingsOverlay.Visibility == Visibility.Visible)
            {
                RebuildSettingsOptions();
            }
        }

        private void RefreshAllUi()
        {
            UpdateLockUi();
            if (_editorOpen)
            {
                UpdateTierUi();
            }
            else
            {
                RenderList();
            }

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
            if (msg == WmHotkey && wParam.ToInt32() == HotkeyToggleId && !_capturingHotkey && !_modalOpen && !_busy)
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
            AddMenuItem(menu, "Lock all", () => _ = LockAllAsync());
            AddMenuItem(menu, "Hide", HidePopup);
            menu.Items.Add(CreateMenuSeparator());
            AddMenuItem(menu, "Exit Krypt Commander", () => _ = ExitApplicationAsync());
            RootBorder.ContextMenu = menu;
        }

        private void InitializeTray()
        {
            try
            {
                Drawing.Icon icon = LoadTrayIcon();
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("Show Krypt Commander", null, (_, _) => ShowPopup());
                _lockMenuItem = new Forms.ToolStripMenuItem("Lock All");
                _lockMenuItem.Click += (_, _) =>
                {
                    if (_editorOpen && _editorDirty)
                    {
                        ShowPopup();
                    }

                    _ = LockAllAsync();
                };
                menu.Items.Add(_lockMenuItem);
                menu.Items.Add("Settings...", null, (_, _) =>
                {
                    ShowPopup();
                    OpenSettings();
                });
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("Exit", null, (_, _) => _ = ExitApplicationAsync());

                _trayIcon = new Forms.NotifyIcon
                {
                    Icon = icon,
                    Text = "Krypt Commander",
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

        private async Task ExitApplicationAsync()
        {
            if (_exiting)
            {
                return;
            }

            if (_busy)
            {
                return;
            }

            if (_editorOpen && _editorDirty)
            {
                if (SettingsOverlay.Visibility == Visibility.Visible)
                {
                    HideSettings();
                }

                if (!IsVisible)
                {
                    ShowPopup();
                }

                string action = PromptSaveDirty();
                if (action == "cancel")
                {
                    return;
                }

                if (action == "save")
                {
                    bool saved = await SaveEditorAsync();
                    if (!saved)
                    {
                        return;
                    }
                }
            }

            _exiting = true;
            CancelGraceLock();
            ClearOwnedClipboard();
            LockAllSilent();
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
            _graceTimer.Stop();
            _beepTimer.Stop();
            StopBeepAndSound();
            ThemeManager.Changed -= ThemeManager_Changed;
            try
            {
                Microsoft.Win32.SystemEvents.SessionSwitch -= SystemEvents_SessionSwitch;
                Microsoft.Win32.SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
            }
            catch
            {
            }

            ClearOwnedClipboard();
            if (_keyDek != null)
            {
                CryptographicOperations.ZeroMemory(_keyDek);
                _keyDek = null;
            }

            if (_masterDek != null)
            {
                CryptographicOperations.ZeroMemory(_masterDek);
                _masterDek = null;
            }

            if (_editorUniqueKey != null)
            {
                CryptographicOperations.ZeroMemory(_editorUniqueKey);
                _editorUniqueKey = null;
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

            SoundService.Stop();
        }
    }
}
