using System;
using System.IO;
using System.Text.Json;

namespace KryptCommander
{
    public sealed class AppSettings
    {
        public string ThemeId { get; set; } = "bios";
        public int ToggleHotkeyModifiers { get; set; } = 0x0001; // MOD_ALT
        public int ToggleHotkeyKey { get; set; } = 0x58;         // VK_X
        public bool StartWithWindows { get; set; }
        public int GracePeriodSeconds { get; set; } = 12;
    }

    public static class SettingsStore
    {
        public static readonly int[] GraceChoices =
        {
            2, 4, 6, 10, 12, 18, 21, 24, 30, 36, 42,
            120, 240, 360, 720
        };

        private static readonly string FolderPath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KryptCommander");

        private static readonly string FilePath = Path.Combine(FolderPath, "settings.json");

        public static string DataFolder => FolderPath;

        public static AppSettings Load()
        {
            AppSettings settings = new AppSettings();
            try
            {
                if (File.Exists(FilePath))
                {
                    AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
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
                File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
            }
        }

        private static void Normalize(AppSettings settings)
        {
            settings.ThemeId = ThemePalette.Get(settings.ThemeId).Id;
            settings.ToggleHotkeyModifiers &= 0x0005; // Alt and Shift only
            if (settings.ToggleHotkeyKey is < 1 or > 0xFE || settings.ToggleHotkeyModifiers == 0)
            {
                settings.ToggleHotkeyModifiers = 0x0001;
                settings.ToggleHotkeyKey = 0x58;
            }

            if (Array.IndexOf(GraceChoices, settings.GracePeriodSeconds) < 0)
            {
                settings.GracePeriodSeconds = 12;
            }
        }

        public static string FormatGrace(int seconds)
        {
            if (seconds >= 60 && seconds % 60 == 0)
            {
                return (seconds / 60) + " min";
            }

            return seconds + "s";
        }
    }
}
