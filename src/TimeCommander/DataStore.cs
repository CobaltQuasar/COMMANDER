using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TimeCommander
{
    public static class DataStore
    {
        private static readonly string FilePath = Path.Combine(SettingsStore.DataFolder, "data.json");

        public static string DataFilePath => FilePath;

        public static AppData Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    string json = File.ReadAllText(FilePath);
                    AppData? data = ParseData(json, out bool migrated);
                    if (data != null)
                    {
                        if (migrated)
                        {
                            Save(data);
                        }

                        return data;
                    }
                }
            }
            catch
            {
            }

            return new AppData();
        }

        public static void Save(AppData data)
        {
            try
            {
                Directory.CreateDirectory(SettingsStore.DataFolder);
                string json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
                string tempPath = FilePath + ".tmp";
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, FilePath, true);
            }
            catch
            {
            }
        }

        public static bool ExportBackup(string path)
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    return false;
                }

                File.Copy(FilePath, path, true);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static AppData? ImportBackup(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                return ParseData(File.ReadAllText(path), out _);
            }
            catch
            {
                return null;
            }
        }

        private static AppData? ParseData(string json, out bool migrated)
        {
            migrated = false;
            int version = 1;
            using (JsonDocument document = JsonDocument.Parse(json))
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return null;
                }

                if (document.RootElement.TryGetProperty("SchemaVersion", out JsonElement versionElement) &&
                    versionElement.TryGetInt32(out int parsedVersion))
                {
                    version = parsedVersion;
                }
            }

            if (version >= 3)
            {
                AppData? data = JsonSerializer.Deserialize<AppData>(json);
                if (data == null)
                {
                    return null;
                }

                data.SchemaVersion = 3;
                data.AlarmEvents ??= new();
                data.Snoozes ??= new();
                foreach (AlarmEvent item in data.AlarmEvents)
                {
                    if (string.IsNullOrWhiteSpace(item.SoundId))
                    {
                        item.SoundId = SoundCatalog.DefaultId;
                    }

                    item.Interval = Math.Max(1, item.Interval);
                }

                return data;
            }

            LegacyData? legacy = JsonSerializer.Deserialize<LegacyData>(json);
            if (legacy == null)
            {
                return null;
            }

            migrated = true;
            return MigrateLegacy(legacy);
        }

        private static AppData MigrateLegacy(LegacyData legacy)
        {
            var data = new AppData { SchemaVersion = 3 };
            DateOnly today = DateOnly.FromDateTime(DateTime.Today);

            if (legacy.Events != null)
            {
                foreach (LegacyEvent old in legacy.Events)
                {
                    data.AlarmEvents.Add(new AlarmEvent
                    {
                        Id = old.Id == Guid.Empty ? Guid.NewGuid() : old.Id,
                        Title = old.Title ?? "",
                        Description = old.Description ?? "",
                        Date = old.Date,
                        Time = old.Time,
                        AllDay = false,
                        Category = EventCategory.General,
                        Repeat = RepeatMode.Once,
                        Interval = 1,
                        Days = WeekdayFlags.None,
                        EndDate = null,
                        Ring = old.AlarmEnabled,
                        SoundId = MapLegacySound(old.SoundId, old.CustomSoundPath),
                        CustomSoundPath = old.CustomSoundPath,
                        LastFiredDate = old.AlarmTriggered ? old.Date : null
                    });
                }
            }

            if (legacy.DailyAlarms != null)
            {
                foreach (LegacyDailyAlarm old in legacy.DailyAlarms)
                {
                    data.AlarmEvents.Add(new AlarmEvent
                    {
                        Id = old.Id == Guid.Empty ? Guid.NewGuid() : old.Id,
                        Title = string.IsNullOrWhiteSpace(old.Label) ? "Alarm" : old.Label,
                        Description = "",
                        Date = today,
                        Time = old.Time,
                        AllDay = false,
                        Category = EventCategory.General,
                        Repeat = RepeatMode.Weekly,
                        Interval = 1,
                        Days = WeekdayFlags.All,
                        EndDate = null,
                        Ring = old.Enabled,
                        SoundId = MapLegacySound(old.SoundId, old.CustomSoundPath),
                        CustomSoundPath = old.CustomSoundPath,
                        LastFiredDate = old.LastFiredDate
                    });
                }
            }

            return data;
        }

        private static string MapLegacySound(string? soundId, string? customSoundPath)
        {
            if (!string.IsNullOrWhiteSpace(customSoundPath))
            {
                return SoundCatalog.CustomId;
            }

            if (string.IsNullOrWhiteSpace(soundId) ||
                soundId == "exclamation" ||
                soundId == SoundCatalog.CustomId)
            {
                return SoundCatalog.DefaultId;
            }

            return soundId;
        }

        private sealed class LegacyData
        {
            public int SchemaVersion { get; set; }
            public List<LegacyEvent>? Events { get; set; }
            public List<LegacyDailyAlarm>? DailyAlarms { get; set; }
        }

        private sealed class LegacyEvent
        {
            public Guid Id { get; set; }
            public string? Title { get; set; }
            public string? Description { get; set; }
            public DateOnly Date { get; set; }
            public TimeOnly Time { get; set; }
            public bool AlarmEnabled { get; set; }
            public string? SoundId { get; set; }
            public string? CustomSoundPath { get; set; }
            public bool AlarmTriggered { get; set; }
        }

        private sealed class LegacyDailyAlarm
        {
            public Guid Id { get; set; }
            public string? Label { get; set; }
            public TimeOnly Time { get; set; }
            public bool Enabled { get; set; }
            public string? SoundId { get; set; }
            public string? CustomSoundPath { get; set; }
            public DateOnly? LastFiredDate { get; set; }
        }
    }
}
