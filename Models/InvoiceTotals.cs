using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Aggregate of the invoices matching the current filters (all pages).
    /// Fed by a separate SQL aggregate so the totals bar never depends on the
    /// rows that happen to be loaded in the grid.
    /// </summary>
    public sealed class InvoiceTotals
    {
        /// <summary>Number of invoices matching the filter (cancelled included).</summary>
        public int InvoiceCount { get; init; }

        /// <summary>Sum of the total amount of the non-cancelled invoices.</summary>
        public decimal TotalAmount { get; init; }

        /// <summary>Sum of the paid amount of the non-cancelled invoices.</summary>
        public decimal AmountPaid { get; init; }

        /// <summary>Sum of the remaining amount of the non-cancelled invoices.</summary>
        public decimal Remaining { get; init; }
    }
}
