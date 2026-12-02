using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access of the financial reports.
    ///
    /// All statements:
    ///  - are parameterized,
    ///  - filter by the ClinicID given by the BLL (Session.ClinicID),
    ///  - exclude cancelled invoices from the revenue (money actually collected),
    ///  - use the business dates (Invoices.QueueDate, Expenses.ExpenseDate).
    ///
    /// The report is assembled from small aggregate queries instead of loading
    /// rows into memory, so the cost stays constant whatever the number of
    /// invoices / expenses of the period.
    /// </summary>
    public static class ReportDAL
    {
        /// <summary>Invoice filter shared by every aggregate (status = optional).</summary>
        private const string InvoiceWhere = @"
WHERE i.ClinicID = @ClinicID
  AND i.QueueDate >= @DateFrom
  AND i.QueueDate <= @DateTo
  AND i.PaymentStatus <> N'Cancelled'
  AND (@Status IS NULL OR i.PaymentStatus = @Status)";

        /// <summary>Expense filter (expenses have no payment status).</summary>
        private const string ExpenseWhere = @"
WHERE e.ClinicID = @ClinicID
  AND e.ExpenseDate >= @DateFrom
  AND e.ExpenseDate <= @DateTo";

        // ------------------------------------------------------------------
        //  Report
        // ------------------------------------------------------------------
        /// <summary>
        /// Builds the complete financial report of the clinic for the period.
        /// </summary>
        public static async Task<FinancialReport> GetAsync(
            int clinicId,
            DateTime dateFrom,
            DateTime dateTo,
            string? status)
        {
            DateTime from = dateFrom.Date;
            DateTime to = dateTo.Date;
            string? statusFilter = string.IsNullOrWhiteSpace(status) ? null : status.Trim();

            var report = new FinancialReport
            {
                DateFrom = from,
                DateTo = to,
                PaymentStatus = statusFilter
            };

            // ---------------- Summary ----------------
            const string summarySql = @"
SELECT
    ISNULL(SUM(i.AmountPaid), 0)  AS TotalRevenue,
    ISNULL(SUM(i.TotalAmount), 0) AS TotalCharged,
    ISNULL(SUM(i.Remaining), 0)   AS Outstanding,
    COUNT(*)                      AS InvoiceCount,
    COUNT(DISTINCT i.PatientID)   AS PatientCount
FROM dbo.Invoices i" + InvoiceWhere + ";";

            await Db.ExecuteReaderAsync(
                summarySql,
                async reader =>
                {
                    if (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        report.TotalRevenue = reader.GetDecimal(reader.GetOrdinal("TotalRevenue"));
                        report.TotalCharged = reader.GetDecimal(reader.GetOrdinal("TotalCharged"));
                        report.Outstanding = reader.GetDecimal(reader.GetOrdinal("Outstanding"));
                        report.InvoiceCount = reader.GetInt32(reader.GetOrdinal("InvoiceCount"));
                        report.PatientCount = reader.GetInt32(reader.GetOrdinal("PatientCount"));
                    }

                    return true;
                },
                IntParam("@ClinicID", clinicId),
                DateParam("@DateFrom", from),
                DateParam("@DateTo", to),
                NvarCharParam("@Status", statusFilter)).ConfigureAwait(false);

            // ---------------- Expenses total ----------------
            const string expensesSql = "SELECT ISNULL(SUM(e.Amount), 0) FROM dbo.Expenses e" + ExpenseWhere;

            report.TotalExpenses = await Db.ExecuteScalarAsync<decimal>(
                expensesSql,
                IntParam("@ClinicID", clinicId),
                DateParam("@DateFrom", from),
                DateParam("@DateTo", to)).ConfigureAwait(false);

            // ---------------- By payment method ----------------
            const string methodSql = @"
SELECT
    i.PaymentMethod               AS PaymentMethod,
    ISNULL(SUM(i.AmountPaid), 0)  AS Collected,
    COUNT(*)                      AS InvoiceCount
FROM dbo.Invoices i" + InvoiceWhere + @"
GROUP BY i.PaymentMethod
ORDER BY Collected DESC;";

            report.ByMethod.AddRange(await Db.ExecuteReaderAsync(
                methodSql,
                async reader =>
                {
                    var rows = new List<ReportMethodRow>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        rows.Add(new ReportMethodRow
                        {
                            PaymentMethod = reader.GetString(reader.GetOrdinal("PaymentMethod")),
                            Collected = reader.GetDecimal(reader.GetOrdinal("Collected")),
                            InvoiceCount = reader.GetInt32(reader.GetOrdinal("InvoiceCount"))
                        });
                    }
                    return rows;
                },
                IntParam("@ClinicID", clinicId),
                DateParam("@DateFrom", from),
                DateParam("@DateTo", to),
                NvarCharParam("@Status", statusFilter)).ConfigureAwait(false));

            // ---------------- By doctor (doctor of the linked appointment) ----------------
            const string doctorSql = @"
SELECT
    ISNULL(d.FullName, N'')       AS DoctorName,
    ISNULL(SUM(i.AmountPaid), 0)  AS Collected,
    COUNT(*)                      AS InvoiceCount
FROM dbo.Invoices i
LEFT JOIN dbo.Appointments ap
       ON ap.AppointmentID = i.AppointmentID
      AND ap.ClinicID      = i.ClinicID
LEFT JOIN dbo.Users d
       ON d.UserID = ap.DoctorID" + InvoiceWhere + @"
GROUP BY d.FullName
ORDER BY Collected DESC;";

            report.ByDoctor.AddRange(await Db.ExecuteReaderAsync(
                doctorSql,
                async reader =>
                {
                    var rows = new List<ReportDoctorRow>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        rows.Add(new ReportDoctorRow
                        {
                            DoctorName = reader.GetString(reader.GetOrdinal("DoctorName")),
                            Collected = reader.GetDecimal(reader.GetOrdinal("Collected")),
                            InvoiceCount = reader.GetInt32(reader.GetOrdinal("InvoiceCount"))
                        });
                    }
                    return rows;
                },
                IntParam("@ClinicID", clinicId),
                DateParam("@DateFrom", from),
                DateParam("@DateTo", to),
                NvarCharParam("@Status", statusFilter)).ConfigureAwait(false));

            // ---------------- By day (invoices + expenses merged) ----------------
            var days = new Dictionary<DateTime, ReportDayRow>();

            const string dayRevenueSql = @"
