using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace ViewCommander
{
    public partial class MainWindow : Window
    {
        private const int WmHotkey = 0x0312;
        private const int HotkeyToggleId = 0x5643;

        private static readonly string[] ImageExtensions =
        {
            ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".bmp", ".gif", ".tif", ".tiff",
            ".ico", ".wdp", ".jxr", ".webp"
        };

        private readonly AppSettings _settings;
        private readonly List<string> _files = new();
        private readonly DispatcherTimer _slideshowTimer;

        private readonly ScaleTransform _zoomTransform = new(1, 1);
        private readonly RotateTransform _rotateTransform = new(0);
        private readonly ScaleTransform _flipTransform = new(1, 1);
        private readonly TranslateTransform _translateTransform = new(0, 0);

        private Forms.NotifyIcon? _trayIcon;
        private HwndSource? _hwndSource;
        private IntPtr _windowHandle;
        private bool _toggleHotkeyRegistered;
        private bool _hotkeyRegistrationFailed;
        private bool _capturingHotkey;
        private bool _exiting;
        private bool _trayHintShown;

        private BitmapSource? _source;
        private int _index = -1;
        private long _fileSize;
        private double _zoom = 1.0;
        private bool _fitMode = true;
        private double _panX;
        private double _panY;
        private int _rotation;
        private bool _flipH;
        private bool _flipV;
        private bool _panning;
        private Point _dragStart;
        private double _panStartX;
        private double _panStartY;
        private bool _slideshowOn;
        private bool _fullscreen;
        private bool _customMaximized;
        private bool _preFullMaximized;
        private Rect _preFullBounds;
        private Rect _preMaxBounds;

        public MainWindow()
        {
            _settings = SettingsStore.Load();

            InitializeComponent();

            try
            {
                Icon = BitmapFrame.Create(new Uri("pack://application:,,,/ViewCommander.ico", UriKind.Absolute));
            }
            catch
            {
            }

            BiosUI.ApplyChrome(this);

            var transform = new TransformGroup();
            transform.Children.Add(_zoomTransform);
            transform.Children.Add(_rotateTransform);
            transform.Children.Add(_flipTransform);
            transform.Children.Add(_translateTransform);
            ImageView.RenderTransform = transform;

            _slideshowTimer = new DispatcherTimer();
            _slideshowTimer.Tick += (_, _) => Navigate(1);
            ApplySlideshowInterval();

            ThemeManager.Changed += ThemeManager_Changed;
            UpdateCheckerBrush();
            BuildContextMenu();
            RenderEmptyState();
            UpdateNavigationUi();
            UpdateCursor();

            InitializeTray();

            new WindowInteropHelper(this).EnsureHandle();
            _windowHandle = new WindowInteropHelper(this).Handle;
            BiosUI.MakeSquareCorners(this);
            _hwndSource = HwndSource.FromHwnd(_windowHandle);
            _hwndSource?.AddHook(WndProc);
            _hotkeyRegistrationFailed = !RegisterConfiguredHotkey();

            Loaded += (_, _) =>
            {
                if (Application.Current is App app)
                {
                    List<string> paths = app.TakePendingOpenPaths();
                    if (paths.Count > 0)
                    {
                        OpenFile(paths[0]);
                    }
                }

                if (_hotkeyRegistrationFailed)
                {
                    ShowTrayBalloon("Hotkey unavailable",
                        "Could not register " + FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey) +
                        ". Open Settings (F12) to choose another hotkey.");
                }
            };
        }

        // ------------------------------------------------------------------
        // Show / hide
        // ------------------------------------------------------------------

        public void ShowViewer()
        {
            if (!IsVisible)
            {
                Show();
            }

            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Topmost = true;
            Topmost = false;
            Activate();
        }

        public void HandleExternalOpen(List<string> paths)
        {
            ShowViewer();
            if (paths.Count > 0)
            {
                OpenFile(paths[0]);
            }
        }

        private void HideToTray()
        {
            if (_capturingHotkey)
            {
                _capturingHotkey = false;
                UpdateHotkeyUi();
            }

            SettingsOverlay.Visibility = Visibility.Collapsed;
            if (_slideshowOn)
            {
                StopSlideshow();
            }

            if (_fullscreen)
            {
                ToggleFullscreen();
            }

            Hide();
        }

        private void HideButton_Click(object sender, RoutedEventArgs e)
        {
            HideToTray();
            ShowTrayHintOnce();
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void ShowTrayHintOnce()
        {
            if (_trayHintShown)
            {
                return;
            }

            _trayHintShown = true;
            ShowTrayBalloon("View Commander is still running",
                "Use the tray icon or " + FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyKey) + " to bring it back.");
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                ToggleCustomMaximize();
                e.Handled = true;
                return;
            }

            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                }
                catch
                {
                }
            }
        }

        private void ToggleCustomMaximize()
        {
            if (_fullscreen)
            {
                return;
            }

            if (_customMaximized)
            {
                _customMaximized = false;
                Left = _preMaxBounds.Left;
                Top = _preMaxBounds.Top;
                Width = _preMaxBounds.Width;
                Height = _preMaxBounds.Height;
            }
            else
            {
                _preMaxBounds = new Rect(Left, Top, Width, Height);
                _customMaximized = true;
                Rect area = SystemParameters.WorkArea;
                Left = area.Left;
                Top = area.Top;
                Width = area.Width;
                Height = area.Height;
            }
        }

        private void ToggleFullscreen()
        {
            if (!_fullscreen)
            {
                _fullscreen = true;
                _preFullBounds = new Rect(Left, Top, Width, Height);
                _preFullMaximized = _customMaximized;
                _customMaximized = false;

                TitleBarBorder.Visibility = Visibility.Collapsed;
                ToolbarBorder.Visibility = Visibility.Collapsed;
                InfoBar.Visibility = Visibility.Collapsed;
                ResizeGrip.Visibility = Visibility.Collapsed;
                FullscreenHint.Visibility = Visibility.Visible;
                RootBorder.BorderThickness = new Thickness(0);
                Topmost = true;
                if (_windowHandle != IntPtr.Zero)
                {
                    Drawing.Rectangle screen = Forms.Screen.FromHandle(_windowHandle).Bounds;
                    NativeMethods.SetWindowPos(_windowHandle, NativeMethods.HwndTopmost,
                        screen.Left, screen.Top, screen.Width, screen.Height, NativeMethods.SwpShowWindow);
                }
                else
                {
                    WindowState = WindowState.Maximized;
                }
            }
            else
            {
                _fullscreen = false;
                Topmost = false;
                if (_windowHandle != IntPtr.Zero)
                {
                    NativeMethods.SetWindowPos(_windowHandle, NativeMethods.HwndNotTopmost, 0, 0, 0, 0, NativeMethods.SwpNoMoveNoSize);
                }

                if (WindowState == WindowState.Maximized)
                {
                    WindowState = WindowState.Normal;
                }

                Left = _preFullBounds.Left;
                Top = _preFullBounds.Top;
                Width = _preFullBounds.Width;
                Height = _preFullBounds.Height;
                TitleBarBorder.Visibility = Visibility.Visible;
                ToolbarBorder.Visibility = Visibility.Visible;
                InfoBar.Visibility = Visibility.Visible;
                ResizeGrip.Visibility = Visibility.Visible;
                FullscreenHint.Visibility = Visibility.Collapsed;
                RootBorder.BorderThickness = new Thickness(1);

                if (_preFullMaximized)
                {
                    _customMaximized = true;
                    Rect area = SystemParameters.WorkArea;
                    Left = area.Left;
                    Top = area.Top;
                    Width = area.Width;
                    Height = area.Height;
                }
            }

            Activate();
        }

        private void ResizeGrip_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
        {
            if (_fullscreen)
            {
                return;
            }

            Width = Math.Max(MinWidth, Width + e.HorizontalChange);
            Height = Math.Max(MinHeight, Height + e.VerticalChange);
        }

        // ------------------------------------------------------------------
        // Opening and loading
        // ------------------------------------------------------------------

        private void OpenButton_Click(object sender, RoutedEventArgs e)
        {
            OpenImageDialog();
        }

        private void OpenImageDialog()
        {
            var dialog = new OpenFileDialog
            {
                Title = "Open Image",
                Filter = "Images|*.png;*.jpg;*.jpeg;*.jpe;*.jfif;*.bmp;*.gif;*.tif;*.tiff;*.ico;*.wdp;*.jxr;*.webp|All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) == true)
            {
                OpenFile(dialog.FileName);
            }
        }

        private void OpenFile(string path)
        {
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path);
            }
            catch
            {
                ShowFileMissing(path);
                return;
            }

            if (!File.Exists(fullPath))
            {
                ShowFileMissing(fullPath);
                return;
            }

            string? folder = Path.GetDirectoryName(fullPath);
            var siblings = new List<string>();
            if (!string.IsNullOrEmpty(folder))
            {
                try
                {
                    foreach (string file in Directory.EnumerateFiles(folder))
                    {
                        if (ImageExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                        {
                            siblings.Add(file);
                        }
                    }
                }
                catch
                {
                }
            }

            siblings.Sort((a, b) => string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase));
            if (!siblings.Any(f => string.Equals(f, fullPath, StringComparison.OrdinalIgnoreCase)))
            {
                siblings.Add(fullPath);
                siblings.Sort((a, b) => string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase));
            }

            _files.Clear();
            _files.AddRange(siblings);
            _index = _files.FindIndex(f => string.Equals(f, fullPath, StringComparison.OrdinalIgnoreCase));
            if (_index < 0)
            {
                _index = 0;
            }

            LoadCurrent();
        }

        private void ShowFileMissing(string path)
        {
            _files.Clear();
            _index = -1;
            _source = null;
            ImageView.Source = null;
            StopSlideshow();
            RenderEmptyState("FILE NOT FOUND", path + "\nThe file may have been moved or deleted.");
            TitleFileText.Text = "NO IMAGE";
            InfoText.Text = "File not found: " + path;
            UpdateNavigationUi();
        }

        private void LoadCurrent()
        {
            if (_index < 0 || _index >= _files.Count)
            {
                RenderEmptyState();
                UpdateNavigationUi();
                return;
            }

            string path = _files[_index];
            _rotation = 0;
            _flipH = false;
            _flipV = false;
            _panX = 0;
            _panY = 0;
            _fitMode = true;
            _panning = false;

            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();

                _source = bitmap;
                _fileSize = new FileInfo(path).Length;
                ImageView.Source = bitmap;
                ImageView.Visibility = Visibility.Visible;
                EmptyPanel.Visibility = Visibility.Collapsed;
                TitleFileText.Text = Path.GetFileName(path);
                Title = "VIEW COMMANDER - " + Path.GetFileName(path);
                ApplyFit();
            }
            catch (Exception ex)
            {
                _source = null;
                ImageView.Source = null;
                TitleFileText.Text = Path.GetFileName(path);
                Title = "VIEW COMMANDER - " + Path.GetFileName(path);
                RenderEmptyState("CANNOT OPEN IMAGE", Path.GetFileName(path) + "\n" + ShortError(ex));
                InfoText.Text = "Cannot open: " + path + "  (" + ShortError(ex) + ")";
            }

            UpdateNavigationUi();
            UpdateInfo();
        }

        private void ReloadCurrent()
        {
            if (_index >= 0 && _index < _files.Count)
            {
                LoadCurrent();
            }
        }

        private void RenderEmptyState(string title = "[ NO IMAGE ]", string? subtitle = null)
        {
            EmptyTitleText.Text = title;
            EmptySubText.Text = subtitle ?? "Drop an image here, or open one from disk.";
            EmptyPanel.Visibility = Visibility.Visible;
            ImageView.Visibility = Visibility.Collapsed;
            if (title == "[ NO IMAGE ]")
            {
                Title = "VIEW COMMANDER";
            }

            UpdateCursor();
        }

        private void Navigate(int delta)
        {
            if (_files.Count <= 1)
            {
                return;
            }

            int current = Math.Max(0, _index);
            _index = (current + delta + _files.Count) % _files.Count;
            LoadCurrent();
        }

        // ------------------------------------------------------------------
        // Zoom / fit / pan / transform
        // ------------------------------------------------------------------

        private void ApplyFit()
        {
            if (_source == null)
            {
                UpdateInfo();
                return;
            }

            _fitMode = true;
            _panX = 0;
            _panY = 0;
            _panning = false;

            double vw = Math.Max(1, Viewport.ActualWidth - 32);
            double vh = Math.Max(1, Viewport.ActualHeight - 32);
            double w = _source.PixelWidth;
            double h = _source.PixelHeight;
            if (_rotation == 90 || _rotation == 270)
            {
                (w, h) = (h, w);
            }

            _zoom = Math.Clamp(Math.Min(vw / w, vh / h), 0.01, 1.0);
            UpdateTransform();
            UpdateInfo();
            UpdateCursor();
        }

        private void SetActualSize()
        {
            if (_source == null)
            {
                return;
            }

            _zoom = 1.0;
            _fitMode = false;
            _panX = 0;
            _panY = 0;
            UpdateTransform();
            UpdateInfo();
            UpdateCursor();
        }

        private void ZoomAt(double newZoom, Point? cursorInViewport)
        {
            if (_source == null)
            {
                return;
            }

            newZoom = Math.Clamp(newZoom, 0.02, 32.0);
            double k = newZoom / _zoom;

            if (cursorInViewport.HasValue)
            {
                double cx = cursorInViewport.Value.X - Viewport.ActualWidth / 2.0;
                double cy = cursorInViewport.Value.Y - Viewport.ActualHeight / 2.0;
                _panX = cx - k * (cx - _panX);
                _panY = cy - k * (cy - _panY);
            }
            else
            {
                _panX *= k;
                _panY *= k;
            }

            _zoom = newZoom;
            _fitMode = false;
            UpdateTransform();
            UpdateInfo();
            UpdateCursor();
        }

        private void Rotate(bool clockwise)
        {
            if (_source == null)
            {
                return;
            }

            _rotation = (_rotation + (clockwise ? 90 : 270)) % 360;
            _panX = 0;
            _panY = 0;
            if (_fitMode)
            {
                ApplyFit();
            }
            else
            {
                UpdateTransform();
                UpdateInfo();
            }
        }

        private void Flip(bool horizontal)
        {
            if (_source == null)
            {
                return;
            }

            if (horizontal)
            {
                _flipH = !_flipH;
            }
            else
            {
                _flipV = !_flipV;
            }

            UpdateTransform();
            UpdateInfo();
        }

        private void UpdateTransform()
        {
            _zoomTransform.ScaleX = _zoom;
            _zoomTransform.ScaleY = _zoom;
            _rotateTransform.Angle = _rotation;
            _flipTransform.ScaleX = _flipH ? -1 : 1;
            _flipTransform.ScaleY = _flipV ? -1 : 1;
            _translateTransform.X = _panX;
            _translateTransform.Y = _panY;
            RenderOptions.SetBitmapScalingMode(ImageView,
                _zoom >= 2.0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        }

        private void UpdateCursor()
        {
            if (_source == null)
            {
                Viewport.Cursor = Cursors.Arrow;
            }
            else if (_panning)
            {
                Viewport.Cursor = Cursors.SizeAll;
            }
            else
            {
                Viewport.Cursor = _fitMode ? Cursors.Hand : Cursors.SizeAll;
            }
        }

        private void UpdateNavigationUi()
        {
            int count = _files.Count;
            CounterText.Text = count == 0 || _index < 0 ? "0 / 0" : (_index + 1) + " / " + count;
            bool multiple = count > 1;
            PrevButton.IsEnabled = multiple;
            NextButton.IsEnabled = multiple;
            SlideshowButton.IsEnabled = multiple;
            SlideshowButton.Content = _slideshowOn ? "SLIDES ON" : "SLIDES";
        }

        private void UpdateInfo()
        {
            if (_source == null)
            {
                return;
            }

            string name = _index >= 0 && _index < _files.Count ? Path.GetFileName(_files[_index]) : "image";
            string format = Path.GetExtension(name).TrimStart('.').ToUpperInvariant();
            string zoomText = Math.Round(_zoom * 100) + "%" + (_fitMode ? " (FIT)" : string.Empty);
            string transform = string.Empty;
            if (_rotation != 0)
            {
                transform += "  |  rot " + _rotation + " deg";
            }

            if (_flipH)
            {
                transform += "  |  flip H";
            }

            if (_flipV)
            {
                transform += "  |  flip V";
            }

            InfoText.Text = name + "  |  " + _source.PixelWidth + " x " + _source.PixelHeight + " px  |  " +
                            format + "  |  " + FormatBytes(_fileSize) + "  |  " + zoomText + transform;
        }

        // ------------------------------------------------------------------
        // Toolbar handlers
        // ------------------------------------------------------------------

        private void PrevButton_Click(object sender, RoutedEventArgs e) => Navigate(-1);
        private void NextButton_Click(object sender, RoutedEventArgs e) => Navigate(1);
        private void FitButton_Click(object sender, RoutedEventArgs e) => ApplyFit();
        private void ActualButton_Click(object sender, RoutedEventArgs e) => SetActualSize();
        private void ZoomOutButton_Click(object sender, RoutedEventArgs e) => ZoomAt(_zoom / 1.25, null);
        private void ZoomInButton_Click(object sender, RoutedEventArgs e) => ZoomAt(_zoom * 1.25, null);
        private void RotateLeftButton_Click(object sender, RoutedEventArgs e) => Rotate(false);
        private void RotateRightButton_Click(object sender, RoutedEventArgs e) => Rotate(true);
        private void FlipHButton_Click(object sender, RoutedEventArgs e) => Flip(true);
        private void FlipVButton_Click(object sender, RoutedEventArgs e) => Flip(false);
        private void CopyButton_Click(object sender, RoutedEventArgs e) => CopyImage();
        private void SaveButton_Click(object sender, RoutedEventArgs e) => SaveAs();
        private void SlideshowButton_Click(object sender, RoutedEventArgs e) => ToggleSlideshow();

        // ------------------------------------------------------------------
        // Viewport input
        // ------------------------------------------------------------------

        private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_source == null)
            {
                return;
            }

            e.Handled = true;
            double factor = e.Delta > 0 ? 1.25 : 1.0 / 1.25;
            ZoomAt(_zoom * factor, e.GetPosition(Viewport));
        }

        private void Viewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_source == null)
            {
                return;
            }

            if (e.ClickCount == 2)
            {
                if (_fitMode)
                {
                    SetActualSize();
                }
                else
                {
                    ApplyFit();
                }

                e.Handled = true;
                return;
            }

            if (_fitMode)
            {
                return;
            }

            _panning = true;
            _dragStart = e.GetPosition(Viewport);
            _panStartX = _panX;
            _panStartY = _panY;
            Viewport.CaptureMouse();
            UpdateCursor();
            e.Handled = true;
        }

        private void Viewport_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_panning || _source == null)
            {
                return;
            }

            Point point = e.GetPosition(Viewport);
            _panX = _panStartX + (point.X - _dragStart.X);
            _panY = _panStartY + (point.Y - _dragStart.Y);
            UpdateTransform();
        }

        private void Viewport_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_panning)
            {
                EndPan(true);
            }
        }

        private void Viewport_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_panning)
            {
                EndPan(false);
            }
        }

        private void EndPan(bool releaseCapture)
        {
            _panning = false;
            if (releaseCapture && Viewport.IsMouseCaptured)
            {
                Viewport.ReleaseMouseCapture();
            }

            UpdateCursor();
        }

        private void Viewport_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_fitMode && _source != null && IsLoaded)
            {
                ApplyFit();
            }
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                return;
            }

            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                if (Directory.Exists(files[0]))
                {
                    string? first = null;
                    try
                    {
                        first = Directory.EnumerateFiles(files[0])
                            .Where(f => ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                            .FirstOrDefault();
                    }
                    catch
                    {
                    }

                    if (first != null)
                    {
                        OpenFile(first);
                    }
                    else
                    {
                        InfoText.Text = "No supported images found in " + files[0];
                    }
                }
                else
                {
                    OpenFile(files[0]);
                }
            }

            e.Handled = true;
        }

        // ------------------------------------------------------------------
        // Copy / save
        // ------------------------------------------------------------------

        private static bool IsIndexed(PixelFormat format)
        {
            return format.ToString().StartsWith("Indexed", StringComparison.Ordinal);
        }

        private BitmapSource? BuildRenderedBitmap()
        {
            if (_source == null)
            {
                return null;
            }

            BitmapSource bitmap = _source;
            bool transformed = _rotation != 0 || _flipH || _flipV;
            if (transformed && IsIndexed(bitmap.Format))
            {
                bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            }

            if (_rotation != 0)
            {
                bitmap = new TransformedBitmap(bitmap, new RotateTransform(_rotation));
            }

            if (_flipH || _flipV)
            {
                bitmap = new TransformedBitmap(bitmap, new ScaleTransform(_flipH ? -1 : 1, _flipV ? -1 : 1));
            }

            if (transformed)
            {
                try
                {
                    bitmap.Freeze();
                }
                catch
                {
                }
            }

            return bitmap;
        }

        private void CopyImage()
        {
            if (_source == null)
            {
                InfoText.Text = "No image to copy.";
                return;
            }

            try
            {
                BitmapSource? rendered = BuildRenderedBitmap();
                if (rendered == null)
                {
                    return;
                }

                Clipboard.SetImage(rendered);
                InfoText.Text = "Image copied to clipboard (" + rendered.PixelWidth + " x " + rendered.PixelHeight + " px).";
            }
            catch (Exception ex)
            {
                InfoText.Text = "Clipboard copy failed: " + ShortError(ex);
            }
        }

        private void SaveAs()
        {
            if (_source == null)
            {
                InfoText.Text = "No image to save.";
                return;
            }

            string baseName = _index >= 0 && _index < _files.Count ? Path.GetFileNameWithoutExtension(_files[_index]) : "image";
            var dialog = new SaveFileDialog
            {
                Title = "Save Image As",
                FileName = baseName + ".png",
                DefaultExt = ".png",
                AddExtension = true,
                OverwritePrompt = true,
                Filter = "PNG image (*.png)|*.png|JPEG image (*.jpg)|*.jpg|BMP image (*.bmp)|*.bmp|TIFF image (*.tif)|*.tif"
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            try
            {
                BitmapSource? rendered = BuildRenderedBitmap();
                if (rendered == null)
                {
                    return;
                }

                BitmapEncoder encoder;
                switch (Path.GetExtension(dialog.FileName).ToLowerInvariant())
                {
                    case ".jpg":
                    case ".jpeg":
                        encoder = new JpegBitmapEncoder { QualityLevel = 92 };
                        break;
                    case ".bmp":
                        encoder = new BmpBitmapEncoder();
                        break;
                    case ".tif":
                    case ".tiff":
                        encoder = new TiffBitmapEncoder();
                        break;
                    default:
                        encoder = new PngBitmapEncoder();
                        break;
                }

                encoder.Frames.Add(BitmapFrame.Create(rendered));
                using (FileStream stream = File.Create(dialog.FileName))
                {
                    encoder.Save(stream);
                }

                InfoText.Text = "Saved: " + dialog.FileName;
            }
            catch (Exception ex)
            {
                BiosDialogs.Error(this, "VIEW COMMANDER", "Could not save the image.\n\n" + ShortError(ex));
            }
        }

        // ------------------------------------------------------------------
        // Slideshow
        // ------------------------------------------------------------------

        private void ApplySlideshowInterval()
        {
            _slideshowTimer.Interval = TimeSpan.FromSeconds(_settings.SlideshowSeconds);
        }

        private void ToggleSlideshow()
        {
            if (_slideshowOn)
            {
                StopSlideshow();
                return;
            }

            if (_files.Count < 2 || _source == null)
            {
                InfoText.Text = "Slideshow needs at least two images in the folder.";
                return;
            }

            _slideshowOn = true;
            ApplySlideshowInterval();
            _slideshowTimer.Start();
            UpdateNavigationUi();
        }

        private void StopSlideshow()
        {
            if (!_slideshowOn)
            {
                return;
            }

            _slideshowOn = false;
            _slideshowTimer.Stop();
            UpdateNavigationUi();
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

            Key key = e.Key == Key.System ? e.SystemKey : e.Key;

            if (SettingsOverlay.Visibility == Visibility.Visible)
            {
                if (key == Key.Escape)
                {
                    HideSettings();
                    e.Handled = true;
                }
                else if (key == Key.F12)
                {
                    HideSettings();
                    e.Handled = true;
                }

                return;
            }

            if (key == Key.F1)
            {
                ShowHelp();
                e.Handled = true;
                return;
            }

            if (key == Key.F12)
            {
                OpenSettings();
                e.Handled = true;
                return;
            }

            if (key == Key.F11)
            {
                ToggleFullscreen();
                e.Handled = true;
                return;
            }

            if (key == Key.Escape)
            {
                if (_fullscreen)
                {
                    ToggleFullscreen();
                }
                else if (_slideshowOn)
                {
                    StopSlideshow();
                }
                else
                {
                    HideToTray();
                }

                e.Handled = true;
                return;
            }

            ModifierKeys modifiers = Keyboard.Modifiers;

            if (modifiers == ModifierKeys.Control)
            {
                switch (key)
                {
                    case Key.O:
                        OpenImageDialog();
                        e.Handled = true;
                        return;
                    case Key.C:
                        CopyImage();
                        e.Handled = true;
                        return;
                    case Key.S:
                        SaveAs();
                        e.Handled = true;
                        return;
                }

                return;
            }

            if (modifiers == ModifierKeys.Alt)
            {
                return;
            }

            switch (key)
            {
                case Key.Left:
                case Key.PageUp:
                    Navigate(-1);
                    e.Handled = true;
                    break;
                case Key.Right:
                case Key.PageDown:
                    Navigate(1);
                    e.Handled = true;
                    break;
                case Key.OemPlus:
                case Key.Add:
                    ZoomAt(_zoom * 1.25, null);
                    e.Handled = true;
                    break;
                case Key.OemMinus:
                case Key.Subtract:
                    ZoomAt(_zoom / 1.25, null);
                    e.Handled = true;
                    break;
                case Key.D0:
                case Key.NumPad0:
                case Key.F:
                    ApplyFit();
                    e.Handled = true;
                    break;
                case Key.D1:
                case Key.NumPad1:
                    SetActualSize();
                    e.Handled = true;
                    break;
                case Key.R:
                    Rotate((modifiers & ModifierKeys.Shift) == 0);
                    e.Handled = true;
                    break;
                case Key.H:
                    Flip(true);
                    e.Handled = true;
                    break;
                case Key.V:
                    Flip(false);
                    e.Handled = true;
                    break;
                case Key.Space:
                    ToggleSlideshow();
                    e.Handled = true;
                    break;
                case Key.F5:
                    ReloadCurrent();
                    e.Handled = true;
                    break;
            }
        }

        private void ShowHelp()
        {
            string text =
                "OPENING\n" +
                "- Ctrl+O or OPEN: choose an image.\n" +
                "- Drag an image or a folder onto the window.\n" +
                "- Command line: ViewCommander.exe \"C:\\path\\image.png\"\n" +
                "- Opening a file loads every supported image in the same folder,\n" +
                "  sorted by file name, so Left / Right can browse the folder.\n\n" +
                "NAVIGATION\n" +
                "- Left / PgUp: previous image      Right / PgDn: next image\n" +
                "- Space: start / stop slideshow (interval is set in F12 settings)\n" +
                "- F5: reload the current file from disk\n" +
                "- Esc: stop slideshow, leave fullscreen, or hide to tray\n\n" +
                "ZOOM AND PAN\n" +
                "- Mouse wheel: zoom around the pointer\n" +
                "- + / -: zoom in / out\n" +
                "- Double-click the image: toggle fit / 100%\n" +
                "- F or 0: fit to window (never upscales past 100%)\n" +
                "- 1: actual size (100%)\n" +
                "- Drag with the left mouse button to pan when not in fit mode\n\n" +
                "TRANSFORM (the original file is never modified)\n" +
                "- R: rotate right 90 degrees      Shift+R: rotate left 90 degrees\n" +
                "- H: flip horizontal      V: flip vertical\n" +
                "- Ctrl+C: copy the transformed image to the clipboard\n" +
                "- Ctrl+S: save a copy as PNG, JPEG, BMP, or TIFF\n\n" +
                "WINDOW AND SETTINGS\n" +
                "- F11: fullscreen\n" +
                "- F12: settings (theme, Start with Windows, slideshow interval, hotkey)\n" +
                "- Default global hotkey: Alt+P shows / hides View Commander\n" +
                "- Drag the bottom-right corner to resize; double-click the title bar to maximize\n\n" +
                "FORMATS\n" +
                "- PNG, JPG/JPEG, BMP, GIF (first frame), TIFF (first frame), ICO, WDP/JXR.\n" +
                "- WebP works when a WIC codec is installed on Windows.\n" +
                "- Animated images show their first frame. SVG is not supported.\n\n" +
                "DATA\n" +
                "- Settings: %APPDATA%\\ViewCommander\\settings.json\n" +
                "- View Commander is an image viewer, not an editor: it has no crop,\n" +
                "  paint, filters, or destructive editing tools.";

            BiosDialogs.Help(this, "VIEW COMMANDER - HELP", text);
        }

        // ------------------------------------------------------------------
        // Settings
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

        private void RebuildSettingsOptions()
        {
            ThemeOptionsPanel.Children.Clear();
            foreach (ThemePalette palette in ThemePalette.All)
            {
                string id = palette.Id;
                ThemeOptionsPanel.Children.Add(MakeOption(
                    (id == ThemeManager.Current.Id ? "> " : "  ") + palette.DisplayName.ToUpperInvariant(),
                    id == ThemeManager.Current.Id,
                    124,
                    () =>
                    {
                        ThemeManager.SetTheme(id);
                        _settings.ThemeId = id;
                        SettingsStore.Save(_settings);
                    }));
            }

            BehaviorOptionsPanel.Children.Clear();
            bool startupOn = StartupManager.IsEnabled();
            BehaviorOptionsPanel.Children.Add(MakeOption(
                "START WITH WINDOWS: " + (startupOn ? "ON" : "OFF"), startupOn, 270, ToggleStartup));

            IntervalOptionsPanel.Children.Clear();
            foreach (int seconds in new[] { 2, 3, 5, 10 })
            {
                int value = seconds;
                IntervalOptionsPanel.Children.Add(MakeOption(
                    value + " SEC", _settings.SlideshowSeconds == value, 76,
                    () =>
                    {
                        _settings.SlideshowSeconds = value;
                        SettingsStore.Save(_settings);
                        ApplySlideshowInterval();
                        RebuildSettingsOptions();
                    }));
            }

            AboutText.Text = "View Commander 1.0.0 - image viewer\n" +
                             "Shared core: CommanderCore (themes, dialogs, startup)\n" +
                             "Data folder: " + SettingsStore.DataFolder + "\n" +
                             "PNG, JPG, BMP, GIF/TIFF (first frame), ICO, WDP/JXR; WebP via WIC codec.";
        }

        private static Button MakeOption(string text, bool active, double width, Action onClick)
        {
            Button button = FormHelpers.CreateOptionButton(text, width);
            if (active)
            {
                button.Background = ThemeManager.Accent;
                button.Foreground = ThemeManager.SelectionText;
            }

            button.Click += (_, _) => onClick();
            return button;
        }

        private void ToggleStartup()
        {
            bool enable = !StartupManager.IsEnabled();
            if (!StartupManager.SetEnabled(enable))
            {
                BiosDialogs.Error(this, "VIEW COMMANDER", "Could not update the Windows startup entry.");
                return;
            }

            _settings.StartWithWindows = enable;
            SettingsStore.Save(_settings);
            RebuildSettingsOptions();
        }

        private void ThemeManager_Changed(object? sender, EventArgs e)
        {
            UpdateCheckerBrush();
            UpdateInfo();
            if (SettingsOverlay.Visibility == Visibility.Visible)
            {
                RebuildSettingsOptions();
            }
        }

        private void UpdateCheckerBrush()
        {
            ThemePalette palette = ThemeManager.Current;
            Color tile = palette.TileFill;
            Color window = palette.WindowBackground;
            Color blend = Color.FromRgb(
                (byte)Math.Round(tile.R + (window.R - tile.R) * 0.35),
                (byte)Math.Round(tile.G + (window.G - tile.G) * 0.35),
                (byte)Math.Round(tile.B + (window.B - tile.B) * 0.35));

            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(
                new SolidColorBrush(tile), null, new RectangleGeometry(new Rect(0, 0, 32, 32))));
            var alternate = new SolidColorBrush(blend);
            group.Children.Add(new GeometryDrawing(alternate, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
            group.Children.Add(new GeometryDrawing(alternate, null, new RectangleGeometry(new Rect(16, 16, 16, 16))));
            var brush = new DrawingBrush(group)
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 32, 32),
                ViewportUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.None
            };
            brush.Freeze();
            Viewport.Background = brush;
        }

        // ------------------------------------------------------------------
        // Hotkey capture and registration
        // ------------------------------------------------------------------

        private void HotkeyButton_Click(object sender, RoutedEventArgs e)
        {
            _capturingHotkey = true;
            UpdateHotkeyUi();
            HotkeyStatusText.Text = "Press the new hotkey now (Alt and/or Shift + key). Esc cancels.";
        }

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
                if (IsVisible && IsActive && WindowState != WindowState.Minimized &&
                    SettingsOverlay.Visibility != Visibility.Visible)
                {
                    HideToTray();
                }
                else
                {
                    ShowViewer();
                }

                handled = true;
            }

            return IntPtr.Zero;
        }

        // ------------------------------------------------------------------
        // Context menu / tray / lifecycle
        // ------------------------------------------------------------------

        private void BuildContextMenu()
        {
            var menu = new ContextMenu();
            AddMenuItem(menu, "Open...", OpenImageDialog);
            AddMenuItem(menu, "Copy Image", CopyImage);
            AddMenuItem(menu, "Save As...", SaveAs);
            menu.Items.Add(CreateMenuSeparator());
            AddMenuItem(menu, "Previous Image", () => Navigate(-1));
            AddMenuItem(menu, "Next Image", () => Navigate(1));
            AddMenuItem(menu, "Slideshow", ToggleSlideshow);
            menu.Items.Add(CreateMenuSeparator());
            AddMenuItem(menu, "Fit to Window", ApplyFit);
            AddMenuItem(menu, "Actual Size (100%)", SetActualSize);
            AddMenuItem(menu, "Rotate Right", () => Rotate(true));
            AddMenuItem(menu, "Rotate Left", () => Rotate(false));
            AddMenuItem(menu, "Flip Horizontal", () => Flip(true));
            AddMenuItem(menu, "Flip Vertical", () => Flip(false));
            menu.Items.Add(CreateMenuSeparator());
            AddMenuItem(menu, "Fullscreen", ToggleFullscreen);
            AddMenuItem(menu, "Settings...", OpenSettings);
            AddMenuItem(menu, "Hide to Tray", HideToTray);
            Viewport.ContextMenu = menu;
        }

        private static void AddMenuItem(ContextMenu menu, string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        private Separator CreateMenuSeparator()
        {
            return new Separator { Style = (Style)FindResource("BiosMenuSeparatorStyle") };
        }

        private void InitializeTray()
        {
            try
            {
                Drawing.Icon icon = LoadTrayIcon();
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("Show View Commander", null, (_, _) => ShowViewer());
                menu.Items.Add("Open Image...", null, (_, _) =>
                {
                    ShowViewer();
                    OpenImageDialog();
                });
                menu.Items.Add("Next Image", null, (_, _) => Navigate(1));
                menu.Items.Add("Previous Image", null, (_, _) => Navigate(-1));
                menu.Items.Add("Settings...", null, (_, _) =>
                {
                    ShowViewer();
                    OpenSettings();
                });
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("Exit", null, (_, _) => ExitApplication());

                _trayIcon = new Forms.NotifyIcon
                {
                    Icon = icon,
                    Text = "View Commander",
                    ContextMenuStrip = menu,
                    Visible = true
                };
                _trayIcon.DoubleClick += (_, _) => ShowViewer();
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
                HideToTray();
                ShowTrayHintOnce();
            }
        }

        private void Window_Closed(object? sender, EventArgs e)
        {
            _slideshowTimer.Stop();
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

        // ------------------------------------------------------------------
        // Misc helpers
        // ------------------------------------------------------------------

        private static string ShortError(Exception ex)
        {
            string message = ex.GetBaseException().Message;
            if (string.IsNullOrWhiteSpace(message))
            {
                message = ex.Message;
            }

            message = message.Replace("\r", " ").Replace("\n", " ").Trim();
            return message.Length > 140 ? message[..140] + "..." : message;
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024)
            {
                return bytes + " B";
            }

            double kb = bytes / 1024.0;
            if (kb < 1024)
            {
                return kb.ToString("0.0") + " KB";
            }

            double mb = kb / 1024.0;
            if (mb < 1024)
            {
                return mb.ToString("0.00") + " MB";
            }

            return (mb / 1024.0).ToString("0.00") + " GB";
        }
    }
}
