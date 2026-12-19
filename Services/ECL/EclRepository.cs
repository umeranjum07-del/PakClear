using System;
using System.Collections.Generic;
using System.Data;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using PakClear.Database;
using PakClear.Models;

namespace PakClear.Services.Ecl
{
    public sealed record EclResult(bool Success, string? Error = null);

    public sealed record EclChangeLogEntry(DateTime ChangedAtUtc, string ChangedBy, string ChangeType, string PassportNumber, string FullName);

    /// <summary>ECL_WATCHLIST CRUD (parameterised SQL only). Every change is written to ECL_CHANGE_LOG in the same transaction.</summary>
    public static class EclRepository
    {
        private const string SelectColumns =
            "WatchlistID, PassportNumber, CNIC, FullName, OffenseCategory, IssuingAgency, FirReference, RestrictionLevel, ReasonNotes, AddedDate, IsActive";

        public static async Task<(bool Online, List<EclWatchlistEntry> Entries)> GetAllAsync()
        {
            var list = new List<EclWatchlistEntry>();
            try
            {
                using SqlConnection conn = await DatabaseConnection.CreateConnectionAsync();
                using var cmd = new SqlCommand($"SELECT {SelectColumns} FROM dbo.ECL_WATCHLIST ORDER BY AddedDate DESC, WatchlistID DESC", conn);
                using SqlDataReader reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    list.Add(ReadEntry(reader));
                }
                return (true, list);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("ECL read failed: " + ex.Message);
                return (false, list);
            }
        }

