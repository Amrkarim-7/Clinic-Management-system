using System;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access of the dashboard.
    ///
    /// The five operational KPIs come from the database procedure
    /// dbo.usp_Dashboard (created in Phase 1); the month-to-date revenue and
    /// expenses are computed by a second, parameterized SELECT on the same
    /// command (two result sets, one round trip).
    ///
    /// Everything is filtered by the ClinicID given by the BLL
    /// (Session.ClinicID); the procedure also filters internally.
    /// </summary>
    public static class DashboardDAL
    {
        /// <summary>
        /// Loads one dashboard snapshot of the clinic. The financial figures are
        /// always read here; the BLL decides whether the user may see them.
        /// </summary>
        public static async Task<DashboardSnapshot> GetAsync(int clinicId)
        {
            const string sql = @"
EXEC dbo.usp_Dashboard @ClinicID = @ClinicID;

DECLARE @MonthStart DATE = DATEFROMPARTS(YEAR(SYSDATETIME()), MONTH(SYSDATETIME()), 1);
DECLARE @Today      DATE = CAST(SYSDATETIME() AS DATE);

SELECT
    (SELECT ISNULL(SUM(i.AmountPaid), 0)
       FROM dbo.Invoices i
      WHERE i.ClinicID = @ClinicID
        AND i.PaymentStatus <> N'Cancelled'
        AND i.QueueDate >= @MonthStart
        AND i.QueueDate <= @Today)                     AS MonthRevenue,

    (SELECT ISNULL(SUM(e.Amount), 0)
       FROM dbo.Expenses e
      WHERE e.ClinicID = @ClinicID
        AND e.ExpenseDate >= @MonthStart
        AND e.ExpenseDate <= @Today)                   AS MonthExpenses;";

            return await Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var snapshot = new DashboardSnapshot { FetchedAt = DateTime.Now };

                    // ---------------- Result set 1: dbo.usp_Dashboard ----------------
                    if (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        snapshot.TodayPatients = reader.GetInt32(reader.GetOrdinal("TodayPatients"));
                        snapshot.TodayRevenue = reader.GetDecimal(reader.GetOrdinal("TodayRevenue"));
                        snapshot.PendingAppointments = reader.GetInt32(reader.GetOrdinal("PendingAppointments"));
                        snapshot.TodayInvoices = reader.GetInt32(reader.GetOrdinal("TodayInvoices"));
                        snapshot.OutstandingAmount = reader.GetDecimal(reader.GetOrdinal("OutstandingAmount"));
                    }

                    // ---------------- Result set 2: month to date ----------------
                    if (await reader.NextResultAsync().ConfigureAwait(false) &&
                        await reader.ReadAsync().ConfigureAwait(false))
                    {
                        snapshot.MonthRevenue = reader.GetDecimal(reader.GetOrdinal("MonthRevenue"));
                        snapshot.MonthExpenses = reader.GetDecimal(reader.GetOrdinal("MonthExpenses"));
                    }

                    return snapshot;
                },
                new SqlParameter("@ClinicID", SqlDbType.Int) { Value = clinicId }).ConfigureAwait(false);
        }
    }
}
