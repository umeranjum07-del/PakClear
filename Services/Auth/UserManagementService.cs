using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using PakClear.Database;

namespace PakClear.Services.Auth
{
    public class UserAccountItem
    {
        public int UserID { get; set; }
        public string BadgeID { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string RankTitle { get; set; } = string.Empty;
        public string StationID { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public int FailedAttempts { get; set; }
        public DateTime? LockedUntilUtc { get; set; }

        public bool IsCurrentlyLocked => LockedUntilUtc.HasValue && LockedUntilUtc.Value > DateTime.UtcNow;

        public string ActiveDisplay => IsActive ? "Yes" : "No";

        public string LockedDisplay
        {
            get
            {
                if (!IsCurrentlyLocked || !LockedUntilUtc.HasValue)
                    return "No";

                int mins = Math.Max(1, (int)Math.Ceiling((LockedUntilUtc.Value - DateTime.UtcNow).TotalMinutes));
                return $"Locked ({mins}m)";
            }
        }
    }

    /// <summary>
    /// Admin user-management service for dbo.USERS (with offline fallback).
    /// All SQL is parameterized. Never reads, exposes, or logs PasswordHash or Salt.
    /// </summary>
    public class UserManagementService
    {
        private readonly string _connectionString;
        private readonly bool _forceInMemory;

        public UserManagementService(string? connectionString = null, bool forceInMemory = false)
        {
            _connectionString = string.IsNullOrWhiteSpace(connectionString)
                ? DatabaseConnection.ConnectionString
                : connectionString;
            _forceInMemory = forceInMemory;
        }

        public async Task<List<UserAccountItem>> GetAllUsersAsync()
        {
            if (!_forceInMemory)
            {
                try
                {
                    var users = new List<UserAccountItem>();
                    using var conn = new SqlConnection(_connectionString);
                    await conn.OpenAsync().ConfigureAwait(false);

                    // Intentionally excludes PasswordHash and Salt
                    const string sql = @"
                        SELECT
                            UserID, BadgeID, FullName, RankTitle, StationID,
                            Role, IsActive, FailedAttempts, LockedUntil
                        FROM dbo.USERS
                        ORDER BY UserID ASC;";

                    using var cmd = new SqlCommand(sql, conn);
                    using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);

                    int lockedOrd = reader.GetOrdinal("LockedUntil");
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        DateTime? lockedUtc = reader.IsDBNull(lockedOrd)
                            ? null
                            : DateTime.SpecifyKind(reader.GetDateTime(lockedOrd), DateTimeKind.Utc);

                        users.Add(new UserAccountItem
                        {
                            UserID = reader.GetInt32(reader.GetOrdinal("UserID")),
                            BadgeID = reader.GetString(reader.GetOrdinal("BadgeID")),
                            FullName = reader.GetString(reader.GetOrdinal("FullName")),
                            RankTitle = reader.GetString(reader.GetOrdinal("RankTitle")),
                            StationID = reader.GetString(reader.GetOrdinal("StationID")),
                            Role = reader.GetString(reader.GetOrdinal("Role")),
                            IsActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                            FailedAttempts = reader.GetInt32(reader.GetOrdinal("FailedAttempts")),
                            LockedUntilUtc = lockedUtc
                        });
                    }

                    return users;
                }
                catch (SqlException ex)
                {
                    Debug.WriteLine($"UserManagementService DB fallback in GetAllUsersAsync: {ex.Message}");
                }
                catch (TimeoutException ex)
                {
                    Debug.WriteLine($"UserManagementService DB timeout fallback in GetAllUsersAsync: {ex.Message}");
                }
            }

            lock (OfflineUserStore.SyncRoot)
            {
                return OfflineUserStore.Users.Select(u => new UserAccountItem
                {
                    UserID = u.UserID,
                    BadgeID = u.BadgeID,
                    FullName = u.FullName,
                    RankTitle = u.RankTitle,
                    StationID = u.StationID,
                    Role = u.Role,
                    IsActive = u.IsActive,
                    FailedAttempts = u.FailedAttempts,
                    LockedUntilUtc = u.LockedUntilUtc
                }).ToList();
            }
        }

