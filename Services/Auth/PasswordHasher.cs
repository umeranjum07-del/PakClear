using System;
using System.Security.Cryptography;
using System.Text;

namespace PakClear.Services.Auth
{
    /// <summary>
    /// Password hashing helper using PBKDF2 (SHA-256, 100,000 iterations, random per-user salt).
    /// Also verifies legacy unsalted SHA-256 hashes so existing seed accounts can auto-upgrade.
    /// </summary>
    public static class PasswordHasher
    {
        public const int SaltSizeBytes = 16;      // 128-bit random salt (32 hex chars -> fits NVARCHAR(64))
        public const int HashSizeBytes = 32;      // 256-bit derived key (64 hex chars -> fits NVARCHAR(256))
        public const int Pbkdf2Iterations = 100_000;

        /// <summary>
        /// Generates a new random salt and PBKDF2-SHA256 hash for a password.
        /// </summary>
        public static (string SaltHex, string HashHex) HashPassword(string password)
        {
            if (string.IsNullOrEmpty(password))
                throw new ArgumentException("Password cannot be empty.", nameof(password));

            byte[] saltBytes = RandomNumberGenerator.GetBytes(SaltSizeBytes);
            byte[] hashBytes = Rfc2898DeriveBytes.Pbkdf2(
                password,
                saltBytes,
                Pbkdf2Iterations,
                HashAlgorithmName.SHA256,
                HashSizeBytes);

            return (
                Convert.ToHexString(saltBytes).ToLowerInvariant(),
                Convert.ToHexString(hashBytes).ToLowerInvariant()
            );
        }

        /// <summary>
        /// Verifies a password against a stored PBKDF2-SHA256 hash and hex salt.
        /// </summary>
        public static bool VerifyPassword(string password, string saltHex, string storedHashHex)
        {
            if (string.IsNullOrEmpty(password) ||
                string.IsNullOrWhiteSpace(saltHex) ||
                string.IsNullOrWhiteSpace(storedHashHex))
            {
                return false;
            }

            try
            {
                byte[] saltBytes = Convert.FromHexString(saltHex.Trim());
                byte[] expectedHashBytes = Convert.FromHexString(storedHashHex.Trim());

                byte[] actualHashBytes = Rfc2898DeriveBytes.Pbkdf2(
                    password,
                    saltBytes,
                    Pbkdf2Iterations,
                    HashAlgorithmName.SHA256,
                    expectedHashBytes.Length);

                return CryptographicOperations.FixedTimeEquals(actualHashBytes, expectedHashBytes);
            }
            catch (FormatException)
            {
                return false;
            }
        }

        /// <summary>
        /// Computes the legacy unsalted SHA-256 lowercase hex hash (used by original seed rows).
        /// </summary>
        public static string ComputeLegacyUnsaltedSha256(string password)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(password ?? string.Empty);
            byte[] hash = SHA256.HashData(bytes);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        /// <summary>
        /// Verifies a password against an old unsalted SHA-256 hash.
        /// </summary>
        public static bool VerifyLegacyUnsaltedSha256(string password, string storedHashHex)
        {
            if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(storedHashHex))
                return false;

            string computed = ComputeLegacyUnsaltedSha256(password);
            return string.Equals(computed, storedHashHex.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}