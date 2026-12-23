using System;
using System.Globalization;

namespace TimeCommander
{
    public static class DateTimeParsing
    {
        public static readonly CultureInfo UsCulture = CultureInfo.GetCultureInfo("en-US");

        private static readonly string[] DateFormats = { "M/d/yyyy", "MM/dd/yyyy", "yyyy-MM-dd" };
        private static readonly string[] TimeFormats = { "h:mm tt", "h:mmtt", "hh:mm tt", "H:mm", "HH:mm" };

        public static bool TryParseDate(string text, out DateOnly date)
        {
            return DateOnly.TryParseExact(text.Trim(), DateFormats, UsCulture, DateTimeStyles.None, out date);
        }

        public static bool TryParseTime(string text, out TimeOnly time)
        {
            return TimeOnly.TryParseExact(text.Trim(), TimeFormats, UsCulture, DateTimeStyles.None, out time);
        }

        public static string FormatDate(DateOnly date) => date.ToString("MM/dd/yyyy", UsCulture);

        public static string FormatTime(TimeOnly time) => time.ToString("h:mm tt", UsCulture);
    }
}
