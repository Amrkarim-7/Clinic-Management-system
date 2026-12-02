using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for dbo.Patients and the read-only patient history
    /// (visits, prescriptions, files, invoices).
    ///
    /// Rules:
    ///  - every statement is parameterized (never string concatenation),
    ///  - every query filters by the ClinicID passed by the BLL (Session.ClinicID),
    ///  - soft-deleted patients (IsDeleted = 1) are invisible everywhere,
    ///  - paging is done by SQL Server (OFFSET / FETCH), never in memory.
    /// </summary>
    public static class PatientDAL
    {
        /// <summary>Shared SELECT list of one patient row.</summary>
        private const string SelectColumns = @"
SELECT p.PatientID,
       p.ClinicID,
       p.FullName,
       p.DateOfBirth,
       p.Gender,
       p.Phone,
       p.Address,
       p.HeightCm,
       p.WeightKg,
       p.ChronicDiseases,
       p.Allergies,
       p.Notes,
       p.CreatedDate,
       p.Source,
       p.IsDeleted
FROM dbo.Patients p";

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>
        /// Loads one page of patients of a clinic, filtered by a name / phone
        /// search. 50 rows per page by default.
        /// </summary>
        public static async Task<PagedResult<Patient>> GetPageAsync(
            int clinicId,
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
FROM dbo.Patients p
WHERE p.ClinicID = @ClinicID
  AND p.IsDeleted = 0
  AND (@Search IS NULL OR p.FullName LIKE @Search OR p.Phone LIKE @Search
       OR CONVERT(NVARCHAR(20), p.PatientID) LIKE @Search)";

            int totalCount = await Db.ExecuteScalarAsync<int>(
                countSql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@Search", SqlDbType.NVarChar, like)).ConfigureAwait(false);

            const string pageSql = SelectColumns + @"
WHERE p.ClinicID = @ClinicID
  AND p.IsDeleted = 0
  AND (@Search IS NULL OR p.FullName LIKE @Search OR p.Phone LIKE @Search
       OR CONVERT(NVARCHAR(20), p.PatientID) LIKE @Search)
ORDER BY p.CreatedDate DESC, p.PatientID DESC
OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY";

            List<Patient> items = await Db.ExecuteReaderAsync(
                pageSql,
                async reader =>
                {
                    var patients = new List<Patient>(safePageSize);
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        patients.Add(Map(reader));
                    return patients;
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@Search", SqlDbType.NVarChar, like),
                Db.Param("@Offset", SqlDbType.Int, offset),
                Db.Param("@PageSize", SqlDbType.Int, safePageSize)).ConfigureAwait(false);

            return new PagedResult<Patient>
            {
                Items = items,
                TotalCount = totalCount,
                PageNumber = safePageNumber,
                PageSize = safePageSize
            };
        }

        /// <summary>Loads one patient of the clinic (null when not found / deleted).</summary>
        public static Task<Patient?> GetByIdAsync(int clinicId, int patientId)
        {
            const string sql = SelectColumns + @"
WHERE p.PatientID = @PatientID
  AND p.ClinicID = @ClinicID
  AND p.IsDeleted = 0";

            return Db.ExecuteReaderAsync(
                sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@PatientID", SqlDbType.Int, patientId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>
        /// Finds the (non-deleted) patients of the clinic that already use this
        /// phone number. Used for the duplicate-phone warning before saving.
        /// </summary>
        public static Task<List<Patient>> GetByPhoneAsync(
            int clinicId,
            string phone,
            int? excludePatientId = null)
        {
            const string sql = SelectColumns + @"
WHERE p.ClinicID = @ClinicID
  AND p.IsDeleted = 0
  AND p.Phone = @Phone
  AND (@ExcludePatientID IS NULL OR p.PatientID <> @ExcludePatientID)
ORDER BY p.FullName ASC";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var patients = new List<Patient>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        patients.Add(Map(reader));
                    return patients;
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@Phone", SqlDbType.NVarChar, phone),
                Db.ParamInt("@ExcludePatientID", excludePatientId));
        }

        // ------------------------------------------------------------------
        //  Writes
        // ------------------------------------------------------------------
        /// <summary>Inserts a patient of the given clinic and returns the new PatientID.</summary>
        public static async Task<int> InsertAsync(Patient patient)
        {
            const string sql = @"
INSERT INTO dbo.Patients
    (ClinicID, FullName, DateOfBirth, Gender, Phone, Address, HeightCm, WeightKg,
     ChronicDiseases, Allergies, Notes, Source, IsDeleted)
VALUES
    (@ClinicID, @FullName, @DateOfBirth, @Gender, @Phone, @Address, @HeightCm, @WeightKg,
     @ChronicDiseases, @Allergies, @Notes, @Source, 0);

SELECT CAST(SCOPE_IDENTITY() AS INT);";

            int newId = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, patient.ClinicID),
                Db.Param("@FullName", SqlDbType.NVarChar, patient.FullName),
                Db.ParamDate("@DateOfBirth", patient.DateOfBirth),
                Db.Param("@Gender", SqlDbType.NVarChar, patient.Gender),
                Db.Param("@Phone", SqlDbType.NVarChar, patient.Phone),
                Db.Param("@Address", SqlDbType.NVarChar, patient.Address),
                DecimalParam("@HeightCm", patient.HeightCm),
                DecimalParam("@WeightKg", patient.WeightKg),
                Db.Param("@ChronicDiseases", SqlDbType.NVarChar, patient.ChronicDiseases),
                Db.Param("@Allergies", SqlDbType.NVarChar, patient.Allergies),
                Db.Param("@Notes", SqlDbType.NVarChar, patient.Notes),
                Db.Param("@Source", SqlDbType.NVarChar, RecordSources.Normalize(patient.Source))).ConfigureAwait(false);

            return newId;
        }

        /// <summary>
        /// Updates the medical / personal fields of a patient.
        /// The ClinicID is part of the WHERE clause: a clinic can never edit a
        /// patient of another clinic.
        /// </summary>
        public static Task<int> UpdateAsync(Patient patient)
        {
            const string sql = @"
UPDATE dbo.Patients
SET FullName        = @FullName,
    DateOfBirth     = @DateOfBirth,
    Gender          = @Gender,
    Phone           = @Phone,
    Address         = @Address,
    HeightCm        = @HeightCm,
    WeightKg        = @WeightKg,
    ChronicDiseases = @ChronicDiseases,
    Allergies       = @Allergies,
    Notes           = @Notes
WHERE PatientID = @PatientID
  AND ClinicID = @ClinicID
  AND IsDeleted = 0";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@PatientID", SqlDbType.Int, patient.PatientID),
                Db.Param("@ClinicID", SqlDbType.Int, patient.ClinicID),
                Db.Param("@FullName", SqlDbType.NVarChar, patient.FullName),
                Db.ParamDate("@DateOfBirth", patient.DateOfBirth),
                Db.Param("@Gender", SqlDbType.NVarChar, patient.Gender),
                Db.Param("@Phone", SqlDbType.NVarChar, patient.Phone),
                Db.Param("@Address", SqlDbType.NVarChar, patient.Address),
                DecimalParam("@HeightCm", patient.HeightCm),
                DecimalParam("@WeightKg", patient.WeightKg),
                Db.Param("@ChronicDiseases", SqlDbType.NVarChar, patient.ChronicDiseases),
                Db.Param("@Allergies", SqlDbType.NVarChar, patient.Allergies),
                Db.Param("@Notes", SqlDbType.NVarChar, patient.Notes));
        }

        /// <summary>Soft delete (IsDeleted = 1): the row is kept for history.</summary>
        public static Task<int> SoftDeleteAsync(int clinicId, int patientId)
        {
            const string sql = @"
UPDATE dbo.Patients
SET IsDeleted = 1
WHERE PatientID = @PatientID
  AND ClinicID = @ClinicID
  AND IsDeleted = 0";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@PatientID", SqlDbType.Int, patientId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        // ------------------------------------------------------------------
        //  Patient profile (read-only summaries)
        // ------------------------------------------------------------------
        /// <summary>Last appointments of the patient (visit history).</summary>
        public static Task<List<Appointment>> GetVisitHistoryAsync(int clinicId, int patientId, int take = 100)
        {
            const string sql = @"
SELECT TOP (@Take)
       a.AppointmentID,
       a.ClinicID,
       a.PatientID,
       p.FullName AS PatientName,
       a.DoctorID,
       u.FullName AS DoctorName,
       a.AppointmentDate,
       a.VisitType,
       a.ExamType,
       a.Status,
       a.Notes
FROM dbo.Appointments a
INNER JOIN dbo.Patients p ON p.PatientID = a.PatientID
INNER JOIN dbo.Users    u ON u.UserID    = a.DoctorID
WHERE a.ClinicID = @ClinicID
  AND a.PatientID = @PatientID
ORDER BY a.AppointmentDate DESC, a.AppointmentID DESC";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var items = new List<Appointment>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        int iExam = reader.GetOrdinal("ExamType");
                        int iNotes = reader.GetOrdinal("Notes");
                        int iPatientName = reader.GetOrdinal("PatientName");
                        int iDoctorName = reader.GetOrdinal("DoctorName");

                        items.Add(new Appointment
                        {
                            AppointmentID = reader.GetInt32(reader.GetOrdinal("AppointmentID")),
                            ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                            PatientID = reader.GetInt32(reader.GetOrdinal("PatientID")),
                            PatientName = reader.IsDBNull(iPatientName) ? null : reader.GetString(iPatientName),
                            DoctorID = reader.GetInt32(reader.GetOrdinal("DoctorID")),
                            DoctorName = reader.IsDBNull(iDoctorName) ? null : reader.GetString(iDoctorName),
                            AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
                            VisitType = reader.GetString(reader.GetOrdinal("VisitType")),
                            ExamType = reader.IsDBNull(iExam) ? null : reader.GetString(iExam),
                            Status = reader.GetString(reader.GetOrdinal("Status")),
                            Notes = reader.IsDBNull(iNotes) ? null : reader.GetString(iNotes)
                        });
                    }
                    return items;
                },
                Db.Param("@Take", SqlDbType.Int, take <= 0 ? 100 : take),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@PatientID", SqlDbType.Int, patientId));
        }

        /// <summary>Prescription headers of the patient (no medicine lines yet).</summary>
        public static Task<List<Prescription>> GetPrescriptionHistoryAsync(int clinicId, int patientId, int take = 100)
        {
            const string sql = @"
SELECT TOP (@Take)
       pr.PrescriptionID,
       pr.ClinicID,
       pr.PatientID,
       p.FullName AS PatientName,
       pr.DoctorID,
       u.FullName AS DoctorName,
       pr.AppointmentID,
       pr.Diagnosis,
       pr.Notes,
       pr.CreatedDate
FROM dbo.Prescriptions pr
INNER JOIN dbo.Patients p ON p.PatientID = pr.PatientID
INNER JOIN dbo.Users    u ON u.UserID    = pr.DoctorID
WHERE pr.ClinicID = @ClinicID
  AND pr.PatientID = @PatientID
ORDER BY pr.CreatedDate DESC, pr.PrescriptionID DESC";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var items = new List<Prescription>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        int iAppointment = reader.GetOrdinal("AppointmentID");
                        int iDiagnosis = reader.GetOrdinal("Diagnosis");
                        int iNotes = reader.GetOrdinal("Notes");
                        int iPatientName = reader.GetOrdinal("PatientName");
                        int iDoctorName = reader.GetOrdinal("DoctorName");

                        items.Add(new Prescription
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
                            CreatedDate = reader.GetDateTime(reader.GetOrdinal("CreatedDate"))
                        });
                    }
                    return items;
                },
                Db.Param("@Take", SqlDbType.Int, take <= 0 ? 100 : take),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@PatientID", SqlDbType.Int, patientId));
        }

        /// <summary>File metadata of the patient (the binary content is NOT loaded).</summary>
        public static Task<List<PatientFile>> GetFilesAsync(int clinicId, int patientId, int take = 100)
        {
            const string sql = @"
SELECT TOP (@Take)
       f.FileID,
       f.ClinicID,
       f.PatientID,
       p.FullName AS PatientName,
       f.FileName,
       f.FileType,
       f.Description,
       f.UploadDate,
       f.UploadedBy,
       u.FullName AS UploadedByName
FROM dbo.PatientFiles f
INNER JOIN dbo.Patients p ON p.PatientID = f.PatientID
LEFT JOIN dbo.Users    u ON u.UserID    = f.UploadedBy
WHERE f.ClinicID = @ClinicID
  AND f.PatientID = @PatientID
ORDER BY f.UploadDate DESC";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var items = new List<PatientFile>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        int iFileType = reader.GetOrdinal("FileType");
                        int iDescription = reader.GetOrdinal("Description");
                        int iUploadedBy = reader.GetOrdinal("UploadedBy");
                        int iUploadedByName = reader.GetOrdinal("UploadedByName");
                        int iPatientName = reader.GetOrdinal("PatientName");

                        items.Add(new PatientFile
                        {
                            FileID = reader.GetInt32(reader.GetOrdinal("FileID")),
                            ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                            PatientID = reader.GetInt32(reader.GetOrdinal("PatientID")),
                            PatientName = reader.IsDBNull(iPatientName) ? null : reader.GetString(iPatientName),
                            FileName = reader.GetString(reader.GetOrdinal("FileName")),
                            FileType = reader.IsDBNull(iFileType) ? null : reader.GetString(iFileType),
                            Description = reader.IsDBNull(iDescription) ? null : reader.GetString(iDescription),
                            UploadDate = reader.GetDateTime(reader.GetOrdinal("UploadDate")),
                            UploadedBy = reader.IsDBNull(iUploadedBy) ? null : reader.GetInt32(iUploadedBy),
                            UploadedByName = reader.IsDBNull(iUploadedByName) ? null : reader.GetString(iUploadedByName)
                        });
                    }
                    return items;
                },
                Db.Param("@Take", SqlDbType.Int, take <= 0 ? 100 : take),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@PatientID", SqlDbType.Int, patientId));
        }

        /// <summary>Invoice summaries of the patient.</summary>
        public static Task<List<Invoice>> GetInvoicesAsync(int clinicId, int patientId, int take = 100)
        {
            const string sql = @"
SELECT TOP (@Take)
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
       i.CancelReason
FROM dbo.Invoices i
INNER JOIN dbo.Patients p ON p.PatientID = i.PatientID
INNER JOIN dbo.Users    u ON u.UserID    = i.CreatedBy
WHERE i.ClinicID = @ClinicID
  AND i.PatientID = @PatientID
ORDER BY i.InvoiceDate DESC, i.InvoiceID DESC";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var items = new List<Invoice>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        int iAppointment = reader.GetOrdinal("AppointmentID");
                        int iCancelReason = reader.GetOrdinal("CancelReason");
                        int iPatientName = reader.GetOrdinal("PatientName");
                        int iCreatedByName = reader.GetOrdinal("CreatedByName");

                        items.Add(new Invoice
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
                            CancelReason = reader.IsDBNull(iCancelReason) ? null : reader.GetString(iCancelReason)
                        });
                    }
                    return items;
                },
                Db.Param("@Take", SqlDbType.Int, take <= 0 ? 100 : take),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@PatientID", SqlDbType.Int, patientId));
        }

        // ------------------------------------------------------------------
        //  Mapping / helpers
        // ------------------------------------------------------------------
        /// <summary>Maps the current row of <see cref="SelectColumns"/> to a Patient.</summary>
        private static Patient Map(SqlDataReader reader)
        {
            int iPhone = reader.GetOrdinal("Phone");
            int iAddress = reader.GetOrdinal("Address");
            int iHeight = reader.GetOrdinal("HeightCm");
            int iWeight = reader.GetOrdinal("WeightKg");
            int iChronic = reader.GetOrdinal("ChronicDiseases");
            int iAllergies = reader.GetOrdinal("Allergies");
            int iNotes = reader.GetOrdinal("Notes");

            return new Patient
            {
                PatientID = reader.GetInt32(reader.GetOrdinal("PatientID")),
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                FullName = reader.GetString(reader.GetOrdinal("FullName")),
                DateOfBirth = reader.GetDateTime(reader.GetOrdinal("DateOfBirth")),
                Gender = reader.GetString(reader.GetOrdinal("Gender")),
                Phone = reader.IsDBNull(iPhone) ? null : reader.GetString(iPhone),
                Address = reader.IsDBNull(iAddress) ? null : reader.GetString(iAddress),
                HeightCm = reader.IsDBNull(iHeight) ? null : reader.GetDecimal(iHeight),
                WeightKg = reader.IsDBNull(iWeight) ? null : reader.GetDecimal(iWeight),
                ChronicDiseases = reader.IsDBNull(iChronic) ? null : reader.GetString(iChronic),
                Allergies = reader.IsDBNull(iAllergies) ? null : reader.GetString(iAllergies),
                Notes = reader.IsDBNull(iNotes) ? null : reader.GetString(iNotes),
                CreatedDate = reader.GetDateTime(reader.GetOrdinal("CreatedDate")),
                Source = reader.IsDBNull(reader.GetOrdinal("Source"))
                    ? RecordSources.Internal
                    : reader.GetString(reader.GetOrdinal("Source")),
                IsDeleted = reader.GetBoolean(reader.GetOrdinal("IsDeleted"))
            };
        }

        /// <summary>
        /// Explicit DECIMAL(5,1) parameter: Id, height and weight are nullable and
        /// must keep their precision (an untyped NULL decimal parameter would lose it).
        /// </summary>
        private static SqlParameter DecimalParam(string name, decimal? value)
        {
            return new SqlParameter(name, SqlDbType.Decimal)
            {
                Precision = 5,
                Scale = 1,
                Value = value.HasValue ? value.Value : DBNull.Value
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
