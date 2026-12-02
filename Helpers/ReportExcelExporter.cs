using System;
using System.Globalization;
using System.IO;
using ClosedXML.Excel;
using ClinicManagement.Models;

namespace ClinicManagement.Helpers
{
    /// <summary>
    /// Excel export of a <see cref="FinancialReport"/> with ClosedXML (the only
    /// spreadsheet package allowed by the project rules).
    ///
    /// Five worksheets: Summary, By Day, By Method, By Doctor and Cancelled
    /// Invoices. Headers use the maroon / white application style, money cells use
    /// a two-decimal format and Arabic workbooks are created right-to-left.
    /// </summary>
    public static class ReportExcelExporter
    {
        private const string MaroonHex = "#800000";
        private const string MoneyFormat = "#,##0.00";
        private const string DateFormat = "yyyy-mm-dd";

        /// <summary>Suggested file name of the export.</summary>
        public static string SuggestedFileName(FinancialReport report)
        {
            DateTime from = report?.DateFrom ?? DateTime.Today;
            DateTime to = report?.DateTo ?? DateTime.Today;

            return "financial_report_" +
                   from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "_" +
                   to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".xlsx";
        }

        /// <summary>Writes the workbook to <paramref name="path"/> (throws on I/O errors).</summary>
        public static void Export(FinancialReport report, Clinic? clinic, string path)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("The target path is empty.", nameof(path));

            using var workbook = new XLWorkbook();

            BuildSummarySheet(workbook, report, clinic);
            BuildDaySheet(workbook, report);
            BuildMethodSheet(workbook, report);
            BuildDoctorSheet(workbook, report);
            BuildCancelledSheet(workbook, report);

            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(folder) && !Directory.Exists(folder))
                Directory.CreateDirectory(folder);

