using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PakClear.Services.Ecl;

namespace PakClear.Tests;

public class EclCsvImporterTests
{
    [Fact]
    public void ParseCsv_QuotedFieldsWithCommasAndEscapedQuotes_ParsesProperly()
    {
        // Arrange
        string csv = "Name,Note\n\"Rashid, Tariq\",\"Said \"\"stop\"\" immediately\"\n";

        // Act
        List<string[]> rows = EclCsvImporter.ParseCsv(csv);

        // Assert
        Assert.Equal(2, rows.Count);
        Assert.Equal(new[] { "Rashid, Tariq", "Said \"stop\" immediately" }, rows[1]);
    }

    [Fact]
    public void ParseCsv_LineBreaksInsideQuotes_PreservesSingleField()
    {
        // Arrange
        string csv = "A,B\n1,\"line1\nline2\"\n2,\"r1\r\nr2\"";

        // Act
        List<string[]> rows = EclCsvImporter.ParseCsv(csv);

        // Assert
        Assert.Equal(3, rows.Count);
        Assert.Equal("line1\nline2", rows[1][1]);
        Assert.Equal("r1\r\nr2", rows[2][1]);
    }

    [Fact]
    public void ParseCsv_BomBlankLinesAndNoTrailingNewline_HandledCleanly()
    {
        // Arrange
        string csv = "\uFEFFPassport,Name\r\nPK1234567,Ali\r\n\r\nPK7654321,Sara";

        // Act
        List<string[]> rows = EclCsvImporter.ParseCsv(csv);

        // Assert
        Assert.Equal(4, rows.Count);
        Assert.Equal("Passport", rows[0][0]); // BOM stripped
        Assert.Equal(new[] { "PK1234567", "Ali" }, rows[1]);
        Assert.Equal(new[] { "" }, rows[2]); // blank line preserved as single empty cell (ImportAsync skips it)
        Assert.Equal(new[] { "PK7654321", "Sara" }, rows[3]);
    }

    [Fact]
    public void ParseCsv_EmptyInput_ReturnsNoRows()
    {
        // Act
        List<string[]> rows = EclCsvImporter.ParseCsv(string.Empty);

        // Assert
        Assert.Empty(rows);
    }

    private static string FindSampleEclCsvPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "Assets", "sample_ecl.csv");
            if (File.Exists(candidate))
                return candidate;

            directory = directory.Parent;
        }

        throw new FileNotFoundException(
            $"Could not find Assets{Path.DirectorySeparatorChar}sample_ecl.csv searching upward from {AppContext.BaseDirectory}");
    }

    [Fact]
    public void ParseCsv_SampleEclCsv_ParsesHeaderAndFiveRows()
    {
        // Arrange: locate Assets\sample_ecl.csv by walking up from the test output dir
        string samplePath = FindSampleEclCsvPath();

        string text = File.ReadAllText(samplePath, Encoding.UTF8);

        // Act
        List<string[]> rows = EclCsvImporter.ParseCsv(text);

        // Assert
        Assert.Equal(6, rows.Count); // 1 header + 5 data rows
        Assert.Equal("PassportNumber", rows[0][0]);
        Assert.Equal("PK7712001", rows[1][0]);
        Assert.Equal("PK7712005", rows[5][0]);
        Assert.Equal("Rashid, Tariq", rows[5][2]);
        Assert.Equal("Interpol red notice, contact Islamabad NCB", rows[5][7]);

        for (int i = 1; i < rows.Count; i++)
            Assert.Equal(8, rows[i].Length);
    }
}
