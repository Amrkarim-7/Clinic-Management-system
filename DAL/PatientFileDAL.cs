using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for dbo.PatientFiles (files are stored INSIDE the database as
    /// VARBINARY(MAX); no file path is persisted).
    ///
    ///  - every statement is parameterized,
    ///  - every statement filters by ClinicID, so a file of another clinic is
    ///    never listed, opened, exported or deleted,
    ///  - the list query reads the metadata + DATALENGTH only (the binary content
    ///    is loaded by <see cref="GetByIdAsync"/> when the file is opened).
    /// </summary>
    public static class PatientFileDAL
    {
        /// <summary>Metadata columns (content excluded, size from DATALENGTH).</summary>
        private const string ColumnList = @"
       f.FileID,
       f.ClinicID,
       f.PatientID,
       f.FileName,
       f.FileType,
       f.Description,
       f.UploadDate,
       f.UploadedBy,
       u.FullName AS UploadedByName,
       CAST(DATALENGTH(f.FileData) AS BIGINT) AS StoredSize";

        /// <summary>FROM + JOIN of the metadata query.</summary>
        private const string FromJoins = @"
FROM dbo.PatientFiles f
LEFT JOIN dbo.Users u ON u.UserID = f.UploadedBy";

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>File metadata of one patient (content NOT loaded), newest first.</summary>
        public static Task<List<PatientFile>> GetListAsync(int clinicId, int patientId)
        {
            const string sql = @"
WHERE f.ClinicID  = @ClinicID
  AND f.PatientID = @PatientID
ORDER BY f.UploadDate DESC, f.FileID DESC";

            return Db.ExecuteReaderAsync(
                "SELECT" + ColumnList + FromJoins + sql,
                async reader =>
                {
                    var files = new List<PatientFile>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        files.Add(Map(reader, false));
                    return files;
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@PatientID", SqlDbType.Int, patientId));
        }

        /// <summary>One file of the clinic WITH its binary content (null when not found).</summary>
        public static Task<PatientFile?> GetByIdAsync(int clinicId, int fileId)
        {
            const string sql = @"
WHERE f.FileID   = @FileID
  AND f.ClinicID = @ClinicID";

            return Db.ExecuteReaderAsync(
                "SELECT" + ColumnList + ", f.FileData" + FromJoins + sql,
                async reader =>
                {
                    if (!await reader.ReadAsync().ConfigureAwait(false)) return null;

                    PatientFile file = Map(reader, true);
                    int iData = reader.GetOrdinal("FileData");

                    file.FileData = reader.IsDBNull(iData) ? null : (byte[])reader["FileData"];
                    return file;
                },
                Db.Param("@FileID", SqlDbType.Int, fileId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>Number of files and total size in bytes of one patient.</summary>
        public static async Task<(int Count, long TotalBytes)> GetStatsAsync(int clinicId, int patientId)
        {
            const string sql = @"
SELECT COUNT(*),
       ISNULL(SUM(CAST(DATALENGTH(FileData) AS BIGINT)), 0)
FROM dbo.PatientFiles
WHERE ClinicID  = @ClinicID
  AND PatientID = @PatientID";

            return await Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    if (!await reader.ReadAsync().ConfigureAwait(false))
                        return (0, 0L);

                    return (reader.GetInt32(0), Convert.ToInt64(reader.GetValue(1)));
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@PatientID", SqlDbType.Int, patientId)).ConfigureAwait(false);
        }

        // ------------------------------------------------------------------
        //  Writes
        // ------------------------------------------------------------------
        /// <summary>Inserts one file (metadata + VARBINARY content) and returns its FileID.</summary>
        public static async Task<int> InsertAsync(PatientFile file)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            if (file.FileData == null || file.FileData.Length == 0)
                throw new ArgumentException("The file content is empty.", nameof(file));

            const string sql = @"
INSERT INTO dbo.PatientFiles
    (ClinicID, PatientID, FileName, FileType, FileData, Description, UploadedBy)
VALUES
    (@ClinicID, @PatientID, @FileName, @FileType, @FileData, @Description, @UploadedBy);

SELECT CAST(SCOPE_IDENTITY() AS INT);";

            var data = new SqlParameter("@FileData", SqlDbType.VarBinary, -1) { Value = file.FileData };

            return await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, file.ClinicID),
                Db.Param("@PatientID", SqlDbType.Int, file.PatientID),
                Db.Param("@FileName", SqlDbType.NVarChar, file.FileName),
                Db.Param("@FileType", SqlDbType.NVarChar, Clean(file.FileType)),
                data,
                Db.Param("@Description", SqlDbType.NVarChar, Clean(file.Description)),
                Db.ParamInt("@UploadedBy", file.UploadedBy)).ConfigureAwait(false);
        }

        /// <summary>Deletes one file of the clinic (the row disappears permanently).</summary>
        public static Task<int> DeleteAsync(int clinicId, int fileId)
        {
            const string sql = @"
DELETE FROM dbo.PatientFiles
WHERE FileID   = @FileID
  AND ClinicID = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@FileID", SqlDbType.Int, fileId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        // ------------------------------------------------------------------
        //  Mapping / helpers
        // ------------------------------------------------------------------
        /// <summary>Maps the current row of <see cref="ColumnList"/> (+ content when requested).</summary>
        private static PatientFile Map(SqlDataReader reader, bool withContent)
        {
            int iFileType = reader.GetOrdinal("FileType");
            int iDescription = reader.GetOrdinal("Description");
            int iUploadedBy = reader.GetOrdinal("UploadedBy");
            int iUploadedByName = reader.GetOrdinal("UploadedByName");
            int iSize = reader.GetOrdinal("StoredSize");

            var file = new PatientFile
            {
                FileID = reader.GetInt32(reader.GetOrdinal("FileID")),
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                PatientID = reader.GetInt32(reader.GetOrdinal("PatientID")),
                FileName = reader.GetString(reader.GetOrdinal("FileName")),
                FileType = reader.IsDBNull(iFileType) ? null : reader.GetString(iFileType),
                Description = reader.IsDBNull(iDescription) ? null : reader.GetString(iDescription),
                UploadDate = reader.GetDateTime(reader.GetOrdinal("UploadDate")),
                UploadedBy = reader.IsDBNull(iUploadedBy) ? null : reader.GetInt32(iUploadedBy),
                UploadedByName = reader.IsDBNull(iUploadedByName) ? null : reader.GetString(iUploadedByName),
                StoredSize = reader.IsDBNull(iSize) ? 0L : Convert.ToInt64(reader.GetValue(iSize))
            };

            return file;
        }

        /// <summary>Empty optional text is stored as NULL instead of an empty string.</summary>
        private static object? Clean(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }
}
