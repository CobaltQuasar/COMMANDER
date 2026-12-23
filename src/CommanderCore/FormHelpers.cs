using System.Windows;
using System.Windows.Controls;

namespace CommanderCore
{
    public static class FormHelpers
    {
        public static TextBlock CreateLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = ThemeManager.TextSecondary,
                Margin = new Thickness(0, 10, 0, 2)
            };
        }

        public static TextBox CreateTextBox(string text, double width, bool multiline = false, double height = 0)
        {
            var box = new TextBox
            {
                Text = text,
                Width = width,
                Style = (Style)Application.Current.FindResource("BiosTextBoxStyle"),
                HorizontalAlignment = HorizontalAlignment.Left
            };

            if (multiline)
            {
                box.AcceptsReturn = true;
                box.TextWrapping = TextWrapping.Wrap;
                box.Height = height > 0 ? height : 100;
                box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                box.VerticalContentAlignment = VerticalAlignment.Top;
            }

            return box;
        }

        public static Button CreateChoiceButton(string text, double width = 0)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)Application.Current.FindResource("ThemeChoiceButtonStyle"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 0)
            };

            if (width > 0)
            {
                button.Width = width;
            }

            return button;
        }

        public static Button CreateOptionButton(string text, double width = 0)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)Application.Current.FindResource("OptionButtonStyle"),
                HorizontalAlignment = HorizontalAlignment.Left
            };

            if (width > 0)
            {
                button.Width = width;
            }

            return button;
        }

        public static void AddField(StackPanel panel, string label, UIElement control)
        {
            panel.Children.Add(CreateLabel(label));
            panel.Children.Add(control);
        }
    }
}
