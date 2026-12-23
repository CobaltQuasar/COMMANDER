using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SpaceCommander
{
    public sealed class JumpTarget
    {
        public JumpTarget(string name, string targetPath, string displayText)
        {
            Name = name;
            TargetPath = targetPath;
            DisplayText = displayText;
        }

        public string Name { get; }
        public string TargetPath { get; }
        public string DisplayText { get; }

        public override string ToString() => DisplayText;
    }

    public sealed class JumpWindow : Window
    {
        private readonly ListBox _list = new();

        public JumpWindow(Window owner, string title, IReadOnlyList<JumpTarget> targets)
        {
            Owner = owner;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Width = 820;
            Height = 560;
            Background = ThemeManager.OpaqueWindowBackground;
            Foreground = ThemeManager.TextPrimary;
            FontFamily = BiosUI.Font;
            FontSize = 14;
            FontWeight = FontWeights.Bold;

            BiosUI.ApplyChrome(this);

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border titleBar = BiosUI.TitleBar(title);
            Grid.SetRow(titleBar, 0);
            grid.Children.Add(titleBar);

            _list.Background = ThemeManager.TileFill;
            _list.Foreground = ThemeManager.TextPrimary;
            _list.BorderBrush = ThemeManager.Accent;
            _list.BorderThickness = new Thickness(1);
            _list.Padding = new Thickness(2);
            _list.Margin = new Thickness(8);
            _list.ItemsSource = targets;
            _list.DisplayMemberPath = nameof(JumpTarget.DisplayText);
            _list.ItemContainerStyle = (Style)FindResource("BiosCursorItemStyle");
            _list.SelectionMode = SelectionMode.Single;
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(_list, ScrollBarVisibility.Auto);

            Grid.SetRow(_list, 1);
            grid.Children.Add(_list);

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
                Text = "ENTER = Go     ESC = Cancel",
                Foreground = ThemeManager.Accent
            });

            var hint = new TextBlock
            {
                Text = "Drives + Desktop / Downloads / Documents",
                Foreground = ThemeManager.TextSecondary,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Grid.SetColumn(hint, 1);
            footerGrid.Children.Add(hint);

            footer.Child = footerGrid;
            Grid.SetRow(footer, 2);
            grid.Children.Add(footer);

            Content = BiosUI.Frame(grid);

            if (_list.Items.Count > 0)
            {
                _list.SelectedIndex = 0;
            }

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    DialogResult = false;
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter)
                {
                    Accept();
                    e.Handled = true;
                }
            };

            _list.MouseDoubleClick += (_, _) => Accept();

            Loaded += (_, _) => _list.Focus();
        }

        public string? SelectedPath { get; private set; }

        private void Accept()
        {
            if (_list.SelectedItem is JumpTarget target)
            {
                SelectedPath = target.TargetPath;
                DialogResult = true;
            }
            else
            {
                DialogResult = false;
            }
        }
    }
}

