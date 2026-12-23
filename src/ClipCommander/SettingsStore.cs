using System;
using System.IO;
using System.Text.Json;

namespace ClipCommander
{
    public sealed class AppSettings
    {
        public string ThemeId { get; set; } = "bios";
        public int ToggleHotkeyModifiers { get; set; } = 0x0001; // MOD_ALT
        public int ToggleHotkeyKey { get; set; } = 0x56;         // VK_V
        public bool StartWithWindows { get; set; }
        public bool ImageCapture { get; set; } = true;
        public int HistoryLimit { get; set; } = 200;
        public int ImageStorageMB { get; set; } = 50;
    }

    public static class SettingsStore
    {
        private static readonly string FolderPath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClipCommander");

        private static readonly string FilePath = Path.Combine(FolderPath, "settings.json");

        public static string DataFolder => FolderPath;

        public static string ImagesFolder => Path.Combine(FolderPath, "images");

        public static string HistoryFile => Path.Combine(FolderPath, "history.json");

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
                settings.ToggleHotkeyKey = 0x56;
            }

            settings.HistoryLimit = Math.Clamp(settings.HistoryLimit, 20, 1000);
            settings.ImageStorageMB = Math.Clamp(settings.ImageStorageMB, 5, 500);
        }
    }
}
