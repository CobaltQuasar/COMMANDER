using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SpaceCommander
{
    public sealed class ViewWindow : Window
    {
        private const long PreviewLimit = 4L * 1024 * 1024;

        public ViewWindow(Window owner, string filePath)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Width = Math.Min(1180, Math.Max(760, owner.ActualWidth * 0.9));
            Height = Math.Min(820, Math.Max(480, owner.ActualHeight * 0.9));
            Background = ThemeManager.OpaqueWindowBackground;
            Foreground = ThemeManager.TextPrimary;
            FontFamily = BiosUI.Font;
            FontSize = 14;
            FontWeight = FontWeights.Bold;

            BiosUI.ApplyChrome(this);

            string fileName = Path.GetFileName(filePath);
            string text;
            try
            {
                text = ReadPreview(filePath);
            }
            catch (Exception ex)
            {
                text = $"Unable to read this file.\n\n{ex.Message}";
            }

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border titleBar = BiosUI.TitleBar($"VIEW  |  {fileName}");
            Grid.SetRow(titleBar, 0);
            grid.Children.Add(titleBar);

            var viewer = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                IsReadOnlyCaretVisible = false,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Background = ThemeManager.TileFill,
                Foreground = ThemeManager.TextPrimary,
                BorderBrush = ThemeManager.Accent,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6),
                FontFamily = BiosUI.Font,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                SelectionBrush = ThemeManager.Accent,
                FocusVisualStyle = null,
                Margin = new Thickness(8)
            };

            Grid.SetRow(viewer, 1);
            grid.Children.Add(viewer);

            var footer = new Border
            {
                Background = ThemeManager.HeaderBackground,
                BorderBrush = ThemeManager.SubtleBorder,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(8, 3, 8, 3)
            };

            var footerGrid = new Grid();
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            footerGrid.Children.Add(new TextBlock
            {
                Text = "ESC / F3 = Close",
                Foreground = ThemeManager.Accent
            });

            var pathText = new TextBlock
            {
                Text = filePath,
                Foreground = ThemeManager.TextSecondary,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(16, 0, 0, 0)
            };
            Grid.SetColumn(pathText, 1);
            footerGrid.Children.Add(pathText);

            footer.Child = footerGrid;
            Grid.SetRow(footer, 2);
            grid.Children.Add(footer);

            Content = BiosUI.Frame(grid);

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape || e.Key == Key.F3)
                {
                    Close();
                    e.Handled = true;
                }
            };

            Loaded += (_, _) => viewer.Focus();
        }

        private static string ReadPreview(string path)
        {
            var info = new FileInfo(path);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            int length = (int)Math.Min(info.Length, PreviewLimit);
            byte[] data = new byte[length];
            int read = 0;
            while (read < length)
            {
                int count = stream.Read(data, read, length - read);
                if (count <= 0)
                {
                    break;
                }

                read += count;
            }

            if (read < data.Length)
            {
                Array.Resize(ref data, read);
            }

            int probe = Math.Min(data.Length, 8192);
            for (int i = 0; i < probe; i++)
            {
                if (data[i] == 0)
                {
                    return "[ Binary file - preview not available ]\n\n" + path;
                }
            }

            string text;
            using (var memory = new MemoryStream(data))
            using (var reader = new StreamReader(memory, Encoding.UTF8, true))
            {
                text = reader.ReadToEnd();
            }

            if (text.Length == 0)
            {
                text = "(empty file)";
            }

            if (info.Length > PreviewLimit)
            {
                text += $"\n\n[ Preview truncated: showing first {PreviewLimit / (1024 * 1024)} MB of {FileEntry.FormatSize(info.Length)} ]";
            }

            return text;
        }
    }
}

