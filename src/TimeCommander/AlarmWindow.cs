using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace TimeCommander
{
    public sealed class AlarmWindow : Window
    {
        private readonly DispatcherTimer _autoStopTimer = new();

        public AlarmWindow(AlarmNotification notification, int snoozeMinutes = 5, int autoStopMinutes = 5)
        {
            int snooze = snoozeMinutes > 0 ? snoozeMinutes : 5;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            Width = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            ShowInTaskbar = true;
            Background = ThemeManager.WindowBackground;
            Foreground = ThemeManager.TextPrimary;
            FontFamily = BiosUI.Font;
            FontSize = 14;
            FontWeight = FontWeights.Bold;
            TrySetIcon();

            BiosUI.ApplyChrome(this);

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border titleBar = BiosUI.TitleBar("ALARM");
            Grid.SetRow(titleBar, 0);
            grid.Children.Add(titleBar);

            var content = new StackPanel { Margin = new Thickness(22, 18, 22, 10) };
            content.Children.Add(new TextBlock
            {
                Text = notification.Label,
                Foreground = ThemeManager.TextPrimary,
                FontSize = 22,
                TextWrapping = TextWrapping.Wrap
            });
            content.Children.Add(new TextBlock
            {
                Text = notification.Detail,
                Foreground = ThemeManager.Accent,
                FontSize = 16,
                Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
            content.Children.Add(new TextBlock
            {
                Text = "Dismiss to stop the sound.",
                Foreground = ThemeManager.TextSecondary,
                Margin = new Thickness(0, 14, 0, 0)
            });

            Grid.SetRow(content, 1);
            grid.Children.Add(content);

            var buttonBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            var snoozeButton = new Button
            {
                Content = $"SNOOZE {snooze} MIN",
                Style = (Style)FindResource("BiosButtonStyle")
            };
            snoozeButton.Click += (_, _) => Finish(AlarmAction.Snooze);

            var dismissButton = new Button
            {
                Content = "DISMISS",
                Style = (Style)FindResource("BiosButtonStyle"),
                IsDefault = true
            };
            dismissButton.Click += (_, _) => Finish(AlarmAction.Dismiss);

            buttonBar.Children.Add(snoozeButton);
            buttonBar.Children.Add(dismissButton);

            var buttonBorder = new Border
            {
                Padding = new Thickness(22, 8, 22, 18),
                Child = buttonBar
            };
            Grid.SetRow(buttonBorder, 2);
            grid.Children.Add(buttonBorder);

            Content = BiosUI.Frame(grid);

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Finish(AlarmAction.Dismiss);
                    e.Handled = true;
                }
            };

            _autoStopTimer.Tick += (_, _) =>
            {
                _autoStopTimer.Stop();
                SoundService.Stop();
            };

            Loaded += (_, _) =>
            {
                dismissButton.Focus();
                SoundService.Play(notification.SoundId, notification.CustomSoundPath, loop: true);

                if (autoStopMinutes > 0)
                {
                    _autoStopTimer.Interval = TimeSpan.FromMinutes(autoStopMinutes);
                    _autoStopTimer.Start();
                }
            };

            Closed += (_, _) =>
            {
                _autoStopTimer.Stop();
                SoundService.Stop();
            };
        }

        public AlarmAction Action { get; private set; } = AlarmAction.Dismiss;

        private void Finish(AlarmAction action)
        {
            Action = action;
            _autoStopTimer.Stop();
            SoundService.Stop();
            Close();
        }

        private void TrySetIcon()
        {
            try
            {
                if (Application.Current?.MainWindow?.Icon != null)
                {
                    Icon = Application.Current.MainWindow.Icon;
                }
            }
            catch
            {
            }
        }
    }
}
