using System;
using System.Collections.Generic;
using System.Drawing;

namespace ClinicManagement.Helpers
{
    /// <summary>
    /// One colour theme of the application.
    ///
    /// A theme is built from six shades taken from the official palette
    /// (darkest -> lightest). The rule of the design is always the same:
    ///  - the dark shades are used for the side navigation and the header,
    ///  - the mid shades are used for the buttons and the grid headers,
    ///  - the light shades are used for the backgrounds and the alternate rows.
    ///
    /// Text colours are derived so that every theme keeps a readable contrast;
    /// the themes are all light surfaces with a dark navigation, so the grids and
    /// the printed documents stay legible.
    /// </summary>
    public sealed class Theme
    {
        /// <summary>Key of the theme used when the user has no saved preference.</summary>
        public const string DefaultKey = ThemePresets.Green;

        // ------------------------------------------------------------------
        //  Core palette (the members requested by the design specification)
        // ------------------------------------------------------------------
        /// <summary>Application / screen background (very light tint of the theme).</summary>
        public Color Background { get; }

        /// <summary>Card / panel surface (almost white tint of the theme).</summary>
        public Color Surface { get; }

        /// <summary>Main action colour (buttons, grid headers, selected navigation entry).</summary>
        public Color Primary { get; }

        /// <summary>Pressed / darker variant of <see cref="Primary"/>.</summary>
        public Color PrimaryDark { get; }

        /// <summary>Highlight colour (secondary accents, charts, previews).</summary>
        public Color Accent { get; }

        /// <summary>Body text colour, readable on <see cref="Surface"/>.</summary>
        public Color Text { get; }

        /// <summary>Text drawn on top of <see cref="Primary"/> / <see cref="GridHeader"/>.</summary>
        public Color TextOnPrimary { get; }

        /// <summary>DataGridView column header colour.</summary>
        public Color GridHeader { get; }

        /// <summary>Alternating grid row colour.</summary>
        public Color GridAlternateRow { get; }

        /// <summary>Thin border colour of cards, fields and separators.</summary>
        public Color Border { get; }

        // ------------------------------------------------------------------
        //  Derived colours (kept public so screens never hard-code a colour)
        // ------------------------------------------------------------------
        public Color PrimaryLight { get; }
        public Color PrimarySoft { get; }
        public Color AccentSoft { get; }
        public Color TextMuted { get; }
        public Color GridLine { get; }
        public Color GridSelectionBack { get; }
        public Color GridSelectionFore { get; }
        public Color CardBackground { get; }

        /// <summary>
        /// Soft tint of the grid row under the mouse. It never overrides the
        /// status colours set by the screens (appointments / invoices).
        /// </summary>
        public Color HoverRow { get; }

        /// <summary>
        /// Gentle tint of the row selected by a click. It is a light surface, not
        /// a dark fill, so the dark body text stays readable.
        /// </summary>
        public Color SelectedRow { get; }

        /// <summary>Dark header of the shell and of the dialogs.</summary>
        public Color HeaderBackground { get; }

        /// <summary>Side navigation background (darkest shade of the palette).</summary>
        public Color NavBackground { get; }

        public Color NavHover { get; }
        public Color NavPressed { get; }
        public Color NavText { get; }
        public Color NavTextMuted { get; }

        public Color Danger { get; }
        public Color DangerLight { get; }
        public Color Success { get; }
        public Color Warning { get; }

        /// <summary>The six raw shades of the palette (used by the theme previews).</summary>
        public IReadOnlyList<Color> Palette { get; }

        /// <summary>Key of the theme ("Green", "Graphite", "Teal", "Slate", "Burgundy").</summary>
        public string Key { get; }

        /// <summary>Localization key of the theme name (e.g. "theme.green").</summary>
        public string DisplayKey => "theme." + Key.ToLowerInvariant();

        /// <summary>
        /// Builds a theme from its six palette shades (darkest to lightest).
        /// The light surfaces are deliberately mixed with white so a palette with a
        /// dark last shade (e.g. Teal) still produces a light, readable background.
        /// </summary>
        public Theme(string key, Color shade1, Color shade2, Color shade3, Color shade4, Color shade5, Color shade6)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("A theme key is required.", nameof(key));

            Key = key.Trim();
            Palette = new[] { shade1, shade2, shade3, shade4, shade5, shade6 };

            // --- Row hover / selection tints (fixed per theme) ------------------
            GetRowTints(Key, out Color hoverRow, out Color selectedRow);
            HoverRow = hoverRow;
            SelectedRow = selectedRow;

            // --- Dark shades: shell header + side navigation -------------------
            HeaderBackground = shade2;
            NavBackground = shade1;
            NavHover = ColorMix.Mix(shade1, Color.White, 0.12);
            NavPressed = ColorMix.Mix(shade1, Color.White, 0.18);
            NavText = ColorMix.Mix(Color.White, shade6, 0.08);
            NavTextMuted = ColorMix.Mix(shade1, Color.White, 0.62);

