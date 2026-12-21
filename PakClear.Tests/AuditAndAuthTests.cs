using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using PakClear.Models;
using PakClear.Services.Audit;
using PakClear.Services.Auth;

namespace PakClear.Tests;

public class AuditAndAuthTests
{
    private static List<AuditLogRecord> GetMemoryStore(AuditService service)
    {
        FieldInfo? field = typeof(AuditService).GetField("_memoryStore", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        return (List<AuditLogRecord>)field!.GetValue(service)!;
    }

    // -------------------------------------------------------------------------
    // Audit hash chain (Services\Audit)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task AuditService_UntouchedChain_VerifiesValid()
    {
        // Arrange
        var service = new AuditService(forceInMemory: true);
        await service.AppendAsync(new GateAuditLog
        {
            Timestamp = new DateTime(2026, 2, 1, 9, 0, 0, DateTimeKind.Utc),
            GateId = "Gate A1",
            PassportNumber = "PK1112223",
            PassengerName = "Test One",
            FlightNumber = "PK 785",
            BiometricCosineScore = 0.92,
            EclStatus = "CLEAR",
            ManifestStatus = "CONFIRMED",
            FinalDecision = "AUTO_CLEARED"
        });

        // Act
        var (valid, firstBrokenLogId) = await service.VerifyChainAsync();

        // Assert
        Assert.True(valid);
        Assert.Null(firstBrokenLogId);
    }

    [Theory]
    [InlineData("PassportNumber")]
    [InlineData("FinalDecision")]
    [InlineData("OfficerNotes")]
    [InlineData("BiometricCosineScore")]
    [InlineData("PreviousHash")]
    public async Task AuditService_TamperedMiddleRow_IsDetectedWithExactLogId(string fieldToTamper)
    {
        // Arrange
        var service = new AuditService(forceInMemory: true);
        // Trigger seeding + append one more row so we have 4 rows and mutate row #2 (index 1).
        await service.AppendAsync(new GateAuditLog
        {
            Timestamp = new DateTime(2026, 2, 1, 9, 5, 0, DateTimeKind.Utc),
            GateId = "Gate A2",
            PassportNumber = "PK5556667",
            PassengerName = "Extra Row",
            FlightNumber = "EK 601",
            BiometricCosineScore = 0.89,
            EclStatus = "CLEAR",
            ManifestStatus = "CONFIRMED",
            FinalDecision = "AUTO_CLEARED"
        });

        var store = GetMemoryStore(service);
        Assert.True(store.Count >= 4);
        int middleIndex = 1;
        int expectedBrokenId = store[middleIndex].Log.LogId;

        switch (fieldToTamper)
        {
            case "PassportNumber": store[middleIndex].Log.PassportNumber = "TAMPERED"; break;
            case "FinalDecision": store[middleIndex].Log.FinalDecision = "MANUAL_OVERRIDE"; break;
            case "OfficerNotes": store[middleIndex].Log.OfficerNotes = "Altered note"; break;
            case "BiometricCosineScore": store[middleIndex].Log.BiometricCosineScore = 0.123; break;
            case "PreviousHash": store[middleIndex].PreviousHash = AuditHasher.GenesisHash; break;
        }

        // Act
        var (valid, firstBrokenLogId) = await service.VerifyChainAsync();

        // Assert
        Assert.False(valid);
        Assert.Equal(expectedBrokenId, firstBrokenLogId);
    }

    [Fact]
    public async Task AuditService_LeadingLegacyRowsWithEmptyPreviousHash_AreSkipped_AndValidChainAfterVerifies()
    {
        // Arrange: build a store with leading legacy seed rows (PreviousHash == "")
        // followed by a valid hash-chained sequence.
        var service = new AuditService(forceInMemory: true);
        await service.VerifyChainAsync(); // ensures _memorySeeded is true

        var store = GetMemoryStore(service);
        store.Clear();

        var legacy1 = new AuditLogRecord
        {
            PreviousHash = string.Empty,
            Log = new GateAuditLog
            {
                LogId = 1,
                Timestamp = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc),
                GateId = "Gate A1",
                PassportNumber = "PK2048593",
                PassengerName = "Legacy Seed One",
                FlightNumber = "PK 785",
                BiometricCosineScore = 0.94,
                EclStatus = "CLEAR",
                ManifestStatus = "CONFIRMED",
                FinalDecision = "AUTO_CLEARED",
                Sha256Hash = "LEGACY_PLACEHOLDER_HASH_1"
            }
        };
        var legacy2 = new AuditLogRecord
        {
            PreviousHash = string.Empty,
            Log = new GateAuditLog
            {
                LogId = 2,
                Timestamp = new DateTime(2026, 1, 1, 8, 5, 0, DateTimeKind.Utc),
                GateId = "Gate A2",
                PassportNumber = "PK9918234",
                PassengerName = "Legacy Seed Two",
                FlightNumber = "PK 785",
                BiometricCosineScore = 0.88,
                EclStatus = "ECL_MATCH_FLAGGED",
                ManifestStatus = "CONFIRMED",
                FinalDecision = "ECL_INTERCEPT_DETAIN",
                Sha256Hash = "LEGACY_PLACEHOLDER_HASH_2"
            }
        };

        var row3 = new GateAuditLog
        {
            LogId = 3,
            Timestamp = new DateTime(2026, 2, 1, 9, 0, 0, DateTimeKind.Utc),
            GateId = "Gate A1",
            PassportNumber = "TST100001",
            PassengerName = "Chain Row One",
            FlightNumber = "PK 785",
            BiometricCosineScore = 0.92,
            EclStatus = "CLEAR",
            ManifestStatus = "CONFIRMED",
            FinalDecision = "AUTO_CLEARED"
        };
        row3.Sha256Hash = AuditHasher.ComputeHash(AuditHasher.GenesisHash, row3);

        var row4 = new GateAuditLog
        {
            LogId = 4,
            Timestamp = new DateTime(2026, 2, 1, 9, 5, 0, DateTimeKind.Utc),
            GateId = "Gate A1",
            PassportNumber = "TST100002",
            PassengerName = "Chain Row Two",
            FlightNumber = "PK 785",
            BiometricCosineScore = 0.90,
            EclStatus = "CLEAR",
            ManifestStatus = "CONFIRMED",
            FinalDecision = "AUTO_CLEARED"
        };
        row4.Sha256Hash = AuditHasher.ComputeHash(row3.Sha256Hash, row4);

        store.Add(legacy1);
        store.Add(legacy2);
        store.Add(new AuditLogRecord { Log = row3, PreviousHash = AuditHasher.GenesisHash });
        store.Add(new AuditLogRecord { Log = row4, PreviousHash = row3.Sha256Hash });

        // Act: valid chain after legacy rows
        var (validBeforeTamper, brokenIdBeforeTamper) = await service.VerifyChainAsync();

        // Assert: legacy rows skipped and valid chain verifies
        Assert.True(validBeforeTamper);
        Assert.Null(brokenIdBeforeTamper);

        // Act: tamper one field of row 4
        row4.FinalDecision = "MANUAL_OVERRIDE";
        var (validAfterTamper, brokenIdAfterTamper) = await service.VerifyChainAsync();

        // Assert: tampered later row reported with its LogId
        Assert.False(validAfterTamper);
        Assert.Equal(4, brokenIdAfterTamper);
    }

