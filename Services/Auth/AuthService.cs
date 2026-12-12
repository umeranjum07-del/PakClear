using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using PakClear.Database;
using PakClear.Models;

namespace PakClear.Services.Auth
{
    public class AuthResult
    {
        public bool IsSuccess { get; init; }
        public UserOfficer? Officer { get; init; }
        public string ErrorMessage { get; init; } = string.Empty;
        public bool UpgradedFromLegacy { get; init; }

        public static AuthResult Success(UserOfficer officer, bool upgraded = false) => new()
        {
            IsSuccess = true,
            Officer = officer,
            UpgradedFromLegacy = upgraded
        };

        public static AuthResult Failure(string errorMessage) => new()
        {
            IsSuccess = false,
            ErrorMessage = errorMessage
        };
    }

    internal sealed class InMemoryUserRecord
    {
        public int UserID { get; set; }
        public string BadgeID { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string RankTitle { get; set; } = string.Empty;
        public string StationID { get; set; } = string.Empty;
        public string Role { get; set; } = "BORDER_OFFICER";
        public bool IsActive { get; set; } = true;
        public string PasswordHash { get; set; } = string.Empty;
        public string? Salt { get; set; }
        public int FailedAttempts { get; set; }
        public DateTime? LockedUntilUtc { get; set; }
        public DateTime? LastLoginUtc { get; set; }
    }

    internal static class OfflineUserStore
    {
        public static readonly object SyncRoot = new();
        private static readonly List<InMemoryUserRecord> _users = new();
        private static bool _seeded;

        public static List<InMemoryUserRecord> Users
        {
            get
            {
                EnsureSeeded();
                return _users;
            }
        }

        public static List<InMemoryUserRecord> CreateDefaultSeedUsers()
        {
            string officerLegacyHash = PasswordHasher.ComputeLegacyUnsaltedSha256("password");
            string adminLegacyHash = PasswordHasher.ComputeLegacyUnsaltedSha256("admin123");

            return new List<InMemoryUserRecord>
            {
                new InMemoryUserRecord
                {
                    UserID = 1,
                    BadgeID = "FIA-7841",
                    FullName = "Ahmed Raza",
                    RankTitle = "Assistant Director FIA",
                    StationID = "ISB-TERMINAL-1",
                    Role = "SUPERVISOR",
                    IsActive = true,
                    PasswordHash = officerLegacyHash,
                    Salt = null
                },
                new InMemoryUserRecord
                {
                    UserID = 2,
                    BadgeID = "FIA-8820",
                    FullName = "Fatima Malik",
                    RankTitle = "Inspector Border Control",
                    StationID = "ISB-TERMINAL-1",
                    Role = "BORDER_OFFICER",
                    IsActive = true,
                    PasswordHash = officerLegacyHash,
                    Salt = null
                },
                new InMemoryUserRecord
                {
                    UserID = 3,
                    BadgeID = "FIA-9012",
                    FullName = "Kamran Abbasi",
                    RankTitle = "Sub-Inspector Immigration",
                    StationID = "LHE-TERMINAL-2",
                    Role = "BORDER_OFFICER",
                    IsActive = true,
                    PasswordHash = officerLegacyHash,
                    Salt = null
                },
                new InMemoryUserRecord
                {
                    UserID = 4,
                    BadgeID = "FIA-0001",
                    FullName = "Tariq Javed",
                    RankTitle = "Chief Systems Administrator",
                    StationID = "HQ-ISLAMABAD",
                    Role = "ADMIN",
                    IsActive = true,
                    PasswordHash = adminLegacyHash,
                    Salt = null
                }
            };
        }

        private static void EnsureSeeded()
        {
            if (_seeded) return;
            _seeded = true;
            _users.AddRange(CreateDefaultSeedUsers());
        }
    }

