using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PakClear.Services.Audit
{
    public class AuditExportRow
    {
        public int LogId { get; set; }
        public DateTime TimestampUtc { get; set; }
        public string GateId { get; set; } = string.Empty;
        public string PassportNumber { get; set; } = string.Empty;
        public string PassengerName { get; set; } = string.Empty;
        public string FlightNumber { get; set; } = string.Empty;
        public double BiometricCosineScore { get; set; }
        public string FinalDecision { get; set; } = string.Empty;
        public string OfficerBadgeID { get; set; } = "—";
        public string OfficerNotes { get; set; } = "—";
        public string ShortHash { get; set; } = string.Empty;
        public string FullHash { get; set; } = string.Empty;
        public string PreviousHash { get; set; } = string.Empty;
    }

    public class AuditPdfMetadata
    {
        public string OfficerName { get; set; } = string.Empty;
        public string OfficerBadgeId { get; set; } = string.Empty;
        public string OfficerRole { get; set; } = string.Empty;
        public bool IsChainValid { get; set; }
        public int? FirstBrokenLogId { get; set; }
        public int TotalChainRecords { get; set; }
    }

    /// <summary>
    /// Exports filtered audit log rows to CSV (RFC 4180 escaped) and PDF (QuestPDF Community).
    /// </summary>
    public class AuditExportService
    {
        static AuditExportService()
        {
            QuestPDF.Settings.License = LicenseType.Community;
        }

        public static string EscapeCsv(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            bool mustQuote = value.Contains(',') ||
                             value.Contains('"') ||
                             value.Contains('\r') ||
                             value.Contains('\n');

            if (!mustQuote)
                return value;

            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        public void ExportToCsv(string filePath, IReadOnlyList<AuditExportRow> rows)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("File path is required.", nameof(filePath));

            var sb = new StringBuilder();
            sb.AppendLine("LogID,TimestampUTC,GateID,PassportNumber,PassengerName,FlightNumber,BiometricCosineScore,FinalDecision,OfficerBadgeID,OfficerNotes,PreviousHash,Sha256Hash");

            foreach (var row in rows)
            {
                string line = string.Join(",",
                    row.LogId.ToString(CultureInfo.InvariantCulture),
                    EscapeCsv(row.TimestampUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                    EscapeCsv(row.GateId),
                    EscapeCsv(row.PassportNumber),
                    EscapeCsv(row.PassengerName),
                    EscapeCsv(row.FlightNumber),
                    row.BiometricCosineScore.ToString("F3", CultureInfo.InvariantCulture),
                    EscapeCsv(row.FinalDecision),
                    EscapeCsv(row.OfficerBadgeID),
                    EscapeCsv(row.OfficerNotes),
                    EscapeCsv(row.PreviousHash),
                    EscapeCsv(row.FullHash));

                sb.AppendLine(line);
            }

            // UTF-8 with BOM so Excel opens special characters cleanly
            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        public void ExportToPdf(string filePath, IReadOnlyList<AuditExportRow> rows, AuditPdfMetadata metadata)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("File path is required.", nameof(filePath));

            QuestPDF.Settings.License = LicenseType.Community;

            string dateRangeText = rows.Count > 0
                ? $"{rows.Min(r => r.TimestampUtc):yyyy-MM-dd HH:mm:ss} UTC  to  {rows.Max(r => r.TimestampUtc):yyyy-MM-dd HH:mm:ss} UTC"
                : "No rows exported";

            string chainStatusText = metadata.IsChainValid
                ? $"VALID ({metadata.TotalChainRecords} total chain records verified)"
                : $"BROKEN at LogID {metadata.FirstBrokenLogId}";

            string chainBgHex = metadata.IsChainValid ? "#DCFCE7" : "#FEE2E2";
            string chainBorderHex = metadata.IsChainValid ? "#16A34A" : "#DC2626";
            string chainTextHex = metadata.IsChainValid ? "#166534" : "#991B1B";

            Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.Margin(24);
                    page.PageColor(Colors.White);
                    page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor("#0F172A"));

                    // Header
                    page.Header().Column(col =>
                    {
                        col.Spacing(4);

                        col.Item().Row(row =>
                        {
                            row.RelativeItem().Column(left =>
                            {
                                left.Item().Text("PakClear Audit Report").FontSize(18).Bold().FontColor("#064E3B");
                                left.Item().Text("Federal Investigation Agency (FIA) — Airport e-Gate Audit Trail").FontSize(9.5f).FontColor("#475569");
                            });

                            row.AutoItem().AlignRight().Column(right =>
                            {
                                right.Item().Text($"Generated: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC").FontSize(8.5f).FontColor("#475569");
                                right.Item().Text($"Officer: {metadata.OfficerName} ({metadata.OfficerBadgeId}) — {metadata.OfficerRole}").FontSize(8.5f).SemiBold();
                            });
                        });

                        col.Item().PaddingTop(4).Background("#F1F5F9").Border(1).BorderColor("#CBD5E1").Padding(8).Row(info =>
                        {
                            info.RelativeItem(2).Text(t =>
                            {
                                t.Span("Date Range: ").SemiBold();
                                t.Span(dateRangeText);
                            });

                            info.RelativeItem(1).AlignRight().Text(t =>
                            {
                                t.Span("Total Exported Rows: ").SemiBold();
                                t.Span(rows.Count.ToString(CultureInfo.InvariantCulture)).Bold();
                            });
                        });

                        col.Item().Background(chainBgHex).Border(1).BorderColor(chainBorderHex).Padding(7).Text(t =>
                        {
                            t.Span("Chain Verification Status (VerifyChainAsync): ").SemiBold().FontColor(chainTextHex);
                            t.Span(chainStatusText).Bold().FontColor(chainTextHex);
                        });
                    });

                    // Table Content
                    page.Content().PaddingTop(10).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(32);     // LogID
                            columns.ConstantColumn(96);     // Time UTC
                            columns.ConstantColumn(52);     // Gate
                            columns.ConstantColumn(68);     // Passport
                            columns.RelativeColumn(1.2f);   // Passenger
                            columns.RelativeColumn(1.4f);   // Decision
                            columns.ConstantColumn(62);     // Badge
                            columns.RelativeColumn(2.0f);   // Notes
                            columns.ConstantColumn(68);     // Hash (10)
                        });

                        table.Header(header =>
                        {
                            static IContainer HeaderCell(IContainer c) =>
                                c.Background("#0F172A").Padding(5).BorderBottom(1).BorderColor("#334155");

                            header.Cell().Element(HeaderCell).Text("ID").FontColor(Colors.White).Bold();
                            header.Cell().Element(HeaderCell).Text("Time (UTC)").FontColor(Colors.White).Bold();
                            header.Cell().Element(HeaderCell).Text("Gate").FontColor(Colors.White).Bold();
                            header.Cell().Element(HeaderCell).Text("Passport").FontColor(Colors.White).Bold();
                            header.Cell().Element(HeaderCell).Text("Passenger").FontColor(Colors.White).Bold();
                            header.Cell().Element(HeaderCell).Text("Decision").FontColor(Colors.White).Bold();
                            header.Cell().Element(HeaderCell).Text("Badge").FontColor(Colors.White).Bold();
                            header.Cell().Element(HeaderCell).Text("Officer Notes").FontColor(Colors.White).Bold();
                            header.Cell().Element(HeaderCell).Text("Hash (10)").FontColor(Colors.White).Bold();
                        });

                        if (rows.Count == 0)
                        {
                            table.Cell().ColumnSpan(9).Padding(14).AlignCenter()
                                .Text("No audit rows match the current filter criteria.")
                                .FontColor("#64748B");
                        }
                        else
                        {
                            for (int i = 0; i < rows.Count; i++)
                            {
                                AuditExportRow item = rows[i];
                                string bg = i % 2 == 0 ? "#FFFFFF" : "#F8FAFC";

                                IContainer BodyCell(IContainer c) =>
                                    c.Background(bg).BorderBottom(1).BorderColor("#E2E8F0").Padding(4);

                                table.Cell().Element(BodyCell).Text(item.LogId.ToString(CultureInfo.InvariantCulture));
                                table.Cell().Element(BodyCell).Text(item.TimestampUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                                table.Cell().Element(BodyCell).Text(item.GateId);
                                table.Cell().Element(BodyCell).Text(item.PassportNumber);
                                table.Cell().Element(BodyCell).Text(item.PassengerName);
                                table.Cell().Element(BodyCell).Text(item.FinalDecision);
                                table.Cell().Element(BodyCell).Text(item.OfficerBadgeID);
                                table.Cell().Element(BodyCell).Text(item.OfficerNotes);
                                table.Cell().Element(BodyCell).Text(item.ShortHash);
                            }
                        }
                    });

                    // Footer
                    page.Footer().AlignCenter().Text(text =>
                    {
                        text.Span("PakClear Audit Report  •  Page ").FontSize(8).FontColor("#64748B");
                        text.CurrentPageNumber().FontSize(8).FontColor("#64748B");
                        text.Span(" of ").FontSize(8).FontColor("#64748B");
                        text.TotalPages().FontSize(8).FontColor("#64748B");
                    });
                });
            }).GeneratePdf(filePath);
        }
    }
}