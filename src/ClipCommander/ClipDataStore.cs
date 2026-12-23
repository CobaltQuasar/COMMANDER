using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ClipCommander
{
    public sealed class ClipEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Kind { get; set; } = "text"; // "text" or "image"
        public string Text { get; set; } = string.Empty;
        public string ImageFile { get; set; } = string.Empty;
        public int ImageWidth { get; set; }
        public int ImageHeight { get; set; }
        public int ImageBytes { get; set; }
        public DateTime CopiedUtc { get; set; } = DateTime.UtcNow;
        public bool Pinned { get; set; }
    }

    public sealed class ClipDataStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { WriteIndented = true };

        public List<ClipEntry> Entries { get; } = new List<ClipEntry>();

        public void Load()
        {
            Entries.Clear();
            try
            {
                if (!File.Exists(SettingsStore.HistoryFile))
                {
                    return;
                }

                List<ClipEntry>? loaded = JsonSerializer.Deserialize<List<ClipEntry>>(File.ReadAllText(SettingsStore.HistoryFile));
                if (loaded == null)
                {
                    return;
                }

                foreach (ClipEntry entry in loaded)
                {
                    if (entry == null)
                    {
                        continue;
                    }

                    if (entry.Kind == "text")
                    {
                        if (string.IsNullOrEmpty(entry.Text))
                        {
                            continue;
                        }

                        entry.ImageFile = string.Empty;
                    }
                    else if (entry.Kind == "image")
                    {
                        if (string.IsNullOrEmpty(entry.ImageFile) || !File.Exists(GetImagePath(entry.ImageFile)))
                        {
                            continue;
                        }

                        entry.Text = string.Empty;
                    }
                    else
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(entry.Id))
                    {
                        entry.Id = Guid.NewGuid().ToString("N");
                    }

                    if (entry.CopiedUtc == default)
                    {
                        entry.CopiedUtc = DateTime.UtcNow;
                    }

                    Entries.Add(entry);
                }
            }
            catch
            {
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(SettingsStore.DataFolder);
                File.WriteAllText(SettingsStore.HistoryFile, JsonSerializer.Serialize(Entries, JsonOptions));
            }
            catch
            {
            }
        }

        public static string GetImagePath(string fileName) => Path.Combine(SettingsStore.ImagesFolder, fileName);

        public void Prune(int historyLimit, int imageStorageMb)
        {
            // Keep pinned entries; drop oldest unpinned entries beyond the count limit.
            while (Entries.Count > historyLimit)
            {
                int index = FindOldestUnpinnedIndex(onlyImages: false);
                if (index < 0)
                {
                    break;
                }

                RemoveEntryAt(index);
            }

            long capBytes = (long)imageStorageMb * 1024L * 1024L;
            long total = 0;
            foreach (ClipEntry entry in Entries)
            {
                if (entry.Kind == "image")
                {
                    total += Math.Max(0, entry.ImageBytes);
                }
            }

            while (total > capBytes)
            {
                int index = FindOldestUnpinnedIndex(onlyImages: true);
                if (index < 0)
                {
                    break;
                }

                total -= Math.Max(0, Entries[index].ImageBytes);
                RemoveEntryAt(index);
            }
        }

        private int FindOldestUnpinnedIndex(bool onlyImages)
        {
            int oldestIndex = -1;
            DateTime oldest = DateTime.MaxValue;
            for (int i = 0; i < Entries.Count; i++)
            {
                ClipEntry entry = Entries[i];
                if (entry.Pinned)
                {
                    continue;
                }

                if (onlyImages && entry.Kind != "image")
                {
                    continue;
                }

                if (entry.CopiedUtc < oldest)
                {
                    oldest = entry.CopiedUtc;
                    oldestIndex = i;
                }
            }

            return oldestIndex;
        }

        public void RemoveEntryAt(int index)
        {
            if (index < 0 || index >= Entries.Count)
            {
                return;
            }

            ClipEntry entry = Entries[index];
            Entries.RemoveAt(index);
            if (entry.Kind == "image" && !string.IsNullOrEmpty(entry.ImageFile))
            {
                DeleteImageFileIfUnused(entry.ImageFile);
            }
        }

        private void DeleteImageFileIfUnused(string imageFile)
        {
            foreach (ClipEntry entry in Entries)
            {
                if (entry.Kind == "image" && string.Equals(entry.ImageFile, imageFile, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            try
            {
                string path = GetImagePath(imageFile);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }

        public void ClearAll()
        {
            Entries.Clear();
            try
            {
                if (Directory.Exists(SettingsStore.ImagesFolder))
                {
                    foreach (string file in Directory.GetFiles(SettingsStore.ImagesFolder))
                    {
                        try
                        {
                            File.Delete(file);
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }

            Save();
        }
    }
}
