using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for dbo.Prescriptions and dbo.PrescriptionItems.
    ///
    /// Rules:
    ///  - every statement is parameterized (never string concatenation),
    ///  - every query filters by the ClinicID passed by the BLL (Session.ClinicID),
    ///  - the header and its medicine lines are written in ONE transaction,
    ///  - the grid is paged by SQL Server (OFFSET / FETCH), never in memory.
    /// </summary>
    public static class PrescriptionDAL
    {
        /// <summary>Columns of one prescription header (with the joined names).</summary>
        private const string SelectList = @"
       pr.PrescriptionID,
       pr.ClinicID,
       pr.PatientID,
       p.FullName AS PatientName,
       pr.DoctorID,
       u.FullName AS DoctorName,
       pr.AppointmentID,
       pr.Diagnosis,
       pr.Notes,
       pr.CreatedDate,
       (SELECT COUNT(*) FROM dbo.PrescriptionItems pi
         WHERE pi.PrescriptionID = pr.PrescriptionID) AS ItemCount";

        /// <summary>Joins needed by <see cref="SelectList"/>.</summary>
        private const string FromJoins = @"
FROM dbo.Prescriptions pr
INNER JOIN dbo.Patients p ON p.PatientID = pr.PatientID
INNER JOIN dbo.Users    u ON u.UserID    = pr.DoctorID";

        /// <summary>Full SELECT of one prescription header.</summary>
        private const string SelectColumns = "SELECT" + SelectList + FromJoins;

        /// <summary>Filters shared by the count and the page query of the prescriptions grid.</summary>
        private const string FilterWhere = @"
WHERE pr.ClinicID = @ClinicID
  AND (@PatientID IS NULL OR pr.PatientID = @PatientID)
  AND (@DateFrom  IS NULL OR pr.CreatedDate >= @DateFrom)
  AND (@DateTo    IS NULL OR pr.CreatedDate <  DATEADD(DAY, 1, @DateTo))
  AND (@Search    IS NULL OR p.FullName LIKE @Search OR p.Phone LIKE @Search)";

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>
        /// Loads one page of prescriptions of a clinic. Every filter is optional
        /// (null = "all"); the date range uses whole days on CreatedDate.
        /// </summary>
        public static async Task<PagedResult<Prescription>> GetPageAsync(
            int clinicId,
            int? patientId,
            DateTime? dateFrom,
            DateTime? dateTo,
            string? search,
            int pageNumber,
            int pageSize)
        {
            int safePageSize = pageSize <= 0 ? 50 : Math.Min(pageSize, 500);
            int safePageNumber = pageNumber <= 0 ? 1 : pageNumber;
            int offset = (safePageNumber - 1) * safePageSize;
            string? like = BuildLike(search);

            const string countSql = @"
SELECT COUNT(*)
FROM dbo.Prescriptions pr
INNER JOIN dbo.Patients p ON p.PatientID = pr.PatientID" + FilterWhere;

            int totalCount = await Db.ExecuteScalarAsync<int>(
                countSql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.ParamInt("@PatientID", patientId),
                DateParam("@DateFrom", dateFrom),
                DateParam("@DateTo", dateTo),
                Db.Param("@Search", SqlDbType.NVarChar, like)).ConfigureAwait(false);

            string pageSql = SelectColumns + FilterWhere + @"
ORDER BY pr.CreatedDate DESC, pr.PrescriptionID DESC
OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY";

            List<Prescription> items = await Db.ExecuteReaderAsync(
                pageSql,
                async reader =>
                {
                    var prescriptions = new List<Prescription>(safePageSize);
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        prescriptions.Add(Map(reader));
                    return prescriptions;
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.ParamInt("@PatientID", patientId),
                DateParam("@DateFrom", dateFrom),
                DateParam("@DateTo", dateTo),
                Db.Param("@Search", SqlDbType.NVarChar, like),
                Db.Param("@Offset", SqlDbType.Int, offset),
                Db.Param("@PageSize", SqlDbType.Int, safePageSize)).ConfigureAwait(false);

            return new PagedResult<Prescription>
            {
                Items = items,
                TotalCount = totalCount,
                PageNumber = safePageNumber,
                PageSize = safePageSize
            };
        }

        /// <summary>
        /// Loads one prescription of the clinic with all of its medicine lines
        /// (null when not found).
        /// </summary>
        public static async Task<Prescription?> GetByIdAsync(int clinicId, int prescriptionId)
        {
            const string sql = @"
WHERE pr.PrescriptionID = @PrescriptionID
  AND pr.ClinicID        = @ClinicID";

            Prescription? prescription = await Db.ExecuteReaderAsync(
                SelectColumns + sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@PrescriptionID", SqlDbType.Int, prescriptionId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId)).ConfigureAwait(false);

            if (prescription == null) return null;

            prescription.Items = await GetItemsAsync(clinicId, prescription.PrescriptionID).ConfigureAwait(false);
            return prescription;
        }

        /// <summary>Medicine lines of one prescription (ordered by insertion).</summary>
        public static Task<List<PrescriptionItem>> GetItemsAsync(int clinicId, int prescriptionId)
        {
            const string sql = @"
SELECT pi.ItemID,
       pi.PrescriptionID,
       pi.MedicineName,
       pi.Dose,
       pi.Frequency,
       pi.Duration,
       pi.Instructions
FROM dbo.PrescriptionItems pi
INNER JOIN dbo.Prescriptions pr ON pr.PrescriptionID = pi.PrescriptionID
WHERE pi.PrescriptionID = @PrescriptionID
  AND pr.ClinicID       = @ClinicID
ORDER BY pi.ItemID ASC";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var items = new List<PrescriptionItem>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        int iDose = reader.GetOrdinal("Dose");
                        int iFrequency = reader.GetOrdinal("Frequency");
                        int iDuration = reader.GetOrdinal("Duration");
                        int iInstructions = reader.GetOrdinal("Instructions");

                        items.Add(new PrescriptionItem
                        {
                            ItemID = reader.GetInt32(reader.GetOrdinal("ItemID")),
                            PrescriptionID = reader.GetInt32(reader.GetOrdinal("PrescriptionID")),
                            MedicineName = reader.GetString(reader.GetOrdinal("MedicineName")),
                            Dose = reader.IsDBNull(iDose) ? null : reader.GetString(iDose),
                            Frequency = reader.IsDBNull(iFrequency) ? null : reader.GetString(iFrequency),
                            Duration = reader.IsDBNull(iDuration) ? null : reader.GetString(iDuration),
                            Instructions = reader.IsDBNull(iInstructions) ? null : reader.GetString(iInstructions)
                        });
                    }
                    return items;
                },
                Db.Param("@PrescriptionID", SqlDbType.Int, prescriptionId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>Last prescriptions of one patient (headers only, newest first).</summary>
        public static Task<List<Prescription>> GetHistoryAsync(int clinicId, int patientId, int take = 100)
        {
            const string sql = @"
SELECT TOP (@Take)" + SelectList + FromJoins + @"
WHERE pr.ClinicID   = @ClinicID
  AND pr.PatientID  = @PatientID
ORDER BY pr.CreatedDate DESC, pr.PrescriptionID DESC";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var items = new List<Prescription>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        items.Add(Map(reader));
                    return items;
                },
                Db.Param("@Take", SqlDbType.Int, take <= 0 ? 100 : take),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@PatientID", SqlDbType.Int, patientId));
        }

        // ------------------------------------------------------------------
        //  Writes
        // ------------------------------------------------------------------
        /// <summary>
        /// Inserts a prescription and its medicine lines in ONE transaction.
        /// The caller has already validated the data (PrescriptionBLL).
        /// Returns the new PrescriptionID.
        /// </summary>
        public static async Task<int> InsertAsync(Prescription prescription)
        {
            if (prescription == null) throw new ArgumentNullException(nameof(prescription));

            const string headerSql = @"
INSERT INTO dbo.Prescriptions
    (ClinicID, PatientID, DoctorID, AppointmentID, Diagnosis, Notes)
VALUES
    (@ClinicID, @PatientID, @DoctorID, @AppointmentID, @Diagnosis, @Notes);

SELECT CAST(SCOPE_IDENTITY() AS INT);";

            const string itemSql = @"
INSERT INTO dbo.PrescriptionItems
    (PrescriptionID, MedicineName, Dose, Frequency, Duration, Instructions)
VALUES
    (@PrescriptionID, @MedicineName, @Dose, @Frequency, @Duration, @Instructions);";

            int newId = 0;

            await Db.ExecuteInTransactionAsync(async scope =>
            {
                object? id = await scope.ExecuteScalarAsync(
                    headerSql,
                    Db.Param("@ClinicID", SqlDbType.Int, prescription.ClinicID),
                    Db.Param("@PatientID", SqlDbType.Int, prescription.PatientID),
                    Db.Param("@DoctorID", SqlDbType.Int, prescription.DoctorID),
                    Db.ParamInt("@AppointmentID", prescription.AppointmentID),
                    Db.Param("@Diagnosis", SqlDbType.NVarChar, prescription.Diagnosis),
                    Db.Param("@Notes", SqlDbType.NVarChar, prescription.Notes)).ConfigureAwait(false);

                newId = id == null ? 0 : Convert.ToInt32(id);
                if (newId <= 0)
                    throw new InvalidOperationException("The prescription header could not be inserted.");

                foreach (PrescriptionItem item in prescription.Items)
                {
                    await scope.ExecuteNonQueryAsync(
                        itemSql,
                        Db.Param("@PrescriptionID", SqlDbType.Int, newId),
                        Db.Param("@MedicineName", SqlDbType.NVarChar, item.MedicineName),
                        Db.Param("@Dose", SqlDbType.NVarChar, Clean(item.Dose)),
                        Db.Param("@Frequency", SqlDbType.NVarChar, Clean(item.Frequency)),
                        Db.Param("@Duration", SqlDbType.NVarChar, Clean(item.Duration)),
                        Db.Param("@Instructions", SqlDbType.NVarChar, Clean(item.Instructions))).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);

            return newId;
        }

        // ------------------------------------------------------------------
        //  Mapping / helpers
        // ------------------------------------------------------------------
        /// <summary>Maps the current row of <see cref="SelectColumns"/> to a Prescription.</summary>
        private static Prescription Map(SqlDataReader reader)
        {
            int iPatientName = reader.GetOrdinal("PatientName");
            int iDoctorName = reader.GetOrdinal("DoctorName");
            int iAppointment = reader.GetOrdinal("AppointmentID");
            int iDiagnosis = reader.GetOrdinal("Diagnosis");
            int iNotes = reader.GetOrdinal("Notes");

            return new Prescription
            {
                PrescriptionID = reader.GetInt32(reader.GetOrdinal("PrescriptionID")),
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                PatientID = reader.GetInt32(reader.GetOrdinal("PatientID")),
                PatientName = reader.IsDBNull(iPatientName) ? null : reader.GetString(iPatientName),
                DoctorID = reader.GetInt32(reader.GetOrdinal("DoctorID")),
                DoctorName = reader.IsDBNull(iDoctorName) ? null : reader.GetString(iDoctorName),
                AppointmentID = reader.IsDBNull(iAppointment) ? null : reader.GetInt32(iAppointment),
                Diagnosis = reader.IsDBNull(iDiagnosis) ? null : reader.GetString(iDiagnosis),
                Notes = reader.IsDBNull(iNotes) ? null : reader.GetString(iNotes),
                CreatedDate = reader.GetDateTime(reader.GetOrdinal("CreatedDate")),
                ItemCount = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("ItemCount")))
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

        /// <summary>Empty optional text is stored as NULL instead of an empty string.</summary>
        private static object? Clean(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        /// <summary>Builds a "%text%" LIKE pattern, or null when the search is empty.</summary>
        private static string? BuildLike(string? search)
        {
            if (string.IsNullOrWhiteSpace(search)) return null;
            return "%" + search.Trim() + "%";
        }
    }
}
