using System;
using System.Drawing;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Row colors of the appointment grids (schedule + daily queue).
    ///
    /// Every status has its own pastel background so the queue can be read at a
    /// glance: waiting (white), arrived (yellow), completed (green),
    /// cancelled (gray), no-show (red). Selection keeps the maroon color of
    /// <see cref="UiStyle"/> because the grids never override SelectionBackColor.
    /// </summary>
    internal static class AppointmentVisuals
    {
        private static readonly Color CheckedInRow = Color.FromArgb(255, 248, 220);
        private static readonly Color CompletedRow = Color.FromArgb(232, 245, 233);
        private static readonly Color CancelledRow = Color.FromArgb(242, 242, 242);
        private static readonly Color NoShowRow = Color.FromArgb(253, 235, 235);

        /// <summary>
        /// Background of a row. <see cref="Color.Empty"/> means "keep the default"
        /// (white / alternating row color) and is used for the Booked status.
        /// </summary>
        public static Color RowBackColor(string? status)
        {
            if (string.Equals(status, AppointmentStatuses.CheckedIn, StringComparison.OrdinalIgnoreCase))
                return CheckedInRow;

            if (string.Equals(status, AppointmentStatuses.Completed, StringComparison.OrdinalIgnoreCase))
                return CompletedRow;

            if (string.Equals(status, AppointmentStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
                return CancelledRow;

            if (string.Equals(status, AppointmentStatuses.NoShow, StringComparison.OrdinalIgnoreCase))
                return NoShowRow;

            return Color.Empty;
        }

        /// <summary>Text color of a row (muted for cancelled appointments).</summary>
        public static Color RowForeColor(string? status)
        {
            return string.Equals(status, AppointmentStatuses.Cancelled, StringComparison.OrdinalIgnoreCase)
                ? UiStyle.TextMuted
                : UiStyle.TextPrimary;
        }
    }
}
