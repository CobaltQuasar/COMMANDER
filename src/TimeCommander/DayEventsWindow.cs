using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TimeCommander
{
    public static class DayEventsWindow
    {
        private static readonly CultureInfo UsCulture = CultureInfo.GetCultureInfo("en-US");

        public static bool Show(Window owner, AppData data, DateOnly date)
        {
            bool changed = false;
            var window = new BiosWindow(
                $"EVENTS & ALARMS - {date.ToString("dddd, MMMM d, yyyy", UsCulture)}", 860)
            {
                Owner = owner
            };

            var list = new ListBox
            {
                Height = 300,
                Background = ThemeManager.TileFill,
                Foreground = ThemeManager.TextPrimary,
                BorderBrush = ThemeManager.Accent,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2),
                FontFamily = BiosUI.Font,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                ItemContainerStyle = (Style)window.FindResource("BiosCursorItemStyle")
            };
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            window.AddContent(list);

            var hint = new TextBlock
            {
                Text = "Select an entry, then choose Edit or Delete. Enter edits the selected entry. Repeating entries apply as a series.",
                Foreground = ThemeManager.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            };
            window.AddContent(hint);

            List<AlarmEvent> entries = new();
            Button? editButton = null;
            Button? deleteButton = null;

            void UpdateButtons()
            {
                bool hasSelection = list.SelectedIndex >= 0 && list.SelectedIndex < entries.Count;
                if (editButton != null)
                {
                    editButton.IsEnabled = hasSelection;
                }

                if (deleteButton != null)
                {
                    deleteButton.IsEnabled = hasSelection;
                }
            }

            void Refresh()
            {
                entries = data.AlarmEvents
                    .Where(item => AlarmSchedule.OccursOn(item, date))
                    .OrderBy(item => item.AllDay ? 0 : 1)
                    .ThenBy(item => item.Time)
                    .ThenBy(item => item.DisplayTitle, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var display = new List<string>();
                foreach (AlarmEvent item in entries)
                {
                    string category = item.Category == EventCategory.General
                        ? ""
                        : $"  [{item.Category}]";
                    display.Add($"{item.DisplayTime}  {item.DisplayTitle}{category}  ({item.ScheduleSummary})  {item.StatusText}");
                }

                if (display.Count == 0)
                {
                    display.Add("(No events or alarms for this day)");
                }

                list.ItemsSource = display;
                list.SelectedIndex = entries.Count > 0 ? 0 : -1;
                UpdateButtons();
            }

            void EditSelected()
            {
                if (list.SelectedIndex < 0 || list.SelectedIndex >= entries.Count)
                {
                    return;
                }

                AlarmEvent selected = entries[list.SelectedIndex];
                if (AlarmEventEditorDialog.Show(window, data, selected, isNew: false))
                {
                    changed = true;
                }

                Refresh();
            }

            void DeleteSelected()
            {
                if (list.SelectedIndex < 0 || list.SelectedIndex >= entries.Count)
                {
                    return;
                }

                AlarmEvent selected = entries[list.SelectedIndex];
                string extra = selected.IsRecurring
                    ? "\n\nThis will delete the repeating entry from every matching day."
                    : "";
                bool confirmed = BiosWindow.Confirm(window, "DELETE ENTRY",
                    $"Delete \"{selected.DisplayTitle}\" on {date.ToString("M/d/yyyy", UsCulture)} at {selected.DisplayTime}?{extra}",
                    danger: true, okText: "Delete", cancelText: "Cancel");
                if (!confirmed)
                {
                    return;
                }

                data.AlarmEvents.Remove(selected);
                DataStore.Save(data);
                changed = true;
                Refresh();
            }

            Refresh();
            list.SelectionChanged += (_, _) => UpdateButtons();
            list.MouseDoubleClick += (_, _) => EditSelected();
            list.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    EditSelected();
                    e.Handled = true;
                }
            };

            window.SetInitialFocus(list);
            window.AddButton("Add Event", null, closeOnClick: false, onClick: () =>
            {
                TimeOnly defaultTime = new(9, 0);
                if (date == DateOnly.FromDateTime(DateTime.Today))
                {
                    DateTime next = DateTime.Now.AddHours(1);
                    defaultTime = new TimeOnly(next.Hour, 0);
                }

                var newEvent = new AlarmEvent
                {
                    Date = date,
                    Time = defaultTime,
                    AllDay = false,
                    Category = EventCategory.General,
                    Repeat = RepeatMode.Once,
                    Interval = 1,
                    Days = WeekdayFlags.None,
                    EndDate = null,
                    Ring = false,
                    SoundId = SoundCatalog.DefaultId
                };

                if (AlarmEventEditorDialog.Show(window, data, newEvent, isNew: true))
                {
                    changed = true;
                }

                Refresh();
                return true;
            });

            editButton = window.AddButton("Edit", null, closeOnClick: false, onClick: () =>
            {
                EditSelected();
                return true;
            });

            deleteButton = window.AddButton("Delete", null, closeOnClick: false, onClick: () =>
            {
                DeleteSelected();
                return true;
            });

            window.AddButton("Close", true, isDefault: false);
            UpdateButtons();
            window.ShowDialog();
            return changed;
        }
    }
}
