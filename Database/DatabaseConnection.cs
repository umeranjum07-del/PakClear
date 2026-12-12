using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using PakClear.Models;

namespace PakClear.Database
{
    public class DatabaseConnection
    {
        private const string DefaultLocalDbConnectionString =
            "Server=(localdb)\\MSSQLLocalDB;Database=PakClearDB;Integrated Security=True;TrustServerCertificate=True;Connection Timeout=3;";

        private static string _connectionString = LoadConnectionStringFromConfig();

        public static string ConnectionString
        {
            get => _connectionString;
            set => _connectionString = string.IsNullOrWhiteSpace(value) ? DefaultLocalDbConnectionString : value;
        }

        private static string LoadConnectionStringFromConfig()
        {
            try
            {
                string? configPath = FindConfigFile("appsettings.json");
                if (configPath != null)
                {
                    string json = File.ReadAllText(configPath);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("ConnectionStrings", out var csSection) &&
                        csSection.TryGetProperty("PakClearDB", out var dbValue))
                    {
                        string? configured = dbValue.GetString();
                        if (!string.IsNullOrWhiteSpace(configured))
                            return configured;
                    }
                }
            }
            catch
            {
                // Keep default LocalDB connection string if config is unreadable
            }
            return DefaultLocalDbConnectionString;
        }

        private static string? FindConfigFile(string fileName)
        {
            var roots = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (var root in roots)
            {
                var dir = new DirectoryInfo(root);
                for (int i = 0; i < 5 && dir != null; i++, dir = dir.Parent)
                {
                    string candidate = Path.Combine(dir.FullName, fileName);
                    if (File.Exists(candidate))
                        return candidate;
                }
            }
            return null;
        }

        public static async Task<SqlConnection> CreateConnectionAsync(CancellationToken cancellationToken = default)
        {
            var conn = new SqlConnection(ConnectionString);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            return conn;
        }

