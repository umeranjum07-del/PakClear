using PakClear.Models;
using PakClear.Services.Ecl;

namespace PakClear.Tests;

public class EclValidatorTests
{
    private static EclWatchlistEntry ValidEntry() => new()
    {
        PassportNumber = "PK1234567",
        CNIC = "35202-1234567-1",
        FullName = "Imran Sheikh",
        OffenseCategory = "Financial Crime",
        IssuingAgency = "NAB",
        FirReference = "NAB-REF-2026/101",
        RestrictionLevel = "OFFLOAD_AND_DETAIN",
        ReasonNotes = "Pending reference"
    };

    [Fact]
    public void Validate_ValidEntry_ReturnsNull()
    {
        // Arrange
        var entry = ValidEntry();

        // Act
        string? error = EclValidator.Validate(entry);

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData("PassportNumber")]
    [InlineData("FullName")]
    [InlineData("OffenseCategory")]
    [InlineData("IssuingAgency")]
    [InlineData("FirReference")]
    public void Validate_MissingRequiredField_ReturnsError(string field)
    {
        // Arrange
        var entry = ValidEntry();
        switch (field)
        {
            case "PassportNumber": entry.PassportNumber = "   "; break;
            case "FullName": entry.FullName = ""; break;
            case "OffenseCategory": entry.OffenseCategory = " "; break;
            case "IssuingAgency": entry.IssuingAgency = ""; break;
            case "FirReference": entry.FirReference = "  "; break;
        }

        // Act
        string? error = EclValidator.Validate(entry);

        // Assert
        Assert.NotNull(error);
    }

    [Fact]
    public void Validate_FullNameOver150Chars_ReturnsError()
    {
        // Arrange
        var entry = ValidEntry();
        entry.FullName = new string('A', 151);

        // Act
        string? error = EclValidator.Validate(entry);

        // Assert
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("PK123")]          // too short (5)
    [InlineData("PK12345678901")]  // too long (13)
    [InlineData("PK-12345")]       // dash
    [InlineData("PK 12345")]       // internal space
    public void Validate_BadPassportFormat_ReturnsError(string passport)
    {
        // Arrange
        var entry = ValidEntry();
        entry.PassportNumber = passport;

        // Act
        string? error = EclValidator.Validate(entry);

        // Assert
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("35202-1234567-1", true)]
    [InlineData("3520212345671", true)]
    [InlineData(null, true)]
    [InlineData("   ", true)]
    [InlineData("35202-123456-1", false)]
    [InlineData("352021234567", false)]
    [InlineData("35202-1234567-A", false)]
    public void Validate_CnicFormats_ValidateCorrectly(string? cnic, bool expectedValid)
    {
        // Arrange
        var entry = ValidEntry();
        entry.CNIC = cnic;

        // Act
        string? error = EclValidator.Validate(entry);

        // Assert
        if (expectedValid)
            Assert.Null(error);
        else
            Assert.NotNull(error);
    }

    [Theory]
    [InlineData("OFFLOAD_AND_DETAIN", true)]
    [InlineData("INTERROGATE_ONLY", true)]
    [InlineData("TRAVEL_BAN", true)]
    [InlineData("  travel_ban  ", true)]
    [InlineData("UNKNOWN_LEVEL", false)]
    [InlineData("", false)]
    public void Validate_RestrictionLevels_ValidateCorrectly(string level, bool expectedValid)
    {
        // Arrange
        var entry = ValidEntry();
        entry.RestrictionLevel = level;

        // Act
        string? error = EclValidator.Validate(entry);

        // Assert
        if (expectedValid)
            Assert.Null(error);
        else
            Assert.NotNull(error);
    }

    [Fact]
    public void Validate_TrimsAndUppercasesFieldsInPlace()
    {
        // Arrange
        var entry = new EclWatchlistEntry
        {
            PassportNumber = "  pk1234567  ",
            CNIC = "   ",
            FullName = "  Imran Sheikh  ",
            OffenseCategory = "  Fraud ",
            IssuingAgency = " FIA ",
            FirReference = " FIR-1 ",
            RestrictionLevel = "  interrogate_only ",
            ReasonNotes = "   "
        };

        // Act
        string? error = EclValidator.Validate(entry);

        // Assert
        Assert.Null(error);
        Assert.Equal("PK1234567", entry.PassportNumber);
        Assert.Null(entry.CNIC);
        Assert.Equal("Imran Sheikh", entry.FullName);
        Assert.Equal("Fraud", entry.OffenseCategory);
        Assert.Equal("FIA", entry.IssuingAgency);
        Assert.Equal("FIR-1", entry.FirReference);
        Assert.Equal("INTERROGATE_ONLY", entry.RestrictionLevel);
        Assert.Null(entry.ReasonNotes);
    }
}
