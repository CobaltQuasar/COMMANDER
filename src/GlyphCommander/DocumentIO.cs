using System;
using System.IO;
using System.Text;

namespace GlyphCommander
{
    public sealed class DocumentLoadResult
    {
        public bool Success { get; init; }
        public string? Error { get; init; }
        public string Text { get; init; } = string.Empty;
        public TextEncodingKind Encoding { get; init; } = TextEncodingKind.Utf8;
        public string LineEnding { get; init; } = "\r\n";
        public DateTime LastWriteTimeUtc { get; init; }
        public bool LargeFile { get; init; }
    }

    public static class DocumentIO
    {
        public const long MaxFileSizeBytes = 10L * 1024 * 1024;

        public static DocumentLoadResult Load(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return new DocumentLoadResult { Success = false, Error = "No file path was provided." };
                }

                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    return new DocumentLoadResult { Success = false, Error = "File not found:\n" + path };
                }

                if (info.Length > MaxFileSizeBytes)
                {
                    return new DocumentLoadResult
                    {
                        Success = false,
                        Error = string.Format(
                            "File is too large to open ({0:N1} MB).\nThe maximum supported size is 10 MB.",
                            info.Length / (1024.0 * 1024.0))
                    };
                }

                byte[] bytes = File.ReadAllBytes(path);
                TextEncodingKind encoding = TextEncodingKind.Utf8;
                int offset = 0;
                bool hasBom = false;

                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                {
                    encoding = TextEncodingKind.Utf8Bom;
                    offset = 3;
                    hasBom = true;
                }
                else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                {
                    encoding = TextEncodingKind.Utf16Le;
                    offset = 2;
                    hasBom = true;
                }
                else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                {
                    encoding = TextEncodingKind.Utf16Be;
                    offset = 2;
                    hasBom = true;
                }

                if (!hasBom)
                {
                    for (int i = 0; i < bytes.Length; i++)
                    {
                        if (bytes[i] == 0)
                        {
                            return new DocumentLoadResult
                            {
                                Success = false,
                                Error = "This looks like a binary file and cannot be opened as text."
                            };
                        }
                    }
                }

                string text;
                switch (encoding)
                {
                    case TextEncodingKind.Utf8Bom:
                        text = new UTF8Encoding(false, false).GetString(bytes, offset, bytes.Length - offset);
                        break;
                    case TextEncodingKind.Utf16Le:
                        text = new UnicodeEncoding(false, false, false).GetString(bytes, offset, bytes.Length - offset);
                        break;
                    case TextEncodingKind.Utf16Be:
                        text = new UnicodeEncoding(true, false, false).GetString(bytes, offset, bytes.Length - offset);
                        break;
                    default:
                        text = new UTF8Encoding(false, false).GetString(bytes, 0, bytes.Length);
                        break;
                }

                return new DocumentLoadResult
                {
                    Success = true,
                    Text = text,
                    Encoding = encoding,
                    LineEnding = DetectLineEnding(text),
                    LastWriteTimeUtc = info.LastWriteTimeUtc,
                    LargeFile = info.Length > LanguageService.MaxHighlightLength
                };
            }
            catch (Exception ex)
            {
                return new DocumentLoadResult
                {
                    Success = false,
                    Error = "Could not open file:\n" + ex.Message
                };
            }
        }

        public static string DetectLineEnding(string text)
        {
            int crlf = 0;
            int lf = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    if (i > 0 && text[i - 1] == '\r')
                    {
                        crlf++;
                    }
                    else
                    {
                        lf++;
                    }
                }
            }

            if (crlf == 0 && lf == 0)
            {
                return "\r\n";
            }

            return crlf >= lf ? "\r\n" : "\n";
        }

        public static void Save(string path, string text, TextEncodingKind encoding)
        {
            string fullPath = Path.GetFullPath(path);
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            Encoding encoder;
            switch (encoding)
            {
                case TextEncodingKind.Utf8Bom:
                    encoder = new UTF8Encoding(true);
                    break;
                case TextEncodingKind.Utf16Le:
                    encoder = new UnicodeEncoding(false, true);
                    break;
                case TextEncodingKind.Utf16Be:
                    encoder = new UnicodeEncoding(true, true);
                    break;
                default:
                    encoder = new UTF8Encoding(false);
                    break;
            }

            string tempPath = fullPath + ".~gc-" + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tempPath, text, encoder);
                File.Move(tempPath, fullPath, true);
            }
            catch
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                }

                throw;
            }
        }
    }
}
