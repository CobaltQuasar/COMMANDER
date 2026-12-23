using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GlyphCommander
{
    public sealed class FindReplaceWindow : Window
    {
        private readonly TextBox _findBox;
        private readonly TextBox? _replaceBox;
        private readonly Button _matchCaseButton;
        private readonly Button _wholeWordButton;
        private readonly TextBlock _statusText;
        private bool _matchCase;
        private bool _wholeWord;

        public Func<string, bool, bool, bool, bool>? FindRequested { get; set; }
        public Action<string, string, bool, bool>? ReplaceRequested { get; set; }
        public Func<string, string, bool, bool, int>? ReplaceAllRequested { get; set; }

        public FindReplaceWindow(Window owner, bool replaceMode, string initialSearch, string initialReplace)
        {
            Owner = owner;
            Title = replaceMode ? "REPLACE" : "FIND";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SizeToContent = SizeToContent.Height;
            Width = replaceMode ? 590 : 460;
            Background = ThemeManager.OpaqueWindowBackground;
            Foreground = ThemeManager.TextPrimary;
            FontFamily = BiosUI.Font;
            FontSize = 14;
            FontWeight = FontWeights.Bold;

            BiosUI.ApplyChrome(this);

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border titleBar = BiosUI.TitleBar(Title);
            Grid.SetRow(titleBar, 0);
            root.Children.Add(titleBar);

            var content = new StackPanel { Margin = new Thickness(14, 12, 14, 6) };
            Grid.SetRow(content, 1);
            root.Children.Add(content);

            content.Children.Add(CreateLabel("FIND:"));
            _findBox = new TextBox
            {
                Text = initialSearch,
                Style = (Style)Application.Current.FindResource("BiosTextBoxStyle"),
                Margin = new Thickness(0, 3, 0, 0)
            };
            content.Children.Add(_findBox);

            if (replaceMode)
            {
                content.Children.Add(CreateLabel("REPLACE WITH:"));
                _replaceBox = new TextBox
                {
                    Text = initialReplace,
                    Style = (Style)Application.Current.FindResource("BiosTextBoxStyle"),
                    Margin = new Thickness(0, 3, 0, 0)
                };
                content.Children.Add(_replaceBox);
            }

            var optionRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            _matchCaseButton = new Button
            {
                Style = (Style)Application.Current.FindResource("OptionButtonStyle"),
                Margin = new Thickness(0, 0, 6, 4)
            };
            _matchCaseButton.Click += (_, _) =>
            {
                _matchCase = !_matchCase;
                UpdateOptionLabels();
                _findBox.Focus();
            };
            optionRow.Children.Add(_matchCaseButton);

            _wholeWordButton = new Button
            {
                Style = (Style)Application.Current.FindResource("OptionButtonStyle"),
                Margin = new Thickness(0, 0, 6, 4)
            };
            _wholeWordButton.Click += (_, _) =>
            {
                _wholeWord = !_wholeWord;
                UpdateOptionLabels();
                _findBox.Focus();
            };
            optionRow.Children.Add(_wholeWordButton);
            content.Children.Add(optionRow);
            UpdateOptionLabels();

            _statusText = new TextBlock
            {
                Foreground = ThemeManager.Status,
                FontFamily = BiosUI.Font,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 4, 0, 0),
                MinHeight = 16
            };
            content.Children.Add(_statusText);

            var buttonBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(14, 4, 14, 12)
            };
            Grid.SetRow(buttonBar, 3);
            root.Children.Add(buttonBar);

            AddActionButton(buttonBar, "FIND NEXT", () => ExecuteFind(forward: true), true);
            AddActionButton(buttonBar, "FIND PREV", () => ExecuteFind(forward: false));
            if (replaceMode)
            {
                AddActionButton(buttonBar, "REPLACE", ExecuteReplace);
                AddActionButton(buttonBar, "REPLACE ALL", ExecuteReplaceAll);
            }

            AddActionButton(buttonBar, "CLOSE", Close);

            Content = BiosUI.Frame(root);

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Close();
                    e.Handled = true;
                }
            };

            _findBox.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    ExecuteFind(forward: (Keyboard.Modifiers & ModifierKeys.Shift) == 0);
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    Close();
                    e.Handled = true;
                }
            };

            if (_replaceBox != null)
            {
                _replaceBox.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter)
                    {
                        ExecuteReplace();
                        e.Handled = true;
                    }
                    else if (e.Key == Key.Escape)
                    {
                        Close();
                        e.Handled = true;
                    }
                };
            }

            Loaded += (_, _) =>
            {
                _findBox.Focus();
                _findBox.SelectAll();
            };
        }

        private static TextBlock CreateLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = ThemeManager.TextSecondary,
                FontFamily = BiosUI.Font,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 8, 0, 0)
            };
        }

        private void AddActionButton(Panel panel, string text, Action action, bool isDefault = false)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)Application.Current.FindResource("SmallButtonStyle"),
                Height = 24,
                MinWidth = 0,
                Padding = new Thickness(10, 2, 10, 2),
                Margin = new Thickness(6, 0, 0, 0)
            };
            if (isDefault)
            {
                button.IsDefault = false;
            }

            button.Click += (_, _) => action();
            panel.Children.Add(button);
        }

        private void UpdateOptionLabels()
        {
            _matchCaseButton.Content = "MATCH CASE: " + (_matchCase ? "ON" : "OFF");
            _wholeWordButton.Content = "WHOLE WORD: " + (_wholeWord ? "ON" : "OFF");
        }

        private string SearchText => _findBox.Text;

        private void ExecuteFind(bool forward)
        {
            string search = SearchText;
            if (string.IsNullOrEmpty(search))
            {
                _statusText.Text = "Enter text to find.";
                _findBox.Focus();
                return;
            }

            bool found = FindRequested?.Invoke(search, _matchCase, _wholeWord, forward) ?? false;
            _statusText.Text = found ? string.Empty : "Not found.";
        }

        private void ExecuteReplace()
        {
            string search = SearchText;
            if (string.IsNullOrEmpty(search))
            {
                _statusText.Text = "Enter text to find.";
                _findBox.Focus();
                return;
            }

            ReplaceRequested?.Invoke(search, _replaceBox?.Text ?? string.Empty, _matchCase, _wholeWord);
            _statusText.Text = string.Empty;
        }

        private void ExecuteReplaceAll()
        {
            string search = SearchText;
            if (string.IsNullOrEmpty(search))
            {
                _statusText.Text = "Enter text to find.";
                _findBox.Focus();
                return;
            }

            int count = ReplaceAllRequested?.Invoke(search, _replaceBox?.Text ?? string.Empty, _matchCase, _wholeWord) ?? 0;
            _statusText.Text = count == 0
                ? "Not found."
                : $"Replaced {count} occurrence{(count == 1 ? string.Empty : "s")}.";
        }
    }
}
