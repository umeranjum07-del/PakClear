using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using PakClear.Database;
using PakClear.Models;

namespace PakClear.Services.Audit
{
    public class AuditLogFilter
    {
        public DateTime? DateFrom { get; set; }
        public DateTime? DateTo { get; set; }
        public string? GateId { get; set; }
        public string? FinalDecision { get; set; }
        public string? PassportNumber { get; set; }
        public string? OfficerBadgeId { get; set; }
    }

    public class AuditLogRecord
    {
        public GateAuditLog Log { get; set; } = new();
        public string PreviousHash { get; set; } = string.Empty;
    }

    /// <summary>
    /// Hash-chained audit service for GATE_AUDIT_LOGS.
    /// Append-only from the application (only INSERT and SELECT; never UPDATE or DELETE).
    /// </summary>
    public class AuditService
    {
        private readonly string _connectionString;
        private readonly bool _forceInMemory;
        private readonly SemaphoreSlim _appendLock = new(1, 1);

        private readonly List<AuditLogRecord> _memoryStore = new();
        private bool _memorySeeded;

        public AuditService(string? connectionString = null, bool forceInMemory = false)
        {
            _connectionString = string.IsNullOrWhiteSpace(connectionString)
                ? DatabaseConnection.ConnectionString
                : connectionString;
            _forceInMemory = forceInMemory;
        }

        public async Task<GateAuditLog> AppendAsync(GateAuditLog entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));

