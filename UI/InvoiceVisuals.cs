using System;
using System.Drawing;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Row colors of the invoices grid.
    ///
    /// Each payment status has a pastel background so the desk can read the day
    /// at a glance: paid (green), partial (yellow), unpaid (red) and cancelled
    /// (gray with muted text). Selection keeps the maroon color of
    /// <see cref="UiStyle"/> because the grid never overrides SelectionBackColor.
    /// </summary>
    internal static class InvoiceVisuals
    {
        private static readonly Color PaidRow = Color.FromArgb(232, 245, 233);
        private static readonly Color PartialRow = Color.FromArgb(255, 248, 220);
        private static readonly Color UnpaidRow = Color.FromArgb(253, 235, 235);
        private static readonly Color CancelledRow = Color.FromArgb(242, 242, 242);

        /// <summary>Background of a row; <see cref="Color.Empty"/> means "keep the default".</summary>
        public static Color RowBackColor(string? status)
        {
            if (string.Equals(status, InvoiceStatuses.Paid, StringComparison.OrdinalIgnoreCase))
                return PaidRow;

            if (string.Equals(status, InvoiceStatuses.Partial, StringComparison.OrdinalIgnoreCase))
                return PartialRow;

            if (string.Equals(status, InvoiceStatuses.Unpaid, StringComparison.OrdinalIgnoreCase))
                return UnpaidRow;

            if (string.Equals(status, InvoiceStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
                return CancelledRow;

            return Color.Empty;
        }

        /// <summary>Text color of a row (muted for cancelled invoices).</summary>
        public static Color RowForeColor(string? status)
        {
            return string.Equals(status, InvoiceStatuses.Cancelled, StringComparison.OrdinalIgnoreCase)
                ? UiStyle.TextMuted
                : UiStyle.TextPrimary;
        }
    }
}
