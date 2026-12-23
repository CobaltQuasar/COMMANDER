using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CommanderCore
{
    public sealed class BiosWindow : Window
    {
        private readonly StackPanel _content = new();
        private readonly StackPanel _buttonBar = new();
        private Button? _defaultButton;
        private UIElement? _initialFocus;

        public BiosWindow(string title, double width = 680, bool danger = false)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SizeToContent = SizeToContent.Height;
            Width = width;
            MaxHeight = 880;
            MinWidth = 280;
            Background = ThemeManager.OpaqueWindowBackground;
            Foreground = ThemeManager.TextPrimary;
            FontFamily = BiosUI.Font;
            FontSize = 14;
            FontWeight = FontWeights.Bold;

            BiosUI.ApplyChrome(this);

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border titleBar = BiosUI.TitleBar(title, danger);
            Grid.SetRow(titleBar, 0);
            grid.Children.Add(titleBar);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = 680,
                Content = _content
            };

            var contentBorder = new Border
            {
                Padding = new Thickness(14, 14, 14, 8),
                Child = scroll
            };
            Grid.SetRow(contentBorder, 1);
            grid.Children.Add(contentBorder);

            _buttonBar.Orientation = Orientation.Horizontal;
            _buttonBar.HorizontalAlignment = HorizontalAlignment.Right;

            var buttonBorder = new Border
            {
                Padding = new Thickness(14, 6, 14, 14),
                Child = _buttonBar
            };
            Grid.SetRow(buttonBorder, 2);
            grid.Children.Add(buttonBorder);

            Content = BiosUI.Frame(grid, danger);

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Accepted = false;
                    Close();
                    e.Handled = true;
                }
            };

            Loaded += (_, _) =>
            {
                if (_initialFocus != null)
                {
                    _initialFocus.Focus();
                    if (_initialFocus is TextBox textBox)
                    {
                        textBox.SelectAll();
                    }
                }
                else if (InputBox != null)
                {
                    InputBox.Focus();
                    InputBox.SelectAll();
                }
                else
                {
                    _defaultButton?.Focus();
                }
            };
        }

        public TextBox? InputBox { get; private set; }

        public bool? Accepted { get; private set; }

        public StackPanel ContentPanel => _content;

        public void SetInitialFocus(UIElement element)
        {
            _initialFocus = element;
        }

        public void AddMessage(string text, Brush? foreground = null, double topMargin = 0)
        {
            _content.Children.Add(new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                Foreground = foreground ?? ThemeManager.TextPrimary,
                Margin = new Thickness(0, topMargin, 0, 0),
                MaxWidth = Math.Max(200, Width - 64)
            });
        }

        public void AddSpacer(double height = 8)
        {
            _content.Children.Add(new Border { Height = height });
        }

        public void AddContent(UIElement element)
        {
            _content.Children.Add(element);
        }

        public TextBox AddInput(string initial)
        {
            var box = new TextBox
            {
                Text = initial,
                Style = (Style)FindResource("BiosTextBoxStyle"),
                Margin = new Thickness(0, 10, 0, 0),
                Width = Math.Max(240, Width - 64)
            };

            InputBox = box;
            _content.Children.Add(box);
            return box;
        }

        public Button AddButton(string text, bool? result, bool isDefault = false,
                                bool closeOnClick = true, Func<bool>? onClick = null)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)FindResource("BiosButtonStyle")
            };

            if (isDefault)
            {
                button.IsDefault = true;
                _defaultButton = button;
            }

            button.Click += (_, _) =>
            {
                if (onClick != null && !onClick())
                {
                    return;
                }

                if (closeOnClick)
                {
                    Accepted = result;
                    Close();
                }
            };

            _buttonBar.Children.Add(button);
            return button;
        }

        public static bool Confirm(Window owner, string title, string message, bool danger = false,
                                   string okText = "Yes", string cancelText = "No")
        {
            var window = new BiosWindow(title, 680, danger) { Owner = owner };
            window.AddMessage(message, danger ? ThemeManager.Status : ThemeManager.TextPrimary);
            window.AddButton(okText, true, isDefault: true);
            window.AddButton(cancelText, false);
            window.ShowDialog();
            return window.Accepted == true;
        }

        public static string? Prompt(Window owner, string title, string message, string initial,
                                     double width = 680)
        {
            var window = new BiosWindow(title, width) { Owner = owner };
            window.AddMessage(message);
            TextBox input = window.AddInput(initial);
            window.SetInitialFocus(input);
            window.AddButton("OK", true, isDefault: true);
            window.AddButton("Cancel", false);
            window.ShowDialog();
            return window.Accepted == true ? window.InputBox?.Text : null;
        }

        public static void Info(Window owner, string title, string message)
        {
            var window = new BiosWindow(title, 680) { Owner = owner };
            window.AddMessage(message);
            window.AddButton("OK", null, isDefault: true);
            window.ShowDialog();
        }

        public static void Error(Window owner, string title, string message)
        {
            var window = new BiosWindow(title, 720, danger: true) { Owner = owner };
            window.AddMessage("!!  " + message, ThemeManager.Status);
            window.AddButton("OK", null, isDefault: true);
            window.ShowDialog();
        }

        public static void Help(Window owner, string title, string text)
        {
            var window = new BiosWindow(title, 840) { Owner = owner };
            window.AddMessage(text, ThemeManager.TextPrimary);
            window.AddButton("Close", null, isDefault: true);
            window.ShowDialog();
        }
    }
}
