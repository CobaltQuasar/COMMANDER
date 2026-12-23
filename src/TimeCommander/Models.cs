using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace TimeCommander
{
    [Flags]
    public enum WeekdayFlags
    {
        None = 0,
        Sunday = 1,
        Monday = 2,
        Tuesday = 4,
        Wednesday = 8,
        Thursday = 16,
        Friday = 32,
        Saturday = 64,
        All = Sunday | Monday | Tuesday | Wednesday | Thursday | Friday | Saturday
    }

    public enum RepeatMode
    {
        Once,
        Weekly,
        Monthly,
        Yearly
    }

    public sealed class AlarmEvent
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.Today);
        public TimeOnly Time { get; set; } = new(9, 0);
        public bool AllDay { get; set; }
        public EventCategory Category { get; set; } = EventCategory.General;
        public RepeatMode Repeat { get; set; } = RepeatMode.Once;
        public WeekdayFlags Days { get; set; } = WeekdayFlags.None;
        public int Interval { get; set; } = 1;
        public DateOnly? EndDate { get; set; }
        public bool Ring { get; set; }
        public string SoundId { get; set; } = SoundCatalog.DefaultId;
        public string? CustomSoundPath { get; set; }
        public DateOnly? LastFiredDate { get; set; }

        [JsonIgnore]
        public bool IsRecurring => Repeat != RepeatMode.Once;

        [JsonIgnore]
        public string DisplayTime => AllDay ? "All day" : Time.ToString("h:mm tt", CultureInfo.GetCultureInfo("en-US"));

        [JsonIgnore]
        public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "(untitled)" : Title;

        [JsonIgnore]
        public string StatusText => AllDay ? "EVENT" : (Ring ? "ON" : "MUTED");

        [JsonIgnore]
        public string CategoryName => Category.ToString();

        [JsonIgnore]
        public string ScheduleSummary => AlarmSchedule.RepeatSummary(this);
    }

    public sealed class SnoozeRecord
    {
        public DateTime Due { get; set; }
        public string Label { get; set; } = "Alarm";
        public string Detail { get; set; } = "";
        public string SoundId { get; set; } = SoundCatalog.DefaultId;
        public string? CustomSoundPath { get; set; }
        public AlarmKind Kind { get; set; } = AlarmKind.Snooze;

        public AlarmNotification ToNotification()
        {
            return new AlarmNotification
            {
                Label = Label,
                Detail = Detail,
                SoundId = SoundId,
                CustomSoundPath = CustomSoundPath,
                Kind = Kind
            };
        }
    }

    public sealed class AppData
    {
        public int SchemaVersion { get; set; } = 3;
        public List<AlarmEvent> AlarmEvents { get; set; } = new();
        public List<SnoozeRecord> Snoozes { get; set; } = new();
    }

    public sealed class DayCell
    {
        public DayCell(DateOnly date, bool isCurrentMonth, bool isToday, int eventCount, Brush eventBrush)
        {
            Date = date;
            IsCurrentMonth = isCurrentMonth;
            IsToday = isToday;
            EventCount = eventCount;
            EventBrush = eventBrush;
        }

        public DateOnly Date { get; }
        public int DayNumber => Date.Day;
        public bool IsCurrentMonth { get; }
        public bool IsToday { get; }
        public int EventCount { get; }
        public Brush EventBrush { get; }
        public bool HasEvents => EventCount > 0;
        public string RomanCount => RomanNumerals.ToRoman(EventCount);
    }

    public enum AlarmKind
    {
        Alarm,
        Event,
        Snooze
    }

    public enum AlarmAction
    {
        Dismiss,
        Snooze
    }

    public sealed class AlarmNotification
    {
        public required string Label { get; init; }
        public required string Detail { get; init; }
        public required string SoundId { get; init; }
        public string? CustomSoundPath { get; init; }
        public AlarmKind Kind { get; init; }
    }

    public sealed class SoundSelection
    {
        public required string SoundId { get; init; }
        public string? CustomSoundPath { get; init; }
    }

    public sealed class UpcomingOccurrence
    {
        public Guid EventId { get; init; }
        public string WhenText { get; init; } = "";
        public string Title { get; init; } = "";
        public string MetaText { get; init; } = "";
        public string MuteText { get; init; } = "MUTE";
        public Brush CategoryBrush { get; init; } = Brushes.Transparent;
        public bool IsMuted { get; init; }
        public bool CanMute { get; init; } = true;
    }
}