            // --- Mid shades: buttons + grid headers ---------------------------
            Primary = shade3;
            PrimaryDark = ColorMix.Darken(shade3, 0.24);
            PrimaryLight = ColorMix.Lighten(shade3, 0.16);
            PrimarySoft = ColorMix.Mix(Color.White, shade3, 0.10);
            GridHeader = shade3;
            GridSelectionBack = shade3;
            GridSelectionFore = Color.White;

            // --- Light shades: backgrounds + alternate rows -------------------
            Color tint = ColorMix.IsNearlyWhite(shade6) ? shade5 : shade6;
            Background = ColorMix.Mix(Color.White, tint, 0.18);
            if (ColorMix.IsNearlyWhite(Background, 0.985))
                Background = ColorMix.Mix(Color.White, tint, 0.30);

            Surface = ColorMix.Mix(Color.White, tint, 0.05);
            CardBackground = Surface;
            GridAlternateRow = ColorMix.Mix(Color.White, tint, 0.12);

            Accent = shade5;
            AccentSoft = ColorMix.Mix(Color.White, shade5, 0.22);

            // --- Text ----------------------------------------------------------
            Text = ColorMix.Darken(shade1, 0.10);
            TextMuted = ColorMix.Mix(shade1, Color.White, 0.38);
            TextOnPrimary = Color.White;
            Border = ColorMix.Mix(Color.White, shade4, 0.25);
            GridLine = ColorMix.Mix(Color.White, shade4, 0.16);

            // --- Semantic colours (identical in every theme) --------------------
            Danger = Color.FromArgb(198, 40, 40);
            DangerLight = ColorMix.Mix(Color.White, Danger, 0.12);
            Success = Color.FromArgb(46, 125, 50);
            Warning = Color.FromArgb(239, 108, 0);
        }

        /// <summary>
        /// Row hover / selection tints of each theme.
        /// These are intentionally soft pastels so a hovered or selected row never
        /// looks like a dark block and the status colours stay readable.
        /// </summary>
        private static void GetRowTints(string key, out Color hoverRow, out Color selectedRow)
        {
            switch ((key ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "teal":
                    hoverRow = Color.FromArgb(0xCD, 0xEB, 0xEE);     // #CDEBEE
                    selectedRow = Color.FromArgb(0xA9, 0xDC, 0xE0);  // #A9DCE0
                    return;

                case "graphite":
                    hoverRow = Color.FromArgb(0xE3, 0xE3, 0xE3);     // #E3E3E3
                    selectedRow = Color.FromArgb(0xCF, 0xCF, 0xCF);  // #CFCFCF
                    return;

                case "slate":
                    hoverRow = Color.FromArgb(0xDC, 0xE4, 0xE8);     // #DCE4E8
                    selectedRow = Color.FromArgb(0xC3, 0xD0, 0xD7);  // #C3D0D7
                    return;

                case "burgundy":
                    hoverRow = Color.FromArgb(0xFB, 0xE0, 0xE7);     // #FBE0E7
                    selectedRow = Color.FromArgb(0xF5, 0xC2, 0xD0);  // #F5C2D0
                    return;

                default: // Green (also the fallback of an unknown key)
                    hoverRow = Color.FromArgb(0xCF, 0xEB, 0xDD);     // #CFEBDD
                    selectedRow = Color.FromArgb(0xB7, 0xDE, 0xC9);  // #B7DEC9
                    return;
            }
        }

        public override string ToString() => Key;
    }

    /// <summary>Small colour helpers shared by <see cref="Theme"/> and <see cref="UiStyle"/>.</summary>
    public static class ColorMix
    {
        /// <summary>Linear blend: t = 0 returns <paramref name="from"/>, t = 1 returns <paramref name="to"/>.</summary>
        public static Color Mix(Color from, Color to, double t)
        {
            t = Math.Clamp(t, 0d, 1d);
            return Color.FromArgb(
                Blend(from.A, to.A, t),
                Blend(from.R, to.R, t),
                Blend(from.G, to.G, t),
                Blend(from.B, to.B, t));
        }

        public static Color Lighten(Color color, double amount) => Mix(color, Color.White, amount);

        public static Color Darken(Color color, double amount) => Mix(color, Color.Black, amount);

        /// <summary>Relative luminance (0 = black, 1 = white), WCAG formula.</summary>
        public static double Luminance(Color color)
        {
            static double Channel(int value)
            {
                double c = value / 255d;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
        }

        /// <summary>True when the colour is (almost) white, e.g. the Graphite palette.</summary>
        public static bool IsNearlyWhite(Color color, double threshold = 0.94) => Luminance(color) >= threshold;

        /// <summary>Contrast ratio between two colours (1 … 21).</summary>
        public static double Contrast(Color a, Color b)
        {
            double la = Luminance(a);
            double lb = Luminance(b);
            double lighter = Math.Max(la, lb);
            double darker = Math.Min(la, lb);
            return (lighter + 0.05) / (darker + 0.05);
        }

        private static int Blend(int from, int to, double t)
        {
            return (int)Math.Round(from + (to - from) * t, MidpointRounding.AwayFromZero);
        }
    }

