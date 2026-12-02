using System;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for the clinic information that the Settings screen edits.
    ///
    /// The Clinics table is not a clinical table, but the settings screen only
    /// ever touches the clinic of the session: every statement filters by
    /// <c>ClinicID = @ClinicID</c> and the value always comes from
    /// <see cref="ClinicManagement.Helpers.Session.ClinicID"/>, never from the UI.
    /// </summary>
    public static class SettingsDAL
    {
        /// <summary>Columns of one clinic row.</summary>
        private const string SelectColumns = @"
SELECT
    ClinicID,
    ClinicName,
    Address,
    Phone,
    LogoPath,
    IsActive
FROM dbo.Clinics";

        /// <summary>Loads the clinic of the session (null when the id does not exist).</summary>
        public static Task<Clinic?> GetClinicAsync(int clinicId)
        {
            const string sql = SelectColumns + @"
WHERE ClinicID = @ClinicID";

            return Db.ExecuteReaderAsync(
                sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : (Clinic?)null,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>
        /// Updates the editable clinic information (name, address, phone, logo).
        /// The WHERE clause contains the ClinicID, so a session can never rename
        /// another clinic.
        /// Returns the number of affected rows (0 = not found).
        /// </summary>
        public static Task<int> UpdateClinicInfoAsync(Clinic clinic)
        {
            const string sql = @"
UPDATE dbo.Clinics
SET ClinicName = @ClinicName,
    Address    = @Address,
    Phone      = @Phone,
    LogoPath   = @LogoPath
WHERE ClinicID = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinic.ClinicID),
                Db.Param("@ClinicName", SqlDbType.NVarChar, clinic.ClinicName),
                Db.Param("@Address", SqlDbType.NVarChar, clinic.Address),
                Db.Param("@Phone", SqlDbType.NVarChar, clinic.Phone),
                Db.Param("@LogoPath", SqlDbType.NVarChar, clinic.LogoPath));
        }

        /// <summary>Maps the current row of <see cref="SelectColumns"/> to a Clinic.</summary>
        private static Clinic Map(SqlDataReader reader)
        {
            int iAddress = reader.GetOrdinal("Address");
            int iPhone = reader.GetOrdinal("Phone");
            int iLogo = reader.GetOrdinal("LogoPath");

            return new Clinic
            {
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                ClinicName = reader.GetString(reader.GetOrdinal("ClinicName")),
                Address = reader.IsDBNull(iAddress) ? null : reader.GetString(iAddress),
                Phone = reader.IsDBNull(iPhone) ? null : reader.GetString(iPhone),
                LogoPath = reader.IsDBNull(iLogo) ? null : reader.GetString(iLogo),
                IsActive = reader.GetBoolean(reader.GetOrdinal("IsActive"))
            };
        }
    }
}