        public static async Task ExecuteInTransactionAsync(Func<SqlConnection, SqlTransaction, Task> work, CancellationToken cancellationToken = default)
        {
            using var conn = await CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
            using var tx = conn.BeginTransaction();
            try
            {
                await work(conn, tx).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>
        /// Ensures PakClearDB and its schema exist on LocalDB if SQL Server is reachable.
        /// Returns false gracefully when LocalDB is offline so the in-memory fallback runs cleanly.
        /// </summary>
        public static async Task<bool> EnsureCreatedAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                if (await TestConnectionAsync().ConfigureAwait(false))
                {
                    using var conn = await CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                    using var checkCmd = new SqlCommand("SELECT COUNT(*) FROM sys.tables WHERE name = 'FLIGHT_MANIFEST'", conn);
                    int tableCount = Convert.ToInt32(await checkCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
                    if (tableCount > 0)
                        return true;
                }

                string? sqlPath = FindConfigFile(Path.Combine("Database", "PakClearDB.sql")) ?? FindConfigFile("PakClearDB.sql");
                if (sqlPath == null)
                    return false;

                var builder = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };
                using var masterConn = new SqlConnection(builder.ConnectionString);
                await masterConn.OpenAsync(cancellationToken).ConfigureAwait(false);

                string script = await File.ReadAllTextAsync(sqlPath, cancellationToken).ConfigureAwait(false);
                string[] batches = script.Split(new[] { "\r\nGO", "\nGO", "\r\nGO\r\n", "\nGO\n" }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var batch in batches)
                {
                    string trimmed = batch.Trim();
                    if (string.IsNullOrWhiteSpace(trimmed)) continue;
                    using var cmd = new SqlCommand(trimmed, masterConn);
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static async Task<bool> TestConnectionAsync()
        {
            try
            {
                using var conn = new SqlConnection(ConnectionString);
                await conn.OpenAsync().ConfigureAwait(false);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static async Task<List<EclWatchlistEntry>> GetAllEclEntriesAsync()
        {
            var list = new List<EclWatchlistEntry>();
            try
            {
                using var conn = new SqlConnection(ConnectionString);
                await conn.OpenAsync();
                using var cmd = new SqlCommand("SELECT * FROM dbo.ECL_WATCHLIST WHERE IsActive = 1", conn);
                using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    list.Add(new EclWatchlistEntry
                    {
                        WatchlistID = reader.GetInt32(reader.GetOrdinal("WatchlistID")),
                        PassportNumber = reader.GetString(reader.GetOrdinal("PassportNumber")),
                        CNIC = reader.IsDBNull(reader.GetOrdinal("CNIC")) ? null : reader.GetString(reader.GetOrdinal("CNIC")),
                        FullName = reader.GetString(reader.GetOrdinal("FullName")),
                        OffenseCategory = reader.GetString(reader.GetOrdinal("OffenseCategory")),
                        IssuingAgency = reader.GetString(reader.GetOrdinal("IssuingAgency")),
                        FirReference = reader.GetString(reader.GetOrdinal("FirReference")),
                        RestrictionLevel = reader.GetString(reader.GetOrdinal("RestrictionLevel")),
                        ReasonNotes = reader.IsDBNull(reader.GetOrdinal("ReasonNotes")) ? null : reader.GetString(reader.GetOrdinal("ReasonNotes")),
                        AddedDate = reader.GetDateTime(reader.GetOrdinal("AddedDate")),
                        IsActive = reader.GetBoolean(reader.GetOrdinal("IsActive"))
                    });
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DB Read Warning (Fallback will be used): {ex.Message}");
            }
            return list;
        }

        public static async Task<List<FlightManifest>> GetAllFlightManifestsAsync()
        {
            var list = new List<FlightManifest>();
            try
            {
                using var conn = new SqlConnection(ConnectionString);
                await conn.OpenAsync();
                using var cmd = new SqlCommand("SELECT * FROM dbo.FLIGHT_MANIFEST", conn);
                using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    list.Add(new FlightManifest
                    {
                        ManifestID = reader.GetInt32(reader.GetOrdinal("ManifestID")),
                        FlightNumber = reader.GetString(reader.GetOrdinal("FlightNumber")),
                        Airline = reader.GetString(reader.GetOrdinal("Airline")),
                        OriginAirport = reader.GetString(reader.GetOrdinal("OriginAirport")),
                        DestinationAirport = reader.GetString(reader.GetOrdinal("DestinationAirport")),
                        DepartureTime = reader.GetDateTime(reader.GetOrdinal("DepartureTime")),
                        SeatNumber = reader.GetString(reader.GetOrdinal("SeatNumber")),
                        PNR = reader.GetString(reader.GetOrdinal("PNR")),
                        PassportNumber = reader.GetString(reader.GetOrdinal("PassportNumber")),
                        GateAssigned = reader.GetString(reader.GetOrdinal("GateAssigned")),
                        BoardingStatus = reader.GetString(reader.GetOrdinal("BoardingStatus"))
                    });
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DB Read Warning: {ex.Message}");
            }
            return list;
        }

        public static async Task<List<GateAuditLog>> GetAuditLogsAsync(int top = 50)
        {
            var list = new List<GateAuditLog>();
            try
            {
                using var conn = new SqlConnection(ConnectionString);
                await conn.OpenAsync();
                using var cmd = new SqlCommand($"SELECT TOP ({top}) * FROM dbo.GATE_AUDIT_LOGS ORDER BY LogTimestamp DESC", conn);
                using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    list.Add(new GateAuditLog
                    {
                        LogId = reader.GetInt32(reader.GetOrdinal("LogID")),
                        Timestamp = reader.GetDateTime(reader.GetOrdinal("LogTimestamp")),
                        GateId = reader.GetString(reader.GetOrdinal("GateID")),
                        PassportNumber = reader.GetString(reader.GetOrdinal("PassportNumber")),
                        PassengerName = reader.GetString(reader.GetOrdinal("PassengerName")),
                        FlightNumber = reader.GetString(reader.GetOrdinal("FlightNumber")),
                        BiometricCosineScore = Convert.ToDouble(reader["BiometricCosineScore"]),
                        EclStatus = reader.GetString(reader.GetOrdinal("EclWatchlistStatus")),
                        ManifestStatus = reader.GetString(reader.GetOrdinal("ManifestStatus")),
                        FinalDecision = reader.GetString(reader.GetOrdinal("FinalDecision")),
                        OfficerBadgeID = reader.IsDBNull(reader.GetOrdinal("OfficerBadgeID")) ? null : reader.GetString(reader.GetOrdinal("OfficerBadgeID")),
                        OfficerNotes = reader.IsDBNull(reader.GetOrdinal("OfficerNotes")) ? null : reader.GetString(reader.GetOrdinal("OfficerNotes")),
                        Sha256Hash = reader.GetString(reader.GetOrdinal("Sha256VerificationHash"))
                    });
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DB Read Warning: {ex.Message}");
            }
            return list;
        }

        public static async Task<bool> InsertAuditLogAsync(GateAuditLog log)
        {
            // Compute SHA-256 Hash of audit log entry for cryptographic verification
            string payload = $"{log.Timestamp:O}|{log.GateId}|{log.PassportNumber}|{log.PassengerName}|{log.FlightNumber}|{log.BiometricCosineScore:F3}|{log.EclStatus}|{log.FinalDecision}|{log.OfficerBadgeID}";
            using (var sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(payload));
                log.Sha256Hash = Convert.ToHexString(bytes).ToLowerInvariant();
            }

            try
            {
                using var conn = new SqlConnection(ConnectionString);
                await conn.OpenAsync();
                using var cmd = new SqlCommand("dbo.sp_LogGateAuditEvent", conn)
                {
                    CommandType = CommandType.StoredProcedure
                };

                cmd.Parameters.AddWithValue("@GateID", log.GateId);
                cmd.Parameters.AddWithValue("@PassportNumber", log.PassportNumber);
                cmd.Parameters.AddWithValue("@PassengerName", log.PassengerName);
                cmd.Parameters.AddWithValue("@FlightNumber", log.FlightNumber);
                cmd.Parameters.AddWithValue("@BiometricCosineScore", log.BiometricCosineScore);
                cmd.Parameters.AddWithValue("@EclWatchlistStatus", log.EclStatus);
                cmd.Parameters.AddWithValue("@ManifestStatus", log.ManifestStatus);
                cmd.Parameters.AddWithValue("@FinalDecision", log.FinalDecision);
                cmd.Parameters.AddWithValue("@OfficerBadgeID", (object?)log.OfficerBadgeID ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@OfficerNotes", (object?)log.OfficerNotes ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@Sha256Hash", log.Sha256Hash);

                await cmd.ExecuteNonQueryAsync();
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Audit log write to DB failed (fallback in-memory active): {ex.Message}");
                return false;
            }
        }
    }
}
