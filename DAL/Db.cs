using System;
using System.Data;
using System.Globalization;
using System.Threading.Tasks;
using ClinicManagement.Helpers;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Result of a connection test (used by the Connection Settings form).
    /// </summary>
    public sealed class DbConnectionTestResult
    {
        public bool Success { get; init; }

        /// <summary>"OK" on success, otherwise the SQL Server error message.</summary>
        public string Message { get; init; } = string.Empty;

        /// <summary>Server version string (SELECT @@VERSION) on success.</summary>
        public string ServerVersion { get; init; } = string.Empty;
    }

    /// <summary>
    /// Central ADO.NET helper for the whole DAL.
    ///
    /// Rules:
    ///  - Only Microsoft.Data.SqlClient (no ORM).
    ///  - Every query is parameterized; this class never builds SQL text itself.
    ///  - All methods are asynchronous so the UI thread never blocks.
    ///  - Every method accepts SqlParameter[] (params) and copies nothing: the
    ///    parameters are released after execution, so callers may reuse them.
    /// </summary>
    public static class Db
    {
        /// <summary>Connection string configured at startup from appsettings.json.</summary>
        public static string ConnectionString { get; set; } = string.Empty;

        /// <summary>Default command timeout in seconds.</summary>
        public static int DefaultCommandTimeoutSeconds { get; set; } = 60;

        /// <summary>Sets the connection string (called once at startup).</summary>
        public static void Configure(string? connectionString)
        {
            ConnectionString = connectionString ?? string.Empty;
        }

        // ------------------------------------------------------------------
        //  Connection / command factory
        // ------------------------------------------------------------------
        /// <summary>Creates a new, closed connection using the configured connection string.</summary>
        internal static SqlConnection CreateConnection()
        {
            if (string.IsNullOrWhiteSpace(ConnectionString))
                throw new InvalidOperationException(
                    "The database connection string is not configured. Open the Connection Settings window first.");

            return new SqlConnection(ConnectionString);
        }

        private static SqlCommand CreateCommand(
            SqlConnection connection,
            string sql,
            SqlParameter[]? parameters,
            SqlTransaction? transaction,
            int commandTimeoutSeconds)
        {
            var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandType = CommandType.Text;
            command.CommandTimeout = commandTimeoutSeconds > 0 ? commandTimeoutSeconds : DefaultCommandTimeoutSeconds;
            command.Transaction = transaction;

            if (parameters != null)
            {
                foreach (SqlParameter parameter in parameters)
                {
                    if (parameter != null)
                        command.Parameters.Add(parameter);
                }
            }

            return command;
        }

        // ------------------------------------------------------------------
        //  ExecuteNonQuery
        // ------------------------------------------------------------------
        /// <summary>Executes INSERT / UPDATE / DELETE and returns the affected row count.</summary>
        public static async Task<int> ExecuteNonQueryAsync(string sql, params SqlParameter[] parameters)
        {
            return await ExecuteNonQueryAsync(sql, DefaultCommandTimeoutSeconds, parameters).ConfigureAwait(false);
        }

        /// <summary>Executes INSERT / UPDATE / DELETE with an explicit timeout.</summary>
        public static async Task<int> ExecuteNonQueryAsync(string sql, int commandTimeoutSeconds, params SqlParameter[] parameters)
        {
            using SqlConnection connection = CreateConnection();
            await connection.OpenAsync().ConfigureAwait(false);

            using SqlCommand command = CreateCommand(connection, sql, parameters, null, commandTimeoutSeconds);
            try
            {
                return await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
            finally
            {
                // Release the parameters so the caller can reuse them for another command.
                command.Parameters.Clear();
            }
        }

        // ------------------------------------------------------------------
        //  ExecuteScalar
        // ------------------------------------------------------------------
        /// <summary>Executes a query and returns the first column of the first row.</summary>
        public static async Task<object?> ExecuteScalarAsync(string sql, params SqlParameter[] parameters)
        {
            using SqlConnection connection = CreateConnection();
            await connection.OpenAsync().ConfigureAwait(false);

            using SqlCommand command = CreateCommand(connection, sql, parameters, null, DefaultCommandTimeoutSeconds);
            try
            {
                object? value = await command.ExecuteScalarAsync().ConfigureAwait(false);
                return value == DBNull.Value ? null : value;
            }
            finally
            {
                command.Parameters.Clear();
            }
        }

        /// <summary>
        /// Executes a query and converts the first value to <typeparamref name="T"/>.
        /// Returns default(T) when the query returns NULL.
        /// </summary>
        public static async Task<T?> ExecuteScalarAsync<T>(string sql, params SqlParameter[] parameters)
        {
            object? value = await ExecuteScalarAsync(sql, parameters).ConfigureAwait(false);
            return ConvertValue<T>(value);
        }

        // ------------------------------------------------------------------
        //  DataTable
        // ------------------------------------------------------------------
        /// <summary>
        /// Executes a SELECT and loads the result into a DataTable
        /// (used by the grids / DataAdapters).
        /// </summary>
        public static async Task<DataTable> GetDataTableAsync(string sql, params SqlParameter[] parameters)
        {
            return await GetDataTableAsync(sql, DefaultCommandTimeoutSeconds, parameters).ConfigureAwait(false);
        }

        /// <summary>Executes a SELECT with an explicit timeout and loads a DataTable.</summary>
        public static async Task<DataTable> GetDataTableAsync(string sql, int commandTimeoutSeconds, params SqlParameter[] parameters)
        {
            var table = new DataTable();

            using SqlConnection connection = CreateConnection();
            await connection.OpenAsync().ConfigureAwait(false);

            using SqlCommand command = CreateCommand(connection, sql, parameters, null, commandTimeoutSeconds);
            try
            {
                using SqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
                table.Load(reader);
            }
            finally
            {
                command.Parameters.Clear();
            }

            return table;
        }

        // ------------------------------------------------------------------
        //  DataReader
        // ------------------------------------------------------------------
        /// <summary>
        /// Executes a SELECT and returns an open SqlDataReader.
        /// The reader owns the connection (CommandBehavior.CloseConnection):
        /// the caller MUST dispose the reader (using statement).
        /// </summary>
        public static async Task<SqlDataReader> ExecuteReaderAsync(string sql, params SqlParameter[] parameters)
        {
            SqlConnection connection = CreateConnection();
            await connection.OpenAsync().ConfigureAwait(false);

            SqlCommand command = CreateCommand(connection, sql, parameters, null, DefaultCommandTimeoutSeconds);
            try
            {
                SqlDataReader reader = await command.ExecuteReaderAsync(CommandBehavior.CloseConnection).ConfigureAwait(false);

                // The command has already been executed, the parameter objects are free again.
                // The reader owns the connection (CommandBehavior.CloseConnection); the command
                // itself has no unmanaged resources left and is collected with the reader.
                command.Parameters.Clear();

                return reader;
            }
            catch
            {
                command.Parameters.Clear();
                command.Dispose();
                connection.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Executes a SELECT, maps every row with <paramref name="mapRow"/> and
        /// disposes the reader / connection automatically.
        /// </summary>
        public static async Task<T> ExecuteReaderAsync<T>(
            string sql,
            Func<SqlDataReader, Task<T>> mapRow,
            params SqlParameter[] parameters)
        {
            if (mapRow == null) throw new ArgumentNullException(nameof(mapRow));

            using SqlConnection connection = CreateConnection();
            await connection.OpenAsync().ConfigureAwait(false);

            using SqlCommand command = CreateCommand(connection, sql, parameters, null, DefaultCommandTimeoutSeconds);
            try
            {
                using SqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
                return await mapRow(reader).ConfigureAwait(false);
            }
            finally
            {
                command.Parameters.Clear();
            }
        }

        // ------------------------------------------------------------------
        //  Parameter helpers
        // ------------------------------------------------------------------
        /// <summary>Creates a parameter, converting null to DBNull.Value.</summary>
        public static SqlParameter Param(string name, object? value)
        {
            return new SqlParameter(name, value ?? DBNull.Value);
        }

        /// <summary>Creates a typed parameter, converting null to DBNull.Value.</summary>
        public static SqlParameter Param(string name, SqlDbType type, object? value)
        {
            return new SqlParameter(name, type) { Value = value ?? DBNull.Value };
        }

        /// <summary>
        /// Creates a parameter for a nullable integer (the SqlDbType is explicit so
        /// a NULL value still compares correctly with an INT column).
        /// </summary>
        public static SqlParameter ParamInt(string name, int? value)
        {
            return new SqlParameter(name, SqlDbType.Int) { Value = value.HasValue ? value.Value : DBNull.Value };
        }

        /// <summary>Creates a parameter for a nullable date.</summary>
        public static SqlParameter ParamDate(string name, DateTime? value)
        {
            return new SqlParameter(name, SqlDbType.DateTime2) { Value = value.HasValue ? value.Value : DBNull.Value };
        }

        // ------------------------------------------------------------------
        //  Transactions
        // ------------------------------------------------------------------
        /// <summary>
        /// Runs <paramref name="work"/> inside one transaction: commits on success,
        /// rolls back on any exception and rethrows it.
        /// </summary>
        public static async Task ExecuteInTransactionAsync(
            Func<DbTransactionScope, Task> work,
            IsolationLevel isolationLevel = IsolationLevel.ReadCommitted)
        {
            if (work == null) throw new ArgumentNullException(nameof(work));

            await using DbTransactionScope scope = await DbTransactionScope.BeginAsync(isolationLevel).ConfigureAwait(false);
            try
            {
                await work(scope).ConfigureAwait(false);
                await scope.CommitAsync().ConfigureAwait(false);
            }
            catch
            {
                await scope.RollbackAsync().ConfigureAwait(false);
                throw;
            }
        }

        // ------------------------------------------------------------------
        //  Connection test
        // ------------------------------------------------------------------
        /// <summary>
        /// Opens a connection with the given string and reads the server version.
        /// Never throws: the error message is returned in the result.
        /// </summary>
        public static async Task<DbConnectionTestResult> TestConnectionAsync(string? connectionString, int timeoutSeconds = 15)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                return new DbConnectionTestResult
                {
                    Success = false,
                    Message = "The connection string is empty."
                };
            }

            try
            {
                var builder = new SqlConnectionStringBuilder(connectionString)
                {
                    ConnectTimeout = timeoutSeconds > 0 ? timeoutSeconds : 15
                };

                await using var connection = new SqlConnection(builder.ConnectionString);
                await connection.OpenAsync().ConfigureAwait(false);

                await using var command = new SqlCommand("SELECT @@VERSION", connection);
                object? version = await command.ExecuteScalarAsync().ConfigureAwait(false);

                return new DbConnectionTestResult
                {
                    Success = true,
                    Message = "OK",
                    ServerVersion = Convert.ToString(version, CultureInfo.InvariantCulture) ?? string.Empty
                };
            }
            catch (Exception ex)
            {
                Logger.Error("Database connection test failed.", ex);
                return new DbConnectionTestResult
                {
                    Success = false,
                    Message = ex.Message
                };
            }
        }

        /// <summary>
        /// Synchronous wrapper for the connection test, used once at startup
        /// (before the message loop exists, so there is no deadlock risk).
        /// </summary>
        public static DbConnectionTestResult TestConnection(string? connectionString, int timeoutSeconds = 15)
        {
            return Task.Run(() => TestConnectionAsync(connectionString, timeoutSeconds)).GetAwaiter().GetResult();
        }

        // ------------------------------------------------------------------
        //  Value conversion
        // ------------------------------------------------------------------
        private static T? ConvertValue<T>(object? value)
        {
            if (value == null || value == DBNull.Value)
                return default;

            Type targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);

            if (targetType == typeof(string))
                return (T)(object)Convert.ToString(value, CultureInfo.InvariantCulture)!;

            if (targetType.IsEnum)
            {
                if (value is string enumText)
                    return (T)Enum.Parse(targetType, enumText, true);
                return (T)Enum.ToObject(targetType, value);
            }

            if (targetType == typeof(Guid))
                return (T)(object)Guid.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!);

            if (targetType == typeof(byte[]) && value is byte[] bytes)
                return (T)(object)bytes;

            return (T)Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
        }
    }
}
