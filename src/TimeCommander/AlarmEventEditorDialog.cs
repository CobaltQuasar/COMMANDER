using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TimeCommander
{
    public static class AlarmEventEditorDialog
    {
        private static readonly DayOfWeek[] WeekOrder =
        {
            DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
            DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday
        };

        public static bool Show(Window owner, AppData data, AlarmEvent entry, bool isNew)
        {
            bool changed = false;
            var window = new BiosWindow(isNew ? "NEW ALARM / EVENT" : "EDIT ALARM / EVENT", 860) { Owner = owner };
            double fieldWidth = 796;

            var errorText = new TextBlock
            {
                Foreground = ThemeManager.Error,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 0, 0, 4)
            };
            window.AddContent(errorText);

            var panel = new StackPanel { Width = fieldWidth };

            // Title and description.
            TextBox titleBox = FormHelpers.CreateTextBox(entry.Title, fieldWidth);
            TextBox descriptionBox = FormHelpers.CreateTextBox(entry.Description, fieldWidth, multiline: true, height: 62);
            FormHelpers.AddField(panel, "TITLE", titleBox);
            FormHelpers.AddField(panel, "DESCRIPTION", descriptionBox);

            // Date / time / all-day row.
            bool allDay = entry.AllDay;
            bool ringEnabled = entry.Ring && !allDay;
            var category = entry.Category;
            var repeat = entry.Repeat;
            var days = new HashSet<DayOfWeek>();
            foreach (DayOfWeek day in WeekOrder)
            {
                if ((entry.Days & AlarmSchedule.FlagFor(day)) != 0)
                {
                    days.Add(day);
                }
            }

            int intervalValue = Math.Max(1, entry.Interval);
            var sound = new SoundSelection
            {
                SoundId = entry.SoundId,
                CustomSoundPath = entry.CustomSoundPath
            };

            TextBox dateBox = FormHelpers.CreateTextBox(DateTimeParsing.FormatDate(entry.Date), 220);
            TextBox timeBox = FormHelpers.CreateTextBox(DateTimeParsing.FormatTime(entry.Time), 160);
            Button allDayButton = FormHelpers.CreateOptionButton("ALL DAY: OFF", 160);
            TextBlock dateLabel = FormHelpers.CreateLabel("DATE (MM/DD/YYYY)");

            var dateTimeRow = new StackPanel { Orientation = Orientation.Horizontal };
            dateTimeRow.Children.Add(MakeColumn(dateLabel, dateBox, 236));
            dateTimeRow.Children.Add(MakeColumn(FormHelpers.CreateLabel("TIME (h:mm AM/PM)"), timeBox, 180));
            dateTimeRow.Children.Add(MakeColumn(FormHelpers.CreateLabel("ALL DAY"), allDayButton, 170));
            panel.Children.Add(dateTimeRow);

            // Category.
            var categoryButtons = new Dictionary<EventCategory, Button>();
            var categoryPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 0) };
            foreach (EventCategory value in Enum.GetValues<EventCategory>())
            {
                EventCategory captured = value;
                Button button = FormHelpers.CreateOptionButton(value.ToString().ToUpperInvariant(), 104);
                button.Click += (_, _) =>
                {
                    category = captured;
                    UpdateCategoryButtons();
                };
                categoryButtons[value] = button;
                categoryPanel.Children.Add(button);
            }

            panel.Children.Add(FormHelpers.CreateLabel("CATEGORY"));
            panel.Children.Add(categoryPanel);

            // Repeat mode.
            var repeatButtons = new Dictionary<RepeatMode, Button>();
            var repeatPanel = new WrapPanel();
            foreach (RepeatMode value in Enum.GetValues<RepeatMode>())
            {
                Button button = FormHelpers.CreateOptionButton(value.ToString().ToUpperInvariant(), 104);
                repeatButtons[value] = button;
                repeatPanel.Children.Add(button);
            }

            panel.Children.Add(FormHelpers.CreateLabel("REPEAT"));
            panel.Children.Add(repeatPanel);

            // Weekly weekday controls.
            var weekdayPanel = new StackPanel();
            weekdayPanel.Children.Add(FormHelpers.CreateLabel("DAYS OF WEEK"));
            var weekdayWrap = new WrapPanel();
            var weekdayButtons = new Dictionary<DayOfWeek, Button>();
            foreach (DayOfWeek day in WeekOrder)
            {
                DayOfWeek captured = day;
                Button button = FormHelpers.CreateOptionButton(day.ToString()[..3].ToUpperInvariant(), 58);
                button.Click += (_, _) =>
                {
                    if (!days.Remove(captured))
                    {
                        days.Add(captured);
                    }

                    UpdateWeekdayButtons();
                };
                weekdayButtons[day] = button;
                weekdayWrap.Children.Add(button);
            }

            weekdayPanel.Children.Add(weekdayWrap);

            var presetWrap = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            Button everyDayButton = FormHelpers.CreateOptionButton("EVERY DAY", 104);
            Button weekdaysButton = FormHelpers.CreateOptionButton("WEEKDAYS", 104);
            Button weekendsButton = FormHelpers.CreateOptionButton("WEEKENDS", 104);
            Button clearDaysButton = FormHelpers.CreateOptionButton("CLEAR", 90);
            everyDayButton.Click += (_, _) =>
            {
                days.Clear();
                foreach (DayOfWeek day in WeekOrder)
                {
                    days.Add(day);
                }

                UpdateWeekdayButtons();
            };
            weekdaysButton.Click += (_, _) =>
            {
                days.Clear();
                days.Add(DayOfWeek.Monday);
                days.Add(DayOfWeek.Tuesday);
                days.Add(DayOfWeek.Wednesday);
                days.Add(DayOfWeek.Thursday);
                days.Add(DayOfWeek.Friday);
                UpdateWeekdayButtons();
            };
            weekendsButton.Click += (_, _) =>
            {
                days.Clear();
                days.Add(DayOfWeek.Saturday);
                days.Add(DayOfWeek.Sunday);
                UpdateWeekdayButtons();
            };
            clearDaysButton.Click += (_, _) =>
            {
                days.Clear();
                UpdateWeekdayButtons();
            };
            presetWrap.Children.Add(everyDayButton);
            presetWrap.Children.Add(weekdaysButton);
            presetWrap.Children.Add(weekendsButton);
            presetWrap.Children.Add(clearDaysButton);
            weekdayPanel.Children.Add(presetWrap);
            panel.Children.Add(weekdayPanel);

            // Repeat interval.
            var intervalPanel = new StackPanel();
            intervalPanel.Children.Add(FormHelpers.CreateLabel("REPEAT INTERVAL"));
            var intervalWrap = new WrapPanel();
            var everyLabel = new TextBlock
            {
                Text = "EVERY",
                Foreground = ThemeManager.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            TextBox intervalBox = FormHelpers.CreateTextBox(intervalValue.ToString(), 64);
            var unitLabel = new TextBlock
            {
                Text = "WEEK(S)",
                Foreground = ThemeManager.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            intervalWrap.Children.Add(everyLabel);
            intervalWrap.Children.Add(intervalBox);
            intervalWrap.Children.Add(unitLabel);
            intervalPanel.Children.Add(intervalWrap);

            var repeatHint = new TextBlock
            {
                Foreground = ThemeManager.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            };
            intervalPanel.Children.Add(repeatHint);
            panel.Children.Add(intervalPanel);

            // End date.
            var endPanel = new StackPanel();
            endPanel.Children.Add(FormHelpers.CreateLabel("END DATE (optional, blank = forever)"));
            var endWrap = new WrapPanel();
            TextBox endDateBox = FormHelpers.CreateTextBox(
                entry.EndDate.HasValue ? DateTimeParsing.FormatDate(entry.EndDate.Value) : "",
                190);
            var endQuickPanel = new WrapPanel
            {
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            endWrap.Children.Add(endDateBox);
            endWrap.Children.Add(endQuickPanel);
            endPanel.Children.Add(endWrap);

            var recurrenceNote = new TextBlock
            {
                Text = "Repeating entries are edited as a series; changes apply to every matching day.",
                Foreground = ThemeManager.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            };
            endPanel.Children.Add(recurrenceNote);
            panel.Children.Add(endPanel);

            // Ring and sound.
            panel.Children.Add(FormHelpers.CreateLabel("ALARM"));
            var alarmWrap = new WrapPanel();
            Button ringButton = FormHelpers.CreateOptionButton("RING: OFF", 190);
            Button soundButton = FormHelpers.CreateChoiceButton("SOUND: Alarm Tone", 420);
            soundButton.Margin = new Thickness(0, 0, 6, 6);
            alarmWrap.Children.Add(ringButton);
            alarmWrap.Children.Add(soundButton);
            panel.Children.Add(alarmWrap);

            window.AddContent(panel);
            window.SetInitialFocus(titleBox);

            void UpdateCategoryButtons()
            {
                foreach (KeyValuePair<EventCategory, Button> pair in categoryButtons)
                {
                    bool active = pair.Key == category;
                    pair.Value.BorderBrush = active ? ThemeManager.Accent : ThemeManager.SubtleBorder;
                    pair.Value.BorderThickness = new Thickness(active ? 2 : 1);
                }
            }

            void UpdateWeekdayButtons()
            {
                foreach (KeyValuePair<DayOfWeek, Button> pair in weekdayButtons)
                {
                    bool active = days.Contains(pair.Key);
                    pair.Value.BorderBrush = active ? ThemeManager.Accent : ThemeManager.SubtleBorder;
                    pair.Value.BorderThickness = new Thickness(active ? 2 : 1);
                }
            }

            void UpdateRingControls()
            {
                allDayButton.Content = "ALL DAY: " + (allDay ? "ON" : "OFF");
                timeBox.IsEnabled = !allDay;
                if (allDay)
                {
                    ringEnabled = false;
                }

                ringButton.Content = "RING: " + (ringEnabled ? "ON" : "OFF");
                ringButton.IsEnabled = !allDay;
                soundButton.Content = "SOUND: " + SoundCatalog.GetDisplayName(sound.SoundId, sound.CustomSoundPath);
                soundButton.IsEnabled = !allDay && ringEnabled;
            }

            void UpdateEndQuickButtons()
            {
                endQuickPanel.Children.Clear();
                Button neverButton = FormHelpers.CreateOptionButton("NEVER", 66);
                neverButton.Margin = new Thickness(0, 0, 6, 0);
                neverButton.Click += (_, _) => endDateBox.Text = "";
                endQuickPanel.Children.Add(neverButton);

                if (repeat == RepeatMode.Weekly)
                {
                    foreach (int weeks in new[] { 1, 2, 3, 4 })
                    {
                        int captured = weeks;
                        Button quick = FormHelpers.CreateOptionButton($"+{captured}WK", 62);
                        quick.Margin = new Thickness(0, 0, 6, 0);
                        quick.ToolTip = $"Set end date to {captured} week(s) from the start date";
                        quick.Click += (_, _) =>
                        {
                            DateOnly start = DateTimeParsing.TryParseDate(dateBox.Text, out DateOnly parsed)
                                ? parsed
                                : DateOnly.FromDateTime(DateTime.Today);
                            endDateBox.Text = DateTimeParsing.FormatDate(start.AddDays(7 * captured - 1));
                        };
                        endQuickPanel.Children.Add(quick);
                    }
                }
            }

            void UpdateRepeatUi()
            {
                foreach (KeyValuePair<RepeatMode, Button> pair in repeatButtons)
                {
                    bool active = pair.Key == repeat;
                    pair.Value.BorderBrush = active ? ThemeManager.Accent : ThemeManager.SubtleBorder;
                    pair.Value.BorderThickness = new Thickness(active ? 2 : 1);
                }

                bool recurring = repeat != RepeatMode.Once;
                dateLabel.Text = recurring ? "STARTS ON (MM/DD/YYYY)" : "DATE (MM/DD/YYYY)";
                weekdayPanel.Visibility = repeat == RepeatMode.Weekly ? Visibility.Visible : Visibility.Collapsed;
                intervalPanel.Visibility = recurring ? Visibility.Visible : Visibility.Collapsed;
                endPanel.Visibility = recurring ? Visibility.Visible : Visibility.Collapsed;

                unitLabel.Text = repeat switch
                {
                    RepeatMode.Weekly => "WEEK(S)",
                    RepeatMode.Monthly => "MONTH(S)",
                    RepeatMode.Yearly => "YEAR(S)",
                    _ => "WEEK(S)"
                };

                repeatHint.Text = repeat switch
                {
                    RepeatMode.Weekly => "Repeats on the selected weekdays in every Nth 7-day block starting on the start date.",
                    RepeatMode.Monthly => "Repeats on the same day-of-month; months without that day are skipped.",
                    RepeatMode.Yearly => "Repeats on the same month and day; Feb 29 occurs only in leap years.",
                    _ => ""
                };

                UpdateEndQuickButtons();
            }

            void ShowError(string message)
            {
                errorText.Text = "!!  " + message;
                errorText.Visibility = Visibility.Visible;
            }

            bool TryBuildCandidate(out AlarmEvent candidate, out string error)
            {
                candidate = new AlarmEvent();
                error = "";
                errorText.Visibility = Visibility.Collapsed;

                if (string.IsNullOrWhiteSpace(titleBox.Text))
                {
                    error = "Title cannot be empty.";
                    return false;
                }

                if (!DateTimeParsing.TryParseDate(dateBox.Text, out DateOnly date))
                {
                    error = "Date must be in MM/DD/YYYY format.";
                    return false;
                }

                TimeOnly time = TimeOnly.MinValue;
                if (!allDay && !DateTimeParsing.TryParseTime(timeBox.Text, out time))
                {
                    error = "Time must be in h:mm AM/PM format.";
                    return false;
                }

                int interval = 1;
                WeekdayFlags flags = WeekdayFlags.None;
                DateOnly? endDate = null;

                if (repeat != RepeatMode.Once)
                {
                    int maxInterval = repeat switch
                    {
                        RepeatMode.Weekly => 52,
                        RepeatMode.Monthly => 12,
                        _ => 10
                    };

                    if (!int.TryParse(intervalBox.Text.Trim(), out interval) || interval < 1 || interval > maxInterval)
                    {
                        error = $"Interval must be a number from 1 to {maxInterval}.";
                        return false;
                    }

                    if (repeat == RepeatMode.Weekly)
                    {
                        if (days.Count == 0)
                        {
                            error = "Select at least one weekday for a weekly repeat.";
                            return false;
                        }

                        foreach (DayOfWeek day in days)
                        {
                            flags |= AlarmSchedule.FlagFor(day);
                        }
                    }

                    string endText = endDateBox.Text.Trim();
                    if (endText.Length > 0)
                    {
                        if (!DateTimeParsing.TryParseDate(endText, out DateOnly parsedEnd))
                        {
                            error = "End date must be in MM/DD/YYYY format, or blank for forever.";
                            return false;
                        }

                        if (parsedEnd < date)
                        {
                            error = "End date must be on or after the start date.";
                            return false;
                        }

                        endDate = parsedEnd;

                        var probe = new AlarmEvent
                        {
                            Date = date,
                            Repeat = repeat,
                            Interval = interval,
                            Days = flags,
                            EndDate = endDate
                        };

                        if (!AlarmSchedule.HasOccurrenceInRange(probe, date, parsedEnd))
                        {
                            error = "No selected occurrence falls within the repeat range. Check the weekdays and end date.";
                            return false;
                        }
                    }
                }

                candidate = new AlarmEvent
                {
                    Id = entry.Id,
                    Title = titleBox.Text.Trim(),
                    Description = descriptionBox.Text,
                    Date = date,
                    Time = time,
                    AllDay = allDay,
                    Category = category,
                    Repeat = repeat,
                    Days = flags,
                    Interval = interval,
                    EndDate = endDate,
                    Ring = allDay ? false : ringEnabled,
                    SoundId = sound.SoundId,
                    CustomSoundPath = sound.CustomSoundPath,
                    LastFiredDate = entry.LastFiredDate
                };

                return true;
            }

            // Wire up controls.
            foreach (KeyValuePair<RepeatMode, Button> pair in repeatButtons)
            {
                RepeatMode captured = pair.Key;
                pair.Value.Click += (_, _) =>
                {
                    repeat = captured;
                    if (repeat == RepeatMode.Weekly && days.Count == 0 &&
                        DateTimeParsing.TryParseDate(dateBox.Text, out DateOnly startDate))
                    {
                        days.Add(startDate.DayOfWeek);
                    }

                    UpdateWeekdayButtons();
                    UpdateRepeatUi();
                };
            }

            allDayButton.Click += (_, _) =>
            {
                allDay = !allDay;
                UpdateRingControls();
            };
            ringButton.Click += (_, _) =>
            {
                if (!allDay)
                {
                    ringEnabled = !ringEnabled;
                    UpdateRingControls();
                }
            };
            soundButton.Click += (_, _) =>
            {
                SoundSelection? picked = SoundPickerDialog.Show(window, sound);
                if (picked != null)
                {
                    sound = picked;
                    UpdateRingControls();
                }
            };

            UpdateCategoryButtons();
            UpdateWeekdayButtons();
            UpdateRingControls();
            UpdateRepeatUi();

            if (!isNew)
            {
                window.AddButton("Delete", null, closeOnClick: true, onClick: () =>
                {
                    string extra = entry.IsRecurring
                        ? "\n\nThis will delete the repeating entry from every matching day."
                        : "";
                    bool confirmed = BiosWindow.Confirm(window, "DELETE ENTRY",
                        $"Delete \"{entry.DisplayTitle}\"?{extra}",
                        danger: true, okText: "Delete", cancelText: "Cancel");
                    if (!confirmed)
                    {
                        return false;
                    }

                    data.AlarmEvents.Remove(entry);
                    DataStore.Save(data);
                    changed = true;
                    return true;
                });

                window.AddButton("Duplicate", null, closeOnClick: true, onClick: () =>
                {
                    if (!TryBuildCandidate(out AlarmEvent copy, out string error))
                    {
                        ShowError(error);
                        return false;
                    }

                    copy.Id = Guid.NewGuid();
                    copy.Title = copy.Title + " (copy)";
                    copy.LastFiredDate = null;
                    data.AlarmEvents.Add(copy);
                    DataStore.Save(data);
                    changed = true;
                    return true;
                });
            }

            window.AddButton("Save", true, isDefault: true, onClick: () =>
            {
                if (!TryBuildCandidate(out AlarmEvent candidate, out string error))
                {
                    ShowError(error);
                    return false;
                }

                bool scheduleChanged = entry.Date != candidate.Date ||
                                       entry.Time != candidate.Time ||
                                       entry.AllDay != candidate.AllDay ||
                                       entry.Repeat != candidate.Repeat ||
                                       entry.Interval != candidate.Interval ||
                                       entry.Days != candidate.Days ||
                                       entry.EndDate != candidate.EndDate;

                entry.Title = candidate.Title;
                entry.Description = candidate.Description;
                entry.Date = candidate.Date;
                entry.Time = candidate.Time;
                entry.AllDay = candidate.AllDay;
                entry.Category = candidate.Category;
                entry.Repeat = candidate.Repeat;
                entry.Days = candidate.Days;
                entry.Interval = candidate.Interval;
                entry.EndDate = candidate.EndDate;
                entry.Ring = candidate.Ring;
                entry.SoundId = candidate.SoundId;
                entry.CustomSoundPath = candidate.CustomSoundPath;
                if (scheduleChanged)
                {
                    entry.LastFiredDate = null;
                }

                if (isNew)
                {
                    data.AlarmEvents.Add(entry);
                }

                DataStore.Save(data);
                changed = true;
                return true;
            });

            window.AddButton("Cancel", false);
            window.ShowDialog();
            return changed;
        }

        private static StackPanel MakeColumn(TextBlock label, UIElement control, double width)
        {
            var column = new StackPanel { Width = width, Margin = new Thickness(0, 0, 8, 0) };
            column.Children.Add(label);
            column.Children.Add(control);
            return column;
        }
    }
}
