using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace GlyphCommander
{
    public sealed class RecoveryMeta
    {
        public Guid Id { get; set; }
        public string? FilePath { get; set; }
        public string UntitledName { get; set; } = "Untitled";
        public TextEncodingKind Encoding { get; set; } = TextEncodingKind.Utf8;
        public string LineEnding { get; set; } = "\r\n";
        public string LanguageSelection { get; set; } = "auto";
        public DateTime SavedAtUtc { get; set; }
    }

    public static class RecoveryService
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        public static string RecoveryDirectory
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(appData, "GlyphCommander", "recovery");
            }
        }

        private static string MetaPath(Guid id) => Path.Combine(RecoveryDirectory, id.ToString("N") + ".json");
        private static string SnapPath(Guid id) => Path.Combine(RecoveryDirectory, id.ToString("N") + ".snap");
        private static string BasePath(Guid id) => Path.Combine(RecoveryDirectory, id.ToString("N") + ".base");

        public static void SaveSnapshot(DocumentTab tab)
        {
            if (!tab.IsModified)
            {
                DeleteSnapshot(tab.Id);
                return;
            }

            try
            {
                Directory.CreateDirectory(RecoveryDirectory);
                string snapTemp = SnapPath(tab.Id) + ".tmp";
                string baseTemp = BasePath(tab.Id) + ".tmp";
                string metaTemp = MetaPath(tab.Id) + ".tmp";

                File.WriteAllText(snapTemp, tab.Document.Text, Utf8NoBom);
                File.WriteAllText(baseTemp, tab.SavedText ?? string.Empty, Utf8NoBom);

                var meta = new RecoveryMeta
                {
                    Id = tab.Id,
                    FilePath = tab.FilePath,
                    UntitledName = tab.UntitledName,
                    Encoding = tab.Encoding,
                    LineEnding = tab.LineEnding,
                    LanguageSelection = tab.LanguageSelection,
                    SavedAtUtc = DateTime.UtcNow
                };

                File.WriteAllText(metaTemp, JsonSerializer.Serialize(meta, JsonOptions), Utf8NoBom);

                File.Move(snapTemp, SnapPath(tab.Id), true);
                File.Move(baseTemp, BasePath(tab.Id), true);
                File.Move(metaTemp, MetaPath(tab.Id), true);
            }
            catch
            {
            }
        }

        public static void DeleteSnapshot(Guid id)
        {
            try
            {
                foreach (string path in new[] { MetaPath(id), SnapPath(id), BasePath(id) })
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
            }
            catch
            {
            }
        }

        public static List<DocumentTab> LoadRecoveredTabs()
        {
            var result = new List<DocumentTab>();
            try
            {
                if (!Directory.Exists(RecoveryDirectory))
                {
                    return result;
                }

                string[] metaFiles = Directory.GetFiles(RecoveryDirectory, "*.json");
                Array.Sort(metaFiles, (a, b) =>
                    File.GetLastWriteTimeUtc(a).CompareTo(File.GetLastWriteTimeUtc(b)));

                foreach (string metaFile in metaFiles)
                {
                    try
                    {
                        RecoveryMeta? meta = JsonSerializer.Deserialize<RecoveryMeta>(File.ReadAllText(metaFile, Utf8NoBom));
                        if (meta == null)
                        {
                            continue;
                        }

                        Guid id = meta.Id == Guid.Empty ? Guid.Parse(Path.GetFileNameWithoutExtension(metaFile)) : meta.Id;
                        string snapPath = SnapPath(id);
                        if (!File.Exists(snapPath))
                        {
                            continue;
                        }

                        var tab = new DocumentTab
                        {
                            Id = id,
                            FilePath = meta.FilePath,
                            UntitledName = string.IsNullOrWhiteSpace(meta.UntitledName) ? "Untitled" : meta.UntitledName,
                            Encoding = meta.Encoding,
                            LineEnding = meta.LineEnding == "\n" ? "\n" : "\r\n",
                            LanguageSelection = string.IsNullOrWhiteSpace(meta.LanguageSelection) ? "auto" : meta.LanguageSelection
                        };

                        tab.Document.Text = File.ReadAllText(snapPath, Utf8NoBom);
                        string basePath = BasePath(id);
                        tab.SavedText = File.Exists(basePath) ? File.ReadAllText(basePath, Utf8NoBom) : string.Empty;
                        tab.IsRecovered = true;
                        tab.IsModified = true;

                        if (!string.IsNullOrEmpty(tab.FilePath) && File.Exists(tab.FilePath))
                        {
                            try
                            {
                                tab.LastWriteTimeUtc = File.GetLastWriteTimeUtc(tab.FilePath);
                            }
                            catch
                            {
                            }
                        }

                        result.Add(tab);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            return result;
        }

        public static List<DocumentTab> LoadRecoveredTabsForId(Guid id)
        {
            var list = new List<DocumentTab>();
            try
            {
                string metaFile = MetaPath(id);
                if (!File.Exists(metaFile) || !File.Exists(SnapPath(id)))
                {
                    return list;
                }

                RecoveryMeta? meta = JsonSerializer.Deserialize<RecoveryMeta>(File.ReadAllText(metaFile, Utf8NoBom));
                if (meta == null)
                {
                    return list;
                }

                var tab = new DocumentTab
                {
                    Id = id,
                    FilePath = meta.FilePath,
                    UntitledName = string.IsNullOrWhiteSpace(meta.UntitledName) ? "Untitled" : meta.UntitledName,
                    Encoding = meta.Encoding,
                    LineEnding = meta.LineEnding == "\n" ? "\n" : "\r\n",
                    LanguageSelection = string.IsNullOrWhiteSpace(meta.LanguageSelection) ? "auto" : meta.LanguageSelection
                };

                tab.Document.Text = File.ReadAllText(SnapPath(id), Utf8NoBom);
                string basePath = BasePath(id);
                tab.SavedText = File.Exists(basePath) ? File.ReadAllText(basePath, Utf8NoBom) : string.Empty;
                tab.IsRecovered = true;
                tab.IsModified = true;
                list.Add(tab);
            }
            catch
            {
            }

            return list;
        }
    }
}
