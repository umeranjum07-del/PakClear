using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Util;
using PakClear.Models;
using PakClear.Services.Biometrics;
using Tesseract;

namespace PakClear.Services.Ocr
{
    /// <summary>
    /// Extracts TD3 MRZ data (via Tesseract OCR + ICAO Doc 9303 validation) and
    /// facial photo/embedding from a passport data page image.
    /// </summary>
    public static class PassportAnalyzer
    {
        private const string MrzWhitelist = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789<";
        private static readonly object _ocrLock = new();
        private static TesseractEngine? _engine;

        public static PassportScanResult? Analyze(Mat image)
        {
            if (image == null || image.IsEmpty || image.Cols <= 0 || image.Rows <= 0)
                return null;

            var result = new PassportScanResult();

            // (a)-(c) Extract and validate TD3 MRZ from the bottom ~30% of the page.
            MrzParseResult? mrz = ExtractAndParseMrz(image);
            if (mrz == null)
            {
                result.IsMrzValid = false;
                result.ValidationError = "No MRZ region could be read.";
            }
            else
            {
                ApplyMrzToResult(mrz, result);
            }

            // (d) Detect largest face on upper part of page, crop JPEG, and compute 128-d embedding.
            ExtractFaceData(image, result);

            return result;
        }

        private static TesseractEngine GetEngineLocked()
        {
            if (_engine != null)
                return _engine;

            string tessDataPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "TessData");
            if (!Directory.Exists(tessDataPath))
                throw new DirectoryNotFoundException($"Missing TessData directory at '{tessDataPath}'.");

            var engine = new TesseractEngine(tessDataPath, "eng", EngineMode.Default);
            engine.SetVariable("tessedit_char_whitelist", MrzWhitelist);
            _engine = engine;
            return _engine;
        }

        private static MrzParseResult? ExtractAndParseMrz(Mat image)
        {
            int mrzStartY = Math.Clamp((int)Math.Floor(image.Rows * 0.70), 0, Math.Max(0, image.Rows - 1));
            int mrzHeight = image.Rows - mrzStartY;
            if (mrzHeight <= 0)
                return null;

            var mrzRect = new Rectangle(0, mrzStartY, image.Cols, mrzHeight);
            using var mrzRoi = new Mat(image, mrzRect);
            using var gray = ToGrayscale(mrzRoi);

            MrzParseResult? bestFallback = null;

            // 1. Otsu binarization
            using (var otsu = ApplyOtsu(gray))
            {
                if (TryOcrAndParse(otsu, ref bestFallback, out MrzParseResult valid))
                    return valid;
            }

            // 2. Adaptive threshold
            using (var adaptive = ApplyAdaptive(gray))
            {
                if (TryOcrAndParse(adaptive, ref bestFallback, out MrzParseResult valid))
                    return valid;
            }

            // 3. Upscaled 2x + Otsu (and adaptive fallback if needed)
            using (var upscaled = new Mat())
            {
                CvInvoke.Resize(gray, upscaled, new Size(gray.Cols * 2, gray.Rows * 2), 0, 0, Inter.Cubic);

                using (var upscaledOtsu = ApplyOtsu(upscaled))
                {
                    if (TryOcrAndParse(upscaledOtsu, ref bestFallback, out MrzParseResult valid))
                        return valid;
                }

                using (var upscaledAdaptive = ApplyAdaptive(upscaled))
                {
                    if (TryOcrAndParse(upscaledAdaptive, ref bestFallback, out MrzParseResult valid))
                        return valid;
                }
            }

            return bestFallback;
        }

        private static Mat ToGrayscale(Mat src)
        {
            var gray = new Mat();
            switch (src.NumberOfChannels)
            {
                case 1:
                    src.CopyTo(gray);
                    break;
                case 3:
                    CvInvoke.CvtColor(src, gray, ColorConversion.Bgr2Gray);
                    break;
                case 4:
                    CvInvoke.CvtColor(src, gray, ColorConversion.Bgra2Gray);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported Mat channel count: {src.NumberOfChannels}.");
            }
            return gray;
        }

