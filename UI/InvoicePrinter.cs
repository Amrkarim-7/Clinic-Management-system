using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Invoice / receipt printing with System.Drawing.Printing.
    ///
    ///  - <see cref="PreviewA4"/> and <see cref="PreviewThermal"/> open a
    ///    PrintPreviewDialog (the user can print from there),
    ///  - <see cref="PrintA4"/> / <see cref="PrintThermal"/> print directly,
    ///  - both documents are produced by <see cref="BuildA4Document"/> /
    ///    <see cref="BuildThermalDocument"/> and rendered by
    ///    <see cref="DrawInvoice"/>, so the layout can be rendered into any
    ///    Graphics (the automated verification uses a bitmap),
    ///  - the page contains the clinic header (name, address, phone, logo), the
    ///    queue number, the patient, the amounts and the payment state,
    ///  - Arabic pages are drawn right-to-left (StringFormatFlags.DirectionRightToLeft),
    ///    so the layout is mirrored exactly like the application.
    /// </summary>
    public static class InvoicePrinter
    {
        /// <summary>Custom 80 mm receipt roll (PaperSize is expressed in 1/100 inch).</summary>
        private const int ThermalPaperWidth = 315;

        /// <summary>Height of one receipt page (about 5 inch, enough for the whole invoice).</summary>
        private const int ThermalPaperHeight = 520;

        /// <summary>A4 paper size in 1/100 inch.</summary>
        private const int A4PaperWidth = 827;
        private const int A4PaperHeight = 1169;

        private const string FontFamily = "Segoe UI";

        // ------------------------------------------------------------------
        //  Documents
        // ------------------------------------------------------------------
        /// <summary>Builds the A4 invoice document (paper, margins, print handler).</summary>
        public static PrintDocument BuildA4Document(Invoice invoice, Clinic clinic)
        {
            return BuildDocument(invoice, clinic, false);
        }

        /// <summary>Builds the 80 mm thermal receipt document.</summary>
        public static PrintDocument BuildThermalDocument(Invoice invoice, Clinic clinic)
        {
            return BuildDocument(invoice, clinic, true);
        }

        /// <summary>Shows the A4 invoice in a print preview dialog.</summary>
        public static void PreviewA4(Invoice invoice, Clinic clinic, IWin32Window? owner = null)
        {
            ShowPreview(BuildA4Document(invoice, clinic), owner);
        }

        /// <summary>Shows the 80 mm receipt in a print preview dialog.</summary>
        public static void PreviewThermal(Invoice invoice, Clinic clinic, IWin32Window? owner = null)
        {
            ShowPreview(BuildThermalDocument(invoice, clinic), owner);
        }

        /// <summary>Prints the A4 invoice directly. Returns false when printing failed.</summary>
        public static bool PrintA4(Invoice invoice, Clinic clinic)
        {
            return PrintDocumentSilently(BuildA4Document(invoice, clinic));
        }

        /// <summary>Prints the 80 mm receipt directly. Returns false when printing failed.</summary>
        public static bool PrintThermal(Invoice invoice, Clinic clinic)
        {
            return PrintDocumentSilently(BuildThermalDocument(invoice, clinic));
        }

        // ------------------------------------------------------------------
        //  Rendering (public so a bitmap render can be verified without a printer)
        // ------------------------------------------------------------------
        /// <summary>
        /// Renders one invoice page into <paramref name="graphics"/> inside
        /// <paramref name="bounds"/> (A4 or 80 mm layout).
        /// </summary>
        public static void DrawInvoice(Graphics graphics, Rectangle bounds, Invoice invoice, Clinic clinic, bool thermal)
        {
            if (graphics == null || invoice == null || clinic == null) return;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            if (thermal)
                DrawThermal(graphics, bounds, invoice, clinic);
            else
                DrawA4(graphics, bounds, invoice, clinic);
        }

        // ------------------------------------------------------------------
        //  A4 layout
        // ------------------------------------------------------------------
        private static void DrawA4(Graphics graphics, Rectangle bounds, Invoice invoice, Clinic clinic)
        {
            bool rtl = L.IsRtl;
            float left = bounds.Left;
            float width = bounds.Width;
            float y = bounds.Top;

            using var clinicFont = new Font(FontFamily, 20f, FontStyle.Bold, GraphicsUnit.Point);
            using var titleFont = new Font(FontFamily, 16f, FontStyle.Bold, GraphicsUnit.Point);
            using var bodyFont = new Font(FontFamily, 11f, FontStyle.Regular, GraphicsUnit.Point);
            using var boldFont = new Font(FontFamily, 11f, FontStyle.Bold, GraphicsUnit.Point);
            using var metaFont = new Font(FontFamily, 9.5f, FontStyle.Regular, GraphicsUnit.Point);
            using var smallFont = new Font(FontFamily, 8.5f, FontStyle.Regular, GraphicsUnit.Point);

            using var maroonBrush = new SolidBrush(UiStyle.Maroon);
            using var foreBrush = new SolidBrush(UiStyle.TextPrimary);
            using var mutedBrush = new SolidBrush(UiStyle.TextMuted);

            // ---------------- Clinic header (logo + name / address / phone) ----------------
            float logoHeight = 62f;
            float textLeft = left;
            float textWidth = width;

            using (Image? logo = TryLoadLogo(clinic.LogoPath))
            {
                if (logo != null)
                {
                    float logoWidth = logo.Width * (logoHeight / Math.Max(1f, logo.Height));
                    logoWidth = Math.Min(logoWidth, 120f);

                    float logoX = rtl ? bounds.Right - logoWidth : left;
                    graphics.DrawImage(logo, new RectangleF(logoX, y, logoWidth, logoHeight));

                    textWidth = Math.Max(120f, width - logoWidth - 14f);
                    textLeft = rtl ? left : left + logoWidth + 14f;
                }
            }

            float textY = y;
            DrawText(graphics, clinic.ClinicName, clinicFont, maroonBrush,
                new RectangleF(textLeft, textY, textWidth, 34f), StringAlignment.Near);
            textY += 34f;

            if (!string.IsNullOrWhiteSpace(clinic.Address))
            {
                DrawText(graphics, clinic.Address, metaFont, foreBrush,
                    new RectangleF(textLeft, textY, textWidth, 18f), StringAlignment.Near);
            }
            textY += 18f;

            if (!string.IsNullOrWhiteSpace(clinic.Phone))
            {
                DrawText(graphics, L.T("common.phone") + ": " + clinic.Phone, metaFont, foreBrush,
                    new RectangleF(textLeft, textY, textWidth, 18f), StringAlignment.Near);
            }
            textY += 18f;

            y += Math.Max(logoHeight, textY - y) + 12f;

            using (var rulePen = new Pen(UiStyle.Maroon, 2f))
                graphics.DrawLine(rulePen, left, y, bounds.Right, y);
            y += 16f;

            // ---------------- Title ----------------
            DrawText(graphics, L.T("billing.invoiceTitle"), titleFont, maroonBrush,
                new RectangleF(left, y, width, 30f), StringAlignment.Center);
            y += 44f;

            // ---------------- Invoice meta (3 columns) ----------------
            float metaWidth = width / 3f;
            DrawMetaColumn(graphics, 0, metaWidth, left, width, y, rtl, metaFont, foreBrush,
                L.T("billing.invoiceNumber") + ": " + invoice.InvoiceID.ToString(Localization.FormatCulture));
            DrawMetaColumn(graphics, 1, metaWidth, left, width, y, rtl, metaFont, foreBrush,
                L.T("billing.invoiceDate") + ": " + Localization.FormatDate(invoice.InvoiceDate));
            DrawMetaColumn(graphics, 2, metaWidth, left, width, y, rtl, metaFont, foreBrush,
                L.T("billing.queueNumber") + ": " + invoice.DailyQueueNumber.ToString(Localization.FormatCulture));
            y += 26f;

            DrawMetaColumn(graphics, 0, metaWidth, left, width, y, rtl, metaFont, foreBrush,
                L.T("billing.queueDate") + ": " + Localization.FormatDate(invoice.QueueDate));
            DrawMetaColumn(graphics, 1, metaWidth, left, width, y, rtl, metaFont, foreBrush,
                L.T("billing.paymentMethod") + ": " + L.T(PaymentMethods.ToDisplayKey(invoice.PaymentMethod)));
            y += 34f;

            // ---------------- Patient ----------------
            DrawText(graphics, L.T("billing.patientName") + ": " + (invoice.PatientName ?? string.Empty),
                boldFont, foreBrush, new RectangleF(left, y, width, 24f), StringAlignment.Near);
            y += 32f;

            // ---------------- Amount table ----------------
            var rows = new List<(string Label, string Value, bool Emphasized)>
            {
                (L.T("billing.examFee"), Localization.FormatMoney(invoice.ExamFee), false),
                (L.T("billing.discount"), Localization.FormatMoney(invoice.Discount), false),
                (L.T("billing.total"), Localization.FormatMoney(invoice.TotalAmount), true),
                (L.T("billing.amountPaid"), Localization.FormatMoney(invoice.AmountPaid), false),
                (L.T("billing.remaining"), Localization.FormatMoney(invoice.Remaining), true)
            };

            y = DrawAmountTable(graphics, left, width, y, rtl, rows, bodyFont, boldFont, metaFont, foreBrush);
            y += 18f;

            // ---------------- Payment state ----------------
            DrawText(graphics, L.T("billing.paymentStatus") + ": " +
                               L.T(InvoiceStatuses.ToDisplayKey(invoice.PaymentStatus)),
                boldFont, foreBrush, new RectangleF(left, y, width, 22f), StringAlignment.Near);
            y += 24f;

            DrawText(graphics, L.T("common.createdBy") + ": " + (invoice.CreatedByName ?? string.Empty),
                metaFont, foreBrush, new RectangleF(left, y, width, 20f), StringAlignment.Near);
            y += 22f;

            if (invoice.IsCancelled && !string.IsNullOrWhiteSpace(invoice.CancelReason))
            {
                DrawText(graphics, L.T("billing.cancelReason") + ": " + invoice.CancelReason,
                    metaFont, foreBrush, new RectangleF(left, y, width, 20f), StringAlignment.Near);
            }

            // ---------------- Footer ----------------
            float footerY = bounds.Bottom - 44f;
            DrawText(graphics, L.T("billing.thankYou"), bodyFont, maroonBrush,
                new RectangleF(left, footerY, width, 22f), StringAlignment.Center);

            DrawText(graphics, L.T("billing.printedOn", Localization.FormatDateTime(DateTime.Now)),
                smallFont, mutedBrush, new RectangleF(left, footerY + 22f, width, 18f), StringAlignment.Center);
        }

        /// <summary>Draws one of the three mirrored meta columns of the A4 page.</summary>
        private static void DrawMetaColumn(
            Graphics graphics,
            int index,
            float columnWidth,
            float left,
            float width,
            float y,
            bool rtl,
            Font font,
            Brush brush,
            string text)
        {
            float x = rtl
                ? left + width - (index + 1) * columnWidth
                : left + index * columnWidth;

            DrawText(graphics, text, font, brush, new RectangleF(x, y, columnWidth, 20f), StringAlignment.Near);
        }

        // ------------------------------------------------------------------
        //  80 mm thermal layout
        // ------------------------------------------------------------------
        private static void DrawThermal(Graphics graphics, Rectangle bounds, Invoice invoice, Clinic clinic)
        {
            bool rtl = L.IsRtl;
            float left = bounds.Left;
            float width = bounds.Width;
            float y = bounds.Top;

            using var clinicFont = new Font(FontFamily, 11f, FontStyle.Bold, GraphicsUnit.Point);
            using var titleFont = new Font(FontFamily, 12f, FontStyle.Bold, GraphicsUnit.Point);
            using var bigFont = new Font(FontFamily, 17f, FontStyle.Bold, GraphicsUnit.Point);
            using var bodyFont = new Font(FontFamily, 8.5f, FontStyle.Regular, GraphicsUnit.Point);
            using var boldFont = new Font(FontFamily, 9f, FontStyle.Bold, GraphicsUnit.Point);
            using var smallFont = new Font(FontFamily, 7.5f, FontStyle.Regular, GraphicsUnit.Point);

            using var maroonBrush = new SolidBrush(UiStyle.Maroon);
            using var foreBrush = new SolidBrush(UiStyle.TextPrimary);

            // ---------------- Clinic header ----------------
            DrawText(graphics, clinic.ClinicName, clinicFont, maroonBrush,
                new RectangleF(left, y, width, 18f), StringAlignment.Center);
            y += 18f;

            if (!string.IsNullOrWhiteSpace(clinic.Address))
            {
                DrawText(graphics, clinic.Address, smallFont, foreBrush,
                    new RectangleF(left, y, width, 12f), StringAlignment.Center);
                y += 12f;
            }

            if (!string.IsNullOrWhiteSpace(clinic.Phone))
            {
                DrawText(graphics, L.T("common.phone") + ": " + clinic.Phone, smallFont, foreBrush,
                    new RectangleF(left, y, width, 12f), StringAlignment.Center);
                y += 12f;
            }

            DrawSeparator(graphics, left, width, ref y);

            // ---------------- Title + queue number ----------------
            DrawText(graphics, L.T("billing.receipt"), titleFont, maroonBrush,
                new RectangleF(left, y, width, 18f), StringAlignment.Center);
            y += 20f;

            DrawText(graphics, invoice.DailyQueueNumber.ToString(Localization.FormatCulture),
                bigFont, maroonBrush, new RectangleF(left, y, width, 26f), StringAlignment.Center);
            y += 26f;

            DrawText(graphics, L.T("billing.queueNumber"), smallFont, foreBrush,
                new RectangleF(left, y, width, 12f), StringAlignment.Center);
            y += 14f;

            DrawSeparator(graphics, left, width, ref y);

            // ---------------- Invoice / patient ----------------
            DrawThermalRow(graphics, L.T("billing.invoiceNumber"), invoice.InvoiceID.ToString(Localization.FormatCulture),
                smallFont, smallFont, foreBrush, left, width, ref y, rtl);
            DrawThermalRow(graphics, L.T("billing.invoiceDate"), Localization.FormatDate(invoice.InvoiceDate),
                smallFont, smallFont, foreBrush, left, width, ref y, rtl);
            DrawThermalRow(graphics, L.T("billing.queueDate"), Localization.FormatDate(invoice.QueueDate),
                smallFont, smallFont, foreBrush, left, width, ref y, rtl);
            DrawThermalRow(graphics, L.T("billing.patientName"), invoice.PatientName ?? string.Empty,
                smallFont, boldFont, foreBrush, left, width, ref y, rtl);

            DrawSeparator(graphics, left, width, ref y);

            // ---------------- Amounts ----------------
            DrawThermalRow(graphics, L.T("billing.examFee"), Localization.FormatMoney(invoice.ExamFee),
                bodyFont, bodyFont, foreBrush, left, width, ref y, rtl);
            DrawThermalRow(graphics, L.T("billing.discount"), Localization.FormatMoney(invoice.Discount),
                bodyFont, bodyFont, foreBrush, left, width, ref y, rtl);
            DrawThermalRow(graphics, L.T("billing.total"), Localization.FormatMoney(invoice.TotalAmount),
                boldFont, boldFont, foreBrush, left, width, ref y, rtl);
            DrawThermalRow(graphics, L.T("billing.amountPaid"), Localization.FormatMoney(invoice.AmountPaid),
                bodyFont, bodyFont, foreBrush, left, width, ref y, rtl);
            DrawThermalRow(graphics, L.T("billing.remaining"), Localization.FormatMoney(invoice.Remaining),
                boldFont, boldFont, foreBrush, left, width, ref y, rtl);

            DrawSeparator(graphics, left, width, ref y);

            // ---------------- Payment state ----------------
            DrawThermalRow(graphics, L.T("billing.paymentStatus"),
                L.T(InvoiceStatuses.ToDisplayKey(invoice.PaymentStatus)),
                smallFont, boldFont, foreBrush, left, width, ref y, rtl);
            DrawThermalRow(graphics, L.T("billing.paymentMethod"),
                L.T(PaymentMethods.ToDisplayKey(invoice.PaymentMethod)),
                smallFont, smallFont, foreBrush, left, width, ref y, rtl);

            if (invoice.IsCancelled && !string.IsNullOrWhiteSpace(invoice.CancelReason))
            {
                DrawThermalRow(graphics, L.T("billing.cancelReason"), invoice.CancelReason,
                    smallFont, smallFont, foreBrush, left, width, ref y, rtl);
            }

            DrawSeparator(graphics, left, width, ref y);

            // ---------------- Footer ----------------
            DrawText(graphics, L.T("billing.thankYou"), bodyFont, maroonBrush,
                new RectangleF(left, y, width, 14f), StringAlignment.Center);
            y += 16f;

            DrawText(graphics, L.T("billing.printedOn", Localization.FormatDateTime(DateTime.Now)),
                smallFont, foreBrush, new RectangleF(left, y, width, 12f), StringAlignment.Center);
        }

        /// <summary>Draws a dashed separator line and advances <paramref name="y"/>.</summary>
        private static void DrawSeparator(Graphics graphics, float left, float width, ref float y)
        {
            y += 3f;

            using var pen = new Pen(UiStyle.TextMuted, 1f) { DashStyle = DashStyle.Dash };
            graphics.DrawLine(pen, left, y, left + width, y);

            y += 7f;
        }

        /// <summary>Draws one label/value line of the receipt (mirrored in RTL).</summary>
        private static void DrawThermalRow(
            Graphics graphics,
            string label,
            string value,
            Font labelFont,
            Font valueFont,
            Brush brush,
            float left,
            float width,
            ref float y,
            bool rtl)
        {
            float labelWidth = width * 0.52f;
            float valueWidth = width - labelWidth;
            float height = 14f;

            RectangleF labelRect = rtl
                ? new RectangleF(left + valueWidth, y, labelWidth, height)
                : new RectangleF(left, y, labelWidth, height);

            RectangleF valueRect = rtl
                ? new RectangleF(left, y, valueWidth, height)
                : new RectangleF(left + labelWidth, y, valueWidth, height);

            DrawText(graphics, label, labelFont, brush, labelRect, StringAlignment.Near);
            DrawText(graphics, value, valueFont, brush, valueRect, StringAlignment.Far);

            y += height;
        }

        // ------------------------------------------------------------------
        //  Shared table drawing
        // ------------------------------------------------------------------
        /// <summary>
        /// Draws the maroon amount table (header + rows) and returns the y
        /// coordinate below the table.
        /// </summary>
        private static float DrawAmountTable(
            Graphics graphics,
            float left,
            float width,
            float y,
            bool rtl,
            IReadOnlyList<(string Label, string Value, bool Emphasized)> rows,
            Font bodyFont,
            Font boldFont,
            Font headerFont,
            Brush foreBrush)
        {
            const float headerHeight = 26f;
            const float rowHeight = 24f;

            using (var headerBrush = new SolidBrush(UiStyle.Maroon))
                graphics.FillRectangle(headerBrush, left, y, width, headerHeight);

            float labelWidth = width * 0.6f;

            DrawTableCells(graphics, L.T("common.description"), L.T("common.amount"),
                headerFont, headerFont, Brushes.White, left, width, labelWidth, y, headerHeight, rtl);

            y += headerHeight;

            for (int index = 0; index < rows.Count; index++)
            {
                (string label, string value, bool emphasized) = rows[index];

                if (emphasized)
                {
                    using var softBrush = new SolidBrush(UiStyle.MaroonSoft);
                    graphics.FillRectangle(softBrush, left, y, width, rowHeight);
                }
                else if (index % 2 == 1)
                {
                    using var altBrush = new SolidBrush(UiStyle.GridAlternateRow);
                    graphics.FillRectangle(altBrush, left, y, width, rowHeight);
                }

                Font font = emphasized ? boldFont : bodyFont;
                DrawTableCells(graphics, label, value, font, font, foreBrush,
                    left, width, labelWidth, y, rowHeight, rtl);

                using var linePen = new Pen(UiStyle.GridLine, 1f);
                graphics.DrawLine(linePen, left, y + rowHeight, left + width, y + rowHeight);

                y += rowHeight;
            }

            return y;
        }

        /// <summary>Draws the label / value pair of one table row (mirrored in RTL).</summary>
        private static void DrawTableCells(
            Graphics graphics,
            string label,
            string value,
            Font labelFont,
            Font valueFont,
            Brush brush,
            float left,
            float width,
            float labelWidth,
            float y,
            float height,
            bool rtl)
        {
            RectangleF labelRect = rtl
                ? new RectangleF(left + width - labelWidth, y, labelWidth, height)
                : new RectangleF(left, y, labelWidth, height);

            RectangleF valueRect = rtl
                ? new RectangleF(left, y, width - labelWidth, height)
                : new RectangleF(left + labelWidth, y, width - labelWidth, height);

            DrawText(graphics, label, labelFont, brush, Inset(labelRect, 8f), StringAlignment.Near);
            DrawText(graphics, value, valueFont, brush, Inset(valueRect, 8f), StringAlignment.Far);
        }

        /// <summary>
        /// Draws one line of text. In Arabic the layout is mirrored by
        /// StringFormatFlags.DirectionRightToLeft, so "Near" is the right edge.
        /// </summary>
        private static void DrawText(
            Graphics graphics,
            string? text,
            Font font,
            Brush brush,
            RectangleF rectangle,
            StringAlignment alignment)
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
                format.FormatFlags |= StringFormatFlags.DirectionRightToLeft;

            graphics.DrawString(text, font, brush, rectangle, format);
        }

        private static RectangleF Inset(RectangleF rectangle, float padding)
        {
            return new RectangleF(
                rectangle.X + padding,
                rectangle.Y,
                Math.Max(0f, rectangle.Width - padding * 2f),
                rectangle.Height);
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        /// <summary>Builds the print document and wires the print handler.</summary>
        private static PrintDocument BuildDocument(Invoice invoice, Clinic clinic, bool thermal)
        {
            var document = new PrintDocument
            {
                DocumentName = L.T("billing.invoiceTitle") + " " + invoice.InvoiceID
            };

            ConfigurePaper(document, thermal);

            document.PrintPage += (_, e) =>
            {
                e.HasMorePages = false;

                if (e.Graphics == null) return;

                Rectangle bounds = e.MarginBounds;
                if (bounds.Width <= 0 || bounds.Height <= 0)
                    bounds = new Rectangle(0, 0, thermal ? ThermalPaperWidth : A4PaperWidth,
                        thermal ? ThermalPaperHeight : A4PaperHeight);

                DrawInvoice(e.Graphics, bounds, invoice, clinic, thermal);
            };

            return document;
        }

        /// <summary>Applies the configured printer and the paper size / margins.</summary>
        private static void ConfigurePaper(PrintDocument document, bool thermal)
        {
            PageSettings settings = document.DefaultPageSettings;

            string printer = thermal
                ? AppConfig.Current.Application.ReceiptPrinter
                : AppConfig.Current.Application.InvoicePrinter;

            if (!string.IsNullOrWhiteSpace(printer))
            {
                try
                {
                    settings.PrinterSettings.PrinterName = printer.Trim();
                }
                catch (Exception ex)
                {
                    Logger.Warn("The configured printer '" + printer + "' is not available: " + ex.Message);
                }
            }

            if (thermal)
            {
                settings.Margins = new Margins(8, 8, 4, 6);

                try
                {
                    settings.PaperSize = new PaperSize("Receipt80mm", ThermalPaperWidth, ThermalPaperHeight);
                }
                catch (Exception ex)
                {
                    // A driver that refuses a custom size still renders with its default paper.
                    Logger.Warn("The receipt paper size could not be applied: " + ex.Message);
                }
            }
            else
            {
                settings.Landscape = false;
                settings.Margins = new Margins(50, 50, 50, 50);

                try
                {
                    settings.PaperSize = new PaperSize("A4", A4PaperWidth, A4PaperHeight);
                }
                catch (Exception ex)
                {
                    Logger.Warn("The A4 paper size could not be applied: " + ex.Message);
                }
            }
        }

        /// <summary>Shows a preview dialog; print errors are logged and shown by the caller.</summary>
        private static void ShowPreview(PrintDocument document, IWin32Window? owner)
        {
            using var dialog = new PrintPreviewDialog
            {
                Document = document,
                UseAntiAlias = true,
                WindowState = FormWindowState.Maximized,
                Text = document.DocumentName
            };

            if (L.IsRtl)
            {
                dialog.RightToLeft = RightToLeft.Yes;
                dialog.RightToLeftLayout = true;
            }

            dialog.ShowDialog(owner);
        }

        /// <summary>Prints without any UI; returns false (and logs) when it fails.</summary>
        private static bool PrintDocumentSilently(PrintDocument document)
        {
            try
            {
                using (document)
                    document.Print();

                return true;
            }
            catch (Exception ex)
            {
                Logger.Error("Printing the invoice failed.", ex);
                return false;
            }
        }

        /// <summary>Loads the clinic logo; a missing / unreadable file simply prints no logo.</summary>
        private static Image? TryLoadLogo(string? logoPath)
        {
            if (string.IsNullOrWhiteSpace(logoPath)) return null;

            try
            {
                if (!File.Exists(logoPath)) return null;

                // Copy the bytes so the file handle is released immediately, and
                // copy the pixels so the image does not depend on a live stream.
                byte[] bytes = File.ReadAllBytes(logoPath);
                using var stream = new MemoryStream(bytes);
                using Image loaded = Image.FromStream(stream);
                return new Bitmap(loaded);
            }
            catch (Exception ex)
            {
                Logger.Warn("The clinic logo could not be loaded: " + ex.Message);
                return null;
            }
        }
    }
}
