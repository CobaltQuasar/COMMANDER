using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace CalcCommander
{
    public sealed class TapeEntry
    {
        public string Expression { get; set; } = string.Empty;
        public string Result { get; set; } = string.Empty;
    }

    public sealed class AppSettings
    {
        public string ThemeId { get; set; } = "bios";
        public int ToggleHotkeyModifiers { get; set; } = 0x0001; // MOD_ALT
        public int ToggleHotkeyKey { get; set; } = 0x43;         // VK_C
        public bool StartWithWindows { get; set; }
        public bool PersistTape { get; set; } = true;
        public List<TapeEntry> Tape { get; set; } = new List<TapeEntry>();
    }

    public static class SettingsStore
    {
        private static readonly string FolderPath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CalcCommander");

        private static readonly string FilePath = Path.Combine(FolderPath, "settings.json");

        private static readonly string TapePath = Path.Combine(FolderPath, "tape.json");

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { WriteIndented = true };

        public const int MaxTapeEntries = 50;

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
                File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
            }
            catch
            {
            }
        }

        public static List<TapeEntry> LoadTape()
        {
            try
            {
                if (File.Exists(TapePath))
                {
                    List<TapeEntry>? entries = JsonSerializer.Deserialize<List<TapeEntry>>(File.ReadAllText(TapePath));
                    if (entries != null)
                    {
                        return entries.FindAll(e => e != null && !string.IsNullOrWhiteSpace(e.Expression));
                    }
                }
            }
            catch
            {
            }

            return new List<TapeEntry>();
        }

        public static void SaveTape(List<TapeEntry> entries)
        {
            try
            {
                Directory.CreateDirectory(FolderPath);
                File.WriteAllText(TapePath, JsonSerializer.Serialize(entries, JsonOptions));
            }
            catch
            {
            }
        }

        public static void DeleteTapeFile()
        {
            try
            {
                if (File.Exists(TapePath))
                {
                    File.Delete(TapePath);
                }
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
                settings.ToggleHotkeyKey = 0x43;
            }

            settings.Tape ??= new List<TapeEntry>();
        }
    }
}