        public async Task AddOfficerAsync(
            string badgeId,
            string fullName,
            string rankTitle,
            string role,
            string password,
            string stationId = "ISB-TERMINAL-1")
        {
            string cleanBadge = badgeId.Trim();
            string cleanName = fullName.Trim();
            string cleanRank = rankTitle.Trim();
            string cleanRole = role.Trim().ToUpperInvariant();
            string cleanStation = string.IsNullOrWhiteSpace(stationId) ? "ISB-TERMINAL-1" : stationId.Trim();

            var (saltHex, hashHex) = PasswordHasher.HashPassword(password);

            if (!_forceInMemory)
            {
                try
                {
                    using var conn = new SqlConnection(_connectionString);
                    await conn.OpenAsync().ConfigureAwait(false);

                    const string insertSql = @"
                        INSERT INTO dbo.USERS (
                            BadgeID, FullName, RankTitle, StationID,
                            PasswordHash, Salt, Role, IsActive, FailedAttempts, LockedUntil
                        )
                        VALUES (
                            @BadgeID, @FullName, @RankTitle, @StationID,
                            @PasswordHash, @Salt, @Role, 1, 0, NULL
                        );";

                    using var cmd = new SqlCommand(insertSql, conn);
                    cmd.Parameters.Add(new SqlParameter("@BadgeID", SqlDbType.NVarChar, 50) { Value = cleanBadge });
                    cmd.Parameters.Add(new SqlParameter("@FullName", SqlDbType.NVarChar, 150) { Value = cleanName });
                    cmd.Parameters.Add(new SqlParameter("@RankTitle", SqlDbType.NVarChar, 100) { Value = cleanRank });
                    cmd.Parameters.Add(new SqlParameter("@StationID", SqlDbType.NVarChar, 50) { Value = cleanStation });
                    cmd.Parameters.Add(new SqlParameter("@PasswordHash", SqlDbType.NVarChar, 256) { Value = hashHex });
                    cmd.Parameters.Add(new SqlParameter("@Salt", SqlDbType.NVarChar, 64) { Value = saltHex });
                    cmd.Parameters.Add(new SqlParameter("@Role", SqlDbType.NVarChar, 50) { Value = cleanRole });

                    await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                    return;
                }
                catch (SqlException ex) when (ex.Number is 2627 or 2601)
                {
                    throw new InvalidOperationException($"Badge ID '{cleanBadge}' already exists.", ex);
                }
                catch (SqlException ex)
                {
                    Debug.WriteLine($"UserManagementService DB fallback in AddOfficerAsync: {ex.Message}");
                }
                catch (TimeoutException ex)
                {
                    Debug.WriteLine($"UserManagementService DB timeout fallback in AddOfficerAsync: {ex.Message}");
                }
            }

            lock (OfflineUserStore.SyncRoot)
            {
                bool exists = OfflineUserStore.Users.Any(u =>
                    string.Equals(u.BadgeID, cleanBadge, StringComparison.OrdinalIgnoreCase));
                if (exists)
                    throw new InvalidOperationException($"Badge ID '{cleanBadge}' already exists.");

                int nextId = OfflineUserStore.Users.Count == 0
                    ? 1
                    : OfflineUserStore.Users.Max(u => u.UserID) + 1;

                OfflineUserStore.Users.Add(new InMemoryUserRecord
                {
                    UserID = nextId,
                    BadgeID = cleanBadge,
                    FullName = cleanName,
                    RankTitle = cleanRank,
                    StationID = cleanStation,
                    Role = cleanRole,
                    IsActive = true,
                    PasswordHash = hashHex,
                    Salt = saltHex,
                    FailedAttempts = 0,
                    LockedUntilUtc = null
                });
            }
        }