    /// <summary>
    /// Authenticates FIA officers against dbo.USERS (or offline store when SQL is offline).
    /// Supports PBKDF2 password verification, automatic legacy SHA-256 upgrade,
    /// inactive-account blocking, and 3-attempt / 5-minute account lockout.
    /// </summary>
    public class AuthService
    {
        public const int MaxFailedAttempts = 3;
        public const int LockoutMinutes = 5;

        private readonly string _connectionString;
        private readonly bool _forceInMemory;
        private readonly Func<DateTime> _utcNowProvider;
        private readonly object _isolatedLock = new();
        private readonly List<InMemoryUserRecord>? _isolatedUsers;

        public AuthService(
            string? connectionString = null,
            bool forceInMemory = false,
            Func<DateTime>? utcNowProvider = null,
            bool useIsolatedInMemoryStore = false)
        {
            _connectionString = string.IsNullOrWhiteSpace(connectionString)
                ? DatabaseConnection.ConnectionString
                : connectionString;
            _forceInMemory = forceInMemory;
            _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);

            if (useIsolatedInMemoryStore)
            {
                _isolatedUsers = OfflineUserStore.CreateDefaultSeedUsers();
            }
        }

        public async Task<AuthResult> LoginAsync(string badgeId, string password)
        {
            if (string.IsNullOrWhiteSpace(badgeId) || string.IsNullOrEmpty(password))
            {
                return AuthResult.Failure("Please enter both Badge ID and password.");
            }

            string cleanBadgeId = badgeId.Trim();

            if (!_forceInMemory)
            {
                try
                {
                    return await LoginWithDatabaseAsync(cleanBadgeId, password).ConfigureAwait(false);
                }
                catch (SqlException ex)
                {
                    Debug.WriteLine($"AuthService DB fallback triggered: {ex.Message}");
                }
                catch (TimeoutException ex)
                {
                    Debug.WriteLine($"AuthService DB timeout fallback triggered: {ex.Message}");
                }
            }

            return LoginInMemory(cleanBadgeId, password);
        }

