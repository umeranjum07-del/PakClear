using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PakClear.Models;

namespace PakClear.Services.Audit
{
    /// <summary>
    /// Pure static helper that builds the canonical pipe-delimited audit string
    /// and computes the chained SHA-256 hash for GATE_AUDIT_LOGS rows.
    /// </summary>
    public static class AuditHasher
    {
        /// <summary>
        /// Genesis PreviousHash used by the very first row in the chain (64 zeros).
        /// </summary>
        public static readonly string GenesisHash = new string('0', 64);

        /// <summary>
        /// Ensures any DateTime is treated as UTC without shifting an Unspecified SQL UTC timestamp.
        /// </summary>
        public static DateTime NormalizeToUtc(DateTime timestamp)
        {
            if (timestamp == default)
                return DateTime.UtcNow;

            return timestamp.Kind switch
            {
                DateTimeKind.Utc => timestamp,
                DateTimeKind.Local => timestamp.ToUniversalTime(),
                _ => DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)
            };
        }

        /// <summary>
        /// Builds the exact canonical string:
        /// PreviousHash|LogTimestamp(ISO 8601 UTC)|GateID|PassportNumber|FlightNumber|
        /// BiometricCosineScore(3 decimals)|EclWatchlistStatus|ManifestStatus|FinalDecision|OfficerBadgeID|OfficerNotes
        /// NULL values become an empty string.
        /// </summary>
        public static string BuildCanonicalPayload(
            string? previousHash,
            DateTime logTimestamp,
            string? gateId,
            string? passportNumber,
            string? flightNumber,
            double biometricCosineScore,
            string? eclWatchlistStatus,
            string? manifestStatus,
            string? finalDecision,
            string? officerBadgeId,
            string? officerNotes)
        {
            DateTime utc = NormalizeToUtc(logTimestamp);
            string timestampIsoUtc = utc.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
            string scoreFormatted = biometricCosineScore.ToString("F3", CultureInfo.InvariantCulture);

            return string.Join("|",
                previousHash ?? string.Empty,
                timestampIsoUtc,
                gateId ?? string.Empty,
                passportNumber ?? string.Empty,
                flightNumber ?? string.Empty,
                scoreFormatted,
                eclWatchlistStatus ?? string.Empty,
                manifestStatus ?? string.Empty,
                finalDecision ?? string.Empty,
                officerBadgeId ?? string.Empty,
                officerNotes ?? string.Empty);
        }

        /// <summary>
        /// Computes the lowercase 64-character SHA-256 hex digest from individual fields.
        /// </summary>
        public static string ComputeHash(
            string? previousHash,
            DateTime logTimestamp,
            string? gateId,
            string? passportNumber,
            string? flightNumber,
            double biometricCosineScore,
            string? eclWatchlistStatus,
            string? manifestStatus,
            string? finalDecision,
            string? officerBadgeId,
            string? officerNotes)
        {
            string payload = BuildCanonicalPayload(
                previousHash,
                logTimestamp,
                gateId,
                passportNumber,
                flightNumber,
                biometricCosineScore,
                eclWatchlistStatus,
                manifestStatus,
                finalDecision,
                officerBadgeId,
                officerNotes);

            byte[] utf8Bytes = Encoding.UTF8.GetBytes(payload);
            byte[] hashBytes = SHA256.HashData(utf8Bytes);
            return Convert.ToHexString(hashBytes).ToLowerInvariant();
        }

        /// <summary>
        /// Computes the lowercase 64-character SHA-256 hex digest for a GateAuditLog object.
        /// </summary>
        public static string ComputeHash(string? previousHash, GateAuditLog entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));

            return ComputeHash(
                previousHash,
                entry.Timestamp,
                entry.GateId,
                entry.PassportNumber,
                entry.FlightNumber,
                entry.BiometricCosineScore,
                entry.EclStatus,
                entry.ManifestStatus,
                entry.FinalDecision,
                entry.OfficerBadgeID,
                entry.OfficerNotes);
        }
    }
}