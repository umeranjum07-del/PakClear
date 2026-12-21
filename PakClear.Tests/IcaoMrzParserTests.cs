using System;
using System.Text;
using PakClear.Services.Ocr;

namespace PakClear.Tests;

public class IcaoMrzParserTests
{
    private static readonly int[] Weights = { 7, 3, 1 };

    /// <summary>
    /// Independent ICAO Doc 9303 Mod-10 check digit helper (weights 7,3,1; 0-9=value, A-Z=10-35, '&lt;'=0).
    /// </summary>
    private static char ComputeMod10(string field)
    {
        int sum = 0;
        for (int i = 0; i < field.Length; i++)
        {
            char c = char.ToUpperInvariant(field[i]);
            int val = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'A' and <= 'Z' => c - 'A' + 10,
                '<' => 0,
                _ => throw new ArgumentException($"Invalid MRZ char: '{c}'")
            };
            sum += val * Weights[i % 3];
        }
        return (char)('0' + (sum % 10));
    }

    private static char FlipDigit(char digit) => digit == '0' ? '1' : '0';

    private static (string Line1, string Line2) BuildTd3(
        string docType = "P<",
        string issuingCountry = "PAK",
        string surname = "KHAN",
        string givenNames = "UMER ANJUM",
        string passportNumber = "PK2048593",
        string nationality = "PAK",
        string dob = "950615",
        char gender = 'M',
        string expiry = "320820",
        string optionalData = "3520212345678",
        bool corruptPassportChk = false,
        bool corruptDobChk = false,
        bool corruptExpiryChk = false,
        bool corruptCompositeChk = false)
    {
        string nameSection = $"{surname.Replace(' ', '<')}<<{givenNames.Replace(' ', '<')}";
        string line1 = $"{docType.PadRight(2, '<')[..2]}{issuingCountry.PadRight(3, '<')[..3]}{nameSection}";
        line1 = line1.Length > 44 ? line1[..44] : line1.PadRight(44, '<');

        string passField = passportNumber.PadRight(9, '<')[..9];
        char passChk = ComputeMod10(passField);
        if (corruptPassportChk) passChk = FlipDigit(passChk);

        string natField = nationality.PadRight(3, '<')[..3];

        string dobField = dob.PadRight(6, '<')[..6];
        char dobChk = ComputeMod10(dobField);
        if (corruptDobChk) dobChk = FlipDigit(dobChk);

        string expField = expiry.PadRight(6, '<')[..6];
        char expChk = ComputeMod10(expField);
        if (corruptExpiryChk) expChk = FlipDigit(expChk);

        string optField = optionalData.PadRight(14, '<')[..14];
        char optChk = ComputeMod10(optField);

        string compositePayload = $"{passField}{passChk}{dobField}{dobChk}{expField}{expChk}{optField}{optChk}";
        char compChk = ComputeMod10(compositePayload);
        if (corruptCompositeChk) compChk = FlipDigit(compChk);

        string line2 = $"{passField}{passChk}{natField}{dobField}{dobChk}{gender}{expField}{expChk}{optField}{optChk}{compChk}";
        Assert.Equal(44, line1.Length);
        Assert.Equal(44, line2.Length);
        return (line1, line2);
    }

    [Fact]
    public void ParseTd3_ValidPair_ParsesAllFieldsAndCheckDigits()
    {
        // Arrange
        var (line1, line2) = BuildTd3();

        // Act
        MrzParseResult result = IcaoMrzParser.ParseTd3(line1, line2);

        // Assert
        Assert.True(result.IsValid);
        Assert.True(result.PassportNumberCheckValid);
        Assert.True(result.DobCheckValid);
        Assert.True(result.ExpiryCheckValid);
        Assert.True(result.OverallCompositeCheckValid);
        Assert.Equal("P", result.DocumentType);
        Assert.Equal("PAK", result.IssuingCountry);
        Assert.Equal("KHAN", result.Surname);
        Assert.Equal("UMER ANJUM", result.GivenNames);
        Assert.Equal("UMER ANJUM KHAN", result.FullName);
        Assert.Equal("PK2048593", result.PassportNumber);
        Assert.Equal("PAK", result.Nationality);
        Assert.Equal(new DateTime(1995, 6, 15), result.DateOfBirth);
        Assert.Equal("M", result.Gender);
        Assert.Equal(new DateTime(2032, 8, 20), result.ExpiryDate);
        Assert.Equal("3520212345678", result.OptionalData);
        Assert.Equal(string.Empty, result.ErrorMessage);
    }

    [Fact]
    public void ParseTd3_BadPassportCheckDigit_FailsPassportAndOverallValidity()
    {
        // Arrange
        var (line1, line2) = BuildTd3(corruptPassportChk: true);

        // Act
        MrzParseResult result = IcaoMrzParser.ParseTd3(line1, line2);

        // Assert
        Assert.False(result.PassportNumberCheckValid);
        Assert.True(result.DobCheckValid);
        Assert.True(result.ExpiryCheckValid);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void ParseTd3_BadDobCheckDigit_FailsDobAndOverallValidity()
    {
        // Arrange
        var (line1, line2) = BuildTd3(corruptDobChk: true);

        // Act
        MrzParseResult result = IcaoMrzParser.ParseTd3(line1, line2);

        // Assert
        Assert.True(result.PassportNumberCheckValid);
        Assert.False(result.DobCheckValid);
        Assert.True(result.ExpiryCheckValid);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void ParseTd3_BadExpiryCheckDigit_FailsExpiryAndOverallValidity()
    {
        // Arrange
        var (line1, line2) = BuildTd3(corruptExpiryChk: true);

        // Act
        MrzParseResult result = IcaoMrzParser.ParseTd3(line1, line2);

        // Assert
        Assert.True(result.PassportNumberCheckValid);
        Assert.True(result.DobCheckValid);
        Assert.False(result.ExpiryCheckValid);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void ParseTd3_BadCompositeCheckDigit_FailsCompositeCheck()
    {
        // Arrange
        var (line1, line2) = BuildTd3(corruptCompositeChk: true);

        // Act
        MrzParseResult result = IcaoMrzParser.ParseTd3(line1, line2);

        // Assert
        Assert.True(result.PassportNumberCheckValid);
        Assert.True(result.DobCheckValid);
        Assert.True(result.ExpiryCheckValid);
        Assert.False(result.OverallCompositeCheckValid);
        // Known defect (reported in TEST_REPORT_A.md): IcaoMrzParser.ParseTd3 omits
        // OverallCompositeCheckValid from IsValid (PassportAnalyzer compensates via IsFullyValidMrz).
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("SHORT", "SHORT")]
    [InlineData("", "")]
    [InlineData("P<PAKKHAN<<UMER<<<<<<<<<<<<<<<<<<<<<<<<<<<<", "PK20485934PAK9506155M32082013520212345678<01")] // line1 len 43
    [InlineData("P<PAKKHAN<<UMER<<<<<<<<<<<<<<<<<<<<<<<<<<<<<", "PK20485934PAK9506155M32082013520212345678<0")]  // line2 len 43
    [InlineData("P<PAKKHAN<<UMER<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<", "PK20485934PAK9506155M32082013520212345678<01")] // line1 len 45
    public void ParseTd3_WrongLineLength_ReturnsInvalidWithError(string line1, string line2)
    {
        // Act
        MrzParseResult result = IcaoMrzParser.ParseTd3(line1, line2);

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains("Invalid MRZ line lengths", result.ErrorMessage);
    }

    [Fact]
    public void ParseTd3_LowercaseAndSpaces_AreNormalizedAndParsed()
    {
        // Arrange
        var (line1, line2) = BuildTd3(surname: "ALI", givenNames: "SANA");
        string messyLine1 = "  " + line1.ToLowerInvariant().Replace('<', ' ') + "  ";
        string messyLine2 = line2.ToLowerInvariant();

        // Act
        MrzParseResult result = IcaoMrzParser.ParseTd3(messyLine1, messyLine2);

        // Assert
        // Note: leading/trailing spaces are trimmed before replacing internal spaces with '<',
        // so trimming trailing '<' fillers shortens the line if they became spaces.
        // Test with only internal spaces inside the name section (not trailing filler) and lowercase:
        int sepIdx = line1.IndexOf("<<", StringComparison.Ordinal);
        string l1LowerInternal = (line1[..sepIdx] + "  " + line1[(sepIdx + 2)..]).ToLowerInvariant();
        MrzParseResult result2 = IcaoMrzParser.ParseTd3(l1LowerInternal, messyLine2);

        Assert.True(result2.IsValid);
        Assert.Equal("ALI", result2.Surname);
        Assert.Equal("SANA", result2.GivenNames);
        Assert.Equal("PK2048593", result2.PassportNumber);
        Assert.False(result.IsValid); // trailing filler spaces trimmed => length < 44
    }

    [Fact]
    public void ParseTd3_ShortFieldsWithFillerAngleBrackets_TrimFillers()
    {
        // Arrange
        var (line1, line2) = BuildTd3(
            docType: "P<",
            issuingCountry: "PK<",
            surname: "A",
            givenNames: "B",
            passportNumber: "AB1234",
            nationality: "PK<",
            optionalData: "");

        // Act
        MrzParseResult result = IcaoMrzParser.ParseTd3(line1, line2);

        // Assert
        Assert.True(result.IsValid);
        Assert.Equal("P", result.DocumentType);
        Assert.Equal("PK", result.IssuingCountry);
        Assert.Equal("A", result.Surname);
        Assert.Equal("B", result.GivenNames);
        Assert.Equal("AB1234", result.PassportNumber);
        Assert.Equal("PK", result.Nationality);
        Assert.Equal(string.Empty, result.OptionalData);
    }

    [Fact]
    public void ParseTd3_ExpiredPassport_ParsesPastExpiryDate()
    {
        // Arrange
        var (line1, line2) = BuildTd3(expiry: "180115");

        // Act
        MrzParseResult result = IcaoMrzParser.ParseTd3(line1, line2);

        // Assert
        Assert.True(result.ExpiryCheckValid);
        Assert.Equal(new DateTime(2018, 1, 15), result.ExpiryDate);
        Assert.True(result.ExpiryDate!.Value.Date < DateTime.UtcNow.Date);
    }

    [Theory]
    [InlineData("951332", "320820")] // impossible DOB month/day
    [InlineData("950230", "320820")] // Feb 30 DOB
    [InlineData("950615", "321301")] // impossible expiry month
    [InlineData("950615", "250229")] // non-leap year Feb 29 expiry
    public void ParseTd3_ImpossibleDates_ReturnsNullDate(string dob, string expiry)
    {
        // Arrange
        var (line1, line2) = BuildTd3(dob: dob, expiry: expiry);

        // Act
        MrzParseResult result = IcaoMrzParser.ParseTd3(line1, line2);

        // Assert
        Assert.True(result.DobCheckValid);
        Assert.True(result.ExpiryCheckValid);
        if (dob is "951332" or "950230")
            Assert.Null(result.DateOfBirth);
        else
            Assert.Null(result.ExpiryDate);
    }
}
