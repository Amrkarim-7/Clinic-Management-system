using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ClinicManagement.Helpers
{
    /// <summary>Visual role of a <see cref="RoundedButton"/>.</summary>
    public enum ButtonVisualRole
    {
        /// <summary>Filled main-action button (primary theme colour).</summary>
        Primary,

        /// <summary>Light button with a themed border (secondary action).</summary>
        Secondary,

        /// <summary>Red button for destructive actions (delete / cancel).</summary>
        Danger,

        /// <summary>Side navigation entry (dark background, light text).</summary>
        Nav,

        /// <summary>Link-style button (transparent background).</summary>
        Link
    }

    /// <summary>
    /// Modern flat button with soft, anti-aliased rounded corners.
    ///
    /// The control draws itself (rounded background, optional border, text and
    /// image) so a single implementation gives every screen the same look.
    /// Colours always come from <see cref="UiStyle.CurrentTheme"/> through the
    /// <see cref="Role"/>, which means a theme change is visible immediately
    /// without rebuilding the screens. A BackColor assigned by the caller is
    /// honoured as an explicit fill colour.
    ///
    /// Works in RTL (Arabic) and LTR (English) and scales its radius with the DPI.
    /// </summary>
    public class RoundedButton : Button
    {
        /// <summary>Default corner radius in logical pixels.</summary>
        public const int DefaultCornerRadius = 9;

        private bool _roleAssigned;
        private bool _customFill;
        private bool _applyingRoleColors;
        private bool _hover;
        private bool _pressed;

        public RoundedButton()
        {
            SetStyle(ControlStyles.UserPaint
                     | ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor, true);

            DoubleBuffered = true;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            AutoSize = false;
            Size = new Size(96, 38);

            // The default fill can be replaced by a role fill at any time.
            base.BackColor = UiStyle.CurrentTheme.Surface;
        }

        /// <summary>Corner radius in logical pixels (about 8 - 10 px by design).</summary>
        public int CornerRadius { get; set; } = DefaultCornerRadius;

        /// <summary>Visual role of the button (filled, light, danger, navigation, link).</summary>
        public ButtonVisualRole Role
        {
            get => _role;
            set
            {
                _role = value;
                _roleAssigned = true;
                ApplyRoleColors();
            }
        }
        private ButtonVisualRole _role = ButtonVisualRole.Secondary;

        /// <summary>True for the selected entry of the side navigation.</summary>
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                Invalidate();
            }
        }
        private bool _isSelected;

        /// <summary>True when the caller assigned an explicit fill colour.</summary>
        public bool HasCustomFill => _customFill;

        /// <summary>Clears an explicit fill colour and returns to the role colours.</summary>
        public void ClearCustomFill()
        {
            _customFill = false;
            ApplyRoleColors();
        }

        /// <summary>
        /// Applies the standard colours (fill + text) of the current role.
        /// Called by the UiStyle helpers and after a theme change.
        /// </summary>
        internal void ApplyRoleColors()
        {
            if (!_roleAssigned) return;

            Theme theme = UiStyle.CurrentTheme;

            _applyingRoleColors = true;
            try
            {
                base.BackColor = ResolveFill(theme);
                ForeColor = ResolveFore(theme);
                FlatAppearance.BorderColor = Role == ButtonVisualRole.Secondary ? theme.Primary : theme.Primary;
                FlatAppearance.BorderSize = Role == ButtonVisualRole.Secondary ? 1 : 0;
                _customFill = false;
            }
            finally
            {
                _applyingRoleColors = false;
            }

            Invalidate();
        }

        /// <summary>Re-reads the theme colours after a global theme change.</summary>
        internal void RefreshThemeColors()
        {
            if (!_customFill)
                ApplyRoleColors();
            else
                Invalidate();
        }

        public override Color BackColor
        {
            get => base.BackColor;
            set
            {
                base.BackColor = value;
                if (!_applyingRoleColors && _roleAssigned)
                    _customFill = true;
                Invalidate();
            }
        }

        // ------------------------------------------------------------------
        //  Painting
        // ------------------------------------------------------------------
        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            // The rounded shape is painted by OnPaint; the corners must show the
            // background of the parent, so nothing is painted here.
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme theme = UiStyle.CurrentTheme;
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Rectangle bounds = new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height));
            Color parentColor = UiStyle.GetParentBackColor(this);
            Color fill = ResolveFill(theme);
            Color fore = ResolveFore(theme);
            bool transparent = fill.IsEmpty || fill == Color.Transparent;

            // 1) Background of the parent so the rounded corners blend in.
            using (var backgroundBrush = new SolidBrush(parentColor))
                graphics.FillRectangle(backgroundBrush, bounds);

            int radius = LogicalToDeviceUnits(Math.Max(2, CornerRadius));
            Rectangle shape = new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);

            using (GraphicsPath path = UiStyle.CreateRoundedPath(shape, radius))
            {
                // 2) Rounded fill.
                if (!transparent)
                {
                    using var fillBrush = new SolidBrush(fill);
                    graphics.FillPath(fillBrush, path);
                }

                // 3) Optional border (secondary buttons).
                if (Role == ButtonVisualRole.Secondary || Role == ButtonVisualRole.Link)
                {
                    Color borderColor = Role == ButtonVisualRole.Secondary
                        ? (Enabled ? theme.Primary : theme.Border)
                        : (_hover || _pressed ? theme.PrimarySoft : Color.Empty);

                    if (!borderColor.IsEmpty)
                    {
                        using var borderPen = new Pen(borderColor, 1f);
                        graphics.DrawPath(borderPen, path);
                    }
                }
            }

            // 4) Text and optional image.
            DrawContent(graphics, bounds, fore, radius);

            // 5) Focus rectangle.
            if (Focused && ShowFocusCues)
            {
                Rectangle focus = Rectangle.Inflate(shape, -LogicalToDeviceUnits(4), -LogicalToDeviceUnits(4));
                ControlPaint.DrawFocusRectangle(graphics, focus, fore, fill.IsEmpty ? parentColor : fill);
            }
        }

        private void DrawContent(Graphics graphics, Rectangle bounds, Color fore, int radius)
        {
            const TextFormatFlags baseFlags =
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

            TextFormatFlags flags = baseFlags;
            if (RightToLeft == RightToLeft.Yes)
                flags |= TextFormatFlags.RightToLeft;

            int horizontalPadding = LogicalToDeviceUnits(10);
            Rectangle content = Rectangle.Inflate(bounds, -horizontalPadding, 0);

            // Image support (navigation icons).
            Image? image = Image;
            if (image != null)
            {
                int imageSize = Math.Min(LogicalToDeviceUnits(20), Math.Max(0, bounds.Height - LogicalToDeviceUnits(12)));
                bool imageOnLeft = RightToLeft != RightToLeft.Yes;
                Rectangle imageBounds = new Rectangle(
                    imageOnLeft ? content.Left : content.Right - imageSize,
                    bounds.Top + (bounds.Height - imageSize) / 2,
                    imageSize,
                    imageSize);

                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(image, imageBounds);

                int shift = imageSize + LogicalToDeviceUnits(6);
                content = imageOnLeft
                    ? new Rectangle(content.Left + shift, content.Top, Math.Max(0, content.Width - shift), content.Height)
                    : new Rectangle(content.Left, content.Top, Math.Max(0, content.Width - shift), content.Height);
            }

            switch (TextAlign)
            {
                case ContentAlignment.MiddleRight:
                    flags |= TextFormatFlags.Right;
                    break;
                case ContentAlignment.MiddleCenter:
                case ContentAlignment.TopCenter:
                case ContentAlignment.BottomCenter:
                    flags |= TextFormatFlags.HorizontalCenter;
                    break;
                default:
                    flags |= TextFormatFlags.Left;
                    break;
            }

            if (string.IsNullOrEmpty(Text)) return;

            TextRenderer.DrawText(graphics, Text, Font, content, fore, flags);
        }

        // ------------------------------------------------------------------
        //  Colours
        // ------------------------------------------------------------------
        private Color ResolveFill(Theme theme)
        {
            bool enabled = Enabled;
            Color hover = Color.Empty;

            // An explicit fill colour set by the caller wins (navigation highlight).
            if (_customFill)
            {
                Color custom = base.BackColor;
                if (custom == Color.Transparent) return custom;

                if (_pressed) return ColorMix.Darken(custom, 0.14);
                if (_hover) return ColorMix.Lighten(custom, 0.10);
                return custom;
            }

            Color fill;
            switch (Role)
            {
                case ButtonVisualRole.Primary:
                    fill = _pressed ? theme.PrimaryDark : _hover ? theme.PrimaryLight : theme.Primary;
                    break;

                case ButtonVisualRole.Danger:
                    fill = _pressed
                        ? ColorMix.Darken(theme.Danger, 0.16)
                        : _hover ? ColorMix.Lighten(theme.Danger, 0.10) : theme.Danger;
                    break;

                case ButtonVisualRole.Secondary:
                    fill = _pressed
                        ? ColorMix.Mix(Color.White, theme.Primary, 0.18)
                        : _hover ? theme.PrimarySoft : theme.Surface;
                    break;

                case ButtonVisualRole.Nav:
                    if (IsSelected)
                        fill = _pressed ? theme.PrimaryDark : _hover ? theme.PrimaryLight : theme.Primary;
                    else
                        fill = _pressed ? theme.NavPressed : _hover ? theme.NavHover : theme.NavBackground;
                    break;

                case ButtonVisualRole.Link:
                    fill = _pressed
                        ? ColorMix.Mix(Color.White, theme.Primary, 0.20)
                        : _hover ? theme.PrimarySoft : Color.Transparent;
                    break;

                default:
                    fill = theme.Surface;
                    break;
            }

            if (!enabled)
                fill = ColorMix.Mix(fill, UiStyle.GetParentBackColor(this), 0.55);

            return fill;
        }

        private Color ResolveFore(Theme theme)
        {
            Color fore = Role switch
            {
                ButtonVisualRole.Primary => theme.TextOnPrimary,
                ButtonVisualRole.Danger => Color.White,
                ButtonVisualRole.Secondary => theme.Primary,
                ButtonVisualRole.Nav => IsSelected ? theme.TextOnPrimary : theme.NavText,
                ButtonVisualRole.Link => theme.Primary,
                _ => theme.Text
            };

            if (!Enabled)
                fore = ColorMix.Mix(fore, theme.Surface, 0.55);

            return fore;
        }

        // ------------------------------------------------------------------
        //  Mouse / keyboard state
        // ------------------------------------------------------------------
        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            if (mevent.Button == MouseButtons.Left)
            {
                _pressed = true;
                Invalidate();
            }

            base.OnMouseDown(mevent);
        }

        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            if (_pressed)
            {
                _pressed = false;
                Invalidate();
            }

            base.OnMouseUp(mevent);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnKeyDown(KeyEventArgs kevent)
        {
            if (kevent.KeyCode == Keys.Space)
            {
                _pressed = true;
                Invalidate();
            }

            base.OnKeyDown(kevent);
        }

        protected override void OnKeyUp(KeyEventArgs kevent)
        {
            if (_pressed)
            {
                _pressed = false;
                Invalidate();
            }

            base.OnKeyUp(kevent);
        }
    }
}
