using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>One bar of <see cref="ReportBarChart"/>.</summary>
    public sealed class ReportChartItem
    {
        public string Label { get; init; } = string.Empty;
        public decimal Value { get; init; }
    }

    /// <summary>
    /// Simple bar chart drawn with GDI+ (no extra package).
    ///
    ///  - maroon bars on a white card, horizontal grid lines and a value axis,
    ///  - a label under every bar when they fit, otherwise every n-th bar,
    ///  - the value is written above the bar when there are only a few bars,
    ///  - title / empty text come from the localization dictionary, and Arabic is
    ///    drawn right-to-left (the bars keep their chronological order).
    /// </summary>
    public sealed class ReportBarChart : Control
    {
        private readonly List<ReportChartItem> _items = new List<ReportChartItem>();

        private string _title = string.Empty;
        private string _emptyText = string.Empty;

        public ReportBarChart()
        {
            DoubleBuffered = true;
            BackColor = UiStyle.CardBackground;
            ForeColor = UiStyle.TextPrimary;
            Font = UiStyle.DefaultFont;
            ResizeRedraw = true;
        }

        /// <summary>Replaces the bars and the texts, then repaints the chart.</summary>
        public void SetData(
            IReadOnlyList<ReportChartItem>? items,
            string? title = null,
            string? emptyText = null)
        {
            _items.Clear();

            if (items != null)
                _items.AddRange(items);

            _title = title ?? string.Empty;
            _emptyText = emptyText ?? string.Empty;

            Invalidate();
        }

        /// <summary>Number of bars currently displayed (diagnostics / verification).</summary>
        public int ItemCount => _items.Count;

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle bounds = ClientRectangle;
            if (bounds.Width <= 20 || bounds.Height <= 20) return;

            using (var borderPen = new Pen(UiStyle.Border, 1f))
                graphics.DrawRectangle(borderPen, 0, 0, bounds.Width - 1, bounds.Height - 1);

            // ---------------- Title ----------------
            const float titleHeight = 30f;
            RectangleF titleRect = new RectangleF(14f, 6f, bounds.Width - 28f, titleHeight);

            using (var titleFont = new Font(UiStyle.BoldFont.FontFamily, 10.5f, FontStyle.Bold))
            using (var titleBrush = new SolidBrush(UiStyle.Maroon))
            {
                DrawString(graphics, _title, titleFont, titleBrush, titleRect, true);
            }

            // ---------------- Empty state ----------------
            if (_items.Count == 0)
            {
                RectangleF emptyRect = new RectangleF(
                    14f,
                    titleHeight,
                    bounds.Width - 28f,
                    Math.Max(0f, bounds.Height - titleHeight - 12f));

                using var emptyFont = new Font(UiStyle.DefaultFont.FontFamily, 10f, FontStyle.Regular);
                using var emptyBrush = new SolidBrush(UiStyle.TextMuted);
                DrawString(graphics, _emptyText, emptyFont, emptyBrush, emptyRect, false, StringAlignment.Center);

                return;
            }

            // ---------------- Plot area ----------------
            decimal maxValue = 0m;
            foreach (ReportChartItem item in _items)
                if (item.Value > maxValue) maxValue = item.Value;

            if (maxValue <= 0m)
                maxValue = 1m;

            const float axisLabelWidth = 62f;
            const float bottomLabelsHeight = 34f;
            const float topPadding = 12f;
            const float rightPadding = 14f;

            float plotLeft = axisLabelWidth;
            float plotTop = titleHeight + topPadding;
            float plotRight = bounds.Width - rightPadding;
            float plotBottom = bounds.Height - bottomLabelsHeight;
            float plotWidth = Math.Max(10f, plotRight - plotLeft);
            float plotHeight = Math.Max(10f, plotBottom - plotTop);

            using (var axisPen = new Pen(UiStyle.GridLine, 1f))
            {
                // Four horizontal grid lines with their value labels.
                const int steps = 4;

                for (int step = 0; step <= steps; step++)
                {
                    float ratio = step / (float)steps;
                    float y = plotBottom - ratio * plotHeight;
                    decimal value = maxValue * (decimal)ratio;

                    graphics.DrawLine(axisPen, plotLeft, y, plotRight, y);

                    using var labelFont = new Font(UiStyle.SmallFont.FontFamily, 8f, FontStyle.Regular);
                    using var labelBrush = new SolidBrush(UiStyle.TextMuted);
                    var labelRect = new RectangleF(0f, y - 9f, axisLabelWidth - 8f, 18f);

                    DrawString(graphics, FormatAxisValue(value), labelFont, labelBrush,
                        labelRect, false, StringAlignment.Far);
                }
            }

            using (var baselinePen = new Pen(UiStyle.TextMuted, 1f))
                graphics.DrawLine(baselinePen, plotLeft, plotBottom, plotRight, plotBottom);

            // ---------------- Bars ----------------
            int count = _items.Count;
            float slotWidth = plotWidth / count;
            float barWidth = Math.Max(1f, slotWidth * (slotWidth >= 6f ? 0.72f : 0.9f));

            int labelStep = Math.Max(1, (int)Math.Ceiling(count / 12.0));
            bool showValues = count <= 14 && slotWidth >= 28f;

            using var barBrush = new SolidBrush(UiStyle.Maroon);
            using var barPen = new Pen(UiStyle.MaroonDark, 1f);
            using var labelFontBar = new Font(UiStyle.SmallFont.FontFamily, 8f, FontStyle.Regular);
            using var valueFont = new Font(UiStyle.SmallFont.FontFamily, 8f, FontStyle.Bold);
            using var labelBrushBar = new SolidBrush(UiStyle.TextMuted);
            using var valueBrush = new SolidBrush(UiStyle.MaroonDark);

            for (int index = 0; index < count; index++)
            {
                ReportChartItem item = _items[index];

                float center = plotLeft + slotWidth * index + slotWidth / 2f;
                float barHeight = maxValue <= 0m
                    ? 0f
                    : (float)(item.Value / maxValue) * plotHeight;

                if (item.Value <= 0m) barHeight = 0f;

                var barRect = new RectangleF(
                    center - barWidth / 2f,
                    plotBottom - barHeight,
                    barWidth,
                    Math.Max(0f, barHeight));

                if (barRect.Height >= 1f)
                {
                    graphics.FillRectangle(barBrush, barRect);
                    if (barWidth >= 6f)
                        graphics.DrawRectangle(barPen, barRect.X, barRect.Y, barRect.Width, barRect.Height);
                }

                // Value above the bar (only when the bars are wide enough).
                if (showValues && item.Value > 0m)
                {
                    var valueRect = new RectangleF(center - slotWidth / 2f, barRect.Y - 17f, slotWidth, 16f);
                    DrawString(graphics, FormatAxisValue(item.Value), valueFont, valueBrush,
                        valueRect, false, StringAlignment.Center);
                }

                // Axis label.
                bool showLabel = index % labelStep == 0 || index == count - 1;

                // Never draw the last label on top of the previous one.
                if (index == count - 1 && labelStep > 1 && (index - 1) % labelStep == 0)
                    showLabel = false;

                if (!showLabel) continue;

                var itemLabelRect = new RectangleF(
                    center - Math.Max(slotWidth, 44f) / 2f,
                    plotBottom + 4f,
                    Math.Max(slotWidth, 44f),
                    18f);

                DrawString(graphics, item.Label, labelFontBar, labelBrushBar,
                    itemLabelRect, false, StringAlignment.Center);
            }
        }

        /// <summary>Compact value of the axis / bar (no decimals).</summary>
        private static string FormatAxisValue(decimal value)
        {
            return value.ToString("N0", Localization.FormatCulture);
        }

        /// <summary>Draws a single line, mirrored when the UI is Arabic.</summary>
        private static void DrawString(
            Graphics graphics,
            string? text,
            Font font,
            Brush brush,
            RectangleF rectangle,
            bool boldTitle,
            StringAlignment alignment = StringAlignment.Near)
        {
            if (string.IsNullOrEmpty(text) || rectangle.Width <= 0 || rectangle.Height <= 0) return;

            using var format = new StringFormat
            {
                Alignment = alignment,
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap
            };

            if (L.IsRtl)
            {
                format.FormatFlags |= StringFormatFlags.DirectionRightToLeft;

                // The title starts at the right edge in Arabic.
                if (boldTitle && alignment == StringAlignment.Near)
                    format.Alignment = StringAlignment.Far;
            }

            graphics.DrawString(text, font, brush, rectangle, format);
        }
    }
}