            await _appendLock.WaitAsync().ConfigureAwait(false);
            try
            {
                entry.Timestamp = AuditHasher.NormalizeToUtc(entry.Timestamp);

                if (!_forceInMemory)
                {
                    try
                    {
                        return await AppendToDatabaseAsync(entry).ConfigureAwait(false);
                    }
                    catch (SqlException ex)
                    {
                        Debug.WriteLine($"AuditService DB fallback triggered in AppendAsync: {ex.Message}");
                    }
                    catch (TimeoutException ex)
                    {
                        Debug.WriteLine($"AuditService DB timeout fallback in AppendAsync: {ex.Message}");
                    }
                }

                return AppendToMemory(entry);
            }
            finally
            {
                _appendLock.Release();
            }
        }

        public async Task<(bool Valid, int? FirstBrokenLogId)> VerifyChainAsync()
        {
            List<AuditLogRecord> records;

            if (!_forceInMemory)
            {
                try
                {
                    records = await LoadAllFromDatabaseAsync().ConfigureAwait(false);
                    return VerifyRecords(records);
                }
                catch (SqlException ex)
                {
                    Debug.WriteLine($"AuditService DB fallback triggered in VerifyChainAsync: {ex.Message}");
                }
                catch (TimeoutException ex)
                {
                    Debug.WriteLine($"AuditService DB timeout fallback in VerifyChainAsync: {ex.Message}");
                }
            }

            await _appendLock.WaitAsync().ConfigureAwait(false);
            try
            {
                EnsureMemorySeeded();
                records = new List<AuditLogRecord>(_memoryStore);
            }
            finally
            {
                _appendLock.Release();
            }

            return VerifyRecords(records);
        }

        public async Task<int> GetTotalCountAsync()
        {
            if (!_forceInMemory)
            {
                try
                {
                    using var conn = new SqlConnection(_connectionString);
                    await conn.OpenAsync().ConfigureAwait(false);
                    using var cmd = new SqlCommand("SELECT COUNT(*) FROM dbo.GATE_AUDIT_LOGS;", conn);
                    object? result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
                    return Convert.ToInt32(result);
                }
                catch (SqlException ex)
                {
                    Debug.WriteLine($"AuditService DB fallback triggered in GetTotalCountAsync: {ex.Message}");
                }
                catch (TimeoutException ex)
                {
                    Debug.WriteLine($"AuditService DB timeout fallback in GetTotalCountAsync: {ex.Message}");
                }
            }

            await _appendLock.WaitAsync().ConfigureAwait(false);
            try
            {
                EnsureMemorySeeded();
                return _memoryStore.Count;
            }
            finally
            {
                _appendLock.Release();
            }
        }

        /// <summary>
        /// Reads all audit log rows (oldest first) for Statistics aggregation.
        /// </summary>
        public async Task<List<GateAuditLog>> GetAllLogsForStatsAsync()
        {
            if (!_forceInMemory)
            {
                try
                {
                    var records = await LoadAllFromDatabaseAsync().ConfigureAwait(false);
                    var logs = new List<GateAuditLog>(records.Count);
                    foreach (var rec in records)
                    {
                        logs.Add(rec.Log);
                    }
                    return logs;
                }
                catch (SqlException ex)
                {
                    Debug.WriteLine($"AuditService DB fallback triggered in GetAllLogsForStatsAsync: {ex.Message}");
                }
                catch (TimeoutException ex)
                {
                    Debug.WriteLine($"AuditService DB timeout fallback in GetAllLogsForStatsAsync: {ex.Message}");
                }
            }

            await _appendLock.WaitAsync().ConfigureAwait(false);
            try
            {
                EnsureMemorySeeded();
                var logs = new List<GateAuditLog>(_memoryStore.Count);
                foreach (var rec in _memoryStore)
                {
                    logs.Add(rec.Log);
                }
                return logs;
            }
            finally
            {
                _appendLock.Release();
            }
        }

        public async Task<List<AuditLogRecord>> QueryLogsAsync(AuditLogFilter? filter = null, int top = 500)
        {
            if (!_forceInMemory)
            {
                try
                {
                    return await QueryDatabaseAsync(filter, top).ConfigureAwait(false);
                }
                catch (SqlException ex)
                {
                    Debug.WriteLine($"AuditService DB fallback triggered in QueryLogsAsync: {ex.Message}");
                }
                catch (TimeoutException ex)
                {
                    Debug.WriteLine($"AuditService DB timeout fallback in QueryLogsAsync: {ex.Message}");
                }
            }

            await _appendLock.WaitAsync().ConfigureAwait(false);
            try
            {
                EnsureMemorySeeded();
                return QueryMemory(filter, top);
            }
            finally
            {
                _appendLock.Release();
            }
        }

        public async Task<List<GateAuditLog>> GetLogsAsync(int top = 100)
        {
            var records = await QueryLogsAsync(null, top).ConfigureAwait(false);
            var list = new List<GateAuditLog>(records.Count);
            foreach (var rec in records)
            {
                list.Add(rec.Log);
            }
            return list;
        }

        private async Task<List<AuditLogRecord>> QueryDatabaseAsync(AuditLogFilter? filter, int top)
        {
            var records = new List<AuditLogRecord>();
            using var conn = new SqlConnection(_connectionString);
            await conn.OpenAsync().ConfigureAwait(false);

            var sql = new StringBuilder(@"
                SELECT TOP (@Top)
                    LogID, LogTimestamp, GateID, PassportNumber, PassengerName, FlightNumber,
                    BiometricCosineScore, EclWatchlistStatus, ManifestStatus, FinalDecision,
                    OfficerBadgeID, OfficerNotes, PreviousHash, Sha256VerificationHash
                FROM dbo.GATE_AUDIT_LOGS
                WHERE 1 = 1");

            using var cmd = new SqlCommand();
            cmd.Connection = conn;
            cmd.Parameters.Add(new SqlParameter("@Top", SqlDbType.Int) { Value = top });

            if (filter != null)
            {
                if (filter.DateFrom.HasValue)
                {
                    sql.Append(" AND LogTimestamp >= @DateFrom");
                    cmd.Parameters.Add(new SqlParameter("@DateFrom", SqlDbType.DateTime2)
                    {
                        Value = filter.DateFrom.Value.Date
                    });
                }

                if (filter.DateTo.HasValue)
                {
                    sql.Append(" AND LogTimestamp < @DateToExclusive");
                    cmd.Parameters.Add(new SqlParameter("@DateToExclusive", SqlDbType.DateTime2)
                    {
                        Value = filter.DateTo.Value.Date.AddDays(1)
                    });
                }

                if (!string.IsNullOrWhiteSpace(filter.GateId) &&
                    !string.Equals(filter.GateId, "All Gates", StringComparison.OrdinalIgnoreCase))
                {
                    sql.Append(" AND GateID = @GateID");
                    cmd.Parameters.Add(new SqlParameter("@GateID", SqlDbType.NVarChar, 50)
                    {
                        Value = filter.GateId.Trim()
                    });
                }

                if (!string.IsNullOrWhiteSpace(filter.FinalDecision) &&
                    !string.Equals(filter.FinalDecision, "All Decisions", StringComparison.OrdinalIgnoreCase))
                {
                    sql.Append(" AND FinalDecision = @FinalDecision");
                    cmd.Parameters.Add(new SqlParameter("@FinalDecision", SqlDbType.NVarChar, 50)
                    {
                        Value = filter.FinalDecision.Trim()
                    });
                }

                if (!string.IsNullOrWhiteSpace(filter.PassportNumber))
                {
                    sql.Append(" AND PassportNumber LIKE @PassportPattern");
                    cmd.Parameters.Add(new SqlParameter("@PassportPattern", SqlDbType.NVarChar, 40)
                    {
                        Value = $"%{EscapeLike(filter.PassportNumber.Trim())}%"
                    });
                }

                if (!string.IsNullOrWhiteSpace(filter.OfficerBadgeId))
                {
                    sql.Append(" AND OfficerBadgeID LIKE @BadgePattern");
                    cmd.Parameters.Add(new SqlParameter("@BadgePattern", SqlDbType.NVarChar, 70)
                    {
                        Value = $"%{EscapeLike(filter.OfficerBadgeId.Trim())}%"
                    });
                }
            }

            sql.Append(" ORDER BY LogID DESC;");
            cmd.CommandText = sql.ToString();

            using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            int prevHashOrd = reader.GetOrdinal("PreviousHash");
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                records.Add(new AuditLogRecord
                {
                    Log = ReadGateAuditLog(reader),
                    PreviousHash = reader.IsDBNull(prevHashOrd) ? string.Empty : reader.GetString(prevHashOrd)
                });
            }

            return records;
        }

        private List<AuditLogRecord> QueryMemory(AuditLogFilter? filter, int top)
        {
            var result = new List<AuditLogRecord>();

            for (int i = _memoryStore.Count - 1; i >= 0 && result.Count < top; i--)
            {
                AuditLogRecord rec = _memoryStore[i];
                GateAuditLog log = rec.Log;

                if (filter != null)
                {
                    if (filter.DateFrom.HasValue && log.Timestamp.Date < filter.DateFrom.Value.Date)
                        continue;

                    if (filter.DateTo.HasValue && log.Timestamp.Date > filter.DateTo.Value.Date)
                        continue;

                    if (!string.IsNullOrWhiteSpace(filter.GateId) &&
                        !string.Equals(filter.GateId, "All Gates", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(log.GateId, filter.GateId.Trim(), StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!string.IsNullOrWhiteSpace(filter.FinalDecision) &&
                        !string.Equals(filter.FinalDecision, "All Decisions", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(log.FinalDecision, filter.FinalDecision.Trim(), StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!string.IsNullOrWhiteSpace(filter.PassportNumber) &&
                        !log.PassportNumber.Contains(filter.PassportNumber.Trim(), StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!string.IsNullOrWhiteSpace(filter.OfficerBadgeId) &&
                        !(log.OfficerBadgeID ?? string.Empty).Contains(filter.OfficerBadgeId.Trim(), StringComparison.OrdinalIgnoreCase))
                        continue;
                }

                result.Add(rec);
            }

            return result;
        }

        private static string EscapeLike(string value)
        {
            return value
                .Replace("[", "[[]")
                .Replace("%", "[%]")
                .Replace("_", "[_]");
        }

        private async Task<GateAuditLog> AppendToDatabaseAsync(GateAuditLog entry)
        {
            using var conn = new SqlConnection(_connectionString);
            await conn.OpenAsync().ConfigureAwait(false);

            using var tx = (SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable).ConfigureAwait(false);
            try
            {
                const string getLastHashSql = @"
                    SELECT TOP 1 Sha256VerificationHash
                    FROM dbo.GATE_AUDIT_LOGS WITH (UPDLOCK, HOLDLOCK)
                    ORDER BY LogID DESC;";

                string previousHash = AuditHasher.GenesisHash;
                using (var lastCmd = new SqlCommand(getLastHashSql, conn, tx))
                {
                    object? lastHashObj = await lastCmd.ExecuteScalarAsync().ConfigureAwait(false);
                    if (lastHashObj is string lastHash && !string.IsNullOrWhiteSpace(lastHash))
                    {
                        previousHash = lastHash;
                    }
                }

                entry.Sha256Hash = AuditHasher.ComputeHash(previousHash, entry);

                const string insertSql = @"
                    INSERT INTO dbo.GATE_AUDIT_LOGS (
                        LogTimestamp, GateID, PassportNumber, PassengerName, FlightNumber,
                        BiometricCosineScore, EclWatchlistStatus, ManifestStatus, FinalDecision,
                        OfficerBadgeID, OfficerNotes, PreviousHash, Sha256VerificationHash
                    )
                    OUTPUT INSERTED.LogID
                    VALUES (
                        @LogTimestamp, @GateID, @PassportNumber, @PassengerName, @FlightNumber,
                        @BiometricCosineScore, @EclWatchlistStatus, @ManifestStatus, @FinalDecision,
                        @OfficerBadgeID, @OfficerNotes, @PreviousHash, @Sha256VerificationHash
                    );";

                using var insertCmd = new SqlCommand(insertSql, conn, tx);
                insertCmd.Parameters.Add(new SqlParameter("@LogTimestamp", SqlDbType.DateTime2) { Value = entry.Timestamp });
                insertCmd.Parameters.Add(new SqlParameter("@GateID", SqlDbType.NVarChar, 50) { Value = entry.GateId ?? string.Empty });
                insertCmd.Parameters.Add(new SqlParameter("@PassportNumber", SqlDbType.NVarChar, 20) { Value = entry.PassportNumber ?? string.Empty });
                insertCmd.Parameters.Add(new SqlParameter("@PassengerName", SqlDbType.NVarChar, 150) { Value = entry.PassengerName ?? string.Empty });
                insertCmd.Parameters.Add(new SqlParameter("@FlightNumber", SqlDbType.NVarChar, 20) { Value = entry.FlightNumber ?? string.Empty });
                insertCmd.Parameters.Add(new SqlParameter("@BiometricCosineScore", SqlDbType.Float) { Value = entry.BiometricCosineScore });
                insertCmd.Parameters.Add(new SqlParameter("@EclWatchlistStatus", SqlDbType.NVarChar, 50) { Value = entry.EclStatus ?? string.Empty });
                insertCmd.Parameters.Add(new SqlParameter("@ManifestStatus", SqlDbType.NVarChar, 50) { Value = entry.ManifestStatus ?? string.Empty });
                insertCmd.Parameters.Add(new SqlParameter("@FinalDecision", SqlDbType.NVarChar, 50) { Value = entry.FinalDecision ?? string.Empty });
                insertCmd.Parameters.Add(new SqlParameter("@OfficerBadgeID", SqlDbType.NVarChar, 50)
                {
                    Value = (object?)entry.OfficerBadgeID ?? DBNull.Value
                });
                insertCmd.Parameters.Add(new SqlParameter("@OfficerNotes", SqlDbType.NVarChar, 500)
                {
                    Value = (object?)entry.OfficerNotes ?? DBNull.Value
                });
                insertCmd.Parameters.Add(new SqlParameter("@PreviousHash", SqlDbType.NVarChar, 64) { Value = previousHash });
                insertCmd.Parameters.Add(new SqlParameter("@Sha256VerificationHash", SqlDbType.NVarChar, 64) { Value = entry.Sha256Hash });

                object? newId = await insertCmd.ExecuteScalarAsync().ConfigureAwait(false);
                entry.LogId = Convert.ToInt32(newId);

                await tx.CommitAsync().ConfigureAwait(false);
                return entry;
            }
            catch
            {
                await tx.RollbackAsync().ConfigureAwait(false);
                throw;
            }
        }

        private async Task<List<AuditLogRecord>> LoadAllFromDatabaseAsync()
        {
            var records = new List<AuditLogRecord>();
            using var conn = new SqlConnection(_connectionString);
            await conn.OpenAsync().ConfigureAwait(false);

            const string sql = @"
                SELECT
                    LogID, LogTimestamp, GateID, PassportNumber, PassengerName, FlightNumber,
                    BiometricCosineScore, EclWatchlistStatus, ManifestStatus, FinalDecision,
                    OfficerBadgeID, OfficerNotes, PreviousHash, Sha256VerificationHash
                FROM dbo.GATE_AUDIT_LOGS
                ORDER BY LogID ASC;";

            using var cmd = new SqlCommand(sql, conn);
            using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);

            int prevHashOrd = reader.GetOrdinal("PreviousHash");
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                records.Add(new AuditLogRecord
                {
                    Log = ReadGateAuditLog(reader),
                    PreviousHash = reader.IsDBNull(prevHashOrd) ? string.Empty : reader.GetString(prevHashOrd)
                });
            }

            return records;
        }

        private static GateAuditLog ReadGateAuditLog(SqlDataReader reader)
        {
            DateTime rawTimestamp = reader.GetDateTime(reader.GetOrdinal("LogTimestamp"));
            DateTime utcTimestamp = DateTime.SpecifyKind(rawTimestamp, DateTimeKind.Utc);

            int badgeOrd = reader.GetOrdinal("OfficerBadgeID");
            int notesOrd = reader.GetOrdinal("OfficerNotes");

            return new GateAuditLog
            {
                LogId = reader.GetInt32(reader.GetOrdinal("LogID")),
                Timestamp = utcTimestamp,
                GateId = reader.GetString(reader.GetOrdinal("GateID")),
                PassportNumber = reader.GetString(reader.GetOrdinal("PassportNumber")),
                PassengerName = reader.GetString(reader.GetOrdinal("PassengerName")),
                FlightNumber = reader.GetString(reader.GetOrdinal("FlightNumber")),
                BiometricCosineScore = Convert.ToDouble(reader["BiometricCosineScore"]),
                EclStatus = reader.GetString(reader.GetOrdinal("EclWatchlistStatus")),
                ManifestStatus = reader.GetString(reader.GetOrdinal("ManifestStatus")),
                FinalDecision = reader.GetString(reader.GetOrdinal("FinalDecision")),
                OfficerBadgeID = reader.IsDBNull(badgeOrd) ? null : reader.GetString(badgeOrd),
                OfficerNotes = reader.IsDBNull(notesOrd) ? null : reader.GetString(notesOrd),
                Sha256Hash = reader.GetString(reader.GetOrdinal("Sha256VerificationHash"))
            };
        }

        private static (bool Valid, int? FirstBrokenLogId) VerifyRecords(List<AuditLogRecord> records)
        {
            string expectedPreviousHash = AuditHasher.GenesisHash;
            bool chainStarted = false;

            foreach (var record in records)
            {
                if (!chainStarted && string.IsNullOrEmpty(record.PreviousHash))
                {
                    continue;
                }

                chainStarted = true;

                if (!string.Equals(record.PreviousHash, expectedPreviousHash, StringComparison.Ordinal))
                {
                    return (false, record.Log.LogId);
                }

                string expectedHash = AuditHasher.ComputeHash(expectedPreviousHash, record.Log);
                if (!string.Equals(record.Log.Sha256Hash, expectedHash, StringComparison.Ordinal))
                {
                    return (false, record.Log.LogId);
                }

                expectedPreviousHash = record.Log.Sha256Hash;
            }

            return (true, null);
        }

        private GateAuditLog AppendToMemory(GateAuditLog entry)
        {
            EnsureMemorySeeded();

            string previousHash = _memoryStore.Count == 0
                ? AuditHasher.GenesisHash
                : _memoryStore[^1].Log.Sha256Hash;

            entry.LogId = _memoryStore.Count == 0 ? 1 : _memoryStore[^1].Log.LogId + 1;
            entry.Timestamp = AuditHasher.NormalizeToUtc(entry.Timestamp);
            entry.Sha256Hash = AuditHasher.ComputeHash(previousHash, entry);

            _memoryStore.Add(new AuditLogRecord
            {
                Log = entry,
                PreviousHash = previousHash
            });

            return entry;
        }

        private void EnsureMemorySeeded()
        {
            if (_memorySeeded) return;
            _memorySeeded = true;

            var seed1 = new GateAuditLog
            {
                Timestamp = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc),
                GateId = "Gate A1",
                PassportNumber = "PK2048593",
                PassengerName = "Umer Anjum Khan",
                FlightNumber = "PK 785",
                BiometricCosineScore = 0.94,
                EclStatus = "CLEAR",
                ManifestStatus = "CONFIRMED",
                FinalDecision = "AUTO_CLEARED",
                OfficerBadgeID = null,
                OfficerNotes = "Automated biometric match verified"
            };

            var seed2 = new GateAuditLog
            {
                Timestamp = new DateTime(2026, 1, 1, 8, 5, 0, DateTimeKind.Utc),
                GateId = "Gate A2",
                PassportNumber = "PK3948201",
                PassengerName = "Khizra Liaqat",
                FlightNumber = "EK 601",
                BiometricCosineScore = 0.91,
                EclStatus = "CLEAR",
                ManifestStatus = "CONFIRMED",
                FinalDecision = "AUTO_CLEARED",
                OfficerBadgeID = null,
                OfficerNotes = "Automated biometric match verified"
            };

            var seed3 = new GateAuditLog
            {
                Timestamp = new DateTime(2026, 1, 1, 8, 10, 0, DateTimeKind.Utc),
                GateId = "Gate A3",
                PassportNumber = "PK9918234",
                PassengerName = "Tariq Mehmood",
                FlightNumber = "PK 785",
                BiometricCosineScore = 0.88,
                EclStatus = "ECL_MATCH_FLAGGED",
                ManifestStatus = "CONFIRMED",
                FinalDecision = "ECL_INTERCEPT_DETAIN",
                OfficerBadgeID = "FIA-7841",
                OfficerNotes = "ECL intercept confirmed by Officer Ahmed Raza. Escort dispatched."
            };

            AppendToMemory(seed1);
            AppendToMemory(seed2);
            AppendToMemory(seed3);
        }
    }
}