    /// <summary>
    /// The five colour themes of the application.
    /// "Green" is the default theme; the keys are stored in dbo.Users.ThemeKey.
    /// </summary>
    public static class ThemePresets
    {
        public const string Green = "Green";
        public const string Graphite = "Graphite";
        public const string Teal = "Teal";
        public const string Slate = "Slate";
        public const string Burgundy = "Burgundy";

        /// <summary>All themes in the order shown by the picker.</summary>
        public static IReadOnlyList<Theme> All { get; } = new List<Theme>
        {
            // Green (default): #051F20, #0B2B26, #163832, #235347, #8EB69B, #DAF1DE
            new Theme(Green,
                Color.FromArgb(0x05, 0x1F, 0x20),
                Color.FromArgb(0x0B, 0x2B, 0x26),
                Color.FromArgb(0x16, 0x38, 0x32),
                Color.FromArgb(0x23, 0x53, 0x47),
                Color.FromArgb(0x8E, 0xB6, 0x9B),
                Color.FromArgb(0xDA, 0xF1, 0xDE)),

            // Graphite: #0B0B0B, #1A1A1A, #333333, #6B6B6B, #D9D9D9, #FFFFFF
            new Theme(Graphite,
                Color.FromArgb(0x0B, 0x0B, 0x0B),
                Color.FromArgb(0x1A, 0x1A, 0x1A),
                Color.FromArgb(0x33, 0x33, 0x33),
                Color.FromArgb(0x6B, 0x6B, 0x6B),
                Color.FromArgb(0xD9, 0xD9, 0xD9),
                Color.FromArgb(0xFF, 0xFF, 0xFF)),

            // Teal: #05161A, #072E33, #0C7075, #0F969C, #6DA5C0, #294D61
            new Theme(Teal,
                Color.FromArgb(0x05, 0x16, 0x1A),
                Color.FromArgb(0x07, 0x2E, 0x33),
                Color.FromArgb(0x0C, 0x70, 0x75),
                Color.FromArgb(0x0F, 0x96, 0x9C),
                Color.FromArgb(0x6D, 0xA5, 0xC0),
                Color.FromArgb(0x29, 0x4D, 0x61)),

            // Slate: #06141B, #11212D, #253745, #4A5C6A, #9BA8AB, #CCD0CF
            new Theme(Slate,
                Color.FromArgb(0x06, 0x14, 0x1B),
                Color.FromArgb(0x11, 0x21, 0x2D),
                Color.FromArgb(0x25, 0x37, 0x45),
                Color.FromArgb(0x4A, 0x5C, 0x6A),
                Color.FromArgb(0x9B, 0xA8, 0xAB),
                Color.FromArgb(0xCC, 0xD0, 0xCF)),

            // Burgundy: #800021, #881144, #C2185B, #C24366, #FF69B4, #FFE4D8
            new Theme(Burgundy,
                Color.FromArgb(0x80, 0x00, 0x21),
                Color.FromArgb(0x88, 0x11, 0x44),
                Color.FromArgb(0xC2, 0x18, 0x5B),
                Color.FromArgb(0xC2, 0x43, 0x66),
                Color.FromArgb(0xFF, 0x69, 0xB4),
                Color.FromArgb(0xFF, 0xE4, 0xD8))
        };

        /// <summary>The default theme (Green).</summary>
        public static Theme Default => All[0];

        /// <summary>True when <paramref name="key"/> is one of the known theme keys.</summary>
        public static bool IsKnown(string? key)
        {
            if (string.IsNullOrWhiteSpace(key)) return false;

            string value = key.Trim();
            foreach (Theme theme in All)
            {
                if (string.Equals(theme.Key, value, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>Returns the theme of the key, or the default theme when the key is unknown.</summary>
        public static Theme Resolve(string? key)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                string value = key.Trim();
                foreach (Theme theme in All)
                {
                    if (string.Equals(theme.Key, value, StringComparison.OrdinalIgnoreCase))
                        return theme;
                }
            }

            return Default;
        }

        /// <summary>Canonical key of a (possibly null / unknown) theme key.</summary>
        public static string NormalizeKey(string? key) => Resolve(key).Key;

        /// <summary>Themes differing from <paramref name="key"/> (used by the picker).</summary>
        public static bool IsSame(string? first, string? second) =>
            string.Equals(NormalizeKey(first), NormalizeKey(second), StringComparison.OrdinalIgnoreCase);
    }
}