        public async Task SetUserActiveAsync(int userId, bool isActive)
        {
            if (!_forceInMemory)
            {
                try
                {
                    using var conn = new SqlConnection(_connectionString);
                    await conn.OpenAsync().ConfigureAwait(false);

                    const string sql = @"
                        UPDATE dbo.USERS
                        SET IsActive = @IsActive
                        WHERE UserID = @UserID;";

                    using var cmd = new SqlCommand(sql, conn);
                    cmd.Parameters.Add(new SqlParameter("@IsActive", SqlDbType.Bit) { Value = isActive });
                    cmd.Parameters.Add(new SqlParameter("@UserID", SqlDbType.Int) { Value = userId });

                    await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                    return;
                }
                catch (SqlException ex)
                {
                    Debug.WriteLine($"UserManagementService DB fallback in SetUserActiveAsync: {ex.Message}");
                }
                catch (TimeoutException ex)
                {
                    Debug.WriteLine($"UserManagementService DB timeout fallback in SetUserActiveAsync: {ex.Message}");
                }
            }

            lock (OfflineUserStore.SyncRoot)
            {
                var user = OfflineUserStore.Users.FirstOrDefault(u => u.UserID == userId);
                if (user != null)
                {
                    user.IsActive = isActive;
                }
            }
        }

        public async Task ResetPasswordAsync(int userId, string newPassword)
        {
            var (saltHex, hashHex) = PasswordHasher.HashPassword(newPassword);

            if (!_forceInMemory)
            {
                try
                {
                    using var conn = new SqlConnection(_connectionString);
                    await conn.OpenAsync().ConfigureAwait(false);

                    const string sql = @"
                        UPDATE dbo.USERS
                        SET
                            PasswordHash = @PasswordHash,
                            Salt = @Salt,
                            FailedAttempts = 0,
                            LockedUntil = NULL
                        WHERE UserID = @UserID;";

                    using var cmd = new SqlCommand(sql, conn);
                    cmd.Parameters.Add(new SqlParameter("@PasswordHash", SqlDbType.NVarChar, 256) { Value = hashHex });
                    cmd.Parameters.Add(new SqlParameter("@Salt", SqlDbType.NVarChar, 64) { Value = saltHex });
                    cmd.Parameters.Add(new SqlParameter("@UserID", SqlDbType.Int) { Value = userId });

                    await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                    return;
                }
                catch (SqlException ex)
                {
                    Debug.WriteLine($"UserManagementService DB fallback in ResetPasswordAsync: {ex.Message}");
                }
                catch (TimeoutException ex)
                {
                    Debug.WriteLine($"UserManagementService DB timeout fallback in ResetPasswordAsync: {ex.Message}");
                }
            }

            lock (OfflineUserStore.SyncRoot)
            {
                var user = OfflineUserStore.Users.FirstOrDefault(u => u.UserID == userId);
                if (user != null)
                {
                    user.PasswordHash = hashHex;
                    user.Salt = saltHex;
                    user.FailedAttempts = 0;
                    user.LockedUntilUtc = null;
                }
            }
        }

        public async Task UnlockUserAsync(int userId)
        {
            if (!_forceInMemory)
            {
                try
                {
                    using var conn = new SqlConnection(_connectionString);
                    await conn.OpenAsync().ConfigureAwait(false);

                    const string sql = @"
                        UPDATE dbo.USERS
                        SET
                            FailedAttempts = 0,
                            LockedUntil = NULL
                        WHERE UserID = @UserID;";

                    using var cmd = new SqlCommand(sql, conn);
                    cmd.Parameters.Add(new SqlParameter("@UserID", SqlDbType.Int) { Value = userId });

                    await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                    return;
                }
                catch (SqlException ex)
                {
                    Debug.WriteLine($"UserManagementService DB fallback in UnlockUserAsync: {ex.Message}");
                }
                catch (TimeoutException ex)
                {
                    Debug.WriteLine($"UserManagementService DB timeout fallback in UnlockUserAsync: {ex.Message}");
                }
            }

            lock (OfflineUserStore.SyncRoot)
            {
                var user = OfflineUserStore.Users.FirstOrDefault(u => u.UserID == userId);
                if (user != null)
                {
                    user.FailedAttempts = 0;
                    user.LockedUntilUtc = null;
                }
            }
        }
    }
}