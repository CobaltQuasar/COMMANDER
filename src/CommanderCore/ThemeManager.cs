using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace CommanderCore
{
    public static class ThemeManager
    {
        public static readonly byte[] OpacitySteps = { 0, 51, 102, 153, 204, 255 };

        private static readonly Dictionary<string, Brush> Brushes = new(StringComparer.Ordinal);

        public static ThemePalette Current { get; private set; } = ThemePalette.Get("bios");

        public static int OpacityStep { get; private set; } = 5;

        public static event EventHandler? Changed;

        public static Brush WindowBackground => Get("WindowBackgroundBrush");
        public static Brush OpaqueWindowBackground => Get("OpaqueWindowBackgroundBrush");
        public static Brush HeaderBackground => Get("HeaderBackgroundBrush");
        public static Brush TileFill => Get("TileFillBrush");
        public static Brush TileHover => Get("TileHoverFillBrush");
        public static Brush TextPrimary => Get("TextPrimaryBrush");
        public static Brush TextSecondary => Get("TextSecondaryBrush");
        public static Brush Accent => Get("AccentBrush");
        public static Brush HeaderButton => Get("HeaderButtonBrush");
        public static Brush HeaderButtonBorder => Get("HeaderButtonBorderBrush");
        public static Brush HeaderButtonHover => Get("HeaderButtonHoverBrush");
        public static Brush Status => Get("StatusBrush");
        public static Brush SelectionText => Get("SelectionTextBrush");
        public static Brush DirectoryText => Get("DirectoryTextBrush");
        public static Brush ExecutableText => Get("ExecutableTextBrush");
        public static Brush ArchiveText => Get("ArchiveTextBrush");
        public static Brush FileText => Get("FileTextBrush");
        public static Brush InactiveCursor => Get("InactiveCursorBrush");
        public static Brush SubtleBorder => Get("SubtleBorderBrush");
        public static Brush Overlay => Get("OverlayBrush");
        public static Brush Error => Get("ErrorBrush");
        public static Brush ErrorHeader => Get("ErrorHeaderBrush");
        public static Brush Transparent => Get("TransparentBrush");
        public static Brush SyntaxKeyword => Get("SyntaxKeywordBrush");
        public static Brush SyntaxType => Get("SyntaxTypeBrush");
        public static Brush SyntaxString => Get("SyntaxStringBrush");
        public static Brush SyntaxComment => Get("SyntaxCommentBrush");
        public static Brush SyntaxNumber => Get("SyntaxNumberBrush");
        public static Brush SyntaxMethod => Get("SyntaxMethodBrush");
        public static Brush SyntaxPreprocessor => Get("SyntaxPreprocessorBrush");
        public static Brush SyntaxTag => Get("SyntaxTagBrush");
        public static Brush SyntaxOperator => Get("SyntaxOperatorBrush");
        public static Brush DiffAdded => Get("DiffAddedBrush");
        public static Brush DiffRemoved => Get("DiffRemovedBrush");
        public static Brush CurrentLine => Get("CurrentLineBrush");
        public static Brush CategoryPersonal => Get("CategoryPersonalBrush");
        public static Brush CategoryHealth => Get("CategoryHealthBrush");
        public static Brush CategorySocial => Get("CategorySocialBrush");

        public static Brush GetCategoryBrush(EventCategory category)
        {
            return category switch
            {
                EventCategory.Work => Accent,
                EventCategory.Personal => CategoryPersonal,
                EventCategory.Health => CategoryHealth,
                EventCategory.Social => CategorySocial,
                _ => Status
            };
        }

        public static Brush GetSyntaxBrush(string? name)
        {
            string lower = (name ?? "").ToLowerInvariant();
            if (lower.Contains("comment"))
            {
                return SyntaxComment;
            }

            if (lower.Contains("string") || lower.Contains("char"))
            {
                return SyntaxString;
            }

            if (lower.Contains("preprocess"))
            {
                return SyntaxPreprocessor;
            }

            if (lower.Contains("number") || lower.Contains("digit") || lower.Contains("literal") ||
                lower.Contains("bool") || lower.Contains("null") || lower.Contains("truefalse"))
            {
                return SyntaxNumber;
            }

            if (lower.Contains("method") || lower.Contains("command") || lower.Contains("function"))
            {
                return SyntaxMethod;
            }

            if (lower.Contains("tag") || lower.Contains("entity") || lower.Contains("attribute") ||
                lower.Contains("selector") || lower.Contains("field") || lower.Contains("property"))
            {
                return SyntaxTag;
            }

            if (lower.Contains("type") || lower.Contains("valuetype") || lower.Contains("referencetype") ||
                lower.Contains("void"))
            {
                return SyntaxType;
            }

            if (lower.Contains("keyword") || lower.Contains("modifier") || lower.Contains("visibility") ||
                lower.Contains("statement") || lower.Contains("access") || lower.Contains("namespace") ||
                lower.Contains("loop") || lower.Contains("jump") || lower.Contains("goto") ||
                lower.Contains("exception") || lower.Contains("context") || lower.Contains("operator") ||
                lower.Contains("selection") || lower.Contains("iteration") || lower.Contains("control"))
            {
                return SyntaxKeyword;
            }

            if (lower.Contains("punctuation") || lower.Contains("operator") || lower.Contains("assignment") ||
                lower.Contains("colon") || lower.Contains("brace") || lower.Contains("slash"))
            {
                return SyntaxOperator;
            }

            if (lower.Contains("heading") || lower.Contains("emphasis") || lower.Contains("link") ||
                lower.Contains("image") || lower.Contains("code") || lower.Contains("blockquote"))
            {
                return SyntaxKeyword;
            }

            return TextPrimary;
        }

        public static string OpacityLabel =>
            $"{OpacityStep * 20}% ({OpacitySteps[Math.Clamp(OpacityStep, 0, OpacitySteps.Length - 1)]}/255)";

        public static void Initialize(string? themeId, int opacityStep = 5)
        {
            Current = ThemePalette.Get(themeId);
            OpacityStep = Math.Clamp(opacityStep, 0, OpacitySteps.Length - 1);
            ApplyResources();
        }

        public static void SetTheme(string themeId)
        {
            ThemePalette next = ThemePalette.Get(themeId);
            if (next.Id == Current.Id)
            {
                return;
            }

            Current = next;
            ApplyResources();
            Changed?.Invoke(null, EventArgs.Empty);
        }

        public static void SetOpacityStep(int step)
        {
            int clamped = Math.Clamp(step, 0, OpacitySteps.Length - 1);
            if (clamped == OpacityStep)
            {
                return;
            }

            OpacityStep = clamped;
            ApplyResources();
            Changed?.Invoke(null, EventArgs.Empty);
        }

        public static void CycleTheme(int direction = 1)
        {
            int index = ThemePalette.IndexOf(Current.Id);
            int next = (index + direction + ThemePalette.All.Count) % ThemePalette.All.Count;
            SetTheme(ThemePalette.All[next].Id);
        }

        public static Brush Get(string key)
        {
            return Brushes.TryGetValue(key, out Brush? brush)
                ? brush
                : System.Windows.Media.Brushes.Transparent;
        }

        private static void ApplyResources()
        {
            ThemePalette p = Current;
            Brushes.Clear();

            // Layered windows treat alpha-0 pixels as click-through. Keep the
            // editor background at the smallest non-zero alpha for 0% so the
            // window still receives mouse, drag and drop, and text input.
            byte windowAlpha = (byte)Math.Max(1, (int)OpacitySteps[OpacityStep]);
            Add("WindowBackgroundBrush", SolidWithAlpha(p.WindowBackground, windowAlpha));
            Add("OpaqueWindowBackgroundBrush", Solid(p.WindowBackground));
            Add("HeaderBackgroundBrush", Solid(p.HeaderBackground));
            Add("TileFillBrush", Solid(p.TileFill));
            Add("TileHoverFillBrush", Solid(p.TileHoverFill));
            Add("TextPrimaryBrush", Solid(p.TextPrimary));
            Add("TextSecondaryBrush", Solid(p.TextSecondary));
            Add("AccentBrush", Solid(p.Accent));
            Add("HeaderButtonBrush", Solid(p.HeaderButton));
            Add("HeaderButtonBorderBrush", Solid(p.HeaderButtonBorder));
            Add("HeaderButtonHoverBrush", Solid(p.HeaderButtonHover));
            Add("StatusBrush", Solid(p.Status));
            Add("SelectionTextBrush", Solid(SelectionTextColor(p.Accent)));
            Add("DirectoryTextBrush", Solid(p.TextPrimary));
            Add("ExecutableTextBrush", Solid(ExecutableColor(p)));
            Add("ArchiveTextBrush", Solid(ArchiveColor(p)));
            Add("FileTextBrush", Solid(p.TextSecondary));
            Add("InactiveCursorBrush", SolidWithAlpha(p.Accent, 170));
            Add("SubtleBorderBrush", Solid(p.HeaderButtonBorder));
            Add("OverlayBrush", SolidWithAlpha(Color.FromRgb(0, 0, 0), 180));
            Add("ErrorBrush", Solid(Color.FromRgb(0xFF, 0x55, 0x55)));
            Add("ErrorHeaderBrush", Solid(Color.FromRgb(0xAA, 0x00, 0x00)));
            Add("TransparentBrush", Solid(Colors.Transparent));

            Color keyword, type, str, comment, number, method, preprocessor, tag, op, added, removed;
            if (p.Id == "dark")
            {
                keyword = Rgb(0x56, 0x9C, 0xD6);
                type = Rgb(0x4E, 0xC9, 0xB0);
                str = Rgb(0xCE, 0x91, 0x78);
                comment = Rgb(0x6A, 0x99, 0x55);
                number = Rgb(0xB5, 0xCE, 0xA8);
                method = Rgb(0xDC, 0xDC, 0xAA);
                preprocessor = Rgb(0xC5, 0x86, 0xC0);
                tag = Rgb(0x56, 0x9C, 0xD6);
                op = Rgb(0xD4, 0xD4, 0xD4);
                added = Rgb(0x6A, 0xD6, 0x8A);
                removed = Rgb(0xF4, 0x6A, 0x6A);
            }
            else if (p.Id == "darkblue")
            {
                keyword = Rgb(0x4C, 0xC2, 0xFF);
                type = Rgb(0xFF, 0xCD, 0x5A);
                str = Rgb(0x7E, 0xE7, 0x87);
                comment = Rgb(0x8C, 0xA3, 0xC0);
                number = Rgb(0xFF, 0x9C, 0xDA);
                method = Rgb(0xFF, 0xFF, 0xFF);
                preprocessor = Rgb(0xFF, 0xCD, 0x5A);
                tag = Rgb(0x4C, 0xC2, 0xFF);
                op = Rgb(0xE8, 0xF0, 0xF8);
                added = Rgb(0x7E, 0xE7, 0x87);
                removed = Rgb(0xFF, 0x7A, 0x7A);
            }
            else if (p.Id == "light")
            {
                keyword = Rgb(0x00, 0x00, 0xCC);
                type = Rgb(0xB0, 0x5A, 0x00);
                str = Rgb(0x00, 0x7A, 0x00);
                comment = Rgb(0x5A, 0x7A, 0x5A);
                number = Rgb(0xA0, 0x00, 0xA0);
                method = Rgb(0x00, 0x5A, 0x9E);
                preprocessor = Rgb(0xB0, 0x5A, 0x00);
                tag = Rgb(0x00, 0x00, 0xCC);
                op = Rgb(0x22, 0x22, 0x22);
                added = Rgb(0x00, 0x7A, 0x00);
                removed = Rgb(0xB0, 0x00, 0x20);
            }
            else
            {
                keyword = Rgb(0x55, 0xFF, 0xFF);
                type = Rgb(0xFF, 0xFF, 0x55);
                str = Rgb(0x55, 0xFF, 0x55);
                comment = Rgb(0xB0, 0xB0, 0xFF);
                number = Rgb(0xFF, 0x55, 0xFF);
                method = Rgb(0xFF, 0xFF, 0xFF);
                preprocessor = Rgb(0xFF, 0xFF, 0x55);
                tag = Rgb(0x55, 0xFF, 0xFF);
                op = Rgb(0xFF, 0xFF, 0xFF);
                added = Rgb(0x55, 0xFF, 0x55);
                removed = Rgb(0xFF, 0x55, 0x55);
            }

            Add("SyntaxKeywordBrush", Solid(keyword));
            Add("SyntaxTypeBrush", Solid(type));
            Add("SyntaxStringBrush", Solid(str));
            Add("SyntaxCommentBrush", Solid(comment));
            Add("SyntaxNumberBrush", Solid(number));
            Add("SyntaxMethodBrush", Solid(method));
            Add("SyntaxPreprocessorBrush", Solid(preprocessor));
            Add("SyntaxTagBrush", Solid(tag));
            Add("SyntaxOperatorBrush", Solid(op));
            Add("DiffAddedBrush", Solid(added));
            Add("DiffRemovedBrush", Solid(removed));
            Add("CurrentLineBrush", SolidWithAlpha(p.Accent, 40));

            bool light = p.Id == "light";
            Add("CategoryPersonalBrush", Solid(light ? Rgb(0x00, 0x7A, 0x00) : Rgb(0x55, 0xFF, 0x55)));
            Add("CategoryHealthBrush", Solid(light ? Rgb(0xC6, 0x28, 0x28) : Rgb(0xFF, 0x55, 0x55)));
            Add("CategorySocialBrush", Solid(light ? Rgb(0xA0, 0x00, 0xA0) : Rgb(0xFF, 0x55, 0xFF)));

            if (Application.Current != null)
            {
                foreach (KeyValuePair<string, Brush> pair in Brushes)
                {
                    Application.Current.Resources[pair.Key] = pair.Value;
                }
            }
        }

        private static void Add(string key, Brush brush)
        {
            Brushes[key] = brush;
        }

        private static Color SelectionTextColor(Color accent)
        {
            double brightness = 0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B;
            return brightness > 145.0
                ? Color.FromRgb(0x0B, 0x0B, 0x0B)
                : Colors.White;
        }

        private static Color ExecutableColor(ThemePalette p)
        {
            return p.Id == "light"
                ? Color.FromRgb(0x00, 0x7A, 0x00)
                : Color.FromRgb(0x55, 0xFF, 0x55);
        }

        private static Color ArchiveColor(ThemePalette p)
        {
            return p.Id == "light"
                ? Color.FromRgb(0xA0, 0x00, 0xA0)
                : Color.FromRgb(0xFF, 0x55, 0xFF);
        }

        private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

        private static Brush Solid(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static Brush SolidWithAlpha(Color color, byte alpha)
        {
            var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
            brush.Freeze();
            return brush;
        }
    }

    public enum EventCategory
    {
        General,
        Work,
        Personal,
        Health,
        Social
    }
}


