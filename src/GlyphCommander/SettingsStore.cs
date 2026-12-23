using System;
using System.IO;
using System.Text.Json;

namespace GlyphCommander
{
    public sealed class AppSettings
    {
        public string ThemeId { get; set; } = "bios";
        public int OpacityStep { get; set; } = 4; // 80% default
        public int ToggleHotkeyModifiers { get; set; } = 0x0001; // MOD_ALT
        public int ToggleHotkeyKey { get; set; } = 0x47;         // VK_G
        public bool StartWithWindows { get; set; }
        public bool SyntaxHighlighting { get; set; } = true;
        public int FontSize { get; set; } = 14;
    }

    public static class SettingsStore
    {
        private static readonly string FolderPath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlyphCommander");

        private static readonly string FilePath = Path.Combine(FolderPath, "settings.json");

        public static string DataFolder => FolderPath;

        public static string SettingsFilePath => FilePath;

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
            settings.OpacityStep = Math.Clamp(settings.OpacityStep, 0, 5);
            settings.ToggleHotkeyModifiers &= 0x0005; // Alt and Shift only
            if (settings.ToggleHotkeyKey is < 1 or > 0xFE || settings.ToggleHotkeyModifiers == 0)
            {
                settings.ToggleHotkeyModifiers = 0x0001;
                settings.ToggleHotkeyKey = 0x47;
            }

            int[] fontSizes = { 12, 14, 16, 18, 20, 24 };
            if (Array.IndexOf(fontSizes, settings.FontSize) < 0)
            {
                settings.FontSize = 14;
            }
        }
    }
}