        private static Mat ApplyOtsu(Mat gray)
        {
            var dst = new Mat();
            CvInvoke.Threshold(gray, dst, 0, 255, ThresholdType.Binary | ThresholdType.Otsu);
            return dst;
        }

        private static Mat ApplyAdaptive(Mat gray)
        {
            var dst = new Mat();
            int minDim = Math.Min(gray.Cols, gray.Rows);
            int blockSize = Math.Clamp((minDim / 10) | 1, 11, 51);
            CvInvoke.AdaptiveThreshold(
                gray,
                dst,
                255,
                AdaptiveThresholdType.GaussianC,
                ThresholdType.Binary,
                blockSize,
                10);
            return dst;
        }

        private static bool TryOcrAndParse(Mat binaryMat, ref MrzParseResult? bestFallback, out MrzParseResult validResult)
        {
            string rawText = RecognizeText(binaryMat);
            List<string> lines = ExtractMrzCandidateLines(rawText);

            if (lines.Count >= 2)
            {
                string line1 = PadLine1IfNeeded(lines[0]);
                string line2 = PadLine2IfNeeded(lines[1]);

                MrzParseResult parsed = IcaoMrzParser.ParseTd3(line1, line2);
                if (IsFullyValidMrz(parsed))
                {
                    validResult = parsed;
                    return true;
                }

                if (bestFallback == null || ScoreCandidate(line1, line2, parsed) > ScoreFallback(bestFallback))
                {
                    bestFallback = parsed;
                }
            }
            else if (lines.Count == 1)
            {
                string line1 = PadLine1IfNeeded(lines[0]);
                MrzParseResult parsed = IcaoMrzParser.ParseTd3(line1, string.Empty);
                bestFallback ??= parsed;
            }

            validResult = null!;
            return false;
        }

        private static string PadLine1IfNeeded(string line1)
        {
            if (line1.StartsWith("P", StringComparison.Ordinal) && line1.Length >= 20 && line1.Length <= 43)
                return line1.PadRight(44, '<');
            return line1;
        }

        private static string PadLine2IfNeeded(string line2)
        {
            if (line2.Length >= 40 && line2.Length <= 43)
                return line2.PadRight(44, '<');
            return line2;
        }

        private static string RecognizeText(Mat binaryMat)
        {
            using var vb = new VectorOfByte();
            CvInvoke.Imencode(".bmp", binaryMat, vb);
            byte[] imageBytes = vb.ToArray();

            lock (_ocrLock)
            {
                TesseractEngine engine = GetEngineLocked();
                using Pix pix = Pix.LoadFromMemory(imageBytes);
                using Page page = engine.Process(pix, PageSegMode.SingleBlock);
                return page.GetText() ?? string.Empty;
            }
        }

        private static List<string> ExtractMrzCandidateLines(string rawText)
        {
            var cleanedLines = new List<(int Index, string Text)>();
            if (string.IsNullOrWhiteSpace(rawText))
                return new List<string>();

            string[] rawLines = rawText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rawLines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(rawLines[i]))
                    continue;

