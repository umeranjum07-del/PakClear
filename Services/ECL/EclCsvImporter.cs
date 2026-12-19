using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PakClear.Models;

namespace PakClear.Services.Ecl
{
    public sealed class EclImportSummary
    {
        public int TotalRows { get; set; }
        public int Added { get; set; }
        public int Skipped { get; set; }
        public List<string> Errors { get; } = new();

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Rows read: {TotalRows}");
            sb.AppendLine($"Added: {Added}");
            sb.AppendLine($"Skipped (already on the list): {Skipped}");
            sb.AppendLine($"Errors: {Errors.Count}");
            foreach (string err in Errors.Take(10)) sb.AppendLine("  - " + err);
            if (Errors.Count > 10) sb.AppendLine($"  ... and {Errors.Count - 10} more");
            return sb.ToString().TrimEnd();
        }
    }

    public static class EclCsvImporter
    {
        private static readonly string[] Required = { "PassportNumber", "FullName", "OffenseCategory", "IssuingAgency", "FirReference" };

        public static async Task<EclImportSummary> ImportAsync(string path, string changedBy)
        {
            var summary = new EclImportSummary();
            string text = await File.ReadAllTextAsync(path, Encoding.UTF8);
            List<string[]> rows = ParseCsv(text);

            if (rows.Count == 0)
            {
                summary.Errors.Add("The file is empty.");
                return summary;
            }

            string[] header = rows[0].Select(h => h.Trim()).ToArray();
            var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < header.Length; i++) index[header[i]] = i;

            foreach (string col in Required)
            {
                if (!index.ContainsKey(col))
                {
                    summary.Errors.Add($"Missing required column '{col}'. Expected header: PassportNumber, CNIC, FullName, OffenseCategory, IssuingAgency, FirReference, RestrictionLevel, ReasonNotes");
                    return summary;
                }
            }

            string Cell(string[] row, string col) => index.TryGetValue(col, out int i) && i < row.Length ? row[i] : string.Empty;

            var valid = new List<EclWatchlistEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int r = 1; r < rows.Count; r++)
            {
                string[] row = rows[r];
                if (row.All(string.IsNullOrWhiteSpace)) continue;

                summary.TotalRows++;
                int lineNumber = r + 1;

                var entry = new EclWatchlistEntry
                {
                    PassportNumber = Cell(row, "PassportNumber"),
                    CNIC = Cell(row, "CNIC"),
                    FullName = Cell(row, "FullName"),
                    OffenseCategory = Cell(row, "OffenseCategory"),
                    IssuingAgency = Cell(row, "IssuingAgency"),
                    FirReference = Cell(row, "FirReference"),
                    RestrictionLevel = string.IsNullOrWhiteSpace(Cell(row, "RestrictionLevel")) ? "OFFLOAD_AND_DETAIN" : Cell(row, "RestrictionLevel"),
                    ReasonNotes = Cell(row, "ReasonNotes")
                };

                string? error = EclValidator.Validate(entry);
                if (error != null)
                {
                    summary.Errors.Add($"Line {lineNumber}: {error}");
                    continue;
                }

                if (!seen.Add(entry.PassportNumber))
                {
                    summary.Skipped++;
                    continue;
                }

                valid.Add(entry);
            }

            if (valid.Count > 0)
            {
                var (added, skipped) = await EclRepository.ImportAsync(valid, changedBy);
                summary.Added = added;
                summary.Skipped += skipped;
            }

            return summary;
        }

        /// <summary>Small CSV reader: quoted fields, commas and line breaks inside quotes, "" as an escaped quote.</summary>
        public static List<string[]> ParseCsv(string text)
        {
            var rows = new List<string[]>();
            var row = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else field.Append(c);
                    continue;
                }

                if (c == '"') inQuotes = true;
                else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
                else if (c == '\r') { /* ignore, handled by \n */ }
                else if (c == '\n')
                {
                    row.Add(field.ToString()); field.Clear();
                    rows.Add(row.ToArray()); row.Clear();
                }
                else field.Append(c);
            }

            if (field.Length > 0 || row.Count > 0)
            {
                row.Add(field.ToString());
                rows.Add(row.ToArray());
            }

            if (rows.Count > 0 && rows[0].Length > 0 && rows[0][0].Length > 0 && rows[0][0][0] == '\uFEFF')
                rows[0][0] = rows[0][0].Substring(1);

            return rows;
        }
    }
}
