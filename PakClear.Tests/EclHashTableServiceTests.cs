using System.Collections.Generic;
using System.Reflection;
using PakClear.DSA.HashTable;
using PakClear.Models;

namespace PakClear.Tests;

public class EclHashTableServiceTests
{
    private static CustomHashTable<string, EclWatchlistEntry> GetEducationalTable(EclHashTableService service)
    {
        FieldInfo? field = typeof(EclHashTableService).GetField(
            "_educationalEclTable",
            BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        return (CustomHashTable<string, EclWatchlistEntry>)field!.GetValue(service)!;
    }

    private static EclWatchlistEntry MakeEntry(string passport, string name = "Test Person", bool isActive = true) => new()
    {
        PassportNumber = passport,
        FullName = name,
        OffenseCategory = "Test",
        IssuingAgency = "FIA",
        FirReference = "FIR-1",
        RestrictionLevel = "OFFLOAD_AND_DETAIN",
        IsActive = isActive
    };

    [Fact]
    public void LoadEclData_CalledTwice_FullyReplacesBothMainAndEducationalTables()
    {
        // Arrange
        var service = new EclHashTableService();
        var firstBatch = new List<EclWatchlistEntry>
        {
            MakeEntry("PK1111111", "First A"),
            MakeEntry("PK2222222", "First B")
        };
        var secondBatch = new List<EclWatchlistEntry>
        {
            MakeEntry("PK3333333", "Second A")
        };

        // Act
        service.LoadEclData(firstBatch);
        var eduTable = GetEducationalTable(service);
        Assert.Equal(2, service.EclEntryCount);
        Assert.Equal(2, eduTable.Count);
        Assert.True(service.CheckEclWatchlist("PK1111111").IsFlagged);
        Assert.True(eduTable.ContainsKey("PK1111111"));

        service.LoadEclData(secondBatch);

        // Assert: first list is completely gone in BOTH tables
        Assert.Equal(1, service.EclEntryCount);
        Assert.Equal(1, eduTable.Count);

        Assert.False(service.CheckEclWatchlist("PK1111111").IsFlagged);
        Assert.False(service.CheckEclWatchlist("PK2222222").IsFlagged);
        Assert.True(service.CheckEclWatchlist("PK3333333").IsFlagged);

        Assert.False(eduTable.ContainsKey("PK1111111"));
        Assert.False(eduTable.ContainsKey("PK2222222"));
        Assert.True(eduTable.ContainsKey("PK3333333"));
    }

    [Fact]
    public void CheckEclWatchlist_CaseInsensitiveAndTrimmed_FindsEntry()
    {
        // Arrange
        var service = new EclHashTableService();
        service.LoadEclData(new[] { MakeEntry("  PK9918234  ", "Tariq Mehmood") });

        // Act
        var (flaggedLower, entryLower, _) = service.CheckEclWatchlist("pk9918234");
        var (flaggedMixed, entryMixed, _) = service.CheckEclWatchlist("  Pk9918234 ");

        // Assert
        Assert.True(flaggedLower);
        Assert.Equal("Tariq Mehmood", entryLower!.FullName);
        Assert.True(flaggedMixed);
        Assert.Equal("Tariq Mehmood", entryMixed!.FullName);
    }

    [Fact]
    public void LoadEclData_InactiveEntries_AreExcludedFromBothTables()
    {
        // Arrange
        var service = new EclHashTableService();
        service.LoadEclData(new[]
        {
            MakeEntry("PK1000001", "Active Person", isActive: true),
            MakeEntry("PK1000002", "Inactive Person", isActive: false)
        });

        // Act
        var eduTable = GetEducationalTable(service);

        // Assert
        Assert.Equal(1, service.EclEntryCount);
        Assert.Equal(1, eduTable.Count);
        Assert.True(service.CheckEclWatchlist("PK1000001").IsFlagged);
        Assert.False(service.CheckEclWatchlist("PK1000002").IsFlagged);
        Assert.False(eduTable.ContainsKey("PK1000002"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void CheckEclWatchlist_NullOrWhitespace_ReturnsNotFlagged(string? input)
    {
        // Arrange
        var service = new EclHashTableService();
        service.LoadEclData(new[] { MakeEntry("PK9918234") });

        // Act
        var (flagged, entry, _) = service.CheckEclWatchlist(input!);

        // Assert
        Assert.False(flagged);
        Assert.Null(entry);
    }
}