        private async Task<AuthResult> LoginWithDatabaseAsync(string badgeId, string password)
        {
            using var conn = new SqlConnection(_connectionString);
            await conn.OpenAsync().ConfigureAwait(false);

            const string selectSql = @"
                SELECT
                    UserID, BadgeID, FullName, RankTitle, StationID,
                    PasswordHash, Salt, Role, IsActive, FailedAttempts, LockedUntil
                FROM dbo.USERS
                WHERE BadgeID = @BadgeID;";

            int userId;
            string dbBadgeId;
            string fullName;
            string rankTitle;
            string stationId;
            string storedHash;
            string? salt;
            string role;
            bool isActive;
            int failedAttempts;
            DateTime? lockedUntilUtc = null;

            using (var selectCmd = new SqlCommand(selectSql, conn))
            {
                selectCmd.Parameters.Add(new SqlParameter("@BadgeID", SqlDbType.NVarChar, 50) { Value = badgeId });

                using var reader = await selectCmd.ExecuteReaderAsync().ConfigureAwait(false);
                if (!await reader.ReadAsync().ConfigureAwait(false))
                {
                    return AuthResult.Failure("Invalid Badge ID or password.");
                }

                userId = reader.GetInt32(reader.GetOrdinal("UserID"));
                dbBadgeId = reader.GetString(reader.GetOrdinal("BadgeID"));
                fullName = reader.GetString(reader.GetOrdinal("FullName"));
                rankTitle = reader.GetString(reader.GetOrdinal("RankTitle"));
                stationId = reader.GetString(reader.GetOrdinal("StationID"));
                storedHash = reader.GetString(reader.GetOrdinal("PasswordHash"));

                int saltOrd = reader.GetOrdinal("Salt");
                salt = reader.IsDBNull(saltOrd) ? null : reader.GetString(saltOrd);

                role = reader.GetString(reader.GetOrdinal("Role"));
                isActive = reader.GetBoolean(reader.GetOrdinal("IsActive"));
                failedAttempts = reader.GetInt32(reader.GetOrdinal("FailedAttempts"));

                int lockedOrd = reader.GetOrdinal("LockedUntil");
                if (!reader.IsDBNull(lockedOrd))
                {
                    lockedUntilUtc = DateTime.SpecifyKind(reader.GetDateTime(lockedOrd), DateTimeKind.Utc);
                }
            }

            if (!isActive)
            {
                return AuthResult.Failure("This account is inactive. Contact an administrator.");
            }

            DateTime nowUtc = _utcNowProvider();
            if (lockedUntilUtc.HasValue && lockedUntilUtc.Value > nowUtc)
            {
                int minsLeft = Math.Max(1, (int)Math.Ceiling((lockedUntilUtc.Value - nowUtc).TotalMinutes));
                return AuthResult.Failure($"Account locked. Try after {minsLeft} minute(s).");
            }

            bool isLegacy = string.IsNullOrWhiteSpace(salt);
            bool passwordValid = isLegacy
                ? PasswordHasher.VerifyLegacyUnsaltedSha256(password, storedHash)
                : PasswordHasher.VerifyPassword(password, salt!, storedHash);

            if (!passwordValid)
            {
                int currentFailures = (lockedUntilUtc.HasValue && lockedUntilUtc.Value <= nowUtc) ? 0 : failedAttempts;
                int newFailures = currentFailures + 1;

                if (newFailures >= MaxFailedAttempts)
                {
                    DateTime lockUntil = nowUtc.AddMinutes(LockoutMinutes);
                    await UpdateFailedAttemptDbAsync(conn, userId, newFailures, lockUntil).ConfigureAwait(false);
                    return AuthResult.Failure("Account locked. Try after 5 minutes.");
                }

                await UpdateFailedAttemptDbAsync(conn, userId, newFailures, null).ConfigureAwait(false);
                int remaining = MaxFailedAttempts - newFailures;
                return AuthResult.Failure($"Invalid Badge ID or password. ({remaining} attempt(s) remaining)");
            }

            if (isLegacy)
            {
                var (newSalt, newHash) = PasswordHasher.HashPassword(password);
                const string upgradeSql = @"
                    UPDATE dbo.USERS
                    SET
                        PasswordHash = @PasswordHash,
                        Salt = @Salt,
                        FailedAttempts = 0,
                        LockedUntil = NULL,
                        LastLogin = @LastLogin
                    WHERE UserID = @UserID;";

                using var upgradeCmd = new SqlCommand(upgradeSql, conn);
                upgradeCmd.Parameters.Add(new SqlParameter("@PasswordHash", SqlDbType.NVarChar, 256) { Value = newHash });
                upgradeCmd.Parameters.Add(new SqlParameter("@Salt", SqlDbType.NVarChar, 64) { Value = newSalt });
                upgradeCmd.Parameters.Add(new SqlParameter("@LastLogin", SqlDbType.DateTime2) { Value = nowUtc });
                upgradeCmd.Parameters.Add(new SqlParameter("@UserID", SqlDbType.Int) { Value = userId });
                await upgradeCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
            else
            {
                const string successSql = @"
                    UPDATE dbo.USERS
                    SET
                        FailedAttempts = 0,
                        LockedUntil = NULL,
                        LastLogin = @LastLogin
                    WHERE UserID = @UserID;";

                using var successCmd = new SqlCommand(successSql, conn);
                successCmd.Parameters.Add(new SqlParameter("@LastLogin", SqlDbType.DateTime2) { Value = nowUtc });
                successCmd.Parameters.Add(new SqlParameter("@UserID", SqlDbType.Int) { Value = userId });
                await successCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            var officer = new UserOfficer
            {
                UserID = userId,
                BadgeID = dbBadgeId,
                FullName = fullName,
                RankTitle = rankTitle,
                StationID = stationId,
                Role = role,
                IsActive = isActive
            };

            return AuthResult.Success(officer, upgraded: isLegacy);
        }

        private static async Task UpdateFailedAttemptDbAsync(
            SqlConnection conn, int userId, int failedAttempts, DateTime? lockedUntilUtc)
        {
            const string failSql = @"
                UPDATE dbo.USERS
                SET
                    FailedAttempts = @FailedAttempts,
                    LockedUntil = @LockedUntil
                WHERE UserID = @UserID;";

            using var cmd = new SqlCommand(failSql, conn);
            cmd.Parameters.Add(new SqlParameter("@FailedAttempts", SqlDbType.Int) { Value = failedAttempts });
            cmd.Parameters.Add(new SqlParameter("@LockedUntil", SqlDbType.DateTime2)
            {
                Value = lockedUntilUtc.HasValue ? lockedUntilUtc.Value : DBNull.Value
            });
            cmd.Parameters.Add(new SqlParameter("@UserID", SqlDbType.Int) { Value = userId });

            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        private AuthResult LoginInMemory(string badgeId, string password)
        {
            object sync = _isolatedUsers != null ? _isolatedLock : OfflineUserStore.SyncRoot;
            List<InMemoryUserRecord> store = _isolatedUsers ?? OfflineUserStore.Users;

            lock (sync)
            {
                var user = store.Find(u =>
                    string.Equals(u.BadgeID, badgeId, StringComparison.OrdinalIgnoreCase));

                if (user == null)
                {
                    return AuthResult.Failure("Invalid Badge ID or password.");
                }

                if (!user.IsActive)
                {
                    return AuthResult.Failure("This account is inactive. Contact an administrator.");
                }

                DateTime nowUtc = _utcNowProvider();
                if (user.LockedUntilUtc.HasValue && user.LockedUntilUtc.Value > nowUtc)
                {
                    int minsLeft = Math.Max(1, (int)Math.Ceiling((user.LockedUntilUtc.Value - nowUtc).TotalMinutes));
                    return AuthResult.Failure($"Account locked. Try after {minsLeft} minute(s).");
                }

                bool isLegacy = string.IsNullOrWhiteSpace(user.Salt);
                bool passwordValid = isLegacy
                    ? PasswordHasher.VerifyLegacyUnsaltedSha256(password, user.PasswordHash)
                    : PasswordHasher.VerifyPassword(password, user.Salt!, user.PasswordHash);

                if (!passwordValid)
                {
                    int currentFailures = (user.LockedUntilUtc.HasValue && user.LockedUntilUtc.Value <= nowUtc)
                        ? 0
                        : user.FailedAttempts;
                    int newFailures = currentFailures + 1;

                    user.FailedAttempts = newFailures;

                    if (newFailures >= MaxFailedAttempts)
                    {
                        user.LockedUntilUtc = nowUtc.AddMinutes(LockoutMinutes);
                        return AuthResult.Failure("Account locked. Try after 5 minutes.");
                    }

                    user.LockedUntilUtc = null;
                    int remaining = MaxFailedAttempts - newFailures;
                    return AuthResult.Failure($"Invalid Badge ID or password. ({remaining} attempt(s) remaining)");
                }

                if (isLegacy)
                {
                    var (newSalt, newHash) = PasswordHasher.HashPassword(password);
                    user.Salt = newSalt;
                    user.PasswordHash = newHash;
                }

                user.FailedAttempts = 0;
                user.LockedUntilUtc = null;
                user.LastLoginUtc = nowUtc;

                return AuthResult.Success(new UserOfficer
                {
                    UserID = user.UserID,
                    BadgeID = user.BadgeID,
                    FullName = user.FullName,
                    RankTitle = user.RankTitle,
                    StationID = user.StationID,
                    Role = user.Role,
                    IsActive = user.IsActive
                }, upgraded: isLegacy);
            }
        }
    }
}