                string cleaned = CleanSingleLine(rawLines[i]);
                if (cleaned.Length > 0)
                    cleanedLines.Add((i, cleaned));
            }

            if (cleanedLines.Count <= 2)
                return cleanedLines.Select(x => x.Text).ToList();

            return cleanedLines
                .OrderByDescending(x => x.Text.Length)
                .ThenBy(x => x.Index)
                .Take(2)
                .OrderBy(x => x.Index)
                .Select(x => x.Text)
                .ToList();
        }

        private static string CleanSingleLine(string line)
        {
            var sb = new StringBuilder(line.Length);
            foreach (char ch in line)
            {
                if (char.IsWhiteSpace(ch))
                    continue;

                char upper = char.ToUpperInvariant(ch);
                if ((upper >= 'A' && upper <= 'Z') || (upper >= '0' && upper <= '9') || upper == '<')
                    sb.Append(upper);
            }
            return sb.ToString();
        }

        private static bool IsFullyValidMrz(MrzParseResult mrz)
        {
            return mrz.IsValid
                && mrz.OverallCompositeCheckValid
                && mrz.DateOfBirth.HasValue
                && mrz.ExpiryDate.HasValue;
        }

        private static int ScoreCandidate(string line1, string line2, MrzParseResult parsed)
        {
            int score = 0;
            if (line1.Length == 44) score += 100;
            if (line2.Length == 44) score += 100;
            if (line1.StartsWith("P", StringComparison.Ordinal)) score += 20;
            if (parsed.PassportNumberCheckValid) score += 15;
            if (parsed.DobCheckValid) score += 15;
            if (parsed.ExpiryCheckValid) score += 15;
            if (parsed.OverallCompositeCheckValid) score += 15;
            score -= Math.Abs(44 - line1.Length) + Math.Abs(44 - line2.Length);
            return score;
        }

        private static int ScoreFallback(MrzParseResult fallback)
        {
            string[] parts = fallback.RawLines.Split('\n');
            string l1 = parts.Length > 0 ? parts[0] : string.Empty;
            string l2 = parts.Length > 1 ? parts[1] : string.Empty;
            return ScoreCandidate(l1, l2, fallback);
        }

        private static void ApplyMrzToResult(MrzParseResult mrz, PassportScanResult result)
        {
            result.FullName = mrz.FullName;
            result.PassportNumber = mrz.PassportNumber;
            result.Nationality = mrz.Nationality;
            string[] rawMrz = (mrz.RawLines ?? string.Empty).Split('\n');
            result.MrzLine1 = rawMrz.Length > 0 ? rawMrz[0] : string.Empty;
            result.MrzLine2 = rawMrz.Length > 1 ? rawMrz[1] : string.Empty;
            result.DateOfBirth = mrz.DateOfBirth?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
            result.ExpiryDate = mrz.ExpiryDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

            var errors = new List<string>();
            if (!string.IsNullOrWhiteSpace(mrz.ErrorMessage))
            {
                errors.Add(mrz.ErrorMessage);
            }
            else
            {
                if (!mrz.PassportNumberCheckValid)
                    errors.Add("Passport number Mod-10 check failed.");
                if (!mrz.DobCheckValid)
                    errors.Add("Date of birth Mod-10 check failed.");
                if (!mrz.ExpiryCheckValid)
                    errors.Add("Expiry date Mod-10 check failed.");
                if (!mrz.OverallCompositeCheckValid)
                    errors.Add("Composite Mod-10 check failed.");
                if (!mrz.DateOfBirth.HasValue)
                    errors.Add("Invalid date of birth.");
                if (!mrz.ExpiryDate.HasValue)
                    errors.Add("Invalid expiry date.");
                else if (mrz.ExpiryDate.Value.Date < DateTime.UtcNow.Date)
                    errors.Add("Passport is expired.");
            }

            result.IsMrzValid = errors.Count == 0 && mrz.IsValid;
            result.ValidationError = errors.Count > 0 ? string.Join(" ", errors) : null;
        }

        private static void ExtractFaceData(Mat image, PassportScanResult result)
        {
            int upperHeight = Math.Clamp((int)Math.Ceiling(image.Rows * 0.75), 1, image.Rows);
            var upperRect = new Rectangle(0, 0, image.Cols, upperHeight);
            using var upperRoi = new Mat(image, upperRect);

            var bio = new FaceBiometricService();
            var (faceRect, _) = bio.DetectLargestFace(upperRoi);
            if (!faceRect.HasValue)
                return;

            using Mat? croppedFace = bio.CropFace(upperRoi, faceRect.Value);
            if (croppedFace != null && !croppedFace.IsEmpty)
            {
                using var vb = new VectorOfByte();
                CvInvoke.Imencode(".jpg", croppedFace, vb);
                result.PhotoJpeg = vb.ToArray();
            }

            result.Embedding = bio.GetEmbedding(upperRoi);
        }
    }
}
