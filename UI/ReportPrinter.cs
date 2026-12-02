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
    /// Printing of the financial report (A4) with System.Drawing.Printing.
    ///
    ///  - page 1: clinic header, report title, period / status / generation date,
    ///    the summary (revenue, expenses, net income, outstanding, counts), the
    ///    revenue by payment method and the revenue by doctor,
    ///  - then the day table; it continues on the following pages (the header is
    ///    repeated in a compact form) until every day is printed,
    ///  - then the cancelled-invoice table (date, number, patient, amount, reason,
    ///    cancelled by), also paginated,
    ///  - Arabic pages are mirrored with StringFormatFlags.DirectionRightToLeft,
    ///  - <see cref="DrawReport"/> can render any page into a Graphics, so the
    ///    layout is verifiable without a printer.
    /// </summary>
    public static class ReportPrinter
    {
        private const int A4PaperWidth = 827;
        private const int A4PaperHeight = 1169;
        private const string FontFamily = "Segoe UI";

        private const float RowHeight = 22f;
        private const float HeaderRowHeight = 24f;

        /// <summary>Maximum number of doctors printed on the first page (the rest stay in Excel).</summary>
        private const int MaxDoctorRowsOnPaper = 12;

        // ------------------------------------------------------------------
        //  Documents
        // ------------------------------------------------------------------
        /// <summary>Builds the A4 print document of the report.</summary>
        public static PrintDocument BuildDocument(FinancialReport report, Clinic clinic)
        {
            var document = new PrintDocument
            {
                DocumentName = L.T("reports.printTitle")
            };

            ConfigurePaper(document);

            int dayIndex = 0;
            int cancelledIndex = 0;
            int pageNumber = 1;
            bool dayPhase = true;

            document.PrintPage += (_, e) =>
            {
                e.HasMorePages = false;

                if (e.Graphics == null || report == null || clinic == null) return;

                Rectangle bounds = e.MarginBounds;
                if (bounds.Width <= 0 || bounds.Height <= 0)
                    bounds = new Rectangle(0, 0, A4PaperWidth, A4PaperHeight);

                if (dayPhase)
                {
                    DrawReport(e.Graphics, bounds, report, clinic, dayIndex, out int nextDayIndex, pageNumber);

                    dayIndex = nextDayIndex;

                    if (dayIndex < report.ByDay.Count)
                    {
                        e.HasMorePages = true;
                    }
                    else if (report.CancelledInvoices.Count > 0)
                    {
                        // The cancelled-invoice table starts on its own page, so a
                        // long reason can never overflow the day table.
                        dayPhase = false;
                        e.HasMorePages = true;
                    }
                }
                else
                {
                    DrawCancelledPage(e.Graphics, bounds, report, clinic, cancelledIndex,
                        out int nextCancelledIndex, pageNumber);

                    cancelledIndex = nextCancelledIndex;
                    e.HasMorePages = cancelledIndex < report.CancelledInvoices.Count;
                }

                pageNumber++;
            };

            return document;
        }

        /// <summary>Shows the report in a print preview dialog.</summary>
        public static void Preview(FinancialReport report, Clinic clinic, IWin32Window? owner = null)
        {
            using var dialog = new PrintPreviewDialog
            {
                Document = BuildDocument(report, clinic),
                UseAntiAlias = true,
                WindowState = FormWindowState.Maximized,
                Text = L.T("reports.printTitle")
            };

            if (L.IsRtl)
            {
                dialog.RightToLeft = RightToLeft.Yes;
                dialog.RightToLeftLayout = true;
            }

            dialog.ShowDialog(owner);
        }

        /// <summary>Prints the report directly. Returns false (and logs) on failure.</summary>
        public static bool Print(FinancialReport report, Clinic clinic)
        {
            try
            {
                using PrintDocument document = BuildDocument(report, clinic);
                document.Print();
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error("Printing the financial report failed.", ex);
                return false;
            }
        }

        // ------------------------------------------------------------------
        //  Rendering (public so a bitmap render can be verified)
        // ------------------------------------------------------------------
        /// <summary>
        /// Draws one page of the report starting at day row <paramref name="startDayIndex"/>.
        /// <paramref name="nextDayIndex"/> is the first day row that did not fit.
        /// </summary>
        public static void DrawReport(
            Graphics graphics,
            Rectangle bounds,
            FinancialReport report,
            Clinic clinic,
            int startDayIndex,
            out int nextDayIndex,
            int pageNumber = 1)
        {
            nextDayIndex = startDayIndex;

            if (graphics == null || report == null || clinic == null) return;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            bool rtl = L.IsRtl;
            float left = bounds.Left;
            float width = bounds.Width;
            float y = bounds.Top;

            using var clinicFont = new Font(FontFamily, 18f, FontStyle.Bold, GraphicsUnit.Point);
            using var titleFont = new Font(FontFamily, 15f, FontStyle.Bold, GraphicsUnit.Point);
            using var sectionFont = new Font(FontFamily, 11f, FontStyle.Bold, GraphicsUnit.Point);
            using var bodyFont = new Font(FontFamily, 10f, FontStyle.Regular, GraphicsUnit.Point);
            using var boldFont = new Font(FontFamily, 10f, FontStyle.Bold, GraphicsUnit.Point);
            using var metaFont = new Font(FontFamily, 9f, FontStyle.Regular, GraphicsUnit.Point);
            using var smallFont = new Font(FontFamily, 8f, FontStyle.Regular, GraphicsUnit.Point);

            using var maroonBrush = new SolidBrush(UiStyle.Maroon);
            using var foreBrush = new SolidBrush(UiStyle.TextPrimary);
            using var mutedBrush = new SolidBrush(UiStyle.TextMuted);
            using var whiteBrush = new SolidBrush(UiStyle.White);
            using var softBrush = new SolidBrush(UiStyle.MaroonSoft);
            using var alternateBrush = new SolidBrush(UiStyle.GridAlternateRow);
            using var maroonFill = new SolidBrush(UiStyle.Maroon);
            using var linePen = new Pen(UiStyle.GridLine, 1f);

            bool continuation = startDayIndex > 0;

            // ---------------- Header ----------------
            if (!continuation)
            {
                float logoHeight = 54f;
                float textLeft = left;
                float textWidth = width;

                using (Image? logo = TryLoadLogo(clinic.LogoPath))
                {
                    if (logo != null)
                    {
                        float logoWidth = logo.Width * (logoHeight / Math.Max(1f, logo.Height));
                        logoWidth = Math.Min(logoWidth, 110f);
                        float logoX = rtl ? bounds.Right - logoWidth : left;
                        graphics.DrawImage(logo, new RectangleF(logoX, y, logoWidth, logoHeight));

                        textWidth = Math.Max(140f, width - logoWidth - 12f);
                        textLeft = rtl ? left : left + logoWidth + 12f;
                    }
                }

                DrawText(graphics, clinic.ClinicName, clinicFont, maroonBrush,
                    new RectangleF(textLeft, y, textWidth, 28f), StringAlignment.Near);

                float headerY = y + 30f;
                if (!string.IsNullOrWhiteSpace(clinic.Address))
                {
                    DrawText(graphics, clinic.Address, metaFont, foreBrush,
                        new RectangleF(textLeft, headerY, textWidth, 16f), StringAlignment.Near);
                    headerY += 16f;
                }

                if (!string.IsNullOrWhiteSpace(clinic.Phone))
                {
                    DrawText(graphics, L.T("common.phone") + ": " + clinic.Phone, metaFont, foreBrush,
                        new RectangleF(textLeft, headerY, textWidth, 16f), StringAlignment.Near);
                }

                y += Math.Max(logoHeight, headerY - y) + 10f;

                using (var rulePen = new Pen(UiStyle.Maroon, 2f))
                    graphics.DrawLine(rulePen, left, y, bounds.Right, y);
                y += 14f;

                DrawText(graphics, L.T("reports.printTitle"), titleFont, maroonBrush,
                    new RectangleF(left, y, width, 26f), StringAlignment.Center);
                y += 32f;

                // ---------------- Period / status ----------------
                DrawText(graphics,
                    L.T("reports.period",
                        Localization.FormatDate(report.DateFrom),
                        Localization.FormatDate(report.DateTo)),
                    boldFont, foreBrush, new RectangleF(left, y, width, 18f), StringAlignment.Near);
                y += 18f;

                string statusText = string.IsNullOrEmpty(report.PaymentStatus)
                    ? L.T("reports.filterAllStatuses")
                    : L.T(InvoiceStatuses.ToDisplayKey(report.PaymentStatus));

                DrawText(graphics,
                    L.T("reports.filterStatus") + ": " + statusText + "    |    " +
                    L.T("reports.generatedOn") + ": " + Localization.FormatDateTime(DateTime.Now),
                    metaFont, mutedBrush, new RectangleF(left, y, width, 16f), StringAlignment.Near);
                y += 26f;

                // ---------------- Summary ----------------
                DrawSectionTitle(graphics, L.T("reports.summary"), sectionFont, maroonBrush, left, width, ref y);

                decimal cancelledTotal = 0m;
                foreach (ReportCancelledInvoiceRow cancelled in report.CancelledInvoices)
                    cancelledTotal += cancelled.TotalAmount;

                var summaryRows = new List<(string Label, string Value)>
                {
                    (L.T("reports.totalRevenue"), Localization.FormatMoney(report.TotalRevenue)),
                    (L.T("reports.charged"), Localization.FormatMoney(report.TotalCharged)),
                    (L.T("reports.totalExpenses"), Localization.FormatMoney(report.TotalExpenses)),
                    (L.T("reports.netIncome"), Localization.FormatMoney(report.NetIncome)),
                    (L.T("reports.outstanding"), Localization.FormatMoney(report.Outstanding)),
                    (L.T("reports.invoiceCount"), report.InvoiceCount.ToString(Localization.FormatCulture)
                        + "    |    " + L.T("reports.patientCount") + ": " +
                        report.PatientCount.ToString(Localization.FormatCulture)),
                    (L.T("reports.cancelledCount"), report.CancelledInvoices.Count.ToString(Localization.FormatCulture)
                        + "    |    " + L.T("reports.cancelledTotal") + ": " +
                        Localization.FormatMoney(cancelledTotal))
                };

                y = DrawTwoColumnTable(graphics, left, width, y, rtl, summaryRows,
                    bodyFont, boldFont, foreBrush, softBrush, alternateBrush, linePen);

                y += 12f;

                // ---------------- By payment method ----------------
                if (report.ByMethod.Count > 0)
                {
                    DrawSectionTitle(graphics, L.T("reports.byMethod"), sectionFont, maroonBrush, left, width, ref y);

                    var methodRows = new List<string[]>(report.ByMethod.Count);
                    foreach (ReportMethodRow method in report.ByMethod)
                    {
                        methodRows.Add(new[]
                        {
                            L.T(PaymentMethods.ToDisplayKey(method.PaymentMethod)),
                            method.InvoiceCount.ToString(Localization.FormatCulture),
                            Localization.FormatMoney(method.Collected)
                        });
                    }

                    y = DrawTable(graphics, left, width, y, rtl,
                        new[] { 0.48f, 0.18f, 0.34f },
                        new[] { L.T("reports.method"), L.T("reports.invoiceCount"), L.T("reports.collected") },
                        methodRows, bodyFont, boldFont, foreBrush, whiteBrush, maroonFill,
                        alternateBrush, linePen);

                    y += 12f;
                }

                // ---------------- By doctor ----------------
                if (report.ByDoctor.Count > 0)
                {
                    DrawSectionTitle(graphics, L.T("reports.byDoctor"), sectionFont, maroonBrush, left, width, ref y);

                    var doctorRows = new List<string[]>(Math.Min(report.ByDoctor.Count, MaxDoctorRowsOnPaper));
                    for (int index = 0; index < report.ByDoctor.Count && index < MaxDoctorRowsOnPaper; index++)
                    {
                        ReportDoctorRow doctor = report.ByDoctor[index];
                        doctorRows.Add(new[]
                        {
                            string.IsNullOrWhiteSpace(doctor.DoctorName)
                                ? L.T("reports.noDoctor")
                                : doctor.DoctorName,
                            doctor.InvoiceCount.ToString(Localization.FormatCulture),
                            Localization.FormatMoney(doctor.Collected)
                        });
                    }

                    y = DrawTable(graphics, left, width, y, rtl,
                        new[] { 0.54f, 0.16f, 0.30f },
                        new[] { L.T("reports.doctor"), L.T("reports.invoiceCount"), L.T("reports.collected") },
                        doctorRows, bodyFont, boldFont, foreBrush, whiteBrush, maroonFill,
                        alternateBrush, linePen);

                    if (report.ByDoctor.Count > MaxDoctorRowsOnPaper)
                    {
                        DrawText(graphics,
                            L.T("reports.moreRows", report.ByDoctor.Count - MaxDoctorRowsOnPaper),
                            smallFont, mutedBrush, new RectangleF(left, y, width, 16f), StringAlignment.Near);
                        y += 16f;
                    }

                    y += 12f;
                }
            }
            else
            {
                // Compact header of the continuation pages.
                DrawText(graphics, clinic.ClinicName, sectionFont, maroonBrush,
                    new RectangleF(left, y, width, 20f), StringAlignment.Near);
                y += 20f;

                DrawText(graphics,
                    L.T("reports.printTitle") + "  -  " +
                    L.T("reports.period",
                        Localization.FormatDate(report.DateFrom),
                        Localization.FormatDate(report.DateTo)),
                    metaFont, mutedBrush, new RectangleF(left, y, width, 16f), StringAlignment.Near);
                y += 20f;

                using (var rulePen = new Pen(UiStyle.Maroon, 1f))
                    graphics.DrawLine(rulePen, left, y, bounds.Right, y);
                y += 12f;
            }

            // ---------------- By day (paginated) ----------------
            DrawSectionTitle(graphics, L.T("reports.byDay"), sectionFont, maroonBrush, left, width, ref y);

            float bottomLimit = bounds.Bottom - 34f;   // footer
            int index2 = startDayIndex;
            bool headerDrawn = false;
            bool firstRowForced = false;

            while (index2 < report.ByDay.Count)
            {
                if (!headerDrawn)
                {
                    if (y + HeaderRowHeight > bottomLimit) break;

                    DrawTableHeader(graphics, left, width, y, rtl,
                        new[] { 0.26f, 0.14f, 0.21f, 0.21f, 0.18f },
                        new[] { L.T("reports.day"), L.T("reports.invoiceCount"), L.T("reports.collected"),
                                L.T("reports.expenses"), L.T("reports.net") },
                        boldFont, whiteBrush, maroonFill);

                    y += HeaderRowHeight;
                    headerDrawn = true;
                }

                if (y + RowHeight > bottomLimit)
                {
                    // Always print at least one row per page (never an empty loop).
                    if (!firstRowForced && index2 == startDayIndex) { /* continue below */ }
                    else break;
                }

                ReportDayRow day = report.ByDay[index2];

                if ((index2 - startDayIndex) % 2 == 1)
                    graphics.FillRectangle(alternateBrush, left, y, width, RowHeight);

                DrawTableRow(graphics, left, width, y, rtl,
                    new[] { 0.26f, 0.14f, 0.21f, 0.21f, 0.18f },
                    new[]
                    {
                        Localization.FormatDate(day.Day),
                        day.InvoiceCount.ToString(Localization.FormatCulture),
                        Localization.FormatMoney(day.Collected),
                        Localization.FormatMoney(day.Expenses),
                        Localization.FormatMoney(day.Net)
                    },
                    bodyFont, foreBrush);

                graphics.DrawLine(linePen, left, y + RowHeight, left + width, y + RowHeight);

                y += RowHeight;
                index2++;
                firstRowForced = true;
            }

            nextDayIndex = index2;

            if (report.ByDay.Count == 0)
            {
                DrawText(graphics, L.T("reports.noData"), bodyFont, mutedBrush,
                    new RectangleF(left, y, width, 22f), StringAlignment.Near);
                y += 24f;
            }

            // ---------------- Footer ----------------
            float footerY = bounds.Bottom - 26f;

            using (var rulePen = new Pen(UiStyle.GridLine, 1f))
                graphics.DrawLine(rulePen, left, footerY - 6f, left + width, footerY - 6f);

            DrawText(graphics, L.T("reports.generatedOn") + ": " + Localization.FormatDateTime(DateTime.Now),
                smallFont, mutedBrush, new RectangleF(left, footerY, width * 0.6f, 16f), StringAlignment.Near);

            DrawText(graphics, L.T("reports.pageNumber", pageNumber), smallFont, mutedBrush,
                new RectangleF(left + width * 0.6f, footerY, width * 0.4f, 16f), StringAlignment.Far);
        }

        /// <summary>
        /// Draws one page of the cancelled-invoice table, starting at
        /// <paramref name="startIndex"/>. The table continues on the following
        /// pages; a cancelled invoice is never deleted, so it stays printable.
        /// </summary>
        public static void DrawCancelledPage(
            Graphics graphics,
            Rectangle bounds,
            FinancialReport report,
            Clinic clinic,
            int startIndex,
            out int nextIndex,
            int pageNumber = 1)
        {
            nextIndex = startIndex;

            if (graphics == null || report == null || clinic == null) return;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            if (startIndex < 0) startIndex = 0;

            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            bool rtl = L.IsRtl;
            float left = bounds.Left;
            float width = bounds.Width;
            float y = bounds.Top;

            using var sectionFont = new Font(FontFamily, 11f, FontStyle.Bold, GraphicsUnit.Point);
            using var bodyFont = new Font(FontFamily, 10f, FontStyle.Regular, GraphicsUnit.Point);
            using var boldFont = new Font(FontFamily, 10f, FontStyle.Bold, GraphicsUnit.Point);
            using var metaFont = new Font(FontFamily, 9f, FontStyle.Regular, GraphicsUnit.Point);
            using var smallFont = new Font(FontFamily, 8f, FontStyle.Regular, GraphicsUnit.Point);

            using var maroonBrush = new SolidBrush(UiStyle.Maroon);
            using var foreBrush = new SolidBrush(UiStyle.TextPrimary);
            using var mutedBrush = new SolidBrush(UiStyle.TextMuted);
            using var whiteBrush = new SolidBrush(UiStyle.White);
            using var alternateBrush = new SolidBrush(UiStyle.GridAlternateRow);
            using var maroonFill = new SolidBrush(UiStyle.Maroon);
            using var linePen = new Pen(UiStyle.GridLine, 1f);

            // ---------------- Compact header ----------------
            DrawText(graphics, clinic.ClinicName, sectionFont, maroonBrush,
                new RectangleF(left, y, width, 20f), StringAlignment.Near);
            y += 20f;

            DrawText(graphics,
                L.T("reports.printTitle") + "  -  " +
                L.T("reports.period",
                    Localization.FormatDate(report.DateFrom),
                    Localization.FormatDate(report.DateTo)),
                metaFont, mutedBrush, new RectangleF(left, y, width, 16f), StringAlignment.Near);
            y += 20f;

            using (var rulePen = new Pen(UiStyle.Maroon, 1f))
                graphics.DrawLine(rulePen, left, y, bounds.Right, y);
            y += 12f;

            // ---------------- Section title with count / amount ----------------
            decimal total = 0m;
            foreach (ReportCancelledInvoiceRow row in report.CancelledInvoices)
                total += row.TotalAmount;

            DrawSectionTitle(graphics,
                L.T("reports.cancelledInvoices") + " (" +
                report.CancelledInvoices.Count.ToString(Localization.FormatCulture) + " | " +
                Localization.FormatMoney(total) + ")",
                sectionFont, maroonBrush, left, width, ref y);

            // ---------------- Table (paginated) ----------------
            float[] weights = { 0.17f, 0.09f, 0.20f, 0.13f, 0.26f, 0.15f };
            string[] captions =
            {
                L.T("reports.cancelledAt"),
                L.T("billing.invoiceNumber"),
                L.T("billing.patientName"),
                L.T("reports.amount"),
                L.T("reports.cancelledReason"),
                L.T("reports.cancelledBy")
            };

            float bottomLimit = bounds.Bottom - 34f;
            int index = startIndex;
            bool headerDrawn = false;

            while (index < report.CancelledInvoices.Count)
            {
                if (!headerDrawn)
                {
                    if (y + HeaderRowHeight > bottomLimit) break;

                    DrawTableHeader(graphics, left, width, y, rtl, weights, captions,
                        boldFont, whiteBrush, maroonFill);

                    y += HeaderRowHeight;
                    headerDrawn = true;
                }

                // Always print at least one row per page.
                if (y + RowHeight > bottomLimit && index != startIndex)
                    break;

                ReportCancelledInvoiceRow cancelled = report.CancelledInvoices[index];

                if ((index - startIndex) % 2 == 1)
                    graphics.FillRectangle(alternateBrush, left, y, width, RowHeight);

                DrawTableRow(graphics, left, width, y, rtl, weights,
                    new[]
                    {
                        Localization.FormatDate(cancelled.CancelledDate ?? cancelled.QueueDate),
                        cancelled.InvoiceID.ToString(Localization.FormatCulture),
                        cancelled.PatientName,
                        Localization.FormatMoney(cancelled.TotalAmount),
                        string.IsNullOrWhiteSpace(cancelled.CancelReason)
                            ? L.T("common.none")
                            : cancelled.CancelReason,
                        string.IsNullOrWhiteSpace(cancelled.CancelledByName)
                            ? L.T("common.none")
                            : cancelled.CancelledByName
                    },
                    bodyFont, foreBrush);

                graphics.DrawLine(linePen, left, y + RowHeight, left + width, y + RowHeight);

                y += RowHeight;
                index++;
            }

            nextIndex = index;

            // ---------------- Footer ----------------
            float footerY = bounds.Bottom - 26f;

            using (var rulePen = new Pen(UiStyle.GridLine, 1f))
                graphics.DrawLine(rulePen, left, footerY - 6f, left + width, footerY - 6f);

            DrawText(graphics, L.T("reports.generatedOn") + ": " + Localization.FormatDateTime(DateTime.Now),
                smallFont, mutedBrush, new RectangleF(left, footerY, width * 0.6f, 16f), StringAlignment.Near);

            DrawText(graphics, L.T("reports.pageNumber", pageNumber), smallFont, mutedBrush,
                new RectangleF(left + width * 0.6f, footerY, width * 0.4f, 16f), StringAlignment.Far);
        }

        // ------------------------------------------------------------------
        //  Table drawing
        // ------------------------------------------------------------------
        private static void DrawSectionTitle(
            Graphics graphics,
            string text,
            Font font,
            Brush brush,
            float left,
            float width,
            ref float y)
        {
            DrawText(graphics, text, font, brush, new RectangleF(left, y, width, 20f), StringAlignment.Near);
            y += 22f;
        }

        /// <summary>Draws a two-column label / value table and returns the y below it.</summary>
        private static float DrawTwoColumnTable(
            Graphics graphics,
            float left,
            float width,
            float y,
            bool rtl,
            IReadOnlyList<(string Label, string Value)> rows,
            Font bodyFont,
            Font boldFont,
            Brush foreBrush,
            Brush softBrush,
            Brush alternateBrush,
            Pen linePen)
        {
            float labelWidth = width * 0.46f;

            for (int index = 0; index < rows.Count; index++)
            {
                bool emphasized = index == 3; // net income

                if (emphasized)
                    graphics.FillRectangle(softBrush, left, y, width, RowHeight);
                else if (index % 2 == 1)
                    graphics.FillRectangle(alternateBrush, left, y, width, RowHeight);

                RectangleF labelRect = rtl
                    ? new RectangleF(left + width - labelWidth, y, labelWidth, RowHeight)
                    : new RectangleF(left, y, labelWidth, RowHeight);

                RectangleF valueRect = rtl
                    ? new RectangleF(left, y, width - labelWidth, RowHeight)
                    : new RectangleF(left + labelWidth, y, width - labelWidth, RowHeight);

                Font font = emphasized ? boldFont : bodyFont;

                DrawText(graphics, rows[index].Label, font, foreBrush, Inset(labelRect, 8f), StringAlignment.Near);
                DrawText(graphics, rows[index].Value, font, foreBrush, Inset(valueRect, 8f), StringAlignment.Far);

                graphics.DrawLine(linePen, left, y + RowHeight, left + width, y + RowHeight);
                y += RowHeight;
            }

            return y;
        }

        /// <summary>Draws the maroon header row of a table.</summary>
        private static void DrawTableHeader(
            Graphics graphics,
            float left,
            float width,
            float y,
            bool rtl,
            float[] weights,
            string[] captions,
            Font font,
            Brush textBrush,
            Brush headerBrush)
        {
            graphics.FillRectangle(headerBrush, left, y, width, HeaderRowHeight);

            float[] x = ColumnPositions(left, width, weights, rtl);

            for (int column = 0; column < captions.Length; column++)
            {
                var rect = new RectangleF(x[column], y, width * weights[column], HeaderRowHeight);
                DrawText(graphics, captions[column], font, textBrush, Inset(rect, 6f), StringAlignment.Center);
            }
        }

        /// <summary>Draws the header + rows of a table and returns the y below it.</summary>
        private static float DrawTable(
            Graphics graphics,
            float left,
            float width,
            float y,
            bool rtl,
            float[] weights,
            string[] captions,
            IReadOnlyList<string[]> rows,
            Font bodyFont,
            Font headerFont,
            Brush foreBrush,
            Brush headerTextBrush,
            Brush headerBrush,
            Brush alternateBrush,
            Pen linePen)
        {
            DrawTableHeader(graphics, left, width, y, rtl, weights, captions, headerFont, headerTextBrush, headerBrush);
            y += HeaderRowHeight;

            for (int index = 0; index < rows.Count; index++)
            {
                if (index % 2 == 1)
                    graphics.FillRectangle(alternateBrush, left, y, width, RowHeight);

                DrawTableRow(graphics, left, width, y, rtl, weights, rows[index], bodyFont, foreBrush);

                graphics.DrawLine(linePen, left, y + RowHeight, left + width, y + RowHeight);
                y += RowHeight;
            }

            return y;
        }

        /// <summary>Draws the cells of one row.</summary>
        private static void DrawTableRow(
            Graphics graphics,
            float left,
            float width,
            float y,
            bool rtl,
            float[] weights,
            string[] cells,
            Font font,
            Brush brush)
        {
            float[] x = ColumnPositions(left, width, weights, rtl);

            for (int column = 0; column < cells.Length && column < weights.Length; column++)
            {
                var rect = new RectangleF(x[column], y, width * weights[column], RowHeight);

                // First column near the reading edge, the other columns centered.
                StringAlignment alignment = column == 0 ? StringAlignment.Near : StringAlignment.Center;
                DrawText(graphics, cells[column], font, brush, Inset(rect, 6f), alignment);
            }
        }

        /// <summary>Left position of every column (mirrored in RTL).</summary>
        private static float[] ColumnPositions(float left, float width, float[] weights, bool rtl)
        {
            var positions = new float[weights.Length];
            float cursor = left;

            if (!rtl)
            {
                for (int column = 0; column < weights.Length; column++)
                {
                    positions[column] = cursor;
                    cursor += width * weights[column];
                }
            }
            else
            {
                for (int column = 0; column < weights.Length; column++)
                {
                    cursor += width * weights[column];
                    positions[column] = left + width - cursor;
                }
            }

            return positions;
        }

        // ------------------------------------------------------------------
        //  Text / document helpers
        // ------------------------------------------------------------------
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

        private static void ConfigurePaper(PrintDocument document)
        {
            PageSettings settings = document.DefaultPageSettings;
            settings.Landscape = false;
            settings.Margins = new Margins(50, 50, 50, 50);

            string printer = AppConfig.Current.Application.InvoicePrinter;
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

            try
            {
                settings.PaperSize = new PaperSize("A4", A4PaperWidth, A4PaperHeight);
            }
            catch (Exception ex)
            {
                Logger.Warn("The A4 paper size could not be applied: " + ex.Message);
            }
        }

        private static Image? TryLoadLogo(string? logoPath)
        {
            if (string.IsNullOrWhiteSpace(logoPath)) return null;

            try
            {
                if (!File.Exists(logoPath)) return null;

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