        public static async Task<EclResult> InsertAsync(EclWatchlistEntry e, string changedBy)
        {
            try
            {
                await DatabaseConnection.ExecuteInTransactionAsync(async (conn, tx) =>
                {
                    int id = await InsertRowAsync(conn, tx, e);
                    await LogAsync(conn, tx, id, changedBy, "ADD", null, ToJson(e));
                });
                return new EclResult(true);
            }
            catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601)
            {
                return new EclResult(false, "This passport number is already on the watchlist.");
            }
            catch (Exception ex)
            {
                return new EclResult(false, "Database error: " + ex.Message);
            }
        }

        public static async Task<EclResult> UpdateAsync(EclWatchlistEntry e, string changedBy)
        {
            try
            {
                await DatabaseConnection.ExecuteInTransactionAsync(async (conn, tx) =>
                {
                    EclWatchlistEntry? old = await GetByIdAsync(conn, tx, e.WatchlistID);
                    if (old == null) throw new InvalidOperationException("Record no longer exists.");

                    using var cmd = new SqlCommand(
                        @"UPDATE dbo.ECL_WATCHLIST SET PassportNumber=@p, CNIC=@cnic, FullName=@name, OffenseCategory=@off,
                          IssuingAgency=@agency, FirReference=@fir, RestrictionLevel=@level, ReasonNotes=@notes
                          WHERE WatchlistID=@id", conn, tx);
                    AddFields(cmd, e);
                    cmd.Parameters.AddWithValue("@id", e.WatchlistID);
                    await cmd.ExecuteNonQueryAsync();

                    await LogAsync(conn, tx, e.WatchlistID, changedBy, "EDIT", ToJson(old), ToJson(e));
                });
                return new EclResult(true);
            }
            catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601)
            {
                return new EclResult(false, "Another record already uses this passport number.");
            }
            catch (Exception ex)
            {
                return new EclResult(false, "Database error: " + ex.Message);
            }
        }

        /// <summary>Soft delete (IsActive = 0) or restore (IsActive = 1). Nothing is ever physically deleted.</summary>
        public static async Task<EclResult> SetActiveAsync(int watchlistId, bool active, string changedBy)
        {
            try
            {
                await DatabaseConnection.ExecuteInTransactionAsync(async (conn, tx) =>
                {
                    using var cmd = new SqlCommand("UPDATE dbo.ECL_WATCHLIST SET IsActive=@a WHERE WatchlistID=@id", conn, tx);
                    cmd.Parameters.AddWithValue("@a", active);
                    cmd.Parameters.AddWithValue("@id", watchlistId);
                    await cmd.ExecuteNonQueryAsync();

                    await LogAsync(conn, tx, watchlistId, changedBy, active ? "RESTORE" : "REMOVE",
                        JsonSerializer.Serialize(new { IsActive = !active }),
                        JsonSerializer.Serialize(new { IsActive = active }));
                });
                return new EclResult(true);
            }
            catch (Exception ex)
            {
                return new EclResult(false, "Database error: " + ex.Message);
            }
        }

        /// <summary>Inserts valid rows, skipping passport numbers that already exist. Returns (added, skippedAsDuplicate).</summary>
        public static async Task<(int Added, int Skipped)> ImportAsync(IEnumerable<EclWatchlistEntry> entries, string changedBy)
        {
            int added = 0, skipped = 0;
            await DatabaseConnection.ExecuteInTransactionAsync(async (conn, tx) =>
            {
                foreach (EclWatchlistEntry e in entries)
                {
                    using (var check = new SqlCommand("SELECT COUNT(1) FROM dbo.ECL_WATCHLIST WHERE PassportNumber=@p", conn, tx))
                    {
                        check.Parameters.AddWithValue("@p", e.PassportNumber);
                        int exists = Convert.ToInt32(await check.ExecuteScalarAsync());
                        if (exists > 0)
                        {
                            skipped++;
                            continue;
                        }
                    }

                    int id = await InsertRowAsync(conn, tx, e);
                    await LogAsync(conn, tx, id, changedBy, "IMPORT", null, ToJson(e));
                    added++;
                }
            });
            return (added, skipped);
        }

        /// <summary>Most recent ECL changes (who changed what, and when), newest first.</summary>
        public static async Task<List<EclChangeLogEntry>> GetChangeLogAsync(int top = 300)
        {
            var list = new List<EclChangeLogEntry>();
            try
            {
                using SqlConnection conn = await DatabaseConnection.CreateConnectionAsync();
                using var cmd = new SqlCommand(
                    @"SELECT TOP (@top) c.ChangedAt, c.ChangedBy, c.ChangeType, w.PassportNumber, w.FullName
                      FROM dbo.ECL_CHANGE_LOG c
                      LEFT JOIN dbo.ECL_WATCHLIST w ON w.WatchlistID = c.WatchlistID
                      ORDER BY c.ChangeID DESC", conn);
                cmd.Parameters.AddWithValue("@top", top);
                using SqlDataReader r = await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    list.Add(new EclChangeLogEntry(
                        r.GetDateTime(0),
                        r.GetString(1),
                        r.GetString(2),
                        r.IsDBNull(3) ? string.Empty : r.GetString(3),
                        r.IsDBNull(4) ? string.Empty : r.GetString(4)));
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("ECL change log read failed: " + ex.Message);
            }
            return list;
        }

        // ---------------------------------------------------------------- helpers
        private static async Task<int> InsertRowAsync(SqlConnection conn, SqlTransaction tx, EclWatchlistEntry e)
        {
            using var cmd = new SqlCommand(
                @"INSERT INTO dbo.ECL_WATCHLIST (PassportNumber, CNIC, FullName, OffenseCategory, IssuingAgency, FirReference, RestrictionLevel, ReasonNotes)
                  OUTPUT INSERTED.WatchlistID
                  VALUES (@p, @cnic, @name, @off, @agency, @fir, @level, @notes)", conn, tx);
            AddFields(cmd, e);
            object? id = await cmd.ExecuteScalarAsync();
            return Convert.ToInt32(id);
        }

        private static void AddFields(SqlCommand cmd, EclWatchlistEntry e)
        {
            cmd.Parameters.AddWithValue("@p", e.PassportNumber);
            cmd.Parameters.AddWithValue("@cnic", (object?)e.CNIC ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@name", e.FullName);
            cmd.Parameters.AddWithValue("@off", e.OffenseCategory);
            cmd.Parameters.AddWithValue("@agency", e.IssuingAgency);
            cmd.Parameters.AddWithValue("@fir", e.FirReference);
            cmd.Parameters.AddWithValue("@level", e.RestrictionLevel);
            cmd.Parameters.AddWithValue("@notes", (object?)e.ReasonNotes ?? DBNull.Value);
        }

        private static async Task<EclWatchlistEntry?> GetByIdAsync(SqlConnection conn, SqlTransaction tx, int id)
        {
            using var cmd = new SqlCommand($"SELECT {SelectColumns} FROM dbo.ECL_WATCHLIST WHERE WatchlistID=@id", conn, tx);
            cmd.Parameters.AddWithValue("@id", id);
            using SqlDataReader reader = await cmd.ExecuteReaderAsync();
            return await reader.ReadAsync() ? ReadEntry(reader) : null;
        }

        private static async Task LogAsync(SqlConnection conn, SqlTransaction tx, int watchlistId, string changedBy,
            string changeType, string? oldJson, string? newJson)
        {
            using var cmd = new SqlCommand(
                @"INSERT INTO dbo.ECL_CHANGE_LOG (WatchlistID, ChangedBy, ChangeType, OldValueJson, NewValueJson)
                  VALUES (@id, @by, @type, @old, @new)", conn, tx);
            cmd.Parameters.AddWithValue("@id", watchlistId);
            cmd.Parameters.AddWithValue("@by", changedBy);
            cmd.Parameters.AddWithValue("@type", changeType);
            cmd.Parameters.AddWithValue("@old", (object?)oldJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@new", (object?)newJson ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync();
        }

        private static string ToJson(EclWatchlistEntry e) => JsonSerializer.Serialize(new
        {
            e.PassportNumber, e.CNIC, e.FullName, e.OffenseCategory, e.IssuingAgency,
            e.FirReference, e.RestrictionLevel, e.ReasonNotes
        });

        private static EclWatchlistEntry ReadEntry(SqlDataReader r)
        {
            string? Str(string name) => r.IsDBNull(r.GetOrdinal(name)) ? null : r.GetString(r.GetOrdinal(name));
            return new EclWatchlistEntry
            {
                WatchlistID = r.GetInt32(r.GetOrdinal("WatchlistID")),
                PassportNumber = Str("PassportNumber") ?? string.Empty,
                CNIC = Str("CNIC"),
                FullName = Str("FullName") ?? string.Empty,
                OffenseCategory = Str("OffenseCategory") ?? string.Empty,
                IssuingAgency = Str("IssuingAgency") ?? string.Empty,
                FirReference = Str("FirReference") ?? string.Empty,
                RestrictionLevel = Str("RestrictionLevel") ?? "OFFLOAD_AND_DETAIN",
                ReasonNotes = Str("ReasonNotes"),
                AddedDate = r.GetDateTime(r.GetOrdinal("AddedDate")),
                IsActive = r.GetBoolean(r.GetOrdinal("IsActive"))
            };
        }
    }
}
