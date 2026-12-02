using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Flat KPI card used by the dashboard and the financial reports:
    /// a muted caption with a large maroon value, white card with a thin border.
    /// </summary>
    public sealed class KpiCard : Panel
    {
        private readonly Label _caption;
        private readonly Label _value;

        public KpiCard()
        {
            SetStyle(ControlStyles.UserPaint
                     | ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor, true);

            BackColor = UiStyle.CardBackground;
            BorderStyle = BorderStyle.None;
            Size = new Size(232, 102);
            Margin = new Padding(0, 0, 12, 12);
            Padding = new Padding(14, 10, 14, 8);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            _caption = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };

            _value = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiStyle.KpiValueFont,
                ForeColor = UiStyle.Maroon,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };

            layout.Controls.Add(_caption, 0, 0);
            layout.Controls.Add(_value, 0, 1);
            Controls.Add(layout);
        }

        /// <summary>Caption of the card (localized).</summary>
        public string Caption
        {
            get => _caption.Text;
            set => _caption.Text = value ?? string.Empty;
        }

        /// <summary>Formatted value of the card.</summary>
        public string Value
        {
            get => _value.Text;
            set => _value.Text = value ?? string.Empty;
        }

        /// <summary>Colour of the value (maroon by default, red for a negative net income).</summary>
        public Color ValueColor
        {
            get => _value.ForeColor;
            set => _value.ForeColor = value;
        }

        /// <summary>Mirrors the internal alignment for Arabic (RTL) layout.</summary>
        public void ApplyDirection()
        {
            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            _caption.TextAlign = alignment;
            _value.TextAlign = alignment;
        }

        // ------------------------------------------------------------------
        //  Rounded card painting (anti-aliased, follows the current theme)
        // ------------------------------------------------------------------
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            // The corners must show the background of the parent container.
            using (var parentBrush = new SolidBrush(UiStyle.GetParentBackColor(this)))
                graphics.FillRectangle(parentBrush, ClientRectangle);

            if (Width <= 2 || Height <= 2) return;

            Rectangle bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = UiStyle.CreateRoundedPath(bounds, LogicalToDeviceUnits(UiStyle.CardCornerRadius));

            using (var surfaceBrush = new SolidBrush(UiStyle.CardBackground))
                graphics.FillPath(surfaceBrush, path);

            using var borderPen = new Pen(UiStyle.Border, 1f);
            graphics.DrawPath(borderPen, path);
        }
    }
}