            workbook.SaveAs(path);
        }

        // ------------------------------------------------------------------
        //  Sheets
        // ------------------------------------------------------------------
        private static void BuildSummarySheet(XLWorkbook workbook, FinancialReport report, Clinic? clinic)
        {
            IXLWorksheet sheet = workbook.Worksheets.Add(L.T("reports.summary"));
            sheet.RightToLeft = Localization.IsRightToLeft;

            int row = 1;

            if (clinic != null && !string.IsNullOrWhiteSpace(clinic.ClinicName))
            {
                sheet.Cell(row, 1).Value = clinic.ClinicName;
                sheet.Cell(row, 1).Style.Font.Bold = true;
                sheet.Cell(row, 1).Style.Font.FontSize = 14;
                sheet.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml(MaroonHex);
                row++;
            }

            sheet.Cell(row, 1).Value = L.T("reports.title");
            sheet.Cell(row, 1).Style.Font.Bold = true;
            sheet.Cell(row, 1).Style.Font.FontSize = 16;
            row += 2;

            WriteLabelValue(sheet, row++, L.T("reports.dateRange"),
                report.DateFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " - " +
                report.DateTo.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            WriteLabelValue(sheet, row++, L.T("reports.paymentStatus"),
                string.IsNullOrEmpty(report.PaymentStatus)
                    ? L.T("reports.filterAllStatuses")
                    : L.T(InvoiceStatuses.ToDisplayKey(report.PaymentStatus)));
            WriteLabelValue(sheet, row++, L.T("reports.generatedOn"), Localization.FormatDateTime(DateTime.Now));

            row++;

            WriteMoneyRow(sheet, row++, L.T("reports.totalRevenue"), report.TotalRevenue);
            WriteMoneyRow(sheet, row++, L.T("reports.charged"), report.TotalCharged);
            WriteMoneyRow(sheet, row++, L.T("reports.outstanding"), report.Outstanding);
            WriteMoneyRow(sheet, row++, L.T("reports.totalExpenses"), report.TotalExpenses);
            WriteMoneyRow(sheet, row++, L.T("reports.netIncome"), report.NetIncome);

            sheet.Cell(row, 1).Value = L.T("reports.invoiceCount");
            sheet.Cell(row, 2).Value = report.InvoiceCount;
            row++;

            sheet.Cell(row, 1).Value = L.T("reports.patientCount");
            sheet.Cell(row, 2).Value = report.PatientCount;
            row += 2;

            sheet.Cell(row, 1).Value = L.T("reports.excludedCancelled");
            sheet.Cell(row, 1).Style.Font.Italic = true;
            sheet.Cell(row, 1).Style.Font.FontColor = XLColor.Gray;

            sheet.Columns().AdjustToContents();
        }

        private static void BuildDaySheet(XLWorkbook workbook, FinancialReport report)
        {
            IXLWorksheet sheet = workbook.Worksheets.Add(L.T("reports.byDay"));
            sheet.RightToLeft = Localization.IsRightToLeft;

            WriteHeader(sheet, 1, L.T("reports.day"), L.T("reports.invoiceCount"),
                L.T("reports.collected"), L.T("reports.expenses"), L.T("reports.net"));

            int row = 2;
            foreach (ReportDayRow day in report.ByDay)
            {
                sheet.Cell(row, 1).Value = day.Day;
                sheet.Cell(row, 1).Style.DateFormat.Format = DateFormat;
                sheet.Cell(row, 2).Value = day.InvoiceCount;
                sheet.Cell(row, 3).Value = day.Collected;
                sheet.Cell(row, 4).Value = day.Expenses;
                sheet.Cell(row, 5).Value = day.Net;

                sheet.Cell(row, 3).Style.NumberFormat.Format = MoneyFormat;
                sheet.Cell(row, 4).Style.NumberFormat.Format = MoneyFormat;
                sheet.Cell(row, 5).Style.NumberFormat.Format = MoneyFormat;
                row++;
            }

            sheet.Range(1, 1, Math.Max(1, row - 1), 5).Style.Border.BottomBorder = XLBorderStyleValues.Hair;
            sheet.Columns().AdjustToContents();
        }

        private static void BuildMethodSheet(XLWorkbook workbook, FinancialReport report)
        {
            IXLWorksheet sheet = workbook.Worksheets.Add(L.T("reports.byMethod"));
            sheet.RightToLeft = Localization.IsRightToLeft;

            WriteHeader(sheet, 1, L.T("reports.method"), L.T("reports.invoiceCount"), L.T("reports.collected"));

            int row = 2;
            foreach (ReportMethodRow method in report.ByMethod)
            {
                sheet.Cell(row, 1).Value = L.T(PaymentMethods.ToDisplayKey(method.PaymentMethod));
                sheet.Cell(row, 2).Value = method.InvoiceCount;
                sheet.Cell(row, 3).Value = method.Collected;
                sheet.Cell(row, 3).Style.NumberFormat.Format = MoneyFormat;
                row++;
            }

            sheet.Columns().AdjustToContents();
        }

        private static void BuildDoctorSheet(XLWorkbook workbook, FinancialReport report)
        {
            IXLWorksheet sheet = workbook.Worksheets.Add(L.T("reports.byDoctor"));
            sheet.RightToLeft = Localization.IsRightToLeft;

            WriteHeader(sheet, 1, L.T("reports.doctor"), L.T("reports.invoiceCount"), L.T("reports.collected"));

            int row = 2;
            foreach (ReportDoctorRow doctor in report.ByDoctor)
            {
                sheet.Cell(row, 1).Value = string.IsNullOrWhiteSpace(doctor.DoctorName)
                    ? L.T("reports.noDoctor")
                    : doctor.DoctorName;
                sheet.Cell(row, 2).Value = doctor.InvoiceCount;
                sheet.Cell(row, 3).Value = doctor.Collected;
                sheet.Cell(row, 3).Style.NumberFormat.Format = MoneyFormat;
                row++;
            }

            sheet.Columns().AdjustToContents();
        }

        private static void BuildCancelledSheet(XLWorkbook workbook, FinancialReport report)
        {
            IXLWorksheet sheet = workbook.Worksheets.Add(L.T("reports.cancelledInvoices"));
            sheet.RightToLeft = Localization.IsRightToLeft;

            WriteHeader(sheet, 1,
                L.T("reports.cancelledAt"),
                L.T("billing.invoiceNumber"),
                L.T("billing.patientName"),
                L.T("reports.amount"),
                L.T("reports.cancelledReason"),
                L.T("reports.cancelledBy"));

            int row = 2;
            foreach (ReportCancelledInvoiceRow cancelled in report.CancelledInvoices)
            {
                sheet.Cell(row, 1).Value = cancelled.CancelledDate.HasValue
                    ? Localization.FormatDateTime(cancelled.CancelledDate.Value)
                    : Localization.FormatDate(cancelled.QueueDate);
                sheet.Cell(row, 2).Value = cancelled.InvoiceID;
                sheet.Cell(row, 3).Value = cancelled.PatientName;
                sheet.Cell(row, 4).Value = cancelled.TotalAmount;
                sheet.Cell(row, 4).Style.NumberFormat.Format = MoneyFormat;
                sheet.Cell(row, 5).Value = cancelled.CancelReason;
                sheet.Cell(row, 6).Value = string.IsNullOrWhiteSpace(cancelled.CancelledByName)
                    ? L.T("common.none")
                    : cancelled.CancelledByName;
                row++;
            }

            if (report.CancelledInvoices.Count == 0)
                sheet.Cell(row, 1).Value = L.T("reports.noCancelledInvoices");

            sheet.Columns().AdjustToContents();
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        private static void WriteLabelValue(IXLWorksheet sheet, int row, string label, string value)
        {
            sheet.Cell(row, 1).Value = label;
            sheet.Cell(row, 1).Style.Font.Bold = true;
            sheet.Cell(row, 2).Value = value;
        }

        private static void WriteMoneyRow(IXLWorksheet sheet, int row, string label, decimal value)
        {
            sheet.Cell(row, 1).Value = label;
            sheet.Cell(row, 1).Style.Font.Bold = true;
            sheet.Cell(row, 2).Value = value;
            sheet.Cell(row, 2).Style.NumberFormat.Format = MoneyFormat;
        }

        private static void WriteHeader(IXLWorksheet sheet, int row, params string[] captions)
        {
            for (int column = 0; column < captions.Length; column++)
            {
                IXLCell cell = sheet.Cell(row, column + 1);
                cell.Value = captions[column];
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontColor = XLColor.White;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml(MaroonHex);
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }

            sheet.Row(row).Height = 22;
        }
    }
}
