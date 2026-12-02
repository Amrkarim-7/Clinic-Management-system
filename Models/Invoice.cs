using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Payment status values allowed by CK_Invoices_PaymentStatus.
    /// The status is derived from the amounts (TotalAmount vs AmountPaid).
    /// </summary>
    public static class InvoiceStatuses
    {
        public const string Paid = "Paid";
        public const string Partial = "Partial";
        public const string Unpaid = "Unpaid";
        public const string Cancelled = "Cancelled";

        public static readonly string[] All = { Paid, Partial, Unpaid, Cancelled };

        public static string ToDisplayKey(string? status)
        {
            return status switch
            {
                Paid => "billing.status.paid",
                Partial => "billing.status.partial",
                Unpaid => "billing.status.unpaid",
                Cancelled => "billing.status.cancelled",
                _ => "common.none"
            };
        }
    }

    /// <summary>
    /// Payment methods allowed by CK_Invoices_PaymentMethod.
    /// </summary>
    public static class PaymentMethods
    {
        public const string Cash = "Cash";
        public const string Card = "Card";
        public const string Wallet = "Wallet";
        public const string Transfer = "Transfer";

        public static readonly string[] All = { Cash, Card, Wallet, Transfer };

        public static string ToDisplayKey(string? method)
        {
            return method switch
            {
                Cash => "common.cash",
                Card => "common.card",
                Wallet => "common.wallet",
                Transfer => "common.transfer",
                _ => "common.none"
            };
        }
    }

    /// <summary>
    /// Represents one row of dbo.Invoices.
    /// <see cref="TotalAmount"/> and <see cref="Remaining"/> are PERSISTED computed
    /// columns in SQL Server and must never be written by the application.
    /// </summary>
    public class Invoice
    {
        public int InvoiceID { get; set; }

        public int ClinicID { get; set; }

        public int PatientID { get; set; }

        /// <summary>Filled by joins.</summary>
        public string? PatientName { get; set; }

        public int? AppointmentID { get; set; }

        public DateTime QueueDate { get; set; }

        /// <summary>Generated only by dbo.usp_CreateInvoice (never in client code).</summary>
        public int DailyQueueNumber { get; set; }

        public decimal ExamFee { get; set; }

        public decimal Discount { get; set; }

        /// <summary>ExamFee - Discount (computed column, read-only).</summary>
        public decimal TotalAmount { get; set; }

        public decimal AmountPaid { get; set; }

        /// <summary>TotalAmount - AmountPaid (computed column, read-only).</summary>
        public decimal Remaining { get; set; }

        /// <summary>One of <see cref="InvoiceStatuses"/>.</summary>
        public string PaymentStatus { get; set; } = InvoiceStatuses.Unpaid;

        /// <summary>One of <see cref="PaymentMethods"/>.</summary>
        public string PaymentMethod { get; set; } = PaymentMethods.Cash;

        public DateTime InvoiceDate { get; set; }

        public int CreatedBy { get; set; }

        /// <summary>Filled by joins.</summary>
        public string? CreatedByName { get; set; }

        public string? CancelReason { get; set; }

        /// <summary>
        /// User who cancelled the invoice (dbo.Invoices.CancelledBy).
        /// Null when the invoice was cancelled before the column existed.
        /// </summary>
        public int? CancelledBy { get; set; }

        /// <summary>Filled by the join on dbo.Users (the user who cancelled).</summary>
        public string? CancelledByName { get; set; }

        /// <summary>Moment of the cancellation (dbo.Invoices.CancelledDate).</summary>
        public DateTime? CancelledDate { get; set; }

        public string PaymentStatusDisplayKey => InvoiceStatuses.ToDisplayKey(PaymentStatus);

        public string PaymentMethodDisplayKey => PaymentMethods.ToDisplayKey(PaymentMethod);

        public bool IsCancelled => string.Equals(PaymentStatus, InvoiceStatuses.Cancelled, StringComparison.OrdinalIgnoreCase);

        public override string ToString() => $"#{InvoiceID} - {PatientName} - {TotalAmount:N2}";
    }
}