SELECT
    i.QueueDate                   AS [Day],
    ISNULL(SUM(i.AmountPaid), 0)  AS Collected,
    COUNT(*)                      AS InvoiceCount
FROM dbo.Invoices i" + InvoiceWhere + @"
GROUP BY i.QueueDate
ORDER BY i.QueueDate;";

            await Db.ExecuteReaderAsync(
                dayRevenueSql,
                async reader =>
                {
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        DateTime day = reader.GetDateTime(reader.GetOrdinal("Day")).Date;

                        if (!days.TryGetValue(day, out ReportDayRow? row))
                        {
                            row = new ReportDayRow { Day = day };
                            days[day] = row;
                        }

                        row.Collected = reader.GetDecimal(reader.GetOrdinal("Collected"));
                        row.InvoiceCount = reader.GetInt32(reader.GetOrdinal("InvoiceCount"));
                    }

                    return true;
                },
                IntParam("@ClinicID", clinicId),
                DateParam("@DateFrom", from),
                DateParam("@DateTo", to),
                NvarCharParam("@Status", statusFilter)).ConfigureAwait(false);

            const string dayExpenseSql = @"
SELECT
    e.ExpenseDate          AS [Day],
    ISNULL(SUM(e.Amount), 0) AS Expenses
FROM dbo.Expenses e" + ExpenseWhere + @"
GROUP BY e.ExpenseDate
ORDER BY e.ExpenseDate;";

            await Db.ExecuteReaderAsync(
                dayExpenseSql,
                async reader =>
                {
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        DateTime day = reader.GetDateTime(reader.GetOrdinal("Day")).Date;

                        if (!days.TryGetValue(day, out ReportDayRow? row))
                        {
                            row = new ReportDayRow { Day = day };
                            days[day] = row;
                        }

                        row.Expenses = reader.GetDecimal(reader.GetOrdinal("Expenses"));
                    }

                    return true;
                },
                IntParam("@ClinicID", clinicId),
                DateParam("@DateFrom", from),
                DateParam("@DateTo", to)).ConfigureAwait(false);

            var orderedDays = new List<ReportDayRow>(days.Values);
            orderedDays.Sort((left, right) => left.Day.CompareTo(right.Day));
            report.ByDay.AddRange(orderedDays);

            // ---------------- Cancelled invoices (own table, excluded from revenue) ----------------
            const string cancelledSql = @"
