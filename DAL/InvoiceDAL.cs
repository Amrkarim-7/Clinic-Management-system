using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for dbo.Invoices.
    ///
    /// Rules:
    ///  - every statement is parameterized (never string concatenation),
    ///  - every query filters by the ClinicID passed by the BLL (Session.ClinicID),
    ///    so a clinic can never read or write another clinic's invoices,
    ///  - the daily queue number is generated ONLY by dbo.usp_CreateInvoice;
    ///    this class never computes a number in code,
    ///  - TotalAmount / Remaining are PERSISTED computed columns: they are read,
    ///    never inserted or updated,
    ///  - the grid is paged by SQL Server (OFFSET / FETCH), never in memory.
    /// </summary>
    public static class InvoiceDAL
    {
        /// <summary>Columns of one invoice row (with the joined names).</summary>
        private const string SelectList = @"
       i.InvoiceID,
       i.ClinicID,
       i.PatientID,
       p.FullName AS PatientName,
       i.AppointmentID,
       i.QueueDate,
       i.DailyQueueNumber,
       i.ExamFee,
       i.Discount,
       i.TotalAmount,
       i.AmountPaid,
       i.Remaining,
       i.PaymentStatus,
       i.PaymentMethod,
       i.InvoiceDate,
       i.CreatedBy,
       u.FullName AS CreatedByName,
       i.CancelReason,
       i.CancelledBy,
       cu.FullName AS CancelledByName,
       i.CancelledDate";

        /// <summary>Joins needed by <see cref="SelectList"/>.</summary>
        private const string FromJoins = @"
FROM dbo.Invoices i
INNER JOIN dbo.Patients p ON p.PatientID = i.PatientID
INNER JOIN dbo.Users    u ON u.UserID    = i.CreatedBy
LEFT  JOIN dbo.Users   cu ON cu.UserID   = i.CancelledBy";

        /// <summary>Full SELECT of one invoice row.</summary>
        private const string SelectColumns = "SELECT" + SelectList + FromJoins;

        /// <summary>Filters shared by the count and the page query of the invoices grid.</summary>
        private const string FilterWhere = @"
WHERE i.ClinicID = @ClinicID
  AND (@DateFrom IS NULL OR i.QueueDate >= @DateFrom)
  AND (@DateTo   IS NULL OR i.QueueDate <= @DateTo)
  AND (@Status   IS NULL OR i.PaymentStatus = @Status)
  AND (@Method   IS NULL OR i.PaymentMethod = @Method)
  AND (@Search   IS NULL OR p.FullName LIKE @Search OR p.Phone LIKE @Search)";

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>
        /// Loads one page of invoices of a clinic. Every filter is optional
        /// (null = "all"); the date range uses the business day (QueueDate).
        /// </summary>
        public static async Task<PagedResult<Invoice>> GetPageAsync(
            int clinicId,
            DateTime? dateFrom,
            DateTime? dateTo,
            string? status,
            string? method,
            string? search,
            int pageNumber,
            int pageSize)
        {
            int safePageSize = pageSize <= 0 ? 50 : Math.Min(pageSize, 500);
            int safePageNumber = pageNumber <= 0 ? 1 : pageNumber;
            int offset = (safePageNumber - 1) * safePageSize;
            string? like = BuildLike(search);
            string? statusFilter = string.IsNullOrWhiteSpace(status) ? null : status.Trim();
            string? methodFilter = string.IsNullOrWhiteSpace(method) ? null : method.Trim();

            string countSql = "SELECT COUNT(*) FROM dbo.Invoices i" +
                              " INNER JOIN dbo.Patients p ON p.PatientID = i.PatientID" +
                              FilterWhere;

            int totalCount = await Db.ExecuteScalarAsync<int>(
                countSql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                DateParam("@DateFrom", dateFrom),
                DateParam("@DateTo", dateTo),
                Db.Param("@Status", SqlDbType.NVarChar, statusFilter),
                Db.Param("@Method", SqlDbType.NVarChar, methodFilter),
                Db.Param("@Search", SqlDbType.NVarChar, like)).ConfigureAwait(false);

            string pageSql = SelectColumns + FilterWhere + @"
ORDER BY i.InvoiceDate DESC, i.InvoiceID DESC
OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY";

            List<Invoice> items = await Db.ExecuteReaderAsync(
                pageSql,
                async reader =>
                {
                    var invoices = new List<Invoice>(safePageSize);
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        invoices.Add(Map(reader));
                    return invoices;
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                DateParam("@DateFrom", dateFrom),
                DateParam("@DateTo", dateTo),
                Db.Param("@Status", SqlDbType.NVarChar, statusFilter),
                Db.Param("@Method", SqlDbType.NVarChar, methodFilter),
                Db.Param("@Search", SqlDbType.NVarChar, like),
                Db.Param("@Offset", SqlDbType.Int, offset),
                Db.Param("@PageSize", SqlDbType.Int, safePageSize)).ConfigureAwait(false);

            return new PagedResult<Invoice>
            {
                Items = items,
                TotalCount = totalCount,
                PageNumber = safePageNumber,
                PageSize = safePageSize
            };
        }

        /// <summary>
        /// Aggregate of the invoices matching the same filters as
        /// <see cref="GetPageAsync"/> (all pages, not only the loaded rows).
        /// Cancelled invoices are counted but never summed: their amounts are void.
        /// </summary>
        public static async Task<InvoiceTotals> GetTotalsAsync(
            int clinicId,
            DateTime? dateFrom,
            DateTime? dateTo,
            string? status,
            string? method,
            string? search)
        {
            string? like = BuildLike(search);
            string? statusFilter = string.IsNullOrWhiteSpace(status) ? null : status.Trim();
            string? methodFilter = string.IsNullOrWhiteSpace(method) ? null : method.Trim();

            const string sql = @"
SELECT
    COUNT(*),
    ISNULL(SUM(CASE WHEN i.PaymentStatus = N'Cancelled' THEN 0 ELSE i.TotalAmount END), 0),
    ISNULL(SUM(CASE WHEN i.PaymentStatus = N'Cancelled' THEN 0 ELSE i.AmountPaid  END), 0),
    ISNULL(SUM(CASE WHEN i.PaymentStatus = N'Cancelled' THEN 0 ELSE i.Remaining   END), 0)
FROM dbo.Invoices i
INNER JOIN dbo.Patients p ON p.PatientID = i.PatientID
" + FilterWhere;

            return await Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    if (!await reader.ReadAsync().ConfigureAwait(false))
                        return new InvoiceTotals();

                    return new InvoiceTotals
                    {
                        InvoiceCount = reader.IsDBNull(0) ? 0 : reader.GetInt32(0),
                        TotalAmount = reader.IsDBNull(1) ? 0m : reader.GetDecimal(1),
                        AmountPaid = reader.IsDBNull(2) ? 0m : reader.GetDecimal(2),
                        Remaining = reader.IsDBNull(3) ? 0m : reader.GetDecimal(3)
                    };
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                DateParam("@DateFrom", dateFrom),
                DateParam("@DateTo", dateTo),
                Db.Param("@Status", SqlDbType.NVarChar, statusFilter),
                Db.Param("@Method", SqlDbType.NVarChar, methodFilter),
                Db.Param("@Search", SqlDbType.NVarChar, like)).ConfigureAwait(false);
        }

        /// <summary>Loads one invoice of the clinic (null when not found).</summary>
        public static Task<Invoice?> GetByIdAsync(int clinicId, int invoiceId)
        {
            const string sql = @"
WHERE i.InvoiceID = @InvoiceID
  AND i.ClinicID  = @ClinicID";

            return Db.ExecuteReaderAsync(
                SelectColumns + sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@InvoiceID", SqlDbType.Int, invoiceId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>
        /// Latest non-cancelled invoice of an appointment (null when the
        /// appointment has not been invoiced yet).
        /// </summary>
        public static Task<Invoice?> GetByAppointmentAsync(int clinicId, int appointmentId)
        {
            const string sql = @"
WHERE i.AppointmentID = @AppointmentID
  AND i.ClinicID      = @ClinicID
  AND i.PaymentStatus <> N'Cancelled'
ORDER BY i.InvoiceID DESC";

            return Db.ExecuteReaderAsync(
                "SELECT TOP (1)" + SelectList + FromJoins + sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@AppointmentID", SqlDbType.Int, appointmentId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>True when the appointment already has a non-cancelled invoice.</summary>
        public static async Task<bool> ExistsForAppointmentAsync(int clinicId, int appointmentId)
        {
            const string sql = @"
SELECT COUNT(*)
FROM dbo.Invoices
WHERE ClinicID       = @ClinicID
  AND AppointmentID  = @AppointmentID
  AND PaymentStatus <> N'Cancelled'";

            int count = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@AppointmentID", SqlDbType.Int, appointmentId)).ConfigureAwait(false);

            return count > 0;
        }

        // ------------------------------------------------------------------
        //  Writes
        // ------------------------------------------------------------------
        /// <summary>
        /// Creates an invoice through dbo.usp_CreateInvoice, which reserves the
        /// next daily queue number atomically (MERGE + HOLDLOCK + retry loop).
        /// The client never generates a queue number.
        /// <paramref name="queueDate"/> is ignored by the procedure when an
        /// appointment is linked (the appointment date always wins); for an
        /// invoice without appointment a NULL value means "today".
        /// Returns the new InvoiceID and the queue number the procedure assigned.
        /// </summary>
        public static async Task<(int InvoiceId, int DailyQueueNumber)> CreateAsync(
            int clinicId,
            int patientId,
            int? appointmentId,
            DateTime? queueDate,
            decimal examFee,
            decimal discount,
            decimal amountPaid,
            string paymentMethod,
            int createdBy)
        {
            const string sql = @"
DECLARE @NewInvoiceID   INT = NULL;
DECLARE @NewQueueNumber INT = NULL;

EXEC dbo.usp_CreateInvoice
    @ClinicID         = @ClinicID,
    @PatientID        = @PatientID,
    @ExamFee          = @ExamFee,
    @CreatedBy        = @CreatedBy,
    @AppointmentID    = @AppointmentID,
    @QueueDate        = @QueueDate,
    @Discount         = @Discount,
    @AmountPaid       = @AmountPaid,
    @PaymentMethod    = @PaymentMethod,
    @InvoiceID        = @NewInvoiceID   OUTPUT,
    @DailyQueueNumber = @NewQueueNumber OUTPUT;

SELECT ISNULL(@NewInvoiceID, 0)   AS InvoiceID,
       ISNULL(@NewQueueNumber, 0) AS DailyQueueNumber;";

            return await Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    if (!await reader.ReadAsync().ConfigureAwait(false))
                        return (0, 0);

                    int invoiceId = reader.GetInt32(reader.GetOrdinal("InvoiceID"));
                    int queueNumber = reader.GetInt32(reader.GetOrdinal("DailyQueueNumber"));
                    return (invoiceId, queueNumber);
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@PatientID", SqlDbType.Int, patientId),
                Db.ParamInt("@AppointmentID", appointmentId),
                DateParam("@QueueDate", queueDate),
                MoneyParam("@ExamFee", examFee),
                MoneyParam("@Discount", discount),
                MoneyParam("@AmountPaid", amountPaid),
                Db.Param("@PaymentMethod", SqlDbType.NVarChar, paymentMethod),
                Db.Param("@CreatedBy", SqlDbType.Int, createdBy)).ConfigureAwait(false);
        }

        /// <summary>
        /// Records an additional payment: AmountPaid is increased, the payment
        /// status is re-derived and the payment method of the last payment is
        /// stored. The WHERE clause refuses overpayments and cancelled invoices,
        /// so two receptionists can never collect more than the total.
        /// Returns the number of updated rows (0 = refused by the database).
        /// </summary>
        public static Task<int> CollectPaymentAsync(
            int clinicId,
            int invoiceId,
            decimal amount,
            string paymentMethod)
        {
            const string sql = @"
UPDATE dbo.Invoices
SET AmountPaid    = AmountPaid + @Amount,
    PaymentMethod = @PaymentMethod,
    PaymentStatus = CASE WHEN AmountPaid + @Amount >= TotalAmount THEN N'Paid'
                         ELSE N'Partial' END
WHERE InvoiceID      = @InvoiceID
  AND ClinicID       = @ClinicID
  AND PaymentStatus IN (N'Unpaid', N'Partial')
  AND AmountPaid + @Amount <= TotalAmount";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@InvoiceID", SqlDbType.Int, invoiceId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                MoneyParam("@Amount", amount),
                Db.Param("@PaymentMethod", SqlDbType.NVarChar, paymentMethod));
        }

        /// <summary>
        /// Cancels an invoice (status Cancelled + reason + cancelling user + moment).
        /// The row is kept: an invoice is never deleted. Returns the number of
        /// updated rows. <paramref name="cancelledBy"/> is null only for legacy
        /// callers (the column stays NULL and the report shows an empty user).
        /// </summary>
        public static Task<int> CancelAsync(
            int clinicId,
            int invoiceId,
            string cancelReason,
            int? cancelledBy = null)
        {
            const string sql = @"
UPDATE dbo.Invoices
SET PaymentStatus = N'Cancelled',
    CancelReason  = @CancelReason,
    CancelledBy   = @CancelledBy,
    CancelledDate = SYSDATETIME()
WHERE InvoiceID     = @InvoiceID
  AND ClinicID      = @ClinicID
  AND PaymentStatus <> N'Cancelled'";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@InvoiceID", SqlDbType.Int, invoiceId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@CancelReason", SqlDbType.NVarChar, cancelReason),
                Db.ParamInt("@CancelledBy", cancelledBy));
        }

        // ------------------------------------------------------------------
        //  Mapping / helpers
        // ------------------------------------------------------------------
        /// <summary>Maps the current row of <see cref="SelectColumns"/> to an Invoice.</summary>
        private static Invoice Map(SqlDataReader reader)
        {
            int iPatientName = reader.GetOrdinal("PatientName");
            int iAppointment = reader.GetOrdinal("AppointmentID");
            int iCreatedByName = reader.GetOrdinal("CreatedByName");
            int iCancelReason = reader.GetOrdinal("CancelReason");
            int iCancelledBy = reader.GetOrdinal("CancelledBy");
            int iCancelledByName = reader.GetOrdinal("CancelledByName");
            int iCancelledDate = reader.GetOrdinal("CancelledDate");

            return new Invoice
            {
                InvoiceID = reader.GetInt32(reader.GetOrdinal("InvoiceID")),
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                PatientID = reader.GetInt32(reader.GetOrdinal("PatientID")),
                PatientName = reader.IsDBNull(iPatientName) ? null : reader.GetString(iPatientName),
                AppointmentID = reader.IsDBNull(iAppointment) ? null : reader.GetInt32(iAppointment),
                QueueDate = reader.GetDateTime(reader.GetOrdinal("QueueDate")),
                DailyQueueNumber = reader.GetInt32(reader.GetOrdinal("DailyQueueNumber")),
                ExamFee = reader.GetDecimal(reader.GetOrdinal("ExamFee")),
                Discount = reader.GetDecimal(reader.GetOrdinal("Discount")),
                TotalAmount = reader.GetDecimal(reader.GetOrdinal("TotalAmount")),
                AmountPaid = reader.GetDecimal(reader.GetOrdinal("AmountPaid")),
                Remaining = reader.GetDecimal(reader.GetOrdinal("Remaining")),
                PaymentStatus = reader.GetString(reader.GetOrdinal("PaymentStatus")),
                PaymentMethod = reader.GetString(reader.GetOrdinal("PaymentMethod")),
                InvoiceDate = reader.GetDateTime(reader.GetOrdinal("InvoiceDate")),
                CreatedBy = reader.GetInt32(reader.GetOrdinal("CreatedBy")),
                CreatedByName = reader.IsDBNull(iCreatedByName) ? null : reader.GetString(iCreatedByName),
                CancelReason = reader.IsDBNull(iCancelReason) ? null : reader.GetString(iCancelReason),
                CancelledBy = reader.IsDBNull(iCancelledBy) ? null : reader.GetInt32(iCancelledBy),
                CancelledByName = reader.IsDBNull(iCancelledByName) ? null : reader.GetString(iCancelledByName),
                CancelledDate = reader.IsDBNull(iCancelledDate) ? null : reader.GetDateTime(iCancelledDate)
            };
        }

        /// <summary>Explicit DATE parameter: a nullable date must stay a DATE (not an NVARCHAR NULL).</summary>
        private static SqlParameter DateParam(string name, DateTime? value)
        {
            return new SqlParameter(name, SqlDbType.Date)
            {
                Value = value.HasValue ? value.Value.Date : DBNull.Value
            };
        }

        /// <summary>DECIMAL(18,2) parameter (explicit precision / scale, never a float).</summary>
        private static SqlParameter MoneyParam(string name, decimal value)
        {
            return new SqlParameter(name, SqlDbType.Decimal)
            {
                Precision = 18,
                Scale = 2,
                Value = value
            };
        }

        /// <summary>Builds a "%text%" LIKE pattern, or null when the search is empty.</summary>
        private static string? BuildLike(string? search)
        {
            if (string.IsNullOrWhiteSpace(search)) return null;
            return "%" + search.Trim() + "%";
        }
    }
}
