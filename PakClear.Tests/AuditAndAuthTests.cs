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
