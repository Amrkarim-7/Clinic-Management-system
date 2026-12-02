using System;
using System.Data;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ClinicManagement.Helpers;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for BACKUP DATABASE / RESTORE DATABASE.
    ///
    /// Security notes:
    ///  - the file path is always a parameter (@Path), never concatenated,
    ///  - the database name is a parameter for BACKUP / RESTORE, and it comes from
    ///    appsettings.json (never from a text box). The two ALTER DATABASE
    ///    statements cannot take a parameter for an identifier, so the name is
    ///    validated against a strict identifier pattern before it is used,
    ///  - the restore connects to "master" with the same credentials and drops the
    ///    pooled connections, so SQL Server really gets exclusive access,
    ///  - BACKUP / RESTORE use a long timeout (1 hour) because a clinic database
    ///    with stored patient files can be large.
    /// </summary>
    public static class BackupDAL
    {
        /// <summary>Timeout of a backup / restore operation (seconds).</summary>
        private const int OperationTimeoutSeconds = 3600;

        /// <summary>Timeout of the small ALTER DATABASE statements (seconds).</summary>
        private const int AlterTimeoutSeconds = 60;

        /// <summary>Only plain identifiers are accepted as a database name.</summary>
        private static readonly Regex SafeIdentifier =
            new Regex("^[A-Za-z_][A-Za-z0-9_]{0,127}$", RegexOptions.Compiled);

        /// <summary>
        /// Creates a full backup of the database in <paramref name="filePath"/>.
        /// The file is overwritten (FORMAT / INIT) and verified (CHECKSUM).
        /// </summary>
        public static async Task BackupAsync(string databaseName, string filePath)
        {
            ValidateIdentifier(databaseName);

            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("The backup file path is empty.", nameof(filePath));

            const string sql = @"
BACKUP DATABASE @Database
TO DISK = @Path
WITH FORMAT, INIT, CHECKSUM, STATS = 10;";

            await Db.ExecuteNonQueryAsync(
                sql,
                OperationTimeoutSeconds,
                Db.Param("@Database", SqlDbType.NVarChar, databaseName),
                Db.Param("@Path", SqlDbType.NVarChar, filePath)).ConfigureAwait(false);
        }

        /// <summary>
        /// Restores the database from <paramref name="filePath"/>, replacing the
        /// current data (WITH REPLACE). The database is switched to SINGLE_USER
        /// while the restore runs and back to MULTI_USER afterwards.
        /// </summary>
        public static async Task RestoreAsync(string databaseName, string filePath)
        {
            ValidateIdentifier(databaseName);

            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("The backup file path is empty.", nameof(filePath));

            // Close the pooled connections of the application, otherwise SQL Server
            // cannot take the database to SINGLE_USER for the restore.
            SqlConnection.ClearAllPools();

            var builder = new SqlConnectionStringBuilder(Db.ConnectionString)
            {
                InitialCatalog = "master"
            };

            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync().ConfigureAwait(false);

            // ALTER DATABASE does not accept a parameter for the database name: the
            // identifier was validated above (letters, digits and underscore only).
            string quotedDatabase = QuoteIdentifier(databaseName);

            await ExecuteAsync(
                connection,
                "ALTER DATABASE " + quotedDatabase + " SET SINGLE_USER WITH ROLLBACK IMMEDIATE;",
                AlterTimeoutSeconds).ConfigureAwait(false);

            try
            {
                const string restoreSql = @"
RESTORE DATABASE @Database
FROM DISK = @Path
WITH REPLACE, RECOVERY;";

                await ExecuteAsync(
                    connection,
                    restoreSql,
                    OperationTimeoutSeconds,
                    Db.Param("@Database", SqlDbType.NVarChar, databaseName),
                    Db.Param("@Path", SqlDbType.NVarChar, filePath)).ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    await ExecuteAsync(
                        connection,
                        "ALTER DATABASE " + quotedDatabase + " SET MULTI_USER;",
                        AlterTimeoutSeconds).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Logger.Warn("Could not switch database '" + databaseName + "' back to MULTI_USER: " + ex.Message);
                }
            }

            // The restored database replaced the files, so any pooled handle is stale.
            SqlConnection.ClearAllPools();
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        private static async Task ExecuteAsync(
            SqlConnection connection,
            string sql,
            int timeoutSeconds,
            params SqlParameter[] parameters)
        {
            await using SqlCommand command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandType = CommandType.Text;
            command.CommandTimeout = timeoutSeconds;

            foreach (SqlParameter parameter in parameters)
                command.Parameters.Add(parameter);

            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        /// <summary>Refuses anything that is not a plain SQL identifier.</summary>
        private static void ValidateIdentifier(string databaseName)
        {
            if (string.IsNullOrWhiteSpace(databaseName) || !SafeIdentifier.IsMatch(databaseName))
                throw new ArgumentException(
                    "The database name contains unsupported characters: '" + databaseName + "'.",
                    nameof(databaseName));
        }

        /// <summary>Brackets an already validated identifier.</summary>
        private static string QuoteIdentifier(string identifier)
        {
            return "[" + identifier.Replace("]", "]]") + "]";
        }
    }
}
