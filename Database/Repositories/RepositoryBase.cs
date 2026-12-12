using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace PakClear.Database.Repositories
{
    /// <summary>
    /// Generic parameterised SQL repository base class for PakClear modules (PRD Section 9 D-2).
    /// Provides async CRUD contract, parameterised command helpers, transaction support,
    /// and graceful offline detection for in-memory fallback.
    /// </summary>
    public abstract class Repository<T> where T : class
    {
        public abstract Task<List<T>> GetAllAsync(CancellationToken cancellationToken = default);
        public abstract Task<T?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
        public abstract Task<T> InsertAsync(T entity, CancellationToken cancellationToken = default);
        public abstract Task<bool> UpdateAsync(T entity, CancellationToken cancellationToken = default);
        public abstract Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);

        protected async Task<bool> IsDatabaseOnlineAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                using var conn = await DatabaseConnection.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                return conn.State == ConnectionState.Open;
            }
            catch
            {
                return false;
            }
        }

        protected static SqlCommand CreateParameterizedCommand(
            string sqlOrProcName,
            SqlConnection connection,
            CommandType commandType = CommandType.Text,
            SqlTransaction? transaction = null,
            params (string Name, object? Value)[] parameters)
        {
            var cmd = new SqlCommand(sqlOrProcName, connection, transaction)
            {
                CommandType = commandType
            };

            foreach (var (name, value) in parameters)
            {
                cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }

            return cmd;
        }

        protected static Task ExecuteTransactionAsync(
            Func<SqlConnection, SqlTransaction, Task> action,
            CancellationToken cancellationToken = default)
        {
            return DatabaseConnection.ExecuteInTransactionAsync(action, cancellationToken);
        }
    }
}
