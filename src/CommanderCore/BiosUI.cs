using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace CommanderCore
{
    public static class BiosUI
    {
        private const int DwmWindowCornerPreference = 33;
        private const int DwmWindowCornerDoNotRound = 1;

        public static readonly FontFamily Font = new("Consolas");

        public static void ApplyChrome(Window window)
        {
            WindowChrome.SetWindowChrome(window, new WindowChrome
            {
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0),
                ResizeBorderThickness = new Thickness(0),
                CaptionHeight = 0,
                UseAeroCaptionButtons = false
            });

            window.SourceInitialized += (_, _) => MakeSquareCorners(window);
        }

        public static void MakeSquareCorners(Window window)
        {
            try
            {
                IntPtr handle = new WindowInteropHelper(window).Handle;
                if (handle == IntPtr.Zero)
                {
                    return;
                }

                int preference = DwmWindowCornerDoNotRound;
                DwmSetWindowAttribute(handle, DwmWindowCornerPreference, ref preference, sizeof(int));
            }
            catch
            {
                // Older Windows versions do not support corner preferences.
            }
        }

        public static Border Frame(UIElement content, bool danger = false)
        {
            var outer = new Border
            {
                Background = ThemeManager.OpaqueWindowBackground,
                BorderBrush = danger ? ThemeManager.Error : ThemeManager.SubtleBorder,
                BorderThickness = new Thickness(1)
            };

            outer.Child = new Border
            {
                Background = ThemeManager.OpaqueWindowBackground,
                BorderBrush = danger ? ThemeManager.Error : ThemeManager.Accent,
                BorderThickness = new Thickness(2),
                Child = content
            };

            return outer;
        }

        public static Border TitleBar(string title, bool danger = false)
        {
            var bar = new Border
            {
                Background = danger ? ThemeManager.ErrorHeader : ThemeManager.HeaderBackground,
                BorderBrush = ThemeManager.SubtleBorder,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 3, 8, 3)
            };

            bar.Child = new TextBlock
            {
                Text = title,
                FontFamily = Font,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = danger ? Brushes.White : ThemeManager.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            return bar;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
