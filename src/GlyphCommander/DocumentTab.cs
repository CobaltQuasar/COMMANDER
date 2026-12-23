using System;
using System.IO;
using ICSharpCode.AvalonEdit.Document;

namespace GlyphCommander
{
    public enum TextEncodingKind
    {
        Utf8,
        Utf8Bom,
        Utf16Le,
        Utf16Be
    }

    public sealed class DocumentTab
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        public TextDocument Document { get; } = new TextDocument();

        public string? FilePath { get; set; }

        public string UntitledName { get; set; } = "Untitled";

        public bool IsModified { get; set; }

        public TextEncodingKind Encoding { get; set; } = TextEncodingKind.Utf8;

        public string LineEnding { get; set; } = "\r\n";

        public string LanguageSelection { get; set; } = "auto";

        public string SavedText { get; set; } = string.Empty;

        public DateTime LastWriteTimeUtc { get; set; }

        public bool IsRecovered { get; set; }

        public int CaretOffset { get; set; }

        public int SelectionStart { get; set; }

        public int SelectionLength { get; set; }

        public double VerticalOffset { get; set; }

        public double HorizontalOffset { get; set; }

        public int AddedLines { get; set; }

        public int RemovedLines { get; set; }

        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrEmpty(FilePath))
                {
                    return Path.GetFileName(FilePath) ?? "Untitled";
                }

                return UntitledName;
            }
        }

        public string TabTitle => IsModified ? DisplayName + " *" : DisplayName;

        public string StatusPath => FilePath ?? UntitledName;

        public string EffectiveLanguageId => LanguageService.ResolveLanguageId(FilePath, LanguageSelection);

        public bool HasExplicitLanguage =>
            !string.IsNullOrEmpty(LanguageSelection) &&
            !string.Equals(LanguageSelection, "auto", StringComparison.OrdinalIgnoreCase);

        public string EncodingDisplayName
        {
            get
            {
                switch (Encoding)
                {
                    case TextEncodingKind.Utf8Bom:
                        return "UTF-8 BOM";
                    case TextEncodingKind.Utf16Le:
                        return "UTF-16 LE";
                    case TextEncodingKind.Utf16Be:
                        return "UTF-16 BE";
                    default:
                        return "UTF-8";
                }
            }
        }

        public string EolDisplayName => LineEnding == "\n" ? "LF" : "CRLF";
    }
}
