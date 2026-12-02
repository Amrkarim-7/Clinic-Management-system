using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for dbo.Appointments.
    ///
    /// Rules:
    ///  - every statement is parameterized (never string concatenation),
    ///  - every query filters by the ClinicID passed by the BLL (Session.ClinicID),
    ///    so a clinic can never read or write another clinic's appointments,
    ///  - the patient / doctor names are filled by joins (read-only fields),
    ///  - the daily queue is ordered by time (AppointmentDate ASC),
    ///  - the grid is paged by SQL Server (OFFSET / FETCH), never in memory.
    /// </summary>
    public static class AppointmentDAL
    {
        /// <summary>Shared SELECT list of one appointment row (with patient / doctor names).</summary>
        private const string SelectColumns = @"
SELECT a.AppointmentID,
       a.ClinicID,
       a.PatientID,
       p.FullName AS PatientName,
       p.Phone    AS PatientPhone,
       a.DoctorID,
       u.FullName AS DoctorName,
       a.AppointmentDate,
       a.VisitType,
       a.ExamType,
       a.Status,
       a.Source,
       a.Notes,
       inv.PaymentStatus AS InvoicePaymentStatus
FROM dbo.Appointments a
INNER JOIN dbo.Patients p ON p.PatientID = a.PatientID
INNER JOIN dbo.Users    u ON u.UserID    = a.DoctorID
OUTER APPLY (
    -- Payment status of the active invoice of the visit (NULL = no invoice).
    SELECT TOP (1) i.PaymentStatus
    FROM dbo.Invoices i
    WHERE i.ClinicID = a.ClinicID
      AND i.AppointmentID = a.AppointmentID
      AND i.PaymentStatus <> N'Cancelled'
    ORDER BY i.InvoiceID DESC
) inv";

        /// <summary>Filters shared by the count and the page query of the schedule grid.</summary>
        private const string FilterWhere = @"
WHERE a.ClinicID = @ClinicID
  AND (@Date     IS NULL OR CAST(a.AppointmentDate AS DATE) = @Date)
  AND (@DoctorID IS NULL OR a.DoctorID = @DoctorID)
  AND (@Status   IS NULL OR a.Status   = @Status)
  AND (@Search   IS NULL OR p.FullName LIKE @Search OR p.Phone LIKE @Search)";

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>
        /// Loads one page of appointments of a clinic. Every filter is optional
        /// (null = "all"), the search matches the patient name / phone.
        /// </summary>
        public static async Task<PagedResult<Appointment>> GetPageAsync(
            int clinicId,
            DateTime? date,
            int? doctorId,
            string? status,
            string? search,
            int pageNumber,
            int pageSize)
        {
            int safePageSize = pageSize <= 0 ? 50 : Math.Min(pageSize, 500);
            int safePageNumber = pageNumber <= 0 ? 1 : pageNumber;
            int offset = (safePageNumber - 1) * safePageSize;
            string? like = BuildLike(search);
            string? statusFilter = string.IsNullOrWhiteSpace(status) ? null : status.Trim();

            string countSql = "SELECT COUNT(*) FROM dbo.Appointments a" +
                              " INNER JOIN dbo.Patients p ON p.PatientID = a.PatientID" +
                              FilterWhere;

            int totalCount = await Db.ExecuteScalarAsync<int>(
                countSql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                DateParam("@Date", date),
                Db.ParamInt("@DoctorID", doctorId),
                Db.Param("@Status", SqlDbType.NVarChar, statusFilter),
                Db.Param("@Search", SqlDbType.NVarChar, like)).ConfigureAwait(false);

            string pageSql = SelectColumns + FilterWhere + @"
ORDER BY a.AppointmentDate DESC, a.AppointmentID DESC
OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY";

            List<Appointment> items = await Db.ExecuteReaderAsync(
                pageSql,
                async reader =>
                {
                    var appointments = new List<Appointment>(safePageSize);
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        appointments.Add(Map(reader));
                    return appointments;
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                DateParam("@Date", date),
                Db.ParamInt("@DoctorID", doctorId),
                Db.Param("@Status", SqlDbType.NVarChar, statusFilter),
                Db.Param("@Search", SqlDbType.NVarChar, like),
                Db.Param("@Offset", SqlDbType.Int, offset),
                Db.Param("@PageSize", SqlDbType.Int, safePageSize)).ConfigureAwait(false);

            return new PagedResult<Appointment>
            {
                Items = items,
                TotalCount = totalCount,
                PageNumber = safePageNumber,
                PageSize = safePageSize
            };
        }

        /// <summary>
        /// Today's appointments in time order (the daily queue). The whole day is
        /// loaded at once because a clinic day is a short, bounded list.
        /// </summary>
        public static Task<List<Appointment>> GetQueueAsync(int clinicId, DateTime date, int? doctorId)
        {
            const string sql = @"
WHERE a.ClinicID = @ClinicID
  AND CAST(a.AppointmentDate AS DATE) = @Date
  AND (@DoctorID IS NULL OR a.DoctorID = @DoctorID)
ORDER BY a.AppointmentDate ASC, a.AppointmentID ASC";

            return Db.ExecuteReaderAsync(
                SelectColumns + sql,
                async reader =>
                {
                    var appointments = new List<Appointment>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        appointments.Add(Map(reader));
                    return appointments;
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                DateParam("@Date", date),
                Db.ParamInt("@DoctorID", doctorId));
        }

        /// <summary>
        /// Light read of one doctor's appointments of one day. Used by the slot
        /// builder (free / booked / past) and by the double-booking guard, so it
        /// only loads the columns those rules need (no invoice join).
        /// </summary>
        public static Task<List<Appointment>> GetDoctorDayAsync(int clinicId, int doctorId, DateTime date)
        {
            const string sql = @"
SELECT a.AppointmentID,
       a.ClinicID,
       a.PatientID,
       p.FullName AS PatientName,
       p.Phone    AS PatientPhone,
       a.DoctorID,
       a.AppointmentDate,
       a.VisitType,
       a.Status
FROM dbo.Appointments a
INNER JOIN dbo.Patients p ON p.PatientID = a.PatientID
WHERE a.ClinicID = @ClinicID
  AND a.DoctorID = @DoctorID
  AND a.AppointmentDate >= @DateStart
  AND a.AppointmentDate < @DateEnd
ORDER BY a.AppointmentDate ASC, a.AppointmentID ASC";

            DateTime start = date.Date;
            DateTime end = start.AddDays(1);

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var appointments = new List<Appointment>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        int iPatientName = reader.GetOrdinal("PatientName");
                        int iPatientPhone = reader.GetOrdinal("PatientPhone");
                        int iVisitType = reader.GetOrdinal("VisitType");

                        appointments.Add(new Appointment
                        {
                            AppointmentID = reader.GetInt32(reader.GetOrdinal("AppointmentID")),
                            ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                            PatientID = reader.GetInt32(reader.GetOrdinal("PatientID")),
                            PatientName = reader.IsDBNull(iPatientName) ? null : reader.GetString(iPatientName),
                            PatientPhone = reader.IsDBNull(iPatientPhone) ? null : reader.GetString(iPatientPhone),
                            DoctorID = reader.GetInt32(reader.GetOrdinal("DoctorID")),
                            AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
                            VisitType = reader.IsDBNull(iVisitType) ? VisitTypes.New : reader.GetString(iVisitType),
                            Status = reader.GetString(reader.GetOrdinal("Status"))
                        });
                    }
                    return appointments;
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@DoctorID", SqlDbType.Int, doctorId),
                Db.Param("@DateStart", SqlDbType.DateTime2, start),
                Db.Param("@DateEnd", SqlDbType.DateTime2, end));
        }

        /// <summary>Loads one appointment of the clinic (null when not found).</summary>
        public static Task<Appointment?> GetByIdAsync(int clinicId, int appointmentId)
        {
            const string sql = @"
WHERE a.AppointmentID = @AppointmentID
  AND a.ClinicID = @ClinicID";

            return Db.ExecuteReaderAsync(
                SelectColumns + sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@AppointmentID", SqlDbType.Int, appointmentId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>
        /// True when the doctor already has a (non-cancelled) appointment at the
        /// exact same date and time. Used to prevent double-booking.
        /// </summary>
        public static async Task<bool> ExistsAtAsync(
            int clinicId,
            int doctorId,
            DateTime appointmentDate,
            int? excludeAppointmentId = null)
        {
            const string sql = @"
SELECT COUNT(*)
FROM dbo.Appointments
WHERE ClinicID = @ClinicID
  AND DoctorID = @DoctorID
  AND AppointmentDate = @AppointmentDate
  AND Status <> N'Cancelled'
  AND (@ExcludeAppointmentID IS NULL OR AppointmentID <> @ExcludeAppointmentID)";

            int count = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@DoctorID", SqlDbType.Int, doctorId),
                Db.Param("@AppointmentDate", SqlDbType.DateTime2, appointmentDate),
                Db.ParamInt("@ExcludeAppointmentID", excludeAppointmentId)).ConfigureAwait(false);

            return count > 0;
        }

        // ------------------------------------------------------------------
        //  Writes
        // ------------------------------------------------------------------
        /// <summary>Inserts an appointment of the given clinic and returns the new AppointmentID.</summary>
        public static async Task<int> InsertAsync(Appointment appointment)
        {
            const string sql = @"
INSERT INTO dbo.Appointments
    (ClinicID, PatientID, DoctorID, AppointmentDate, VisitType, ExamType, Status, Source, Notes)
VALUES
    (@ClinicID, @PatientID, @DoctorID, @AppointmentDate, @VisitType, @ExamType, @Status, @Source, @Notes);

SELECT CAST(SCOPE_IDENTITY() AS INT);";

            int newId = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, appointment.ClinicID),
                Db.Param("@PatientID", SqlDbType.Int, appointment.PatientID),
                Db.Param("@DoctorID", SqlDbType.Int, appointment.DoctorID),
                Db.Param("@AppointmentDate", SqlDbType.DateTime2, appointment.AppointmentDate),
                Db.Param("@VisitType", SqlDbType.NVarChar, appointment.VisitType),
                Db.Param("@ExamType", SqlDbType.NVarChar, appointment.ExamType),
                Db.Param("@Status", SqlDbType.NVarChar, appointment.Status),
                Db.Param("@Source", SqlDbType.NVarChar, RecordSources.Normalize(appointment.Source)),
                Db.Param("@Notes", SqlDbType.NVarChar, appointment.Notes)).ConfigureAwait(false);

            return newId;
        }

        /// <summary>
        /// Updates the scheduling fields. The ClinicID is part of the WHERE
        /// clause, so a clinic can never touch another clinic's appointment.
        /// </summary>
        public static Task<int> UpdateAsync(Appointment appointment)
        {
            const string sql = @"
UPDATE dbo.Appointments
SET PatientID       = @PatientID,
    DoctorID        = @DoctorID,
    AppointmentDate = @AppointmentDate,
    VisitType       = @VisitType,
    ExamType        = @ExamType,
    Status          = @Status,
    Notes           = @Notes
WHERE AppointmentID = @AppointmentID
  AND ClinicID      = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@AppointmentID", SqlDbType.Int, appointment.AppointmentID),
                Db.Param("@ClinicID", SqlDbType.Int, appointment.ClinicID),
                Db.Param("@PatientID", SqlDbType.Int, appointment.PatientID),
                Db.Param("@DoctorID", SqlDbType.Int, appointment.DoctorID),
                Db.Param("@AppointmentDate", SqlDbType.DateTime2, appointment.AppointmentDate),
                Db.Param("@VisitType", SqlDbType.NVarChar, appointment.VisitType),
                Db.Param("@ExamType", SqlDbType.NVarChar, appointment.ExamType),
                Db.Param("@Status", SqlDbType.NVarChar, appointment.Status),
                Db.Param("@Notes", SqlDbType.NVarChar, appointment.Notes));
        }

        /// <summary>Changes only the status (check-in / complete / no-show / cancel).</summary>
        public static Task<int> UpdateStatusAsync(int clinicId, int appointmentId, string status)
        {
            const string sql = @"
UPDATE dbo.Appointments
SET Status = @Status
WHERE AppointmentID = @AppointmentID
  AND ClinicID      = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@AppointmentID", SqlDbType.Int, appointmentId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@Status", SqlDbType.NVarChar, status));
        }

        // ------------------------------------------------------------------
        //  Mapping / helpers
        // ------------------------------------------------------------------
        /// <summary>Maps the current row of <see cref="SelectColumns"/> to an Appointment.</summary>
        private static Appointment Map(SqlDataReader reader)
        {
            int iPatientName = reader.GetOrdinal("PatientName");
            int iPatientPhone = reader.GetOrdinal("PatientPhone");
            int iDoctorName = reader.GetOrdinal("DoctorName");
            int iExamType = reader.GetOrdinal("ExamType");
            int iNotes = reader.GetOrdinal("Notes");
            int iInvoicePaymentStatus = reader.GetOrdinal("InvoicePaymentStatus");

            return new Appointment
            {
                AppointmentID = reader.GetInt32(reader.GetOrdinal("AppointmentID")),
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                PatientID = reader.GetInt32(reader.GetOrdinal("PatientID")),
                PatientName = reader.IsDBNull(iPatientName) ? null : reader.GetString(iPatientName),
                PatientPhone = reader.IsDBNull(iPatientPhone) ? null : reader.GetString(iPatientPhone),
                DoctorID = reader.GetInt32(reader.GetOrdinal("DoctorID")),
                DoctorName = reader.IsDBNull(iDoctorName) ? null : reader.GetString(iDoctorName),
                AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
                VisitType = reader.GetString(reader.GetOrdinal("VisitType")),
                ExamType = reader.IsDBNull(iExamType) ? null : reader.GetString(iExamType),
                Status = reader.GetString(reader.GetOrdinal("Status")),
                Source = reader.IsDBNull(reader.GetOrdinal("Source"))
                    ? RecordSources.Internal
                    : reader.GetString(reader.GetOrdinal("Source")),
                Notes = reader.IsDBNull(iNotes) ? null : reader.GetString(iNotes),
                InvoicePaymentStatus = reader.IsDBNull(iInvoicePaymentStatus)
                    ? null
                    : reader.GetString(iInvoicePaymentStatus)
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

        /// <summary>Builds a "%text%" LIKE pattern, or null when the search is empty.</summary>
        private static string? BuildLike(string? search)
        {
            if (string.IsNullOrWhiteSpace(search)) return null;
            return "%" + search.Trim() + "%";
        }
    }
}