    [Fact]
    public async Task AuditService_TamperingAfterLeadingLegacyRows_IsStillDetectedWithLogId()
    {
        // Arrange: leading legacy rows (null/empty PreviousHash) followed by a chained row and a tampered row.
        var service = new AuditService(forceInMemory: true);
        await service.VerifyChainAsync();

        var store = GetMemoryStore(service);
        store.Clear();

        store.Add(new AuditLogRecord
        {
            PreviousHash = null!,
            Log = new GateAuditLog
            {
                LogId = 10,
                Timestamp = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc),
                GateId = "Gate A1",
                PassportNumber = "TST200001",
                PassengerName = "Legacy Null",
                FlightNumber = "PK 785",
                BiometricCosineScore = 0.91,
                EclStatus = "CLEAR",
                ManifestStatus = "CONFIRMED",
                FinalDecision = "AUTO_CLEARED",
                Sha256Hash = "LEGACY_NULL_HASH"
            }
        });
        store.Add(new AuditLogRecord
        {
            PreviousHash = string.Empty,
            Log = new GateAuditLog
            {
                LogId = 11,
                Timestamp = new DateTime(2026, 1, 1, 8, 5, 0, DateTimeKind.Utc),
                GateId = "Gate A1",
                PassportNumber = "TST200002",
                PassengerName = "Legacy Empty",
                FlightNumber = "PK 785",
                BiometricCosineScore = 0.90,
                EclStatus = "CLEAR",
                ManifestStatus = "CONFIRMED",
                FinalDecision = "AUTO_CLEARED",
                Sha256Hash = "LEGACY_EMPTY_HASH"
            }
        });

        var row12 = new GateAuditLog
        {
            LogId = 12,
            Timestamp = new DateTime(2026, 2, 1, 9, 0, 0, DateTimeKind.Utc),
            GateId = "Gate A1",
            PassportNumber = "TST200003",
            PassengerName = "Chained Valid",
            FlightNumber = "PK 785",
            BiometricCosineScore = 0.93,
            EclStatus = "CLEAR",
            ManifestStatus = "CONFIRMED",
            FinalDecision = "AUTO_CLEARED"
        };
        row12.Sha256Hash = AuditHasher.ComputeHash(AuditHasher.GenesisHash, row12);

        var row13 = new GateAuditLog
        {
            LogId = 13,
            Timestamp = new DateTime(2026, 2, 1, 9, 5, 0, DateTimeKind.Utc),
            GateId = "Gate A1",
            PassportNumber = "TST200004",
            PassengerName = "Chained Tampered",
            FlightNumber = "PK 785",
            BiometricCosineScore = 0.89,
            EclStatus = "CLEAR",
            ManifestStatus = "CONFIRMED",
            FinalDecision = "AUTO_CLEARED"
        };
        row13.Sha256Hash = AuditHasher.ComputeHash(row12.Sha256Hash, row13);
        row13.PassportNumber = "TAMPERED";

