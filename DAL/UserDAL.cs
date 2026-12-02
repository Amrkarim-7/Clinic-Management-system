using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for dbo.Users.
    ///
    /// Every statement is parameterized. Password hashes / salts are never
    /// returned to the UI layer directly: the BLL decides what is exposed.
    /// </summary>
    public static class UserDAL
    {
        /// <summary>
        /// Shared SELECT list. A LEFT JOIN on Clinics gives the clinic name and
        /// the clinic active flag (a SuperAdmin has ClinicID = NULL).
        /// </summary>
        private const string SelectColumns = @"
SELECT  u.UserID,
        u.ClinicID,
        c.ClinicName,
        u.Username,
        u.PasswordHash,
        u.PasswordSalt,
        u.FullName,
        u.Role,
        u.IsActive,
        u.FailedAttempts,
        u.LockoutUntil,
        u.CreatedDate,
        u.ThemeKey,
        u.TimeFormat,
        u.RecoveryKeyHash,
        u.RecoveryKeySalt,
        u.RecoveryFailedAttempts,
        u.RecoveryLockoutUntil,
        ISNULL(c.IsActive, 1) AS ClinicIsActive
FROM dbo.Users u
LEFT JOIN dbo.Clinics c ON c.ClinicID = u.ClinicID";

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>Loads one user by username (case-insensitive, database collation).</summary>
        public static Task<User?> GetByUsernameAsync(string username)
        {
            const string sql = SelectColumns + @"
WHERE u.Username = @Username";

            return Db.ExecuteReaderAsync(
                sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@Username", SqlDbType.NVarChar, username));
        }

        /// <summary>Loads one user by primary key.</summary>
        public static Task<User?> GetByIdAsync(int userId)
        {
            const string sql = SelectColumns + @"
WHERE u.UserID = @UserID";

            return Db.ExecuteReaderAsync(
                sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@UserID", SqlDbType.Int, userId));
        }

        /// <summary>
        /// Loads users with optional clinic / role / text filters.
        /// A NULL filter means "all". Used by the Users administration screen.
        /// </summary>
        public static Task<List<User>> GetAllAsync(int? clinicId, string? role, string? search)
        {
            const string sql = SelectColumns + @"
WHERE (@ClinicID IS NULL OR u.ClinicID = @ClinicID)
  AND (@Role     IS NULL OR u.Role    = @Role)
  AND (@Search   IS NULL OR u.Username LIKE @Search OR u.FullName LIKE @Search)
ORDER BY u.CreatedDate DESC, u.UserID DESC";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var users = new List<User>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        users.Add(Map(reader));
                    return users;
                },
                Db.ParamInt("@ClinicID", clinicId),
                Db.Param("@Role", SqlDbType.NVarChar, string.IsNullOrWhiteSpace(role) ? null : role),
                Db.Param("@Search", SqlDbType.NVarChar, BuildLike(search)));
        }

        /// <summary>
        /// Active doctors of one clinic (used by the appointment screens and the
        /// appointment filters). Inactive accounts are excluded by default.
        /// </summary>
        public static Task<List<User>> GetDoctorsAsync(int clinicId, bool includeInactive = false)
        {
            const string sql = SelectColumns + @"
WHERE u.ClinicID = @ClinicID
  AND u.Role     = @Role
  AND (@IncludeInactive = 1 OR u.IsActive = 1)
ORDER BY u.FullName, u.Username";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var doctors = new List<User>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        doctors.Add(Map(reader));
                    return doctors;
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@Role", SqlDbType.NVarChar, UserRoles.Doctor),
                Db.Param("@IncludeInactive", SqlDbType.Bit, includeInactive));
        }

        /// <summary>True when the username is already used by another account.</summary>
        public static async Task<bool> UsernameExistsAsync(string username, int? excludeUserId = null)
        {
            const string sql = @"
SELECT COUNT(*) FROM dbo.Users
WHERE Username = @Username
  AND (@ExcludeUserID IS NULL OR UserID <> @ExcludeUserID)";

            int count = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@Username", SqlDbType.NVarChar, username),
                Db.ParamInt("@ExcludeUserID", excludeUserId)).ConfigureAwait(false);

            return count > 0;
        }

        /// <summary>Number of SuperAdmin accounts (active or not).</summary>
        public static async Task<int> CountSuperAdminsAsync()
        {
            const string sql = "SELECT COUNT(*) FROM dbo.Users WHERE Role = @Role";
            int count = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@Role", SqlDbType.NVarChar, UserRoles.SuperAdmin)).ConfigureAwait(false);
            return count;
        }

        /// <summary>Number of active SuperAdmin accounts (used before demoting / disabling one).</summary>
        public static async Task<int> CountActiveSuperAdminsAsync()
        {
            const string sql = "SELECT COUNT(*) FROM dbo.Users WHERE Role = @Role AND IsActive = 1";
            int count = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@Role", SqlDbType.NVarChar, UserRoles.SuperAdmin)).ConfigureAwait(false);
            return count;
        }

        /// <summary>
        /// Returns the seeded SuperAdmin whose hash / salt are still the Phase 1
        /// placeholders (null when the first-run setup was already completed).
        /// </summary>
        public static Task<User?> GetPlaceholderSuperAdminAsync()
        {
            const string sql = @"
SELECT TOP (1) u.UserID, u.ClinicID, c.ClinicName, u.Username, u.PasswordHash, u.PasswordSalt,
       u.FullName, u.Role, u.IsActive, u.FailedAttempts, u.LockoutUntil, u.CreatedDate, u.ThemeKey,
       u.TimeFormat,
       u.RecoveryKeyHash, u.RecoveryKeySalt, u.RecoveryFailedAttempts, u.RecoveryLockoutUntil,
       ISNULL(c.IsActive, 1) AS ClinicIsActive
FROM dbo.Users u
LEFT JOIN dbo.Clinics c ON c.ClinicID = u.ClinicID
WHERE u.Role = @Role
  AND (u.PasswordHash LIKE N'%PLACEHOLDER%' OR u.PasswordSalt LIKE N'%PLACEHOLDER%')
ORDER BY u.UserID";

            return Db.ExecuteReaderAsync(
                sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@Role", SqlDbType.NVarChar, UserRoles.SuperAdmin));
        }

        // ------------------------------------------------------------------
        //  Writes
        // ------------------------------------------------------------------
        /// <summary>Inserts a user and returns the new UserID.</summary>
        public static async Task<int> InsertAsync(User user)
        {
            const string sql = @"
INSERT INTO dbo.Users
    (ClinicID, Username, PasswordHash, PasswordSalt, FullName, Role, IsActive, FailedAttempts, LockoutUntil, CreatedDate, ThemeKey, TimeFormat)
VALUES
    (@ClinicID, @Username, @PasswordHash, @PasswordSalt, @FullName, @Role, @IsActive, 0, NULL, SYSDATETIME(), @ThemeKey, @TimeFormat);

SELECT CAST(SCOPE_IDENTITY() AS INT);";

            int newId = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.ParamInt("@ClinicID", user.ClinicID),
                Db.Param("@Username", SqlDbType.NVarChar, user.Username),
                Db.Param("@PasswordHash", SqlDbType.NVarChar, user.PasswordHash),
                Db.Param("@PasswordSalt", SqlDbType.NVarChar, user.PasswordSalt),
                Db.Param("@FullName", SqlDbType.NVarChar, user.FullName),
                Db.Param("@Role", SqlDbType.NVarChar, user.Role),
                Db.Param("@IsActive", SqlDbType.Bit, user.IsActive),
                Db.Param("@ThemeKey", SqlDbType.NVarChar,
                    Helpers.ThemePresets.NormalizeKey(user.ThemeKey)),
                Db.Param("@TimeFormat", SqlDbType.NVarChar,
                    UserTimeFormats.Normalize(user.TimeFormat))).ConfigureAwait(false);

            return newId;
        }

        /// <summary>
        /// Updates the editable columns (clinic, username, full name, role, active flag).
        /// The password is never changed here.
        /// </summary>
        public static Task<int> UpdateAsync(User user)
        {
            const string sql = @"
UPDATE dbo.Users
SET ClinicID = @ClinicID,
    Username = @Username,
    FullName = @FullName,
    Role     = @Role,
    IsActive = @IsActive
WHERE UserID = @UserID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@UserID", SqlDbType.Int, user.UserID),
                Db.ParamInt("@ClinicID", user.ClinicID),
                Db.Param("@Username", SqlDbType.NVarChar, user.Username),
                Db.Param("@FullName", SqlDbType.NVarChar, user.FullName),
                Db.Param("@Role", SqlDbType.NVarChar, user.Role),
                Db.Param("@IsActive", SqlDbType.Bit, user.IsActive));
        }

        /// <summary>
        /// Stores a new PBKDF2 hash / salt and clears the lockout state.
        /// </summary>
        public static Task<int> UpdatePasswordAsync(int userId, string passwordHash, string passwordSalt)
        {
            const string sql = @"
UPDATE dbo.Users
SET PasswordHash   = @PasswordHash,
    PasswordSalt   = @PasswordSalt,
    FailedAttempts = 0,
    LockoutUntil   = NULL
WHERE UserID = @UserID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@UserID", SqlDbType.Int, userId),
                Db.Param("@PasswordHash", SqlDbType.NVarChar, passwordHash),
                Db.Param("@PasswordSalt", SqlDbType.NVarChar, passwordSalt));
        }

        /// <summary>Stores the failed-attempt counter and the lockout end time.</summary>
        public static Task<int> UpdateLoginStateAsync(int userId, int failedAttempts, DateTime? lockoutUntil)
        {
            const string sql = @"
UPDATE dbo.Users
SET FailedAttempts = @FailedAttempts,
    LockoutUntil   = @LockoutUntil
WHERE UserID = @UserID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@UserID", SqlDbType.Int, userId),
                Db.Param("@FailedAttempts", SqlDbType.Int, failedAttempts),
                Db.ParamDate("@LockoutUntil", lockoutUntil));
        }

        /// <summary>Clears the failed-attempt counter and the lockout (successful login).</summary>
        public static Task<int> ResetLoginStateAsync(int userId)
        {
            const string sql = @"
UPDATE dbo.Users
SET FailedAttempts = 0,
    LockoutUntil   = NULL
WHERE UserID = @UserID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@UserID", SqlDbType.Int, userId));
        }

        /// <summary>Activates or deactivates an account.</summary>
        public static Task<int> SetActiveAsync(int userId, bool isActive)
        {
            const string sql = "UPDATE dbo.Users SET IsActive = @IsActive WHERE UserID = @UserID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@UserID", SqlDbType.Int, userId),
                Db.Param("@IsActive", SqlDbType.Bit, isActive));
        }

        /// <summary>
        /// Stores the UI theme preference of one user (dbo.Users.ThemeKey).
        /// The value is validated by the BLL (ThemePresets) before it reaches here.
        /// </summary>
        public static Task<int> UpdateThemeKeyAsync(int userId, string? themeKey)
        {
            const string sql = @"
UPDATE dbo.Users
SET ThemeKey = @ThemeKey
WHERE UserID = @UserID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@UserID", SqlDbType.Int, userId),
                Db.Param("@ThemeKey", SqlDbType.NVarChar, themeKey));
        }

        /// <summary>
        /// Stores the personal clock format of one user (dbo.Users.TimeFormat).
        /// The value is validated by the BLL (UserTimeFormats) before it reaches here.
        /// </summary>
        public static Task<int> UpdateTimeFormatAsync(int userId, string? timeFormat)
        {
            const string sql = @"
UPDATE dbo.Users
SET TimeFormat = @TimeFormat
WHERE UserID = @UserID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@UserID", SqlDbType.Int, userId),
                Db.Param("@TimeFormat", SqlDbType.NVarChar, UserTimeFormats.Normalize(timeFormat)));
        }

        // ------------------------------------------------------------------
        //  Password recovery key
        // ------------------------------------------------------------------
        /// <summary>
        /// Stores a new PBKDF2 hash / salt of the recovery key and clears the
        /// recovery counters (the plaintext key itself is never stored).
        /// </summary>
        public static Task<int> UpdateRecoveryKeyAsync(
            int userId,
            string recoveryKeyHash,
            string recoveryKeySalt)
        {
            const string sql = @"
UPDATE dbo.Users
SET RecoveryKeyHash       = @RecoveryKeyHash,
    RecoveryKeySalt       = @RecoveryKeySalt,
    RecoveryFailedAttempts = 0,
    RecoveryLockoutUntil   = NULL
WHERE UserID = @UserID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@UserID", SqlDbType.Int, userId),
                Db.Param("@RecoveryKeyHash", SqlDbType.NVarChar, recoveryKeyHash),
                Db.Param("@RecoveryKeySalt", SqlDbType.NVarChar, recoveryKeySalt));
        }

        /// <summary>Stores the failed recovery-attempt counter and the lockout end time.</summary>
        public static Task<int> UpdateRecoveryStateAsync(int userId, int failedAttempts, DateTime? lockoutUntil)
        {
            const string sql = @"
UPDATE dbo.Users
SET RecoveryFailedAttempts = @FailedAttempts,
    RecoveryLockoutUntil   = @LockoutUntil
WHERE UserID = @UserID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@UserID", SqlDbType.Int, userId),
                Db.Param("@FailedAttempts", SqlDbType.Int, failedAttempts),
                Db.ParamDate("@LockoutUntil", lockoutUntil));
        }

        /// <summary>Clears the failed recovery-attempt counter and the recovery lockout.</summary>
        public static Task<int> ResetRecoveryStateAsync(int userId)
        {
            const string sql = @"
UPDATE dbo.Users
SET RecoveryFailedAttempts = 0,
    RecoveryLockoutUntil   = NULL
WHERE UserID = @UserID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@UserID", SqlDbType.Int, userId));
        }

        /// <summary>
        /// One statement of the successful password recovery: the new password, the
        /// new recovery key and the reset of both lockout counters (login + recovery).
        /// </summary>
        public static Task<int> UpdatePasswordAndRecoveryKeyAsync(
            int userId,
            string passwordHash,
            string passwordSalt,
            string recoveryKeyHash,
            string recoveryKeySalt)
        {
            const string sql = @"
UPDATE dbo.Users
SET PasswordHash           = @PasswordHash,
    PasswordSalt           = @PasswordSalt,
    FailedAttempts         = 0,
    LockoutUntil           = NULL,
    RecoveryKeyHash        = @RecoveryKeyHash,
    RecoveryKeySalt        = @RecoveryKeySalt,
    RecoveryFailedAttempts = 0,
    RecoveryLockoutUntil   = NULL
WHERE UserID = @UserID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@UserID", SqlDbType.Int, userId),
                Db.Param("@PasswordHash", SqlDbType.NVarChar, passwordHash),
                Db.Param("@PasswordSalt", SqlDbType.NVarChar, passwordSalt),
                Db.Param("@RecoveryKeyHash", SqlDbType.NVarChar, recoveryKeyHash),
                Db.Param("@RecoveryKeySalt", SqlDbType.NVarChar, recoveryKeySalt));
        }

        // ------------------------------------------------------------------
        //  Mapping / helpers
        // ------------------------------------------------------------------
        /// <summary>Maps the current row of the shared SELECT list to a User.</summary>
        private static User Map(SqlDataReader reader)
        {
            int iClinicId = reader.GetOrdinal("ClinicID");
            int iClinicName = reader.GetOrdinal("ClinicName");
            int iLockout = reader.GetOrdinal("LockoutUntil");
            int iClinicActive = reader.GetOrdinal("ClinicIsActive");
            int iTheme = reader.GetOrdinal("ThemeKey");
            int iTimeFormat = reader.GetOrdinal("TimeFormat");
            int iRecoveryHash = reader.GetOrdinal("RecoveryKeyHash");
            int iRecoverySalt = reader.GetOrdinal("RecoveryKeySalt");
            int iRecoveryFailed = reader.GetOrdinal("RecoveryFailedAttempts");
            int iRecoveryLockout = reader.GetOrdinal("RecoveryLockoutUntil");

            return new User
            {
                UserID = reader.GetInt32(reader.GetOrdinal("UserID")),
                ClinicID = reader.IsDBNull(iClinicId) ? null : reader.GetInt32(iClinicId),
                ClinicName = reader.IsDBNull(iClinicName) ? null : reader.GetString(iClinicName),
                Username = reader.GetString(reader.GetOrdinal("Username")),
                PasswordHash = reader.GetString(reader.GetOrdinal("PasswordHash")),
                PasswordSalt = reader.GetString(reader.GetOrdinal("PasswordSalt")),
                FullName = reader.GetString(reader.GetOrdinal("FullName")),
                Role = reader.GetString(reader.GetOrdinal("Role")),
                IsActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                FailedAttempts = reader.GetInt32(reader.GetOrdinal("FailedAttempts")),
                LockoutUntil = reader.IsDBNull(iLockout) ? null : reader.GetDateTime(iLockout),
                CreatedDate = reader.GetDateTime(reader.GetOrdinal("CreatedDate")),
                ThemeKey = reader.IsDBNull(iTheme) ? null : reader.GetString(iTheme),
                TimeFormat = reader.IsDBNull(iTimeFormat)
                    ? UserTimeFormats.TwelveHour
                    : UserTimeFormats.Normalize(reader.GetString(iTimeFormat)),
                RecoveryKeyHash = reader.IsDBNull(iRecoveryHash) ? null : reader.GetString(iRecoveryHash),
                RecoveryKeySalt = reader.IsDBNull(iRecoverySalt) ? null : reader.GetString(iRecoverySalt),
                RecoveryFailedAttempts = reader.IsDBNull(iRecoveryFailed) ? 0 : reader.GetInt32(iRecoveryFailed),
                RecoveryLockoutUntil = reader.IsDBNull(iRecoveryLockout) ? null : reader.GetDateTime(iRecoveryLockout),
                ClinicIsActive = reader.GetBoolean(iClinicActive)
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
