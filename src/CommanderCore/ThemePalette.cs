using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace CommanderCore
{
    public sealed class ThemePalette
    {
        public string Id { get; init; } = "";
        public string DisplayName { get; init; } = "";
        public Color WindowBackground { get; init; }
        public Color HeaderBackground { get; init; }
        public Color TileFill { get; init; }
        public Color TileHoverFill { get; init; }
        public Color TextPrimary { get; init; }
        public Color TextSecondary { get; init; }
        public Color Accent { get; init; }
        public Color HeaderButton { get; init; }
        public Color HeaderButtonBorder { get; init; }
        public Color HeaderButtonHover { get; init; }
        public Color Status { get; init; }

        public static readonly IReadOnlyList<ThemePalette> All = new List<ThemePalette>
        {
            new()
            {
                Id = "dark",
                DisplayName = "Dark",
                WindowBackground = Rgb(0x1F, 0x1F, 0x1F),
                HeaderBackground = Rgb(0x25, 0x25, 0x25),
                TileFill = Rgb(0x2B, 0x2B, 0x2B),
                TileHoverFill = Rgb(0x3D, 0x3D, 0x3D),
                TextPrimary = Rgb(0xF0, 0xF0, 0xF0),
                TextSecondary = Rgb(0x9A, 0x9A, 0x9A),
                Accent = Rgb(0x00, 0x78, 0xD7),
                HeaderButton = Rgb(0x3D, 0x3D, 0x3D),
                HeaderButtonBorder = Rgb(0x4A, 0x4A, 0x4A),
                HeaderButtonHover = Rgb(0x4A, 0x4A, 0x4A),
                Status = Rgb(0xFF, 0xB9, 0x00)
            },
            new()
            {
                Id = "darkblue",
                DisplayName = "Dark Blue",
                WindowBackground = Rgb(0x0C, 0x1E, 0x34),
                HeaderBackground = Rgb(0x10, 0x26, 0x40),
                TileFill = Rgb(0x18, 0x37, 0x58),
                TileHoverFill = Rgb(0x24, 0x4E, 0x78),
                TextPrimary = Rgb(0xE8, 0xF0, 0xF8),
                TextSecondary = Rgb(0x96, 0xAF, 0xCD),
                Accent = Rgb(0x4C, 0xC2, 0xFF),
                HeaderButton = Rgb(0x18, 0x37, 0x58),
                HeaderButtonBorder = Rgb(0x36, 0x5A, 0x80),
                HeaderButtonHover = Rgb(0x24, 0x4E, 0x78),
                Status = Rgb(0xFF, 0xCD, 0x5A)
            },
            new()
            {
                Id = "bios",
                DisplayName = "BIOS Blue",
                WindowBackground = Rgb(0x00, 0x00, 0xA8),
                HeaderBackground = Rgb(0x00, 0x00, 0x88),
                TileFill = Rgb(0x00, 0x00, 0x78),
                TileHoverFill = Rgb(0x00, 0x28, 0xB9),
                TextPrimary = Rgb(0xFF, 0xFF, 0xFF),
                TextSecondary = Rgb(0xB0, 0xB0, 0xFF),
                Accent = Rgb(0x55, 0xFF, 0xFF),
                HeaderButton = Rgb(0x00, 0x00, 0x78),
                HeaderButtonBorder = Rgb(0x5A, 0x5A, 0xD2),
                HeaderButtonHover = Rgb(0x00, 0x28, 0xB9),
                Status = Rgb(0xFF, 0xFF, 0x55)
            },
            new()
            {
                Id = "light",
                DisplayName = "Light",
                WindowBackground = Rgb(0xE1, 0xE1, 0xE1),
                HeaderBackground = Rgb(0xD0, 0xD0, 0xD0),
                TileFill = Rgb(0xF4, 0xF4, 0xF4),
                TileHoverFill = Rgb(0xE2, 0xE2, 0xE2),
                TextPrimary = Rgb(0x22, 0x22, 0x22),
                TextSecondary = Rgb(0x5A, 0x5A, 0x5A),
                Accent = Rgb(0x00, 0x78, 0xD7),
                HeaderButton = Rgb(0xE6, 0xE6, 0xE6),
                HeaderButtonBorder = Rgb(0xBC, 0xBC, 0xBC),
                HeaderButtonHover = Rgb(0xD6, 0xD6, 0xD6),
                Status = Rgb(0xB0, 0x5A, 0x00)
            }
        };

        private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

        public static ThemePalette Get(string? id) =>
            All.FirstOrDefault(t => t.Id == id) ?? All[2];

        public static int IndexOf(string? id)
        {
            for (int i = 0; i < All.Count; i++)
            {
                if (All[i].Id == id)
                {
                    return i;
                }
            }

            return 2;
        }
    }
}