        store.Add(new AuditLogRecord { Log = row12, PreviousHash = AuditHasher.GenesisHash });
        store.Add(new AuditLogRecord { Log = row13, PreviousHash = row12.Sha256Hash });

        // Act
        var (valid, firstBrokenLogId) = await service.VerifyChainAsync();

        // Assert
        Assert.False(valid);
        Assert.Equal(13, firstBrokenLogId);
    }

    [Fact]
    public void AuditHasher_GenesisHashAndComputeHash_AreDeterministic64CharHex()
    {
        // Assert genesis
        Assert.Equal(64, AuditHasher.GenesisHash.Length);
        Assert.Equal(new string('0', 64), AuditHasher.GenesisHash);

        // Arrange
        var ts = new DateTime(2026, 3, 10, 12, 30, 0, DateTimeKind.Utc);

        // Act
        string h1 = AuditHasher.ComputeHash(AuditHasher.GenesisHash, ts, "G1", "PK1", "PK785", 0.9, "CLEAR", "OK", "AUTO_CLEARED", null, null);
        string h2 = AuditHasher.ComputeHash(AuditHasher.GenesisHash, ts, "G1", "PK1", "PK785", 0.9, "CLEAR", "OK", "AUTO_CLEARED", null, null);

        // Assert
        Assert.Equal(64, h1.Length);
        Assert.Equal(h1, h2);
        Assert.Equal(h1, h1.ToLowerInvariant());
    }

    // -------------------------------------------------------------------------
    // PasswordHasher & AuthService (Services\Auth)
    // -------------------------------------------------------------------------

    [Fact]
    public void PasswordHasher_SamePassword_ProducesDifferentSaltsAndHashes()
    {
        // Act
        var (salt1, hash1) = PasswordHasher.HashPassword("StrongP@ss123");
        var (salt2, hash2) = PasswordHasher.HashPassword("StrongP@ss123");

        // Assert
        Assert.NotEqual(salt1, salt2);
        Assert.NotEqual(hash1, hash2);
        Assert.Equal(32, salt1.Length); // 16 bytes hex
        Assert.Equal(64, hash1.Length); // 32 bytes hex
    }

    [Fact]
    public void PasswordHasher_VerifyPassword_AcceptsCorrectAndRejectsWrongOrInvalid()
    {
        // Arrange
        var (salt, hash) = PasswordHasher.HashPassword("OfficerPass!9");

        // Assert
        Assert.True(PasswordHasher.VerifyPassword("OfficerPass!9", salt, hash));
        Assert.False(PasswordHasher.VerifyPassword("WrongPass", salt, hash));
        Assert.False(PasswordHasher.VerifyPassword("", salt, hash));
        Assert.False(PasswordHasher.VerifyPassword("OfficerPass!9", "not-hex!", hash));
        Assert.Throws<ArgumentException>(() => PasswordHasher.HashPassword(""));
    }

    [Fact]
    public async Task AuthService_LockoutAfterRepeatedFailures_AndUnlockAfterWindow()
    {
        // Arrange
        DateTime fakeNow = new(2026, 4, 1, 10, 0, 0, DateTimeKind.Utc);
        var auth = new AuthService(
            forceInMemory: true,
            utcNowProvider: () => fakeNow,
            useIsolatedInMemoryStore: true);

        // Act: 3 failed attempts trigger lockout
        var fail1 = await auth.LoginAsync("FIA-7841", "wrong1");
        var fail2 = await auth.LoginAsync("FIA-7841", "wrong2");
        var fail3 = await auth.LoginAsync("FIA-7841", "wrong3");

        // Assert
        Assert.False(fail1.IsSuccess);
        Assert.Contains("2 attempt", fail1.ErrorMessage);
        Assert.False(fail2.IsSuccess);
        Assert.Contains("1 attempt", fail2.ErrorMessage);
        Assert.False(fail3.IsSuccess);
        Assert.Contains("locked", fail3.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // Correct password while still locked must fail
        var whileLocked = await auth.LoginAsync("FIA-7841", "password");
        Assert.False(whileLocked.IsSuccess);
        Assert.Contains("locked", whileLocked.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // Advance past 5-minute lockout window
        fakeNow = fakeNow.AddMinutes(AuthService.LockoutMinutes + 1);
        var afterUnlock = await auth.LoginAsync("FIA-7841", "password");
        Assert.True(afterUnlock.IsSuccess);
        Assert.True(afterUnlock.UpgradedFromLegacy); // legacy SHA-256 upgraded to PBKDF2

        // Subsequent login uses upgraded PBKDF2 hash
        var secondLogin = await auth.LoginAsync("FIA-7841", "password");
        Assert.True(secondLogin.IsSuccess);
        Assert.False(secondLogin.UpgradedFromLegacy);
    }
}
