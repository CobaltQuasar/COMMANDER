using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace TimeCommander
{
    public static class SoundPickerDialog
    {
        public static SoundSelection? Show(Window owner, SoundSelection current)
        {
            SoundSelection? result = null;

            var window = new BiosWindow("ALARM SOUND", 720) { Owner = owner };
            window.AddMessage("Choose an alarm sound. Custom files come from the Alarms folder next to the executable:");

            var list = new ListBox
            {
                Height = 250,
                Margin = new Thickness(0, 10, 0, 0),
                Background = ThemeManager.TileFill,
                Foreground = ThemeManager.TextPrimary,
                BorderBrush = ThemeManager.Accent,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2),
                FontFamily = BiosUI.Font,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                ItemContainerStyle = (Style)window.FindResource("BiosCursorItemStyle"),
                DisplayMemberPath = nameof(SoundChoice.DisplayName)
            };
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            window.AddContent(list);

            var pathLabel = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeManager.TextSecondary,
                Margin = new Thickness(0, 8, 0, 0)
            };
            window.AddContent(pathLabel);

            var folderLabel = new TextBlock
            {
                Text = SoundService.AlarmsDirectory,
                Foreground = ThemeManager.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            };
            window.AddContent(folderLabel);

            string? initialFile = current.SoundId == SoundCatalog.CustomId ? current.CustomSoundPath : null;
            string? externalPath = null;
            if (!string.IsNullOrWhiteSpace(initialFile))
            {
                string? resolved = SoundService.ResolveCustomPath(initialFile);
                if (resolved != null && !resolved.StartsWith(SoundService.AlarmsDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    externalPath = resolved;
                }
            }

            List<SoundChoice> BuildChoices()
            {
                var choices = new List<SoundChoice>(SoundCatalog.Choices);
                foreach (string file in SoundService.GetAlarmFiles())
                {
                    choices.Add(new SoundChoice(SoundCatalog.CustomId, file, file));
                }

                if (externalPath != null && File.Exists(externalPath) &&
                    !choices.Any(choice => choice.FileName != null &&
                        string.Equals(choice.FileName, externalPath, StringComparison.OrdinalIgnoreCase)))
                {
                    string name = Path.GetFileName(externalPath);
                    if (!choices.Any(choice => choice.FileName != null &&
                            string.Equals(choice.FileName, name, StringComparison.OrdinalIgnoreCase)))
                    {
                        choices.Add(new SoundChoice(SoundCatalog.CustomId, name + " (external)", externalPath));
                    }
                }

                return choices;
            }

            SoundChoice? FindInitial(List<SoundChoice> choices)
            {
                if (!string.IsNullOrWhiteSpace(initialFile))
                {
                    string fileName = Path.GetFileName(initialFile);
                    SoundChoice? match = choices.FirstOrDefault(choice =>
                        choice.FileName != null &&
                        (string.Equals(choice.FileName, initialFile, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(Path.GetFileName(choice.FileName), fileName, StringComparison.OrdinalIgnoreCase)));
                    if (match != null)
                    {
                        return match;
                    }
                }

                return choices.FirstOrDefault(choice => choice.FileName == null && choice.Id == current.SoundId)
                       ?? choices.FirstOrDefault();
            }

            void UpdatePathLabel()
            {
                if (list.SelectedItem is not SoundChoice choice)
                {
                    pathLabel.Text = "";
                    return;
                }

                if (choice.FileName != null)
                {
                    string? resolved = SoundService.ResolveCustomPath(choice.FileName);
                    if (resolved == null)
                    {
                        pathLabel.Text = "File not found: " + choice.FileName;
                        pathLabel.Foreground = ThemeManager.Status;
                    }
                    else
                    {
                        pathLabel.Text = resolved;
                        pathLabel.Foreground = ThemeManager.TextSecondary;
                    }
                }
                else if (SoundCatalog.IsTone(choice.Id))
                {
                    pathLabel.Text = "Synthesized alarm tone (loops until dismissed).";
                    pathLabel.Foreground = ThemeManager.TextSecondary;
                }
                else
                {
                    pathLabel.Text = "Built-in Windows sound.";
                    pathLabel.Foreground = ThemeManager.TextSecondary;
                }
            }

            void Populate(SoundChoice? preferred)
            {
                List<SoundChoice> choices = BuildChoices();
                SoundChoice? selection = null;

                if (preferred != null)
                {
                    if (preferred.FileName != null)
                    {
                        string preferredName = Path.GetFileName(preferred.FileName);
                        selection = choices.FirstOrDefault(choice =>
                            choice.FileName != null &&
                            (string.Equals(choice.FileName, preferred.FileName, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(Path.GetFileName(choice.FileName), preferredName, StringComparison.OrdinalIgnoreCase)));
                    }
                    else
                    {
                        selection = choices.FirstOrDefault(choice =>
                            choice.FileName == null && choice.Id == preferred.Id);
                    }
                }

                list.ItemsSource = null;
                list.ItemsSource = choices;
                list.SelectedItem = selection ?? FindInitial(choices);
                UpdatePathLabel();
            }

            Populate(null);
            list.SelectionChanged += (_, _) => UpdatePathLabel();
            list.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject source &&
                    ItemsControl.ContainerFromElement(list, source) is ListBoxItem item &&
                    item.DataContext is SoundChoice choice)
                {
                    list.SelectedItem = choice;
                    list.Focus();
                    e.Handled = true;
                }
            };
            window.SetInitialFocus(list);

            window.AddButton("Open Alarms Folder", null, closeOnClick: false, onClick: () =>
            {
                try
                {
                    SoundService.EnsureAlarmsFolder();
                    Process.Start(new ProcessStartInfo(SoundService.AlarmsDirectory) { UseShellExecute = true });
                }
                catch
                {
                }

                return true;
            });

            window.AddButton("Refresh", null, closeOnClick: false, onClick: () =>
            {
                Populate(list.SelectedItem as SoundChoice);
                return true;
            });

            window.AddButton("Preview", null, closeOnClick: false, onClick: () =>
            {
                if (list.SelectedItem is SoundChoice choice)
                {
                    if (choice.FileName != null)
                    {
                        string? resolved = SoundService.ResolveCustomPath(choice.FileName);
                        if (resolved != null)
                        {
                            SoundService.Play(SoundCatalog.CustomId, resolved, loop: false);
                        }
                        else
                        {
                            pathLabel.Text = "File not found: " + choice.FileName;
                            pathLabel.Foreground = ThemeManager.Status;
                        }
                    }
                    else
                    {
                        SoundService.Play(choice.Id, null, loop: false);
                    }
                }

                return true;
            });

            window.AddButton("Use Sound", true, isDefault: true, onClick: () =>
            {
                if (list.SelectedItem is not SoundChoice choice)
                {
                    return false;
                }

                if (choice.FileName != null)
                {
                    string? resolved = SoundService.ResolveCustomPath(choice.FileName);
                    if (resolved == null)
                    {
                        pathLabel.Text = "File not found: " + choice.FileName;
                        pathLabel.Foreground = ThemeManager.Status;
                        return false;
                    }

                    result = new SoundSelection
                    {
                        SoundId = SoundCatalog.CustomId,
                        CustomSoundPath = choice.FileName
                    };
                }
                else
                {
                    result = new SoundSelection
                    {
                        SoundId = choice.Id,
                        CustomSoundPath = null
                    };
                }

                SoundService.Stop();
                return true;
            });

            window.AddButton("Cancel", false);
            window.ShowDialog();
            if (window.Accepted != true)
            {
                SoundService.Stop();
            }

            return window.Accepted == true ? result : null;
        }
    }
}
