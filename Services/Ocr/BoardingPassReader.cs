using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using PakClear.Common;
using Tesseract;

namespace PakClear.Services.Ocr
{
    /// <summary>
    /// Module D Boarding Pass OCR reader implementing <see cref="IBoardingPassReader"/> (PRD Section 9 D-8).
    /// Applies grayscale + Otsu preprocessing, runs Tesseract 5.2.0 when tessdata is available,
    /// parses IATA BCBP payloads or normal boarding pass text via regex, and falls back gracefully
    /// to manual entry when tessdata is absent or extraction confidence is low.
    /// </summary>
    public class BoardingPassReader : IBoardingPassReader
    {
        private static readonly Regex FlightRegex = new(@"\b([A-Z]{2})\s?-?\s?(\d{3,4})\b", RegexOptions.Compiled);
        private static readonly Regex ExplicitPnrRegex = new(@"\b(?:PNR|BOOKING(?:\s+REF)?|REF|CONFIRMATION)[:\s#-]*([A-Z0-9]{6})\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex GenericPnrRegex = new(@"\b([A-Z0-9]{6})\b", RegexOptions.Compiled);
        private static readonly Regex SeatRegex = new(@"\b(?:SEAT[:\s]*)?(\d{1,2}[A-F])\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex NameRegex = new(@"(?:PASSENGER|NAME|PAX)[:\s]+([A-Z][A-Za-z'\-]+(?:\s+[A-Z][A-Za-z'\-]+){1,3})", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex SlashNameRegex = new(@"\b([A-Z]{2,20})/([A-Z]{2,20})\b", RegexOptions.Compiled);

        private static readonly HashSet<string> PnrStopWords = new(StringComparer.OrdinalIgnoreCase)
        {
            "FLIGHT", "STATUS", "BOARDI", "PASSPORT", "TICKET", "AIRWAY", "QATARA", "EMIRAT",
            "CANCEL", "DEPART", "ORIGIN", "ISLAM", "LAHORE", "KARACH", "FEMALE", "NUMBER"
        };

        public string? TessdataPathOverride { get; set; }

        public Task<BoardingPassData> ReadAsync(Bitmap boardingPassImage)
        {
            if (boardingPassImage == null)
                throw new ArgumentNullException(nameof(boardingPassImage));

            return Task.Run(() =>
            {
                using Bitmap preprocessed = ImagePreprocessor.PreprocessForOcr(boardingPassImage);
                string? tessdataDir = ResolveTessdataDirectory();

                if (tessdataDir == null)
                {
                    return new BoardingPassData
                    {
                        UsedManualFallback = true,
                        OverallConfidence = 0.0,
                        StatusMessage = "Tesseract tessdata/eng.traineddata not found. Image preprocessed; please enter boarding pass details manually or paste raw/BCBP text."
                    };
                }

                try
                {
                    using var engine = new TesseractEngine(tessdataDir, "eng", EngineMode.Default);
                    using var ms = new MemoryStream();
                    preprocessed.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    using var pix = Pix.LoadFromMemory(ms.ToArray());
                    using var page = engine.Process(pix, PageSegMode.Auto);

                    string rawText = page.GetText() ?? string.Empty;
                    double meanConfidence = Math.Clamp(page.GetMeanConfidence(), 0.0, 1.0);

                    var parsed = ParseText(rawText, meanConfidence);
                    if (string.IsNullOrWhiteSpace(parsed.FlightNumber) ||
                        string.IsNullOrWhiteSpace(parsed.Pnr) ||
                        string.IsNullOrWhiteSpace(parsed.SeatNumber))
                    {
                        parsed.UsedManualFallback = true;
                        parsed.StatusMessage = $"Partial OCR read (mean confidence {meanConfidence:P0}). Complete missing fields manually.";
                    }
                    else
                    {
                        parsed.StatusMessage = $"Tesseract OCR extracted boarding pass (mean confidence {meanConfidence:P0}).";
                    }

                    return parsed;
                }
                catch (Exception ex)
                {
                    return new BoardingPassData
                    {
                        UsedManualFallback = true,
                        OverallConfidence = 0.0,
                        StatusMessage = $"OCR engine unavailable ({ex.Message}). Switched to manual entry fallback."
                    };
                }
            });
        }

        /// <summary>
        /// Extracts flight number, PNR, seat, and passenger name from raw OCR text or an IATA BCBP PDF417/QR string.
        /// </summary>
        public BoardingPassData ParseText(string rawText, double ocrBaseConfidence = 0.90)
        {
            var data = new BoardingPassData
            {
                RawText = rawText ?? string.Empty
            };

            if (string.IsNullOrWhiteSpace(rawText))
            {
                data.UsedManualFallback = true;
                data.StatusMessage = "Empty boarding pass text. Please enter fields manually.";
                return data;
            }

            // 1. Try IATA BCBP PDF417/QR format (starts with M1...)
            if (TryParseIataBcbp(rawText, data))
            {
                return data;
            }

            // 2. Standard OCR regex extraction
            string upper = rawText.ToUpperInvariant();

            // Flight Number: ([A-Z]{2}\s?\d{3,4})
            var flightMatch = FlightRegex.Match(upper);
            if (flightMatch.Success)
            {
                string carrier = flightMatch.Groups[1].Value;
                string num = flightMatch.Groups[2].Value.TrimStart('0');
                if (string.IsNullOrEmpty(num)) num = flightMatch.Groups[2].Value;
                data.FlightNumber = $"{carrier} {flightMatch.Groups[2].Value}";
                data.FlightConfidence = Math.Round(0.92 * ocrBaseConfidence, 2);
            }

            // PNR: explicit label first, then mixed alphanumeric 6-char candidate
            var explicitPnr = ExplicitPnrRegex.Match(upper);
            if (explicitPnr.Success)
            {
                data.Pnr = explicitPnr.Groups[1].Value.ToUpperInvariant();
                data.PnrConfidence = Math.Round(0.95 * ocrBaseConfidence, 2);
            }
            else
            {
                foreach (Match m in GenericPnrRegex.Matches(upper))
                {
                    string candidate = m.Groups[1].Value;
                    if (PnrStopWords.Contains(candidate)) continue;
                    // Prefer tokens containing both letters and digits (like PKR982, PIA482, EMR741)
                    bool hasLetter = candidate.Any(char.IsLetter);
                    bool hasDigit = candidate.Any(char.IsDigit);
                    if (hasLetter && hasDigit)
                    {
                        data.Pnr = candidate;
                        data.PnrConfidence = Math.Round(0.85 * ocrBaseConfidence, 2);
                        break;
                    }
                }
            }

            // Seat: \d{1,2}[A-F] (skip matches inside flight number)
            foreach (Match sm in SeatRegex.Matches(upper))
            {
                string candidate = sm.Groups[1].Value.ToUpperInvariant();
                if (!string.IsNullOrEmpty(data.FlightNumber) &&
                    data.FlightNumber.Replace(" ", "").Contains(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (candidate.Length == 2) candidate = "0" + candidate; // Normalize 3A -> 03A
                data.SeatNumber = candidate;
                data.SeatConfidence = Math.Round(0.90 * ocrBaseConfidence, 2);
                break;
            }

            // Passenger Name
            var nameMatch = NameRegex.Match(rawText);
            if (nameMatch.Success)
            {
                data.PassengerName = NormalizeDisplayName(nameMatch.Groups[1].Value);
                data.NameConfidence = Math.Round(0.88 * ocrBaseConfidence, 2);
            }
            else
            {
                var slashMatch = SlashNameRegex.Match(upper);
                if (slashMatch.Success)
                {
                    data.PassengerName = NormalizeDisplayName($"{slashMatch.Groups[2].Value} {slashMatch.Groups[1].Value}");
                    data.NameConfidence = Math.Round(0.86 * ocrBaseConfidence, 2);
                }
            }

            double[] scores = { data.FlightConfidence, data.PnrConfidence, data.SeatConfidence, data.NameConfidence };
            int foundFields = scores.Count(s => s > 0);
            data.OverallConfidence = Math.Round(scores.Average(), 2);
            data.UsedManualFallback = string.IsNullOrEmpty(data.FlightNumber) || string.IsNullOrEmpty(data.Pnr) || string.IsNullOrEmpty(data.SeatNumber) || foundFields < 3;
            data.StatusMessage = data.UsedManualFallback
                ? "Partial boarding pass extraction. Please verify or fill missing fields manually."
                : "Boarding pass fields extracted successfully.";

            return data;
        }

        private static bool TryParseIataBcbp(string rawText, BoardingPassData data)
        {
            // Example IATA BCBP: M1KHAN/AYESHA         EPKR982 KHIISBPK 0301 142Y014B0001 100
            string trimmed = rawText.Trim();
            int m1Idx = trimmed.IndexOf("M1", StringComparison.Ordinal);
            if (m1Idx < 0 || trimmed.Length - m1Idx < 56)
                return false;

            string bcbp = trimmed.Substring(m1Idx);
            if (!bcbp.StartsWith("M1", StringComparison.Ordinal))
                return false;

            try
            {
                string nameField = bcbp.Substring(2, 20).Trim();
                if (nameField.Contains('/'))
                {
                    var parts = nameField.Split('/', 2);
                    data.PassengerName = NormalizeDisplayName($"{parts[1]} {parts[0]}");
                }
                else
                {
                    data.PassengerName = NormalizeDisplayName(nameField);
                }

                // Index 22 is E-ticket indicator ('E'), 23..29 is 7-char PNR field
                string pnrField = bcbp.Substring(23, 7).Trim();
                data.Pnr = pnrField.Length >= 6 ? pnrField[..6].ToUpperInvariant() : pnrField.ToUpperInvariant();
                data.OriginAirport = bcbp.Substring(30, 3).Trim().ToUpperInvariant();
                data.DestinationAirport = bcbp.Substring(33, 3).Trim().ToUpperInvariant();
                string carrier = bcbp.Substring(36, 3).Trim().ToUpperInvariant();
                string flightDigits = bcbp.Substring(39, 5).Trim().TrimStart('0');
                if (string.IsNullOrEmpty(flightDigits)) flightDigits = bcbp.Substring(39, 5).Trim();
                data.FlightNumber = $"{carrier} {flightDigits}".Trim();

                // Compartment/Seat at index 48..52 (e.g. 014B -> 14B)
                string seatRaw = bcbp.Substring(48, 4).Trim().ToUpperInvariant();
                if (seatRaw.Length == 4 && seatRaw[0] == '0')
                    seatRaw = seatRaw[1..];
                data.SeatNumber = seatRaw;

                data.IsBcbpPayload = true;
                data.FlightConfidence = 0.99;
                data.PnrConfidence = 0.99;
                data.SeatConfidence = 0.99;
                data.NameConfidence = 0.98;
                data.OverallConfidence = 0.99;
                data.UsedManualFallback = false;
                data.StatusMessage = "IATA BCBP (PDF417/QR) boarding pass payload parsed with 99% confidence.";
                return !string.IsNullOrEmpty(data.Pnr) && !string.IsNullOrEmpty(data.FlightNumber);
            }
            catch
            {
                return false;
            }
        }

        private string? ResolveTessdataDirectory()
        {
            if (!string.IsNullOrWhiteSpace(TessdataPathOverride) &&
                File.Exists(Path.Combine(TessdataPathOverride, "eng.traineddata")))
            {
                return TessdataPathOverride;
            }

            var roots = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (var root in roots)
            {
                var dir = new DirectoryInfo(root);
                for (int i = 0; i < 5 && dir != null; i++, dir = dir.Parent)
                {
                    string candidate = Path.Combine(dir.FullName, "tessdata");
                    if (File.Exists(Path.Combine(candidate, "eng.traineddata")))
                        return candidate;
                }
            }

            return null;
        }

        private static string NormalizeDisplayName(string input)
        {
            var words = input.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i].ToLowerInvariant();
                words[i] = char.ToUpperInvariant(w[0]) + (w.Length > 1 ? w[1..] : string.Empty);
            }
            return string.Join(" ", words);
        }
    }
}
