using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace ClinicManagement.Helpers
{
    /// <summary>
    /// Central UI style of the application.
    ///
    /// The design is a modern flat look driven by a <see cref="Theme"/>:
    ///  - the legacy maroon members (Maroon, MaroonDark, ...) are kept as
    ///    properties that read the current theme, so no screen had to be renamed,
    ///  - the default theme is "Green"; the user picks a theme in the Settings
    ///    screen and it is stored per user (dbo.Users.ThemeKey),
    ///  - <see cref="SetTheme"/> re-applies the colours to every open form
    ///    immediately (no restart),
    ///  - every button is a <see cref="RoundedButton"/> with soft, anti-aliased
    ///    corners; cards and KPI panels are rounded as well.
    ///
    /// Every screen keeps using these helpers, so a new screen inherits the look.
    /// </summary>
    public static class UiStyle
    {
        // ------------------------------------------------------------------
        //  Theme state
        // ------------------------------------------------------------------
        private static Theme _currentTheme = ThemePresets.Default;
        private static Theme? _previousTheme;

        /// <summary>Theme changed (raised after <see cref="SetTheme"/>).</summary>
        public static event EventHandler? ThemeChanged;

        /// <summary>The theme currently applied to the whole application.</summary>
        public static Theme CurrentTheme => _currentTheme;

        /// <summary>Key of the current theme ("Green", "Graphite", ...).</summary>
        public static string CurrentThemeKey => _currentTheme.Key;

        /// <summary>All available themes, in the order shown by the theme picker.</summary>
        public static IReadOnlyList<Theme> Themes => ThemePresets.All;

        /// <summary>
        /// Applies a theme immediately to every open form (no restart).
        /// An unknown or empty key falls back to the default theme ("Green").
        /// </summary>
        public static void SetTheme(string? key)
        {
            Theme next = ThemePresets.Resolve(key);
            if (string.Equals(next.Key, _currentTheme.Key, StringComparison.OrdinalIgnoreCase))
                return;

            _previousTheme = _currentTheme;
            _currentTheme = next;
            Logger.Info("UI theme changed to '" + next.Key + "'.");

            try
            {
                ThemeChanged?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Logger.Error("A ThemeChanged subscriber failed.", ex);
            }

            ReapplyThemeOnOpenForms();
        }

        /// <summary>Re-applies the current theme to every open form of the application.</summary>
        public static void ReapplyThemeOnOpenForms()
        {
            try
            {
                foreach (Form form in Application.OpenForms)
                {
                    if (form == null || form.IsDisposed) continue;
                    ReapplyTheme(form);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Could not refresh the open forms after a theme change.", ex);
            }
        }

        /// <summary>
        /// Re-applies the theme to a control and all of its children.
        /// Colours that were assigned from the previous theme are remapped to the
        /// new theme, so controls with inline colours (headers, toolbars, forms)
        /// follow the change as well.
        /// </summary>
        public static void ReapplyTheme(Control? root)
        {
            if (root == null || root.IsDisposed) return;

            Theme previous = _previousTheme ?? _currentTheme;
            Dictionary<int, Color> map = BuildColorMap(previous, _currentTheme);

            try
            {
                ApplyThemeRecursive(root, map);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not apply the theme to '" + root.GetType().Name + "'.", ex);
            }
        }

        private static void ApplyThemeRecursive(Control control, Dictionary<int, Color> map)
        {
            if (control == null || control.IsDisposed) return;

            if (control is RoundedButton rounded)
            {
                // Role buttons compute their colours from the live theme; only an
                // explicit fill (navigation highlight) needs to be remapped.
                if (rounded.HasCustomFill)
                    rounded.BackColor = Remap(rounded.BackColor, map);

                rounded.RefreshThemeColors();
            }
            else
            {
                control.BackColor = Remap(control.BackColor, map);
                control.ForeColor = Remap(control.ForeColor, map);
            }

            switch (control)
            {
                case DataGridView grid:
                    RemapGrid(grid, map);
                    break;

                case Panel panel when IsCard(panel):
                    StyleCard(panel);
                    break;
            }

            foreach (Control child in control.Controls)
                ApplyThemeRecursive(child, map);

            control.Invalidate();
        }

        private static Dictionary<int, Color> BuildColorMap(Theme from, Theme to)
        {
            var map = new Dictionary<int, Color>();

            void Pair(Color a, Color b)
            {
                if (a.IsEmpty || b.IsEmpty) return;
                if (a.ToArgb() == b.ToArgb()) return;
                map[a.ToArgb()] = b;
            }

            Pair(from.Background, to.Background);
            Pair(from.Surface, to.Surface);
            Pair(from.CardBackground, to.CardBackground);
            Pair(from.Primary, to.Primary);
            Pair(from.PrimaryDark, to.PrimaryDark);
            Pair(from.PrimaryLight, to.PrimaryLight);
            Pair(from.PrimarySoft, to.PrimarySoft);
            Pair(from.Accent, to.Accent);
            Pair(from.AccentSoft, to.AccentSoft);
            Pair(from.Text, to.Text);
            Pair(from.TextMuted, to.TextMuted);
            Pair(from.TextOnPrimary, to.TextOnPrimary);
            Pair(from.GridHeader, to.GridHeader);
            Pair(from.GridAlternateRow, to.GridAlternateRow);
            Pair(from.GridLine, to.GridLine);
            Pair(from.GridSelectionBack, to.GridSelectionBack);
            Pair(from.GridSelectionFore, to.GridSelectionFore);
            Pair(from.HoverRow, to.HoverRow);
            Pair(from.SelectedRow, to.SelectedRow);
            Pair(from.Border, to.Border);
            Pair(from.HeaderBackground, to.HeaderBackground);
            Pair(from.NavBackground, to.NavBackground);
            Pair(from.NavHover, to.NavHover);
            Pair(from.NavPressed, to.NavPressed);
            Pair(from.NavText, to.NavText);
            Pair(from.NavTextMuted, to.NavTextMuted);
            Pair(from.Danger, to.Danger);
            Pair(from.DangerLight, to.DangerLight);
            Pair(from.Success, to.Success);
            Pair(from.Warning, to.Warning);

            return map;
        }

        private static Color Remap(Color color, Dictionary<int, Color> map)
        {
            if (color.IsEmpty || color == Color.Transparent) return color;
            return map.TryGetValue(color.ToArgb(), out Color mapped) ? mapped : color;
        }

        private static void RemapGrid(DataGridView grid, Dictionary<int, Color> map)
        {
            if (grid == null) return;

            grid.BackgroundColor = Remap(grid.BackgroundColor, map);
            grid.GridColor = Remap(grid.GridColor, map);

            RemapCellStyle(grid.ColumnHeadersDefaultCellStyle, map);
            RemapCellStyle(grid.DefaultCellStyle, map);
            RemapCellStyle(grid.AlternatingRowsDefaultCellStyle, map);
            RemapCellStyle(grid.RowHeadersDefaultCellStyle, map);

            foreach (DataGridViewColumn column in grid.Columns)
                RemapCellStyle(column.DefaultCellStyle, map);

            foreach (DataGridViewRow row in grid.Rows)
                RemapCellStyle(row.DefaultCellStyle, map);
        }

        private static void RemapCellStyle(DataGridViewCellStyle? style, Dictionary<int, Color> map)
        {
            if (style == null) return;

            style.BackColor = Remap(style.BackColor, map);
            style.ForeColor = Remap(style.ForeColor, map);
            style.SelectionBackColor = Remap(style.SelectionBackColor, map);
            style.SelectionForeColor = Remap(style.SelectionForeColor, map);
        }

        // ------------------------------------------------------------------
        //  Palette (theme-driven; the historic member names are unchanged)
        // ------------------------------------------------------------------
        /// <summary>Primary theme colour (formerly the fixed maroon #800000).</summary>
        public static Color Maroon => _currentTheme.Primary;

        /// <summary>Dark shade used by the side navigation.</summary>
        public static Color MaroonDark => _currentTheme.NavBackground;

        /// <summary>Lighter primary colour (hover).</summary>
        public static Color MaroonLight => _currentTheme.PrimaryLight;

        /// <summary>Very light primary tint (secondary hover, soft rows).</summary>
        public static Color MaroonSoft => _currentTheme.PrimarySoft;

        public static Color White => Color.White;
        public static Color Background => _currentTheme.Background;
        public static Color CardBackground => _currentTheme.CardBackground;
        public static Color Border => _currentTheme.Border;

        public static Color TextPrimary => _currentTheme.Text;
        public static Color TextMuted => _currentTheme.TextMuted;
        public static Color TextOnMaroon => _currentTheme.TextOnPrimary;

        /// <summary>Muted colour used for text on the dark header / navigation.</summary>
        public static Color HeaderTextMuted => _currentTheme.NavTextMuted;

        /// <summary>Dark background of the shell header.</summary>
        public static Color HeaderBackground => _currentTheme.HeaderBackground;

        /// <summary>Background of the side navigation.</summary>
        public static Color NavBackground => _currentTheme.NavBackground;

        public static Color GridLine => _currentTheme.GridLine;
        public static Color GridAlternateRow => _currentTheme.GridAlternateRow;
        public static Color GridSelectionBack => _currentTheme.GridSelectionBack;
        public static Color GridSelectionFore => _currentTheme.GridSelectionFore;

        /// <summary>Soft tint of the row under the mouse (theme-driven).</summary>
        public static Color HoverRow => _currentTheme.HoverRow;

        /// <summary>Gentle tint of the selected row (theme-driven, never a dark fill).</summary>
        public static Color SelectedRow => _currentTheme.SelectedRow;

        public static Color Danger => _currentTheme.Danger;
        public static Color DangerLight => _currentTheme.DangerLight;
        public static Color Success => _currentTheme.Success;
        public static Color Warning => _currentTheme.Warning;

        /// <summary>Corner radius of the cards and the KPI panels (logical pixels).</summary>
        public const int CardCornerRadius = 12;

        // ------------------------------------------------------------------
        //  Spacing scale (8/12/16/24 px) — use these instead of magic numbers
        // ------------------------------------------------------------------
        /// <summary>Smallest step — icon gaps, tight insets.</summary>
        public const int SpaceXS  =  8;
        /// <summary>Standard inset for labels, chips.</summary>
        public const int SpaceSM  = 12;
        /// <summary>Standard padding inside cards and panels.</summary>
        public const int SpaceMD  = 16;
        /// <summary>Between cards, between toolbar rows.</summary>
        public const int SpaceLG  = 24;

        /// <summary>Minimum height for every interactive control (button, input, combo).</summary>
        public const int MinControlHeight = 40;

        /// <summary>Minimum width for every button.</summary>
        public const int MinButtonWidth = 110;

        // ------------------------------------------------------------------
        //  Fonts (created once and shared; the process owns them)
        //
        //  Typography scale:
        //    TitleFont        18 pt Bold  — screen/page titles
        //    SectionHeaderFont 13 pt Semi — card section headers
        //    HeaderFont       12 pt Bold  — dialog titles, header bar
        //    BoldFont         11 pt Bold  — button labels, field labels
        //    DefaultFont      11 pt Reg   — body text, grid rows, inputs
        //    SmallFont        10.5 pt Reg — hints, counters (minimum)
        //    SmallBoldFont    10.5 pt Bold— status chips, page labels
        //    KpiValueFont     22 pt Bold  — dashboard KPI numbers
        //    MonoFont         10.5 pt Mon — monospace (recovery key, audit)
        // ------------------------------------------------------------------
        public static readonly Font DefaultFont      = new Font("Segoe UI", 11F, FontStyle.Regular);
        public static readonly Font SmallFont        = new Font("Segoe UI", 10.5F, FontStyle.Regular);
        public static readonly Font SmallBoldFont    = new Font("Segoe UI", 10.5F, FontStyle.Bold);
        public static readonly Font BoldFont         = new Font("Segoe UI", 11F, FontStyle.Bold);
        public static readonly Font SectionHeaderFont= new Font("Segoe UI", 13F, FontStyle.Bold);
        public static readonly Font HeaderFont       = new Font("Segoe UI", 12F, FontStyle.Bold);
        public static readonly Font TitleFont        = new Font("Segoe UI", 19F, FontStyle.Bold);
        public static readonly Font KpiValueFont     = new Font("Segoe UI", 22F, FontStyle.Bold);
        public static readonly Font MonoFont         = new Font("Consolas", 10.5F, FontStyle.Regular);

        // ------------------------------------------------------------------
        //  Rounded geometry helpers
        // ------------------------------------------------------------------
        /// <summary>Builds an anti-aliasing friendly rounded rectangle path.</summary>
        public static GraphicsPath CreateRoundedPath(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            int diameter = Math.Max(2, radius * 2);

            if (bounds.Width <= 1 || bounds.Height <= 1)
            {
                path.AddRectangle(bounds);
                path.CloseFigure();
                return path;
            }

            diameter = Math.Min(diameter, Math.Min(bounds.Width, bounds.Height));
            var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));

            path.AddArc(arc, 180, 90);
            arc.X = bounds.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = bounds.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = bounds.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>Region used to clip a control to rounded corners (cards).</summary>
        public static Region CreateRoundedRegion(Rectangle bounds, int radius)
        {
            using GraphicsPath path = CreateRoundedPath(bounds, radius);
            return new Region(path);
        }

        /// <summary>
        /// Nearest opaque background of the parent chain. Used by the rounded
        /// buttons / cards to paint their corners with the real background colour
        /// (works with transparent layout panels).
        /// </summary>
        public static Color GetParentBackColor(Control? control)
        {
            Control? parent = control?.Parent;
            while (parent != null)
            {
                Color color = parent.BackColor;
                if (color.A == 255 && color != Color.Transparent)
                    return color;

                parent = parent.Parent;
            }

            return _currentTheme.Background;
        }

        // ------------------------------------------------------------------
        //  Theme previews (used by the Settings theme picker)
        // ------------------------------------------------------------------
        /// <summary>Renders the six palette shades of a theme into a small bitmap.</summary>
        public static Bitmap CreateThemePreview(Theme theme, Size size)
        {
            var bitmap = new Bitmap(Math.Max(24, size.Width), Math.Max(8, size.Height));
            using Graphics graphics = Graphics.FromImage(bitmap);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(theme.Surface);

            IReadOnlyList<Color> palette = theme.Palette;
            float width = bitmap.Width / (float)palette.Count;

            for (int i = 0; i < palette.Count; i++)
            {
                using var brush = new SolidBrush(palette[i]);
                graphics.FillRectangle(brush, i * width, 0, width + 1, bitmap.Height);
            }

            return bitmap;
        }

        // ------------------------------------------------------------------
        //  Forms
        // ------------------------------------------------------------------
        /// <summary>Applies the base look to a form (themed surface, brand font, RTL).</summary>
        public static void StyleForm(Form form)
        {
            if (form == null) return;

            form.BackColor = _currentTheme.Surface;
            form.Font = DefaultFont;
            form.ForeColor = TextPrimary;
            form.StartPosition = FormStartPosition.CenterScreen;
            Localization.ApplyRtl(form);
        }

        /// <summary>Themed header panel used at the top of forms and screens.</summary>
        public static Panel CreateHeaderPanel(int height = 64)
        {
            return new Panel
            {
                Dock = DockStyle.Top,
                Height = height,
                BackColor = HeaderBackground,
                Padding = new Padding(16, 0, 16, 0)
            };
        }

        /// <summary>Light label used on a themed header.</summary>
        public static Label CreateHeaderLabel(string text, Font? font = null)
        {
            return new Label
            {
                Text = text,
                Font = font ?? HeaderFont,
                ForeColor = _currentTheme.NavText,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
        }

        // ------------------------------------------------------------------
        //  Buttons
        // ------------------------------------------------------------------
        /// <summary>Filled primary button (ONE main action per screen, visually strong).</summary>
        public static void StylePrimaryButton(Button button)
        {
            if (button == null) return;

            ApplyButtonLook(button, ButtonVisualRole.Primary, BoldFont);
            button.Height = MinControlHeight;
            button.MinimumSize = new Size(MinButtonWidth, MinControlHeight);
            button.Padding = new Padding(SpaceXS, 0, SpaceXS, 0);

            if (button is RoundedButton rb) rb.CornerRadius = 10;
        }

        /// <summary>Surface button with a themed border (secondary / toolbar action).</summary>
        public static void StyleSecondaryButton(Button button)
        {
            if (button == null) return;

            ApplyButtonLook(button, ButtonVisualRole.Secondary, DefaultFont);
            button.Height = MinControlHeight;
            button.MinimumSize = new Size(MinButtonWidth, MinControlHeight);
            button.Padding = new Padding(SpaceXS, 0, SpaceXS, 0);

            if (button is RoundedButton rb) rb.CornerRadius = 10;
        }

        /// <summary>
        /// Soft-red button for destructive actions.
        /// Never the same visual weight as the primary action.
        /// </summary>
        public static void StyleDangerButton(Button button)
        {
            if (button == null) return;

            ApplyButtonLook(button, ButtonVisualRole.Danger, DefaultFont);
            button.Height = MinControlHeight;
            button.MinimumSize = new Size(MinButtonWidth, MinControlHeight);
            button.Padding = new Padding(SpaceXS, 0, SpaceXS, 0);

            if (button is RoundedButton rb) rb.CornerRadius = 10;
        }

        /// <summary>Navigation entry — 52 px tall, icon glyph + text, clear active state.</summary>
        public static void StyleNavButton(Button button)
        {
            if (button == null) return;

            ApplyButtonLook(button, ButtonVisualRole.Nav, DefaultFont);
            button.TextAlign = ContentAlignment.MiddleLeft;
            button.TextImageRelation = TextImageRelation.ImageBeforeText;
            button.ImageAlign = ContentAlignment.MiddleLeft;
            button.Height = 52;          // generous touch target (spec: 52 px)
            button.Dock = DockStyle.Top;
            button.Padding = new Padding(16, 0, 16, 0);

            if (button is RoundedButton rounded)
                rounded.CornerRadius = 8;
        }

        /// <summary>Link-style button (language switch, small actions).</summary>
        public static void StyleLinkButton(Button button)
        {
            if (button == null) return;

            ApplyButtonLook(button, ButtonVisualRole.Link, SmallFont);
            button.AutoSize = true;

            if (button is RoundedButton rounded)
            {
                rounded.CornerRadius = 8;
                rounded.Height = 26;
            }
        }

        /// <summary>
        /// Shared button look: flat, rounded, themed, with hover / pressed states.
        /// A plain <see cref="Button"/> gets the flat fallback of the same colours
        /// so nothing breaks if a screen still creates one directly.
        /// </summary>
        private static void ApplyButtonLook(Button button, ButtonVisualRole role, Font font)
        {
            button.AutoSize = false;
            button.Cursor = Cursors.Hand;
            button.UseVisualStyleBackColor = false;
            button.TextAlign = ContentAlignment.MiddleCenter;
            button.Font = font;

            if (button is RoundedButton rounded)
            {
                rounded.Role = role;
                return;
            }

            Theme theme = _currentTheme;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = role == ButtonVisualRole.Secondary ? 1 : 0;

            switch (role)
            {
                case ButtonVisualRole.Primary:
                    button.BackColor = theme.Primary;
                    button.ForeColor = theme.TextOnPrimary;
                    button.FlatAppearance.MouseOverBackColor = theme.PrimaryLight;
                    button.FlatAppearance.MouseDownBackColor = theme.PrimaryDark;
                    button.FlatAppearance.BorderColor = theme.Primary;
                    break;

                case ButtonVisualRole.Danger:
                    button.BackColor = theme.Danger;
                    button.ForeColor = Color.White;
                    button.FlatAppearance.MouseOverBackColor = ColorMix.Lighten(theme.Danger, 0.10);
                    button.FlatAppearance.MouseDownBackColor = ColorMix.Darken(theme.Danger, 0.16);
                    button.FlatAppearance.BorderColor = theme.Danger;
                    break;

                case ButtonVisualRole.Nav:
                    button.BackColor = theme.NavBackground;
                    button.ForeColor = theme.NavText;
                    button.FlatAppearance.MouseOverBackColor = theme.NavHover;
                    button.FlatAppearance.MouseDownBackColor = theme.NavPressed;
                    button.FlatAppearance.BorderColor = theme.NavBackground;
                    break;

                case ButtonVisualRole.Link:
                    button.BackColor = Color.Transparent;
                    button.ForeColor = theme.Primary;
                    button.FlatAppearance.MouseOverBackColor = theme.PrimarySoft;
                    button.FlatAppearance.MouseDownBackColor = theme.PrimarySoft;
                    button.FlatAppearance.BorderColor = Color.Transparent;
                    break;

                default:
                    button.BackColor = theme.Surface;
                    button.ForeColor = theme.Primary;
                    button.FlatAppearance.BorderColor = theme.Primary;
                    button.FlatAppearance.MouseOverBackColor = theme.PrimarySoft;
                    button.FlatAppearance.MouseDownBackColor = ColorMix.Mix(Color.White, theme.Primary, 0.18);
                    break;
            }
        }

        /// <summary>
        /// Bottom action bar of a dialog (Save + Cancel).
        /// The bar is docked to the bottom of the form so the buttons are always
        /// visible, whatever the height of the form is.
        /// </summary>
        public static Panel CreateDialogButtonBar(params Control[] buttons)
        {
            var bar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 66,
                BackColor = _currentTheme.Surface,
                Padding = new Padding(24, 10, 24, 10)
            };

            // Thin separator line on top of the bar.
            var separator = new Panel
            {
                Dock = DockStyle.Top,
                Height = 1,
                BackColor = Border
            };

            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = false,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };

            if (buttons != null)
            {
                foreach (Control button in buttons)
                {
                    if (button != null)
                        flow.Controls.Add(button);
                }
            }

            bar.Controls.Add(flow);
            bar.Controls.Add(separator);
            return bar;
        }

        /// <summary>
        /// Toolbar / filter strip that wraps its controls instead of clipping them
        /// when the window is narrow (or in Arabic RTL layout).
        /// </summary>
        public static FlowLayoutPanel CreateToolbar()
        {
            return new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                AutoScroll = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
        }

        // ------------------------------------------------------------------
        //  Inputs
        // ------------------------------------------------------------------
        /// <summary>Standard text input (also used for ComboBox / DateTimePicker / NumericUpDown).</summary>
        public static void StyleTextBox(Control control)
        {
            if (control == null) return;

            control.Font = DefaultFont;
            control.ForeColor = TextPrimary;

            switch (control)
            {
                case TextBox textBox:
                    textBox.BorderStyle = BorderStyle.FixedSingle;
                    textBox.BackColor = Color.White;
                    textBox.AutoSize = false;
                    if (textBox.Height < MinControlHeight) textBox.Height = MinControlHeight;
                    textBox.GotFocus  += OnInputFocusGained;
                    textBox.LostFocus += OnInputFocusLost;
                    break;

                case MaskedTextBox maskedTextBox:
                    maskedTextBox.BorderStyle = BorderStyle.FixedSingle;
                    maskedTextBox.BackColor = Color.White;
                    maskedTextBox.AutoSize = false;
                    if (maskedTextBox.Height < MinControlHeight) maskedTextBox.Height = MinControlHeight;
                    maskedTextBox.GotFocus  += OnInputFocusGained;
                    maskedTextBox.LostFocus += OnInputFocusLost;
                    break;

                case ComboBox comboBox:
                    // Standard (themed) style: the flat style does not paint its
                    // border correctly in RTL (Arabic) layout.
                    comboBox.FlatStyle = FlatStyle.Standard;
                    comboBox.BackColor = Color.White;
                    comboBox.DropDownStyle = ComboBoxStyle.DropDownList;
                    comboBox.Height = MinControlHeight;
                    break;

                case DateTimePicker dateTimePicker:
                    dateTimePicker.Format = DateTimePickerFormat.Custom;
                    dateTimePicker.CustomFormat = Localization.DatePattern;
                    dateTimePicker.Font = DefaultFont;
                    dateTimePicker.Height = MinControlHeight;
                    break;

                case NumericUpDown numericUpDown:
                    numericUpDown.BorderStyle = BorderStyle.FixedSingle;
                    numericUpDown.BackColor = Color.White;
                    numericUpDown.TextAlign = HorizontalAlignment.Left;
                    numericUpDown.Height = MinControlHeight;
                    numericUpDown.GotFocus  += OnInputFocusGained;
                    numericUpDown.LostFocus += OnInputFocusLost;
                    break;

                case CheckBox checkBox:
                    checkBox.FlatStyle = FlatStyle.Flat;
                    checkBox.BackColor = Color.Transparent;
                    checkBox.ForeColor = TextPrimary;
                    break;

                case RadioButton radioButton:
                    radioButton.FlatStyle = FlatStyle.Flat;
                    radioButton.BackColor = Color.Transparent;
                    radioButton.ForeColor = TextPrimary;
                    break;

                case Label label:
                    label.ForeColor = TextPrimary;
                    break;
            }
        }

        // Focus-highlight helpers (highlight background on focus, restore on blur)
        private static void OnInputFocusGained(object? sender, EventArgs e)
        {
            if (sender is Control ctrl) ctrl.BackColor = _currentTheme.AccentSoft;
        }
        private static void OnInputFocusLost(object? sender, EventArgs e)
        {
            if (sender is Control ctrl) ctrl.BackColor = Color.White;
        }

        /// <summary>Field label shown above/next to an input.</summary>
        public static void StyleFieldLabel(Label label)
        {
            if (label == null) return;

            label.Font = BoldFont;      // 11 pt bold — always visible above a field
            label.ForeColor = TextPrimary;
            label.AutoSize = true;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.Margin = new Padding(0, 0, 0, 4);  // 4 px gap above the input
        }

        /// <summary>Small muted label (hints, counters). Minimum 10.5 pt.</summary>
        public static void StyleHintLabel(Label label)
        {
            if (label == null) return;

            label.Font = SmallFont;
            label.ForeColor = TextMuted;
            label.AutoSize = true;
        }

        /// <summary>
        /// Inline validation message in a calm red.
        /// Placed directly below the offending input field.
        /// </summary>
        public static void StyleValidationLabel(Label label)
        {
            if (label == null) return;

            label.Font = SmallFont;
            label.ForeColor = Danger;
            label.AutoSize = true;
            label.Visible = false;   // hidden until validation fires
        }

        /// <summary>Red warning label (allergy alert etc.).</summary>
        public static void StyleDangerLabel(Label label)
        {
            if (label == null) return;

            label.Font = BoldFont;
            label.ForeColor = Danger;
            label.BackColor = DangerLight;
            label.Padding = new Padding(SpaceXS, 6, SpaceXS, 6);
            label.AutoSize = true;
        }

        /// <summary>Section header label (13 pt, inside a card).</summary>
        public static void StyleSectionHeader(Label label)
        {
            if (label == null) return;

            label.Font = SectionHeaderFont;
            label.ForeColor = TextPrimary;
            label.AutoSize = true;
            label.Margin = new Padding(0, 0, 0, SpaceXS);
        }

        /// <summary>Screen title label (19 pt bold).</summary>
        public static void StyleTitleLabel(Label label)
        {
            if (label == null) return;

            label.Font = TitleFont;
            label.ForeColor = Maroon;
            label.AutoSize = true;
            label.TextAlign = ContentAlignment.MiddleLeft;
        }

        // ------------------------------------------------------------------
        //  Factory helpers
        // ------------------------------------------------------------------
        /// <summary>
        /// Creates a styled section-header label (13 pt bold) ready to place in a card.
        /// </summary>
        public static Label CreateSectionHeader(string text)
        {
            var lbl = new Label { Text = text };
            StyleSectionHeader(lbl);
            return lbl;
        }

        /// <summary>
        /// Creates an invisible inline validation label to place below an input.
        /// Call label.Text = message; label.Visible = true; to show it.
        /// </summary>
        public static Label CreateValidationLabel()
        {
            var lbl = new Label();
            StyleValidationLabel(lbl);
            return lbl;
        }

        /// <summary>
        /// Creates a centered empty-state panel (icon + friendly message + optional action button).
        /// Place it in a Dock=Fill panel; show/hide the whole panel.
        /// </summary>
        public static Panel CreateEmptyStatePanel(string message, Button? actionButton = null)
        {
            var container = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Color.Transparent
            };
            container.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            container.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            container.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));

            // Icon (Segoe MDL2 inbox glyph)
            var icon = new Label
            {
                Text = "\uE8A0",   // Segoe MDL2 Assets: Inbox
                Font = new Font("Segoe MDL2 Assets", 36F, FontStyle.Regular),
                ForeColor = _currentTheme.TextMuted,
                AutoSize = true,
                Anchor = AnchorStyles.None,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 0, 0, SpaceXS)
            };

            var inner = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = actionButton != null ? 3 : 2,
                Anchor = AnchorStyles.None,
                BackColor = Color.Transparent
            };
            inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lbl = new Label
            {
                Text = message,
                Font = DefaultFont,
                ForeColor = _currentTheme.TextMuted,
                AutoSize = true,
                Anchor = AnchorStyles.None,
                TextAlign = ContentAlignment.MiddleCenter,
                MaximumSize = new Size(600, 0),
                Margin = new Padding(0, 0, 0, SpaceXS),
                BackColor = Color.Transparent
            };

            inner.Controls.Add(icon, 0, 0);
            inner.Controls.Add(lbl,  0, 1);

            if (actionButton != null)
            {
                inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                actionButton.Anchor = AnchorStyles.None;
                actionButton.Margin = new Padding(0, SpaceSM, 0, 0);
                inner.Controls.Add(actionButton, 0, 2);
            }

            container.Controls.Add(inner, 0, 1);
            return container;
        }

        /// <summary>
        /// Applies a "Loading…" style to a label (muted text, italic hint).
        /// Place a label docked to Bottom or inside the toolbar; show/hide as needed.
        /// </summary>
        public static void StyleLoadingLabel(Label label)
        {
            if (label == null) return;

            label.Font = SmallFont;
            label.ForeColor = _currentTheme.TextMuted;
            label.AutoSize = true;
            label.BackColor = Color.Transparent;
        }

        // ------------------------------------------------------------------
        //  Glyph bitmap helper
        // ------------------------------------------------------------------

        /// <summary>
        /// Renders a Segoe MDL2 Assets glyph character into a square Bitmap
        /// of the given pixel size, in the specified colour.
        /// Used by the side-navigation so glyphs render correctly even though
        /// a button can only have one Font.
        /// </summary>
        /// <param name="glyph">A single Segoe MDL2 Assets Unicode character, e.g. "\uE80F".</param>
        /// <param name="size">Square side in pixels (typically 20–24).</param>
        /// <param name="color">Fill colour for the glyph.</param>
        public static Bitmap RenderGlyphBitmap(string glyph, int size, Color color)
        {
            var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.Transparent);
            g.SmoothingMode     = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

            // Try Segoe MDL2 Assets; fall back gracefully to Segoe UI if unavailable.
            string fontFamily = "Segoe MDL2 Assets";
            try
            {
                using var testFont = new Font(fontFamily, 10f);
                if (testFont.Name != fontFamily)
                    fontFamily = "Segoe UI";
            }
            catch { fontFamily = "Segoe UI"; }

            float fontSize = size * 0.62f;   // scale to fit nicely inside the square
            using var glyphFont = new Font(fontFamily, fontSize, FontStyle.Regular, GraphicsUnit.Pixel);
            using var brush    = new SolidBrush(color);
            var sf = new StringFormat
            {
                Alignment     = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                FormatFlags   = StringFormatFlags.NoWrap
            };
            g.DrawString(glyph, glyphFont, brush, new RectangleF(0, 0, size, size), sf);
            return bmp;
        }

        // ------------------------------------------------------------------
        //  Cards
        // ------------------------------------------------------------------
        private static readonly ConditionalWeakTable<Control, object> CardRegistry =
            new ConditionalWeakTable<Control, object>();

        /// <summary>True when the panel was styled as a card (used by the theme refresh).</summary>
        private static bool IsCard(Control control) => CardRegistry.TryGetValue(control, out _);

        /// <summary>
        /// Themed card panel with rounded corners and a thin border.
        /// The rounded region is kept in sync with the size of the panel.
        /// </summary>
        public static void StyleCard(Panel panel)
        {
            if (panel == null) return;

            panel.BackColor = _currentTheme.CardBackground;
            panel.BorderStyle = BorderStyle.None;
            if (panel.Padding == Padding.Empty)
                panel.Padding = new Padding(12);

            panel.Region?.Dispose();
            panel.Region = CreateRoundedRegion(
                new Rectangle(0, 0, Math.Max(1, panel.Width), Math.Max(1, panel.Height)),
                panel.LogicalToDeviceUnits(CardCornerRadius));

            if (CardRegistry.TryGetValue(panel, out _)) return;
            CardRegistry.Add(panel, new object());

            panel.SizeChanged += (_, _) =>
            {
                if (panel.IsDisposed) return;
                Region? old = panel.Region;
                panel.Region = CreateRoundedRegion(
                    new Rectangle(0, 0, Math.Max(1, panel.Width), Math.Max(1, panel.Height)),
                    panel.LogicalToDeviceUnits(CardCornerRadius));
                old?.Dispose();
            };

            panel.Paint += OnCardPaint;
        }

        private static void OnCardPaint(object? sender, PaintEventArgs e)
        {
            if (sender is not Panel panel || panel.Width <= 2 || panel.Height <= 2) return;

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle bounds = new Rectangle(1, 1, panel.Width - 3, panel.Height - 3);

            using GraphicsPath path = CreateRoundedPath(bounds, panel.LogicalToDeviceUnits(CardCornerRadius) - 1);
            using var pen = new Pen(_currentTheme.Border, 1f);
            e.Graphics.DrawPath(pen, path);
        }

        // ------------------------------------------------------------------
        //  DataGridView
        // ------------------------------------------------------------------
        /// <summary>
        /// Applies the mandatory grid style:
        /// themed header with white text, light-gray lines, alternating rows,
        /// read-only, full-row selection, rows cannot be resized by the user.
        /// </summary>
        public static void StyleGrid(DataGridView grid)
        {
            if (grid == null) return;

            Theme theme = _currentTheme;

            grid.BackgroundColor = theme.Surface;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = theme.GridLine;
            grid.EnableHeadersVisualStyles = false;

            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersHeight = 40;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersDefaultCellStyle.BackColor = theme.GridHeader;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = theme.TextOnPrimary;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = theme.GridHeader;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = theme.TextOnPrimary;
            grid.ColumnHeadersDefaultCellStyle.Font = BoldFont;
            grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(4, 0, 4, 0);

            grid.DefaultCellStyle.BackColor = theme.Surface;
            grid.DefaultCellStyle.ForeColor = theme.Text;

            // A selected row keeps a light theme tint with dark, readable text —
            // never a full dark fill (the old GridSelectionBack was a dark block).
            grid.DefaultCellStyle.SelectionBackColor = theme.SelectedRow;
            grid.DefaultCellStyle.SelectionForeColor = theme.Text;
            grid.DefaultCellStyle.Font = DefaultFont;
            grid.DefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.False;

            grid.AlternatingRowsDefaultCellStyle.BackColor = theme.GridAlternateRow;
            grid.AlternatingRowsDefaultCellStyle.ForeColor = theme.Text;
            grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = theme.SelectedRow;
            grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = theme.Text;

            grid.RowTemplate.Height = 48;        // 48 px — airy, easy to read (spec: 46-52 px)
            grid.RowTemplate.MinimumHeight = 40; // never shrink below 40 px
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.AllowUserToOrderColumns = false;
            grid.ReadOnly = true;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.ScrollBars = ScrollBars.Both;
            grid.StandardTab = true;

            // Every grid gets the shared row-hover tint (theme-driven). Attaching it
            // here means no screen can forget it; the call is idempotent.
            GridHover.Attach(grid);
        }

        /// <summary>
        /// Centers a grid column (used for numbers, dates and status columns).
        /// </summary>
        public static void CenterGridColumn(DataGridViewColumn? column)
        {
            if (column == null) return;
            column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        }

        /// <summary>
        /// Right-aligns a numeric column in LTR and left-aligns it in RTL.
        /// </summary>
        public static void AlignNumberColumn(DataGridViewColumn? column)
        {
            if (column == null) return;
            column.DefaultCellStyle.Alignment = Localization.IsRightToLeft
                ? DataGridViewContentAlignment.MiddleLeft
                : DataGridViewContentAlignment.MiddleRight;
        }

        /// <summary>Formats a grid column as money.</summary>
        public static void MoneyGridColumn(DataGridViewColumn? column)
        {
            if (column == null) return;
            column.DefaultCellStyle.Format = "N2";
            AlignNumberColumn(column);
        }
    }
}