SELECT
    i.InvoiceID,
    i.DailyQueueNumber,
    i.QueueDate,
    p.FullName                    AS PatientName,
    i.TotalAmount,
    i.AmountPaid,
    ISNULL(i.CancelReason, N'')   AS CancelReason,
    i.CancelledDate,
    ISNULL(cu.FullName, N'')      AS CancelledByName
FROM dbo.Invoices i
INNER JOIN dbo.Patients p ON p.PatientID = i.PatientID
LEFT  JOIN dbo.Users   cu ON cu.UserID   = i.CancelledBy
WHERE i.ClinicID = @ClinicID
  AND i.QueueDate >= @DateFrom
  AND i.QueueDate <= @DateTo
  AND i.PaymentStatus = N'Cancelled'
ORDER BY ISNULL(i.CancelledDate, i.InvoiceDate) DESC, i.InvoiceID DESC;";

            report.CancelledInvoices.AddRange(await Db.ExecuteReaderAsync(
                cancelledSql,
                async reader =>
                {
                    var rows = new List<ReportCancelledInvoiceRow>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        int iCancelledDate = reader.GetOrdinal("CancelledDate");

                        rows.Add(new ReportCancelledInvoiceRow
                        {
                            InvoiceID = reader.GetInt32(reader.GetOrdinal("InvoiceID")),
                            DailyQueueNumber = reader.GetInt32(reader.GetOrdinal("DailyQueueNumber")),
                            QueueDate = reader.GetDateTime(reader.GetOrdinal("QueueDate")),
                            PatientName = reader.GetString(reader.GetOrdinal("PatientName")),
                            TotalAmount = reader.GetDecimal(reader.GetOrdinal("TotalAmount")),
                            AmountPaid = reader.GetDecimal(reader.GetOrdinal("AmountPaid")),
                            CancelReason = reader.GetString(reader.GetOrdinal("CancelReason")),
                            CancelledDate = reader.IsDBNull(iCancelledDate) ? null : reader.GetDateTime(iCancelledDate),
                            CancelledByName = reader.GetString(reader.GetOrdinal("CancelledByName"))
                        });
                    }
                    return rows;
                },
                IntParam("@ClinicID", clinicId),
                DateParam("@DateFrom", from),
                DateParam("@DateTo", to)).ConfigureAwait(false));

            return report;
        }

        // ------------------------------------------------------------------
        //  Parameter helpers
        // ------------------------------------------------------------------
        private static SqlParameter IntParam(string name, int value)
        {
            return new SqlParameter(name, SqlDbType.Int) { Value = value };
        }

        private static SqlParameter DateParam(string name, DateTime value)
        {
            return new SqlParameter(name, SqlDbType.Date) { Value = value.Date };
        }

        private static SqlParameter NvarCharParam(string name, string? value)
        {
            return new SqlParameter(name, SqlDbType.NVarChar, 20)
            {
                Value = (object?)value ?? DBNull.Value
            };
        }
    }
}
