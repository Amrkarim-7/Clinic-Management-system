using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for dbo.Clinics (administered by the SuperAdmin only).
    /// All statements are parameterized.
    /// </summary>
    public static class ClinicDAL
    {
        private const string SelectColumns = @"
SELECT ClinicID, ClinicName, Address, Phone, LogoPath, IsActive
FROM dbo.Clinics";

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>Loads clinics with an optional active filter and a text search.</summary>
        public static Task<List<Clinic>> GetAllAsync(bool includeInactive = true, string? search = null)
        {
            const string sql = SelectColumns + @"
WHERE (@IncludeInactive = 1 OR IsActive = 1)
  AND (@Search IS NULL OR ClinicName LIKE @Search OR Address LIKE @Search OR Phone LIKE @Search)
ORDER BY ClinicID DESC";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var clinics = new List<Clinic>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        clinics.Add(Map(reader));
                    return clinics;
                },
                Db.Param("@IncludeInactive", SqlDbType.Bit, includeInactive),
                Db.Param("@Search", SqlDbType.NVarChar, BuildLike(search)));
        }

        /// <summary>Loads one clinic by primary key.</summary>
        public static Task<Clinic?> GetByIdAsync(int clinicId)
        {
            const string sql = SelectColumns + @"
WHERE ClinicID = @ClinicID";

            return Db.ExecuteReaderAsync(
                sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>True when another clinic already uses this name.</summary>
        public static async Task<bool> NameExistsAsync(string clinicName, int? excludeClinicId = null)
        {
            const string sql = @"
SELECT COUNT(*) FROM dbo.Clinics
WHERE ClinicName = @ClinicName
  AND (@ExcludeClinicID IS NULL OR ClinicID <> @ExcludeClinicID)";

            int count = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicName", SqlDbType.NVarChar, clinicName),
                Db.ParamInt("@ExcludeClinicID", excludeClinicId)).ConfigureAwait(false);

            return count > 0;
        }

        /// <summary>Number of active clinics (at least one must always remain).</summary>
        public static async Task<int> CountActiveAsync()
        {
            const string sql = "SELECT COUNT(*) FROM dbo.Clinics WHERE IsActive = 1";
            int count = await Db.ExecuteScalarAsync<int>(sql).ConfigureAwait(false);
            return count;
        }

        /// <summary>Number of user accounts attached to a clinic.</summary>
        public static async Task<int> CountUsersAsync(int clinicId)
        {
            const string sql = "SELECT COUNT(*) FROM dbo.Users WHERE ClinicID = @ClinicID";
            int count = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId)).ConfigureAwait(false);
            return count;
        }

        // ------------------------------------------------------------------
        //  Writes
        // ------------------------------------------------------------------
        /// <summary>Inserts a clinic and returns the new ClinicID.</summary>
        public static async Task<int> InsertAsync(Clinic clinic)
        {
            const string sql = @"
INSERT INTO dbo.Clinics (ClinicName, Address, Phone, LogoPath, IsActive)
VALUES (@ClinicName, @Address, @Phone, @LogoPath, @IsActive);

SELECT CAST(SCOPE_IDENTITY() AS INT);";

            int newId = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicName", SqlDbType.NVarChar, clinic.ClinicName),
                Db.Param("@Address", SqlDbType.NVarChar, clinic.Address),
                Db.Param("@Phone", SqlDbType.NVarChar, clinic.Phone),
                Db.Param("@LogoPath", SqlDbType.NVarChar, clinic.LogoPath),
                Db.Param("@IsActive", SqlDbType.Bit, clinic.IsActive)).ConfigureAwait(false);

            return newId;
        }

        /// <summary>Updates every editable column of a clinic.</summary>
        public static Task<int> UpdateAsync(Clinic clinic)
        {
            const string sql = @"
UPDATE dbo.Clinics
SET ClinicName = @ClinicName,
    Address    = @Address,
    Phone      = @Phone,
    LogoPath   = @LogoPath,
    IsActive   = @IsActive
WHERE ClinicID = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinic.ClinicID),
                Db.Param("@ClinicName", SqlDbType.NVarChar, clinic.ClinicName),
                Db.Param("@Address", SqlDbType.NVarChar, clinic.Address),
                Db.Param("@Phone", SqlDbType.NVarChar, clinic.Phone),
                Db.Param("@LogoPath", SqlDbType.NVarChar, clinic.LogoPath),
                Db.Param("@IsActive", SqlDbType.Bit, clinic.IsActive));
        }

        /// <summary>Activates or deactivates a clinic.</summary>
        public static Task<int> SetActiveAsync(int clinicId, bool isActive)
        {
            const string sql = "UPDATE dbo.Clinics SET IsActive = @IsActive WHERE ClinicID = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@IsActive", SqlDbType.Bit, isActive));
        }

        // ------------------------------------------------------------------
        //  Mapping / helpers
        // ------------------------------------------------------------------
        private static Clinic Map(SqlDataReader reader)
        {
            int iAddress = reader.GetOrdinal("Address");
            int iPhoneIndex = reader.GetOrdinal("Phone");
            int iLogo = reader.GetOrdinal("LogoPath");

            return new Clinic
            {
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                ClinicName = reader.GetString(reader.GetOrdinal("ClinicName")),
                Address = reader.IsDBNull(iAddress) ? null : reader.GetString(iAddress),
                Phone = reader.IsDBNull(iPhoneIndex) ? null : reader.GetString(iPhoneIndex),
                LogoPath = reader.IsDBNull(iLogo) ? null : reader.GetString(iLogo),
                IsActive = reader.GetBoolean(reader.GetOrdinal("IsActive"))
            };
        }

        private static string? BuildLike(string? search)
        {
            if (string.IsNullOrWhiteSpace(search)) return null;
            return "%" + search.Trim() + "%";
        }
    }
}
