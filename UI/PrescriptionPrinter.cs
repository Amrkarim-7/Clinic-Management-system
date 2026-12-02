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
    /// Prescription printing with System.Drawing.Printing.
    ///
    ///  - <see cref="PreviewA5"/> / <see cref="PreviewA4"/> open a PrintPreviewDialog
    ///    (the user prints from there), <see cref="PrintA5"/> / <see cref="PrintA4"/>
    ///    print directly,
    ///  - the layout is produced by <see cref="DrawPrescription"/>, so it can be
    ///    rendered into any Graphics (the verification renders a bitmap),
    ///  - one page contains the clinic header (name, address, phone, logo), the
    ///    patient (name, age, phone), the doctor, the date, the allergy warning,
    ///    the diagnosis, the notes and the Rx table of medicines,
    ///  - long prescriptions continue on a second page (the table only),
    ///  - Arabic pages are mirrored with StringFormatFlags.DirectionRightToLeft.
    /// </summary>
    public static class PrescriptionPrinter
    {
        /// <summary>A5 paper size in 1/100 inch (148 x 210 mm).</summary>
        private const int A5PaperWidth = 583;
        private const int A5PaperHeight = 827;

        /// <summary>A4 paper size in 1/100 inch.</summary>
        private const int A4PaperWidth = 827;
        private const int A4PaperHeight = 1169;

        private const string FontFamily = "Segoe UI";

        /// <summary>Column widths of the Rx table, as fractions of the page width.</summary>
        private static readonly float[] ColumnFractions = { 0.06f, 0.33f, 0.14f, 0.17f, 0.12f, 0.18f };

        // ------------------------------------------------------------------
        //  Documents
        // ------------------------------------------------------------------
        /// <summary>Builds the A5 prescription document (paper, margins, print handler).</summary>
        public static PrintDocument BuildA5Document(Prescription prescription, Patient patient, Clinic clinic)
        {
            return BuildDocument(prescription, patient, clinic, true);
        }

        /// <summary>Builds the A4 prescription document.</summary>
        public static PrintDocument BuildA4Document(Prescription prescription, Patient patient, Clinic clinic)
        {
            return BuildDocument(prescription, patient, clinic, false);
        }

        /// <summary>Shows the A5 prescription in a print preview dialog.</summary>
        public static void PreviewA5(Prescription prescription, Patient patient, Clinic clinic,
            IWin32Window? owner = null)
        {
            ShowPreview(BuildA5Document(prescription, patient, clinic), owner);
        }

        /// <summary>Shows the A4 prescription in a print preview dialog.</summary>
        public static void PreviewA4(Prescription prescription, Patient patient, Clinic clinic,
            IWin32Window? owner = null)
        {
            ShowPreview(BuildA4Document(prescription, patient, clinic), owner);
        }

        /// <summary>Prints the A5 prescription directly. Returns false when printing failed.</summary>
        public static bool PrintA5(Prescription prescription, Patient patient, Clinic clinic)
        {
            return PrintDocumentSilently(BuildA5Document(prescription, patient, clinic));
        }

        /// <summary>Prints the A4 prescription directly. Returns false when printing failed.</summary>
        public static bool PrintA4(Prescription prescription, Patient patient, Clinic clinic)
        {
            return PrintDocumentSilently(BuildA4Document(prescription, patient, clinic));
        }

        // ------------------------------------------------------------------
        //  Rendering (public so a bitmap render can be verified without a printer)
        // ------------------------------------------------------------------
        /// <summary>
        /// Renders one page of the prescription into <paramref name="graphics"/>
        /// inside <paramref name="bounds"/>, starting at medicine line
        /// <paramref name="startItemIndex"/>. <paramref name="nextItemIndex"/> is the
        /// first line of the next page (equal to the item count on the last page).
        /// </summary>
        public static void DrawPrescription(
            Graphics graphics,
            Rectangle bounds,
            Prescription prescription,
            Patient patient,
            Clinic clinic,
            bool a5,
            int startItemIndex,
            out int nextItemIndex)
        {
            nextItemIndex = startItemIndex;

            if (graphics == null || prescription == null || clinic == null) return;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            bool rtl = L.IsRtl;
            float left = bounds.Left;
            float width = bounds.Width;
            float y = bounds.Top;

            float scale = a5 ? 0.78f : 1f;

            using var clinicFont = new Font(FontFamily, 20f * scale, FontStyle.Bold, GraphicsUnit.Point);
            using var titleFont = new Font(FontFamily, 15f * scale, FontStyle.Bold, GraphicsUnit.Point);
            using var bodyFont = new Font(FontFamily, 11f * scale, FontStyle.Regular, GraphicsUnit.Point);
            using var boldFont = new Font(FontFamily, 11f * scale, FontStyle.Bold, GraphicsUnit.Point);
            using var metaFont = new Font(FontFamily, 9.5f * scale, FontStyle.Regular, GraphicsUnit.Point);
            using var smallFont = new Font(FontFamily, 8.5f * scale, FontStyle.Regular, GraphicsUnit.Point);
            using var headerFont = new Font(FontFamily, 9.5f * scale, FontStyle.Bold, GraphicsUnit.Point);

            using var maroonBrush = new SolidBrush(UiStyle.Maroon);
            using var foreBrush = new SolidBrush(UiStyle.TextPrimary);
            using var mutedBrush = new SolidBrush(UiStyle.TextMuted);
            using var dangerBrush = new SolidBrush(UiStyle.Danger);

            // ---------------- Clinic header (logo + name / address / phone) ----------------
            float logoHeight = 52f * scale;
            float textLeft = left;
            float textWidth = width;

            using (Image? logo = TryLoadLogo(clinic.LogoPath))
            {
                if (logo != null)
                {
                    float logoWidth = logo.Width * (logoHeight / Math.Max(1f, logo.Height));
                    logoWidth = Math.Min(logoWidth, 100f * scale);

                    float logoX = rtl ? bounds.Right - logoWidth : left;
                    graphics.DrawImage(logo, new RectangleF(logoX, y, logoWidth, logoHeight));

                    textWidth = Math.Max(120f, width - logoWidth - 12f);
                    textLeft = rtl ? left : left + logoWidth + 12f;
                }
            }

            float textY = y;
            DrawText(graphics, clinic.ClinicName, clinicFont, maroonBrush,
                new RectangleF(textLeft, textY, textWidth, 30f * scale), StringAlignment.Near);
            textY += 30f * scale;

            if (!string.IsNullOrWhiteSpace(clinic.Address))
            {
                DrawText(graphics, clinic.Address, metaFont, foreBrush,
                    new RectangleF(textLeft, textY, textWidth, 16f * scale), StringAlignment.Near);
            }
            textY += 16f * scale;

            if (!string.IsNullOrWhiteSpace(clinic.Phone))
            {
                DrawText(graphics, L.T("common.phone") + ": " + clinic.Phone, metaFont, foreBrush,
                    new RectangleF(textLeft, textY, textWidth, 16f * scale), StringAlignment.Near);
            }
            textY += 16f * scale;

            y += Math.Max(logoHeight, textY - y) + 8f * scale;

            using (var rulePen = new Pen(UiStyle.Maroon, 2f))
                graphics.DrawLine(rulePen, left, y, bounds.Right, y);
            y += 12f * scale;

            // ---------------- Title ----------------
            DrawText(graphics, L.T("prescriptions.rxTitle"), titleFont, maroonBrush,
                new RectangleF(left, y, width, 26f * scale), StringAlignment.Center);
            y += 34f * scale;

            // ---------------- Patient / doctor / date ----------------
            string patientLine = L.T("prescriptions.patient") + ": " + (patient.FullName ?? string.Empty) +
                                 "   |   " + L.T("patients.ageYears", patient.Age);

            if (!string.IsNullOrWhiteSpace(patient.Phone))
                patientLine += "   |   " + L.T("common.phone") + ": " + patient.Phone;

            DrawText(graphics, patientLine, boldFont, foreBrush,
                new RectangleF(left, y, width, 20f * scale), StringAlignment.Near);
            y += 22f * scale;

            string doctorLine = L.T("prescriptions.doctorName") + ": " +
                                (string.IsNullOrWhiteSpace(prescription.DoctorName)
                                    ? (Session.CurrentUser?.FullName ?? string.Empty)
                                    : prescription.DoctorName);

            string dateLine = L.T("prescriptions.date") + ": " +
                              Localization.FormatDateTime(prescription.CreatedDate);

            string numberLine = L.T("prescriptions.rxNumber") + ": " +
                                prescription.PrescriptionID.ToString(Localization.FormatCulture);

            DrawText(graphics, doctorLine, metaFont, foreBrush,
                new RectangleF(left, y, width * 0.45f, 16f * scale), StringAlignment.Near);
            DrawText(graphics, dateLine, metaFont, foreBrush,
                new RectangleF(left + width * 0.45f, y, width * 0.55f, 16f * scale), StringAlignment.Far);
            y += 18f * scale;

            DrawText(graphics, numberLine, metaFont, mutedBrush,
                new RectangleF(left, y, width, 16f * scale), StringAlignment.Near);
            y += 20f * scale;

            // ---------------- Allergy warning (always printed when known) ----------------
            if (patient.HasAllergies)
            {
                float boxHeight = 22f * scale;

                using (var softBrush = new SolidBrush(UiStyle.DangerLight))
                    graphics.FillRectangle(softBrush, left, y, width, boxHeight);

                DrawText(graphics, L.T("prescriptions.allergyBanner", patient.Allergies), boldFont, dangerBrush,
                    new RectangleF(left + 6f, y, width - 12f, boxHeight), StringAlignment.Near);

                y += boxHeight + 8f * scale;
            }

            // ---------------- Diagnosis / notes ----------------
            if (!string.IsNullOrWhiteSpace(prescription.Diagnosis))
            {
                DrawText(graphics, L.T("prescriptions.diagnosis") + ": " + prescription.Diagnosis,
                    bodyFont, foreBrush, new RectangleF(left, y, width, 18f * scale), StringAlignment.Near);
                y += 20f * scale;
            }

            if (!string.IsNullOrWhiteSpace(prescription.Notes))
            {
                DrawText(graphics, L.T("prescriptions.notes") + ": " + prescription.Notes,
                    metaFont, mutedBrush, new RectangleF(left, y, width, 16f * scale), StringAlignment.Near);
                y += 18f * scale;
            }

            y += 6f * scale;

            // ---------------- Rx table ----------------
            float headerHeight = 22f * scale;
            float rowHeight = 20f * scale;
            float footerHeight = 46f * scale;
            float tableBottom = bounds.Bottom - footerHeight;

            string[] headers =
            {
                "#",
                L.T("prescriptions.medicine"),
                L.T("prescriptions.dose"),
                L.T("prescriptions.frequency"),
                L.T("prescriptions.duration"),
                L.T("prescriptions.instructions")
            };

            using (var headerBrush = new SolidBrush(UiStyle.Maroon))
                graphics.FillRectangle(headerBrush, left, y, width, headerHeight);

            for (int column = 0; column < headers.Length; column++)
            {
                RectangleF cell = CellRectangle(left, width, column, y, headerHeight, rtl);
                DrawText(graphics, headers[column], headerFont, Brushes.White, Inset(cell, 5f),
                    column == 0 ? StringAlignment.Center : StringAlignment.Near);
            }

            y += headerHeight;

            int itemIndex = Math.Max(0, startItemIndex);
            int row = 0;

            while (itemIndex < prescription.Items.Count && y + rowHeight <= tableBottom)
            {
                PrescriptionItem item = prescription.Items[itemIndex];

                if (row % 2 == 1)
                {
                    using var altBrush = new SolidBrush(UiStyle.GridAlternateRow);
                    graphics.FillRectangle(altBrush, left, y, width, rowHeight);
                }

                string[] values =
                {
                    (itemIndex + 1).ToString(Localization.FormatCulture),
                    item.MedicineName ?? string.Empty,
                    item.Dose ?? string.Empty,
                    item.Frequency ?? string.Empty,
                    item.Duration ?? string.Empty,
                    item.Instructions ?? string.Empty
                };

                for (int column = 0; column < values.Length; column++)
                {
                    RectangleF cell = CellRectangle(left, width, column, y, rowHeight, rtl);
                    DrawText(graphics, values[column], smallFont, foreBrush, Inset(cell, 5f),
                        column == 0 ? StringAlignment.Center : StringAlignment.Near);
                }

                using (var linePen = new Pen(UiStyle.GridLine, 1f))
                    graphics.DrawLine(linePen, left, y + rowHeight, left + width, y + rowHeight);

                y += rowHeight;
                row++;
                itemIndex++;
            }

            nextItemIndex = itemIndex;

            if (prescription.Items.Count == 0)
            {
                DrawText(graphics, L.T("prescriptions.noItems"), metaFont, mutedBrush,
                    new RectangleF(left, y, width, rowHeight), StringAlignment.Near);
                y += rowHeight;
            }

            // ---------------- Footer ----------------
            float footerY = bounds.Bottom - footerHeight + 6f * scale;

            using (var linePen = new Pen(UiStyle.GridLine, 1f))
                graphics.DrawLine(linePen, left, footerY, bounds.Right, footerY);

            footerY += 6f * scale;

            DrawText(graphics, L.T("prescriptions.doctorSignature"), metaFont, mutedBrush,
                new RectangleF(left, footerY, width * 0.5f, 16f * scale),
                rtl ? StringAlignment.Far : StringAlignment.Near);

            DrawText(graphics, L.T("billing.printedOn", Localization.FormatDateTime(DateTime.Now)),
                smallFont, mutedBrush,
                new RectangleF(left + width * 0.5f, footerY, width * 0.5f, 16f * scale),
                rtl ? StringAlignment.Near : StringAlignment.Far);
        }

        // ------------------------------------------------------------------
        //  Document plumbing
        // ------------------------------------------------------------------
        /// <summary>Builds the print document and wires the paginated print handler.</summary>
        private static PrintDocument BuildDocument(Prescription prescription, Patient patient, Clinic clinic, bool a5)
        {
            var document = new PrintDocument
            {
                DocumentName = L.T("prescriptions.rxTitle") + " " + prescription.PrescriptionID
            };

            ConfigurePaper(document, a5);

            int nextItemIndex = 0;

            document.PrintPage += (_, e) =>
            {
                if (e.Graphics == null)
                {
                    e.HasMorePages = false;
                    return;
                }

                Rectangle bounds = e.MarginBounds;
                if (bounds.Width <= 0 || bounds.Height <= 0)
                {
                    bounds = new Rectangle(0, 0,
                        a5 ? A5PaperWidth : A4PaperWidth,
                        a5 ? A5PaperHeight : A4PaperHeight);
                }

                int before = nextItemIndex;

                DrawPrescription(e.Graphics, bounds, prescription, patient, clinic, a5,
                    nextItemIndex, out nextItemIndex);

                // Stop when nothing was drawn any more (a page too small to hold one row).
                e.HasMorePages = nextItemIndex > before && nextItemIndex < prescription.Items.Count;
            };

            return document;
        }

        /// <summary>Applies the configured printer and the A5 / A4 paper size.</summary>
        private static void ConfigurePaper(PrintDocument document, bool a5)
        {
            PageSettings settings = document.DefaultPageSettings;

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

            settings.Landscape = false;

            if (a5)
            {
                settings.Margins = new Margins(40, 40, 40, 40);

                try
                {
                    settings.PaperSize = new PaperSize("A5", A5PaperWidth, A5PaperHeight);
                }
                catch (Exception ex)
                {
                    Logger.Warn("The A5 paper size could not be applied: " + ex.Message);
                }
            }
            else
            {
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

        /// <summary>Shows a preview dialog (RTL aware).</summary>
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
                Logger.Error("Printing the prescription failed.", ex);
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

        // ------------------------------------------------------------------
        //  Drawing helpers
        // ------------------------------------------------------------------
        /// <summary>Rectangle of one Rx table column (mirrored when the language is Arabic).</summary>
        private static RectangleF CellRectangle(float left, float width, int column, float y, float height, bool rtl)
        {
            float offset = 0f;

            for (int index = 0; index < column; index++)
                offset += ColumnFractions[index] * width;

            float columnWidth = ColumnFractions[column] * width;
            float x = rtl ? left + width - offset - columnWidth : left + offset;

            return new RectangleF(x, y, columnWidth, height);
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
    }
}
