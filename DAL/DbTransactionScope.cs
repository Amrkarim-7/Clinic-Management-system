using System;
using System.Data;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// A unit of work on ONE SqlConnection with an active SqlTransaction.
    ///
    /// Usage:
    ///     await using DbTransactionScope scope = await DbTransactionScope.BeginAsync();
    ///     await scope.ExecuteNonQueryAsync(sql1, parameters1);
    ///     await scope.ExecuteNonQueryAsync(sql2, parameters2);
    ///     await scope.CommitAsync();
    ///
    /// When the scope is disposed without a commit, the transaction is rolled back.
    /// </summary>
    public sealed class DbTransactionScope : IAsyncDisposable
    {
        private readonly SqlConnection _connection;
        private readonly SqlTransaction _transaction;
        private bool _completed;

        internal DbTransactionScope(SqlConnection connection, SqlTransaction transaction)
        {
            _connection = connection ?? throw new ArgumentNullException(nameof(connection));
            _transaction = transaction ?? throw new ArgumentNullException(nameof(transaction));
        }

        /// <summary>Connection that owns the transaction.</summary>
        public SqlConnection Connection => _connection;

        /// <summary>The active transaction.</summary>
        public SqlTransaction Transaction => _transaction;

        /// <summary>True after Commit or Rollback.</summary>
        public bool IsCompleted => _completed;

        /// <summary>Opens a connection and starts a transaction.</summary>
        public static async Task<DbTransactionScope> BeginAsync(
            IsolationLevel isolationLevel = IsolationLevel.ReadCommitted)
        {
            SqlConnection connection = Db.CreateConnection();
            try
            {
                await connection.OpenAsync().ConfigureAwait(false);
                SqlTransaction transaction =
                    (SqlTransaction)await connection.BeginTransactionAsync(isolationLevel).ConfigureAwait(false);

                return new DbTransactionScope(connection, transaction);
            }
            catch
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        private SqlCommand CreateCommand(string sql, SqlParameter[]? parameters)
        {
            var command = _connection.CreateCommand();
            command.CommandText = sql;
            command.CommandType = CommandType.Text;
            command.CommandTimeout = Db.DefaultCommandTimeoutSeconds;
            command.Transaction = _transaction;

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

        /// <summary>Executes INSERT / UPDATE / DELETE inside the transaction.</summary>
        public async Task<int> ExecuteNonQueryAsync(string sql, params SqlParameter[] parameters)
        {
            using SqlCommand command = CreateCommand(sql, parameters);
            try
            {
                return await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
            finally
            {
                command.Parameters.Clear();
            }
        }

        /// <summary>Executes a scalar query inside the transaction.</summary>
        public async Task<object?> ExecuteScalarAsync(string sql, params SqlParameter[] parameters)
        {
            using SqlCommand command = CreateCommand(sql, parameters);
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

        /// <summary>Loads a DataTable inside the transaction.</summary>
        public async Task<DataTable> GetDataTableAsync(string sql, params SqlParameter[] parameters)
        {
            var table = new DataTable();
            using SqlCommand command = CreateCommand(sql, parameters);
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

        /// <summary>
        /// Executes a SELECT inside the transaction and returns the reader.
        /// The caller must dispose the reader before the scope is disposed.
        /// </summary>
        public async Task<SqlDataReader> ExecuteReaderAsync(string sql, params SqlParameter[] parameters)
        {
            SqlCommand command = CreateCommand(sql, parameters);
            try
            {
                SqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
                command.Parameters.Clear();
                return reader;
            }
            catch
            {
                command.Parameters.Clear();
                command.Dispose();
                throw;
            }
        }

        /// <summary>Commits the transaction (no-op when already completed).</summary>
        public async Task CommitAsync()
        {
            if (_completed) return;

            await _transaction.CommitAsync().ConfigureAwait(false);
            _completed = true;
        }

        /// <summary>Rolls the transaction back (no-op when already completed).</summary>
        public async Task RollbackAsync()
        {
            if (_completed) return;

            try
            {
                await _transaction.RollbackAsync().ConfigureAwait(false);
            }
            catch
            {
                // A broken connection makes the rollback fail; the server rolls back anyway.
            }
            finally
            {
                _completed = true;
            }
        }

        /// <summary>Rolls back (when not committed) and releases the connection.</summary>
        public async ValueTask DisposeAsync()
        {
            if (!_completed)
            {
                try
                {
                    await _transaction.RollbackAsync().ConfigureAwait(false);
                }
                catch
                {
                    // ignored
                }
                _completed = true;
            }

            await _transaction.DisposeAsync().ConfigureAwait(false);
            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
