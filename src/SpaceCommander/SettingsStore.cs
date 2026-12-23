using System;
using System.IO;
using System.Text.Json;

namespace SpaceCommander
{
    public sealed class AppSettings
    {
        public string ThemeId { get; set; } = "bios";
        public bool StartWithWindows { get; set; }
        public int ToggleHotkeyModifiers { get; set; } = 0x0001; // MOD_ALT
        public int ToggleHotkeyKey { get; set; } = 0x53;         // VK_S
        public bool ShowHiddenFiles { get; set; } = true;
        public bool RememberLastFolders { get; set; } = true;
        public string? LastLeftPath { get; set; }
        public string? LastRightPath { get; set; }
    }

    public static class SettingsStore
    {
        private static readonly string FolderPath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceCommander");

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
            settings.ToggleHotkeyModifiers &= 0x0007;
            settings.ToggleHotkeyKey = settings.ToggleHotkeyKey is >= 0 and <= 0xFE ? settings.ToggleHotkeyKey : 0;

            if (!string.IsNullOrWhiteSpace(settings.LastLeftPath))
            {
                try
                {
                    settings.LastLeftPath = Path.GetFullPath(settings.LastLeftPath);
                }
                catch
                {
                    settings.LastLeftPath = null;
                }
            }

            if (!string.IsNullOrWhiteSpace(settings.LastRightPath))
            {
                try
                {
                    settings.LastRightPath = Path.GetFullPath(settings.LastRightPath);
                }
                catch
                {
                    settings.LastRightPath = null;
                }
            }
        }
    }
}
