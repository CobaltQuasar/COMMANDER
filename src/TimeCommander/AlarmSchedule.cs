using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TimeCommander
{
    public static class AlarmSchedule
    {
        private static readonly CultureInfo UsCulture = CultureInfo.GetCultureInfo("en-US");

        public static WeekdayFlags FlagFor(DayOfWeek day)
        {
            return day switch
            {
                DayOfWeek.Sunday => WeekdayFlags.Sunday,
                DayOfWeek.Monday => WeekdayFlags.Monday,
                DayOfWeek.Tuesday => WeekdayFlags.Tuesday,
                DayOfWeek.Wednesday => WeekdayFlags.Wednesday,
                DayOfWeek.Thursday => WeekdayFlags.Thursday,
                DayOfWeek.Friday => WeekdayFlags.Friday,
                _ => WeekdayFlags.Saturday
            };
        }

        public static bool OccursOn(AlarmEvent entry, DateOnly date)
        {
            if (date < entry.Date)
            {
                return false;
            }

            if (entry.EndDate.HasValue && date > entry.EndDate.Value)
            {
                return false;
            }

            switch (entry.Repeat)
            {
                case RepeatMode.Once:
                    return date == entry.Date;

                case RepeatMode.Weekly:
                {
                    if ((entry.Days & FlagFor(date.DayOfWeek)) == 0)
                    {
                        return false;
                    }

                    int interval = Math.Max(1, entry.Interval);
                    int days = date.DayNumber - entry.Date.DayNumber;
                    return days >= 0 && (days / 7) % interval == 0;
                }

                case RepeatMode.Monthly:
                {
                    if (date.Day != entry.Date.Day)
                    {
                        return false;
                    }

                    int interval = Math.Max(1, entry.Interval);
                    int months = (date.Year - entry.Date.Year) * 12 + (date.Month - entry.Date.Month);
                    return months >= 0 && months % interval == 0;
                }

                case RepeatMode.Yearly:
                {
                    if (date.Month != entry.Date.Month || date.Day != entry.Date.Day)
                    {
                        return false;
                    }

                    int interval = Math.Max(1, entry.Interval);
                    int years = date.Year - entry.Date.Year;
                    return years >= 0 && years % interval == 0;
                }
            }

            return false;
        }

        public static DateTime? NextOccurrence(AlarmEvent entry, DateTime now, int horizonDays = 3660)
        {
            if (entry.Repeat == RepeatMode.Once)
            {
                DateTime oneTime = entry.Date.ToDateTime(entry.AllDay ? TimeOnly.MinValue : entry.Time);
                return oneTime > now ? oneTime : null;
            }

            DateOnly today = DateOnly.FromDateTime(now);
            DateOnly start = today > entry.Date ? today : entry.Date;
            if (entry.EndDate.HasValue && entry.EndDate.Value < start)
            {
                return null;
            }

            DateOnly end = start.AddDays(horizonDays);
            if (entry.EndDate.HasValue && entry.EndDate.Value < end)
            {
                end = entry.EndDate.Value;
            }

            for (DateOnly date = start; date <= end; date = date.AddDays(1))
            {
                if (!OccursOn(entry, date))
                {
                    continue;
                }

                DateTime candidate = date.ToDateTime(entry.AllDay ? TimeOnly.MinValue : entry.Time);
                if (candidate > now)
                {
                    return candidate;
                }
            }

            return null;
        }

        public static bool HasOccurrenceInRange(AlarmEvent entry, DateOnly from, DateOnly to)
        {
            DateOnly start = from > entry.Date ? from : entry.Date;
            if (entry.EndDate.HasValue)
            {
                if (entry.EndDate.Value < start)
                {
                    return false;
                }

                if (to > entry.EndDate.Value)
                {
                    to = entry.EndDate.Value;
                }
            }

            for (DateOnly date = start; date <= to; date = date.AddDays(1))
            {
                if (OccursOn(entry, date))
                {
                    return true;
                }
            }

            return false;
        }

        public static string RepeatSummary(AlarmEvent entry)
        {
            StringBuilder summary = new();
            switch (entry.Repeat)
            {
                case RepeatMode.Once:
                    summary.Append("One time");
                    break;

                case RepeatMode.Weekly:
                {
                    int interval = Math.Max(1, entry.Interval);
                    if (entry.Days == WeekdayFlags.All)
                    {
                        summary.Append(interval == 1 ? "Every day" : $"Every {interval} weeks (all days)");
                    }
                    else if (entry.Days == (WeekdayFlags.Monday | WeekdayFlags.Tuesday |
                                            WeekdayFlags.Wednesday | WeekdayFlags.Thursday | WeekdayFlags.Friday) &&
                             interval == 1)
                    {
                        summary.Append("Weekdays");
                    }
                    else if (entry.Days == (WeekdayFlags.Saturday | WeekdayFlags.Sunday) && interval == 1)
                    {
                        summary.Append("Weekends");
                    }
                    else
                    {
                        string days = DaysSummary(entry.Days);
                        if (interval == 1)
                        {
                            summary.Append(days);
                        }
                        else
                        {
                            summary.Append($"Every {interval} weeks ({days})");
                        }
                    }

                    break;
                }

                case RepeatMode.Monthly:
                    summary.Append(Math.Max(1, entry.Interval) == 1
                        ? $"Monthly on day {entry.Date.Day}"
                        : $"Every {entry.Interval} months on day {entry.Date.Day}");
                    break;

                case RepeatMode.Yearly:
                    summary.Append(Math.Max(1, entry.Interval) == 1
                        ? $"Yearly on {entry.Date.ToString("MMM d", UsCulture)}"
                        : $"Every {entry.Interval} years on {entry.Date.ToString("MMM d", UsCulture)}");
                    break;
            }

            if (entry.Repeat != RepeatMode.Once && entry.EndDate.HasValue)
            {
                summary.Append($" until {entry.EndDate.Value.ToString("M/d/yyyy", UsCulture)}");
            }

            return summary.ToString();
        }

        public static string DaysSummary(WeekdayFlags days)
        {
            if (days == WeekdayFlags.None)
            {
                return "No days";
            }

            if (days == WeekdayFlags.All)
            {
                return "Every day";
            }

            var names = new List<string>();
            foreach (DayOfWeek day in new[]
                     {
                         DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
                         DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday
                     })
            {
                if ((days & FlagFor(day)) != 0)
                {
                    names.Add(day.ToString()[..3]);
                }
            }

            return string.Join(", ", names);
        }

        public static List<(AlarmEvent Entry, DateTime When)> BuildUpcoming(
            IReadOnlyList<AlarmEvent> entries, DateTime now, int maxCount = 21, int horizonDays = 3660)
        {
            var result = new List<(AlarmEvent, DateTime)>();
            if (entries.Count == 0)
            {
                return result;
            }

            DateOnly today = DateOnly.FromDateTime(now);
            DateOnly end = today.AddDays(horizonDays);

            for (DateOnly date = today; date <= end && result.Count < maxCount; date = date.AddDays(1))
            {
                var dayItems = new List<(AlarmEvent Entry, DateTime When)>();
                foreach (AlarmEvent entry in entries)
                {
                    if (!OccursOn(entry, date))
                    {
                        continue;
                    }

                    DateTime when = date.ToDateTime(entry.AllDay ? TimeOnly.MinValue : entry.Time);
                    if (date == today && !entry.AllDay && when <= now)
                    {
                        continue;
                    }

                    dayItems.Add((entry, when));
                }

                dayItems.Sort((left, right) =>
                {
                    int compare = left.When.CompareTo(right.When);
                    return compare != 0
                        ? compare
                        : string.Compare(left.Entry.DisplayTitle, right.Entry.DisplayTitle, StringComparison.OrdinalIgnoreCase);
                });

                foreach ((AlarmEvent Entry, DateTime When) item in dayItems)
                {
                    result.Add(item);
                    if (result.Count >= maxCount)
                    {
                        break;
                    }
                }
            }

            return result;
        }
    }
}

