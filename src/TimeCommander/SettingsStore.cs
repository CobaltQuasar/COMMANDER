using System;
using System.IO;
using System.Text.Json;

namespace TimeCommander
{
    public sealed class AppSettings
    {
        public string ThemeId { get; set; } = "bios";
        public bool StartWithWindows { get; set; }

        public int ToggleHotkeyModifiers { get; set; } = 0x0001; // MOD_ALT
        public int ToggleHotkeyKey { get; set; } = 0x54;         // VK_T
        public int TodayHotkeyModifiers { get; set; }
        public int TodayHotkeyKey { get; set; }

        public int SnoozeMinutes { get; set; } = 5;
        public bool Use24Hour { get; set; }
        public bool ShowSeconds { get; set; } = true;
        public bool ShowSecondHand { get; set; } = true;
        public string ClockView { get; set; } = "both";

        public int AlarmVolume { get; set; } = 100;
        public int AutoStopMinutes { get; set; } = 5;
    }

    public static class SettingsStore
    {
        private static readonly string FolderPath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TimeCommander");

        private static readonly string FilePath = Path.Combine(FolderPath, "settings.json");

        public static string DataFolder => FolderPath;

        public static AppSettings Load()
        {
            AppSettings settings = new();
            try
            {
                if (File.Exists(FilePath))
                {
                    string json = File.ReadAllText(FilePath);
                    AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json);
                    if (loaded != null)
                    {
                        settings = loaded;
                    }
                }
            }
            catch
            {
            }

            Normalize(settings);
            return settings;
        }

        public static void Save(AppSettings settings)
        {
            try
            {
                Normalize(settings);
                Directory.CreateDirectory(FolderPath);
                string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(FilePath, json);
            }
            catch
            {
            }
        }

        private static void Normalize(AppSettings settings)
        {
            settings.ThemeId = ThemePalette.Get(settings.ThemeId).Id;

            settings.SnoozeMinutes = settings.SnoozeMinutes is 5 or 10 or 15 or 30 ? settings.SnoozeMinutes : 5;
            settings.ClockView = settings.ClockView is "both" or "digital" or "analog" ? settings.ClockView : "both";
            settings.AlarmVolume = settings.AlarmVolume is 25 or 50 or 75 or 100 ? settings.AlarmVolume : 100;
            settings.AutoStopMinutes = settings.AutoStopMinutes is 0 or 1 or 2 or 5 ? settings.AutoStopMinutes : 5;

            settings.ToggleHotkeyModifiers &= 0x0007;
            settings.ToggleHotkeyKey = settings.ToggleHotkeyKey is >= 0 and <= 0xFE ? settings.ToggleHotkeyKey : 0;
            settings.TodayHotkeyModifiers &= 0x0007;
            settings.TodayHotkeyKey = settings.TodayHotkeyKey is >= 0 and <= 0xFE ? settings.TodayHotkeyKey : 0;
        }
    }
}
