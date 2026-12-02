using System;
using System.Collections.Generic;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Revenue collected per payment method (Cash / Card / Wallet / Transfer).
    /// </summary>
    public sealed class ReportMethodRow
    {
        /// <summary>One of <see cref="PaymentMethods"/>.</summary>
        public string PaymentMethod { get; set; } = PaymentMethods.Cash;

        /// <summary>Money actually collected (SUM of Invoices.AmountPaid).</summary>
        public decimal Collected { get; set; }

        /// <summary>Number of invoices of that method.</summary>
        public int InvoiceCount { get; set; }
    }

    /// <summary>
    /// Revenue collected per doctor (the doctor of the linked appointment).
    /// Invoices without an appointment are grouped under an empty name and shown
    /// with the localized "no doctor" label.
    /// </summary>
    public sealed class ReportDoctorRow
    {
        /// <summary>Doctor full name, or empty for walk-in invoices.</summary>
        public string DoctorName { get; set; } = string.Empty;

        public decimal Collected { get; set; }

        public int InvoiceCount { get; set; }
    }

    /// <summary>
    /// One day of the financial report: collected revenue and expenses.
    /// </summary>
    public sealed class ReportDayRow
    {
        /// <summary>Business day (Invoices.QueueDate / Expenses.ExpenseDate).</summary>
        public DateTime Day { get; set; }

        public decimal Collected { get; set; }

        public decimal Expenses { get; set; }

        public int InvoiceCount { get; set; }

        /// <summary>Collected - Expenses for the day.</summary>
        public decimal Net => Collected - Expenses;
    }

    /// <summary>
    /// One cancelled invoice of the report period (kept in the records, never
    /// deleted). Shown in its own table of the Reports screen and of the Excel
    /// export so a cancelled invoice is always traceable.
    /// </summary>
    public sealed class ReportCancelledInvoiceRow
    {
        public int InvoiceID { get; set; }

        /// <summary>Daily queue number assigned when the invoice was created.</summary>
        public int DailyQueueNumber { get; set; }

        /// <summary>Business day of the invoice (Invoices.QueueDate).</summary>
        public DateTime QueueDate { get; set; }

        public string PatientName { get; set; } = string.Empty;

        /// <summary>ExamFee - Discount (the invoice amount).</summary>
        public decimal TotalAmount { get; set; }

        /// <summary>Money that had already been collected before the cancellation.</summary>
        public decimal AmountPaid { get; set; }

        /// <summary>Mandatory cancellation reason.</summary>
        public string CancelReason { get; set; } = string.Empty;

        /// <summary>When the invoice was cancelled (null for legacy rows).</summary>
        public DateTime? CancelledDate { get; set; }

        /// <summary>Full name of the user who cancelled, or empty for legacy rows.</summary>
        public string CancelledByName { get; set; } = string.Empty;
    }

    /// <summary>
    /// Complete financial report of one clinic for a period.
    ///
    /// Revenue always means money ACTUALLY collected (SUM of AmountPaid) on
    /// non-cancelled invoices; cancelled invoices are excluded, exactly like
    /// dbo.usp_Dashboard. Expenses are the expenses recorded in the same period.
    /// </summary>
    public sealed class FinancialReport
    {
        public DateTime DateFrom { get; set; }

        public DateTime DateTo { get; set; }

        /// <summary>Optional invoice payment status filter (null = all statuses).</summary>
        public string? PaymentStatus { get; set; }

        /// <summary>Money actually collected in the period.</summary>
        public decimal TotalRevenue { get; set; }

        /// <summary>Total charged on the invoices (ExamFee - Discount), for information.</summary>
        public decimal TotalCharged { get; set; }

        /// <summary>Balance still owed on the invoices of the period.</summary>
        public decimal Outstanding { get; set; }

        /// <summary>Expenses recorded in the period.</summary>
        public decimal TotalExpenses { get; set; }

        /// <summary>Revenue - Expenses.</summary>
        public decimal NetIncome => TotalRevenue - TotalExpenses;

        /// <summary>Number of invoices in the period (cancelled excluded).</summary>
        public int InvoiceCount { get; set; }

        /// <summary>Distinct patients of those invoices.</summary>
        public int PatientCount { get; set; }

        public List<ReportMethodRow> ByMethod { get; } = new List<ReportMethodRow>();

        public List<ReportDayRow> ByDay { get; } = new List<ReportDayRow>();

        public List<ReportDoctorRow> ByDoctor { get; } = new List<ReportDoctorRow>();

        /// <summary>
        /// Cancelled invoices of the period (own table, excluded from the revenue).
        /// </summary>
        public List<ReportCancelledInvoiceRow> CancelledInvoices { get; } = new List<ReportCancelledInvoiceRow>();

        /// <summary>True when the report has nothing to show.</summary>
        public bool IsEmpty => InvoiceCount == 0 && TotalExpenses == 0m && ByDay.Count == 0;

        public override string ToString() =>
            "Report " + DateFrom.ToString("yyyy-MM-dd") + ".." + DateTo.ToString("yyyy-MM-dd") +
            " revenue " + TotalRevenue.ToString("0.00") + ", expenses " +
            TotalExpenses.ToString("0.00") + ", net " + NetIncome.ToString("0.00");
    }
}
