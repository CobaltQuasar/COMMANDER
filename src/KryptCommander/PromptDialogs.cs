using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace KryptCommander
{
    internal sealed class PromptWindow : Window
    {
        private readonly StackPanel _content = new StackPanel();
        private readonly StackPanel _buttonBar = new StackPanel();

        public object? Result { get; private set; }

        public UIElement? FirstInput { get; set; }

        public PromptWindow(Window owner, string title, double width = 580, bool danger = false)
        {
            Owner = owner;
            Title = title;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SizeToContent = SizeToContent.Height;
            Width = width;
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

            Border titleBar = BiosUI.TitleBar(title, danger);
            Grid.SetRow(titleBar, 0);
            root.Children.Add(titleBar);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = 560,
                Content = _content
            };

            var contentBorder = new Border { Padding = new Thickness(14, 12, 14, 6), Child = scroll };
            Grid.SetRow(contentBorder, 1);
            root.Children.Add(contentBorder);

            _buttonBar.Orientation = Orientation.Horizontal;
            _buttonBar.HorizontalAlignment = HorizontalAlignment.Right;
            var buttonBorder = new Border { Padding = new Thickness(14, 4, 14, 12), Child = _buttonBar };
            Grid.SetRow(buttonBorder, 2);
            root.Children.Add(buttonBorder);

            Content = BiosUI.Frame(root, danger);

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Result = "cancel";
                    Close();
                    e.Handled = true;
                }
            };

            Loaded += (_, _) =>
            {
                if (FirstInput is PasswordBox pb)
                {
                    pb.Focus();
                    pb.SelectAll();
                }
                else if (FirstInput is TextBox tb)
                {
                    tb.Focus();
                    tb.SelectAll();
                }
            };
        }

        public void AddMessage(string text, Brush? foreground = null, double topMargin = 0)
        {
            _content.Children.Add(new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                Foreground = foreground ?? ThemeManager.TextPrimary,
                FontFamily = BiosUI.Font,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, topMargin, 0, 0),
                MaxWidth = Math.Max(200, Width - 64)
            });
        }

        public void AddSpacer(double height = 8)
        {
            _content.Children.Add(new Border { Height = height });
        }

        public TextBlock AddLabel(string text)
        {
            var label = new TextBlock
            {
                Text = text,
                Foreground = ThemeManager.TextSecondary,
                FontFamily = BiosUI.Font,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 8, 0, 3)
            };
            _content.Children.Add(label);
            return label;
        }

        public TextBlock AddHint(string text, bool errorStyle = false)
        {
            var hint = new TextBlock
            {
                Text = text,
                Foreground = errorStyle ? ThemeManager.Error : ThemeManager.TextSecondary,
                FontFamily = BiosUI.Font,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
                MinHeight = 16,
                MaxWidth = Math.Max(200, Width - 64)
            };
            _content.Children.Add(hint);
            return hint;
        }

        public TextBox AddTextBox(string initial, bool readOnly = false, bool multiline = false, double height = 0)
        {
            var box = new TextBox
            {
                Text = initial,
                Style = (Style)Application.Current.FindResource("BiosTextBoxStyle"),
                Margin = new Thickness(0, 3, 0, 0),
                Width = Math.Max(240, Width - 64)
            };

            if (readOnly)
            {
                box.IsReadOnly = true;
            }

            if (multiline)
            {
                box.AcceptsReturn = true;
                box.TextWrapping = TextWrapping.Wrap;
                box.Height = height > 0 ? height : 100;
                box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                box.VerticalContentAlignment = VerticalAlignment.Top;
            }

            FirstInput ??= box;
            _content.Children.Add(box);
            return box;
        }

        public PasswordBox AddPasswordBox()
        {
            var box = new PasswordBox
            {
                Style = (Style)Application.Current.FindResource("BiosPasswordBoxStyle"),
                Margin = new Thickness(0, 3, 0, 0),
                Height = 30,
                Width = Math.Max(240, Width - 64)
            };
            FirstInput ??= box;
            _content.Children.Add(box);
            return box;
        }

        public Button AddButton(string text, object? result, bool isDefault = false)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)Application.Current.FindResource("BiosButtonStyle"),
                Margin = new Thickness(6, 0, 0, 0)
            };

            if (isDefault)
            {
                button.IsDefault = true;
            }

            button.Click += (_, _) =>
            {
                Result = result;
                Close();
            };
            _buttonBar.Children.Add(button);
            return button;
        }

        public Button AddButtonWithValidation(string text, object result, Func<string?> validator, TextBlock hint, bool isDefault = false)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)Application.Current.FindResource("BiosButtonStyle"),
                Margin = new Thickness(6, 0, 0, 0)
            };

            if (isDefault)
            {
                button.IsDefault = true;
            }

            button.Click += (_, _) =>
            {
                string? error = validator();
                if (error != null)
                {
                    hint.Text = error;
                    hint.Foreground = ThemeManager.Error;
                    return;
                }

                Result = result;
                Close();
            };
            _buttonBar.Children.Add(button);
            return button;
        }

        public Button AddActionButton(string text, Action action)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)Application.Current.FindResource("BiosButtonStyle"),
                Margin = new Thickness(6, 0, 0, 0)
            };
            button.Click += (_, _) => action();
            _buttonBar.Children.Add(button);
            return button;
        }
    }

    internal static class KryptDialogs
    {
        public static string? AskPassword(Window owner, string title, string message, bool offerRecovery, out bool recoveryChosen)
        {
            recoveryChosen = false;
            var window = new PromptWindow(owner, title, 560);
            window.AddMessage(message);
            window.AddSpacer(4);
            PasswordBox box = window.AddPasswordBox();
            TextBlock hint = window.AddHint(string.Empty, errorStyle: true);

            if (offerRecovery)
            {
                window.AddButton("FORGOT MASTER PASSWORD?", "recovery");
            }

            window.AddButton("CANCEL", "cancel");
            window.AddButtonWithValidation("UNLOCK", "ok", () =>
                string.IsNullOrEmpty(box.Password) ? "Enter the password." : null, hint, isDefault: true);
            window.ShowDialog();

            recoveryChosen = Equals(window.Result, "recovery");
            return Equals(window.Result, "ok") ? box.Password : null;
        }

        public static string? AskText(Window owner, string title, string message, string initial = "")
        {
            var window = new PromptWindow(owner, title, 620);
            window.AddMessage(message);
            window.AddSpacer(4);
            TextBox box = window.AddTextBox(initial);
            TextBlock hint = window.AddHint(string.Empty, errorStyle: true);
            window.AddButton("CANCEL", "cancel");
            window.AddButtonWithValidation("OK", "ok", () =>
                string.IsNullOrWhiteSpace(box.Text) ? "Enter a value." : null, hint, isDefault: true);
            window.ShowDialog();
            return Equals(window.Result, "ok") ? box.Text.Trim() : null;
        }

        public static string? AskNewPassword(Window owner, string title, string message, PasswordPolicy policy)
        {
            var window = new PromptWindow(owner, title, 560);
            window.AddMessage(message);
            window.AddLabel("NEW PASSWORD");
            PasswordBox first = window.AddPasswordBox();
            window.AddLabel("CONFIRM PASSWORD");
            PasswordBox second = window.AddPasswordBox();
            TextBlock hint = window.AddHint(
                policy == PasswordPolicy.KeyPin
                    ? "KEY code: exactly 4 digits. Weak against offline guessing — for non-critical notes only."
                    : "Minimum 8 characters with uppercase, lowercase, digit, and symbol.");

            window.AddButton("CANCEL", "cancel");
            window.AddButtonWithValidation("OK", "ok", () =>
            {
                string? error = CryptoService.ValidatePassword(first.Password, policy);
                if (error != null)
                {
                    return error;
                }

                return first.Password != second.Password ? "Passwords do not match." : null;
            }, hint, isDefault: true);

            window.ShowDialog();
            return Equals(window.Result, "ok") ? first.Password : null;
        }

        public static void ShowRecoveryKey(Window owner, string recoveryKey)
        {
            var window = new PromptWindow(owner, "MASTER RECOVERY KEY", 640);
            window.AddMessage(
                "Save this recovery key somewhere safe and offline. It is the ONLY way to recover MASTER notes if you forget the master password. It will not be shown again.");
            window.AddSpacer(6);
            TextBox keyBox = window.AddTextBox(recoveryKey, readOnly: true);
            keyBox.FontSize = 17;
            keyBox.SelectAll();
            window.AddHint("MASTER notes only. KEY and UNIQUE notes cannot be recovered with this key.");
            TextBlock status = window.AddHint(string.Empty);

            window.AddActionButton("COPY", () =>
            {
                try
                {
                    Clipboard.SetText(recoveryKey);
                    status.Text = "Recovery key copied to clipboard.";
                    status.Foreground = ThemeManager.Status;
                }
                catch
                {
                    status.Text = "Could not access the clipboard.";
                    status.Foreground = ThemeManager.Error;
                }
            });

            window.AddActionButton("SAVE TO FILE...", () =>
            {
                try
                {
                    var dialog = new SaveFileDialog
                    {
                        Title = "Save recovery key",
                        Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
                        FileName = "krypt-commander-recovery-key.txt",
                        AddExtension = true,
                        OverwritePrompt = true
                    };

                    if (dialog.ShowDialog(window) == true)
                    {
                        string content =
                            "KRYPT COMMANDER - MASTER RECOVERY KEY\r\n" +
                            "===============================\r\n\r\n" +
                            recoveryKey + "\r\n\r\n" +
                            "Keep this file offline and away from the vault file.\r\n" +
                            "It recovers MASTER notes only. KEY and UNIQUE notes cannot be recovered.\r\n";
                        File.WriteAllText(dialog.FileName, content);
                        status.Text = "Saved to " + dialog.FileName;
                        status.Foreground = ThemeManager.Status;
                    }
                }
                catch (Exception ex)
                {
                    status.Text = "Save failed: " + ex.Message;
                    status.Foreground = ThemeManager.Error;
                }
            });

            window.AddButton("I HAVE SAVED IT", "ok", isDefault: true);
            window.ShowDialog();
        }

        public static string AskSaveDirty(Window owner, string noteName)
        {
            var window = new PromptWindow(owner, "UNSAVED CHANGES", 600);
            window.AddMessage("Save changes to \"" + noteName + "\"?");
            window.AddHint("Save re-encrypts the note. Discard restores the previously saved version.");
            window.AddButton("CANCEL", "cancel");
            window.AddButton("DISCARD", "discard");
            window.AddButton("RE-ENCRYPT & SAVE", "save", isDefault: true);
            window.ShowDialog();
            return window.Result as string ?? "cancel";
        }
    }
}
