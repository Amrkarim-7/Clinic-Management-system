using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// One snapshot of the dashboard (the KPIs of dbo.usp_Dashboard plus the
    /// month-to-date financial result).
    ///
    /// Operational values are available to every role; the financial values are
    /// only filled when the user has Permission.DashboardFinancials (Doctor /
    /// SuperAdmin), otherwise <see cref="IncludesFinancials"/> is false.
    /// </summary>
    public sealed class DashboardSnapshot
    {
        /// <summary>Distinct patients with a non-cancelled appointment today.</summary>
        public int TodayPatients { get; set; }

        /// <summary>Money actually collected today (cancelled invoices excluded).</summary>
        public decimal TodayRevenue { get; set; }

        /// <summary>Appointments still waiting to be seen (today and later).</summary>
        public int PendingAppointments { get; set; }

        /// <summary>Invoices issued today (cancelled invoices excluded).</summary>
        public int TodayInvoices { get; set; }

        /// <summary>Total unpaid balance of the clinic.</summary>
        public decimal OutstandingAmount { get; set; }

        /// <summary>Money collected from the 1st of the current month until today.</summary>
        public decimal MonthRevenue { get; set; }

        /// <summary>Expenses of the same month-to-date period.</summary>
        public decimal MonthExpenses { get; set; }

        /// <summary>Month-to-date revenue - expenses.</summary>
        public decimal MonthNetIncome => MonthRevenue - MonthExpenses;

        /// <summary>True when the financial figures were loaded for this user.</summary>
        public bool IncludesFinancials { get; set; }

        /// <summary>Local time of the load (shown as "last updated").</summary>
        public DateTime FetchedAt { get; set; }

        public override string ToString() =>
            "Today patients " + TodayPatients + ", revenue " + TodayRevenue.ToString("0.00") +
            ", pending " + PendingAppointments;
    }
}
