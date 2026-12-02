using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for dbo.AuditLog.
    ///
    /// Every login, logout, failed login, lockout, administration change, settings
    /// change and backup / restore is written here. AuditLog.ClinicID / UserID are
    /// nullable so failed logins (unknown user) and SuperAdmin actions can still be
    /// recorded.
    ///
    /// The viewer is always scoped by the ClinicID given by the BLL
    /// (Session.ClinicID). A SuperAdmin has no clinic and passes NULL, which means
    /// "all clinics" — the only account allowed to see the whole log.
    /// </summary>
    public static class AuditLogDAL
    {
        /// <summary>Columns of one audit row (with the joined clinic / user names).</summary>
        private const string SelectColumns = @"
SELECT
    a.LogID,
    a.ClinicID,
    c.ClinicName,
    a.UserID,
    u.Username,
    a.Action,
    a.TableName,
    a.RecordID,
    a.Details,
    a.LogDate
FROM dbo.AuditLog a
LEFT JOIN dbo.Clinics c ON c.ClinicID = a.ClinicID
LEFT JOIN dbo.Users   u ON u.UserID   = a.UserID";

        /// <summary>Filters shared by the page query and the count.</summary>
        private const string FilterWhere = @"
WHERE (@ClinicID IS NULL OR a.ClinicID = @ClinicID)
  AND (@FromDate IS NULL OR a.LogDate >= @FromDate)
  AND (@ToDate   IS NULL OR a.LogDate <  @ToDate)
  AND (@Action   IS NULL OR a.Action   =  @Action)
  AND (@Search   IS NULL
       OR u.Username  LIKE @Search
       OR a.Details   LIKE @Search
       OR a.Action    LIKE @Search
       OR a.TableName LIKE @Search)";

        /// <summary>
        /// Inserts one audit row and returns its LogID.
        /// </summary>
        public static async Task<long> InsertAsync(
            int? clinicId,
            int? userId,
            string action,
            string? tableName = null,
            int? recordId = null,
            string? details = null)
        {
            const string sql = @"
INSERT INTO dbo.AuditLog (ClinicID, UserID, Action, TableName, RecordID, Details, LogDate)
VALUES (@ClinicID, @UserID, @Action, @TableName, @RecordID, @Details, SYSDATETIME());

SELECT CAST(SCOPE_IDENTITY() AS BIGINT);";

            long logId = await Db.ExecuteScalarAsync<long>(
                sql,
                Db.ParamInt("@ClinicID", clinicId),
                Db.ParamInt("@UserID", userId),
                Db.Param("@Action", SqlDbType.NVarChar, action),
                Db.Param("@TableName", SqlDbType.NVarChar, tableName),
                Db.ParamInt("@RecordID", recordId),
                Db.Param("@Details", SqlDbType.NVarChar, details)).ConfigureAwait(false);

            return logId;
        }

        /// <summary>
        /// Loads the most recent audit rows as a DataTable (simple export / diagnostics).
        /// The clinic filter keeps multi-clinic data apart.
        /// </summary>
        public static Task<DataTable> GetRecentAsync(
            int? clinicId,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            string? action = null,
            int maxRows = 500)
        {
            const string sql = @"
SELECT TOP (@MaxRows)
       a.LogID,
       a.ClinicID,
       c.ClinicName,
       a.UserID,
       u.Username,
       a.Action,
       a.TableName,
       a.RecordID,
       a.Details,
       a.LogDate
FROM dbo.AuditLog a
LEFT JOIN dbo.Clinics c ON c.ClinicID = a.ClinicID
LEFT JOIN dbo.Users   u ON u.UserID   = a.UserID
WHERE (@ClinicID IS NULL OR a.ClinicID = @ClinicID)
  AND (@FromDate IS NULL OR a.LogDate >= @FromDate)
  AND (@ToDate   IS NULL OR a.LogDate <  @ToDate)
  AND (@Action   IS NULL OR a.Action   =  @Action)
ORDER BY a.LogDate DESC, a.LogID DESC";

            return Db.GetDataTableAsync(
                sql,
                Db.Param("@MaxRows", SqlDbType.Int, maxRows <= 0 ? 500 : maxRows),
                Db.ParamInt("@ClinicID", clinicId),
                Db.ParamDate("@FromDate", fromDate),
                Db.ParamDate("@ToDate", toDate),
                Db.Param("@Action", SqlDbType.NVarChar, string.IsNullOrWhiteSpace(action) ? null : action));
        }

        /// <summary>
        /// Loads one page of audit rows of a clinic (NULL clinic = every clinic,
        /// SuperAdmin only). All filters are optional; the search matches the
        /// username, the details, the action and the table name.
        /// </summary>
        public static async Task<PagedResult<AuditLogEntry>> GetPageAsync(
            int? clinicId,
            DateTime? fromDate,
            DateTime? toDate,
            string? action,
            string? search,
            int pageNumber,
            int pageSize)
        {
            int safePageSize = pageSize <= 0 ? 100 : Math.Min(pageSize, 500);
            int safePageNumber = pageNumber <= 0 ? 1 : pageNumber;
            int offset = (safePageNumber - 1) * safePageSize;
            string? like = BuildLike(search);
            string? actionFilter = string.IsNullOrWhiteSpace(action) ? null : action.Trim();

            string countSql = "SELECT COUNT(*) FROM dbo.AuditLog a" +
                              " LEFT JOIN dbo.Users u ON u.UserID = a.UserID" +
                              FilterWhere;

            int totalCount = await Db.ExecuteScalarAsync<int>(
                countSql,
                Db.ParamInt("@ClinicID", clinicId),
                Db.ParamDate("@FromDate", fromDate),
                Db.ParamDate("@ToDate", toDate),
                Db.Param("@Action", SqlDbType.NVarChar, actionFilter),
                Db.Param("@Search", SqlDbType.NVarChar, like)).ConfigureAwait(false);

            string pageSql = SelectColumns + FilterWhere + @"
ORDER BY a.LogDate DESC, a.LogID DESC
OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY";

            List<AuditLogEntry> items = await Db.ExecuteReaderAsync(
                pageSql,
                async reader =>
                {
                    var entries = new List<AuditLogEntry>(safePageSize);
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        entries.Add(Map(reader));
                    return entries;
                },
                Db.ParamInt("@ClinicID", clinicId),
                Db.ParamDate("@FromDate", fromDate),
                Db.ParamDate("@ToDate", toDate),
                Db.Param("@Action", SqlDbType.NVarChar, actionFilter),
                Db.Param("@Search", SqlDbType.NVarChar, like),
                Db.Param("@Offset", SqlDbType.Int, offset),
                Db.Param("@PageSize", SqlDbType.Int, safePageSize)).ConfigureAwait(false);

            return new PagedResult<AuditLogEntry>
            {
                Items = items,
                TotalCount = totalCount,
                PageNumber = safePageNumber,
                PageSize = safePageSize
            };
        }

        /// <summary>
        /// Distinct actions recorded for the clinic, for the filter combo.
        /// </summary>
        public static async Task<List<string>> GetActionsAsync(int? clinicId)
        {
            const string sql = @"
SELECT DISTINCT a.Action
FROM dbo.AuditLog a
WHERE (@ClinicID IS NULL OR a.ClinicID = @ClinicID)
ORDER BY a.Action";

            return await Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var actions = new List<string>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        if (!reader.IsDBNull(0))
                            actions.Add(reader.GetString(0));
                    }
                    return actions;
                },
                Db.ParamInt("@ClinicID", clinicId)).ConfigureAwait(false);
        }

        // ------------------------------------------------------------------
        //  Mapping / helpers
        // ------------------------------------------------------------------
        /// <summary>Maps the current row of <see cref="SelectColumns"/> to an AuditLogEntry.</summary>
        private static AuditLogEntry Map(SqlDataReader reader)
        {
            int iClinicId = reader.GetOrdinal("ClinicID");
            int iClinicName = reader.GetOrdinal("ClinicName");
            int iUserId = reader.GetOrdinal("UserID");
            int iUsername = reader.GetOrdinal("Username");
            int iTableName = reader.GetOrdinal("TableName");
            int iRecordId = reader.GetOrdinal("RecordID");
            int iDetails = reader.GetOrdinal("Details");

            return new AuditLogEntry
            {
                LogID = reader.GetInt64(reader.GetOrdinal("LogID")),
                ClinicID = reader.IsDBNull(iClinicId) ? null : reader.GetInt32(iClinicId),
                ClinicName = reader.IsDBNull(iClinicName) ? null : reader.GetString(iClinicName),
                UserID = reader.IsDBNull(iUserId) ? null : reader.GetInt32(iUserId),
                Username = reader.IsDBNull(iUsername) ? null : reader.GetString(iUsername),
                Action = reader.GetString(reader.GetOrdinal("Action")),
                TableName = reader.IsDBNull(iTableName) ? null : reader.GetString(iTableName),
                RecordID = reader.IsDBNull(iRecordId) ? null : reader.GetInt32(iRecordId),
                Details = reader.IsDBNull(iDetails) ? null : reader.GetString(iDetails),
                LogDate = reader.GetDateTime(reader.GetOrdinal("LogDate"))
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
