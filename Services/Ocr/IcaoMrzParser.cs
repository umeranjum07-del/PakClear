using System;
using System.Text;
using System.Text.RegularExpressions;

namespace PakClear.Services.Ocr
{
    public class MrzParseResult
    {
        public bool IsValid { get; set; }
        public string RawLines { get; set; } = string.Empty;
        public string DocumentType { get; set; } = "P";
        public string IssuingCountry { get; set; } = "PAK";
        public string Surname { get; set; } = string.Empty;
        public string GivenNames { get; set; } = string.Empty;
        public string FullName => $"{GivenNames} {Surname}".Trim();
        public string PassportNumber { get; set; } = string.Empty;
        public bool PassportNumberCheckValid { get; set; }
        public string Nationality { get; set; } = "PAK";
        public DateTime? DateOfBirth { get; set; }
        public bool DobCheckValid { get; set; }
        public string Gender { get; set; } = "M";
        public DateTime? ExpiryDate { get; set; }
        public bool ExpiryCheckValid { get; set; }
        public string OptionalData { get; set; } = string.Empty;
        public bool OverallCompositeCheckValid { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
    }

    /// <summary>
    /// ICAO Doc 9303 Machine Readable Zone (MRZ) parser.
    /// Implements standard 7-3-1 weight pattern Modulus 10 check digit algorithms.
    /// Designed for Pakistani International Passports (TD3 Standard: 2 lines of 44 characters).
    /// </summary>
    public static class IcaoMrzParser
    {
        private static readonly int[] Weights = { 7, 3, 1 };

        public static MrzParseResult ParseTd3(string line1, string line2)
        {
            var result = new MrzParseResult();

            line1 = CleanMrzLine(line1);
            line2 = CleanMrzLine(line2);

            result.RawLines = $"{line1}\n{line2}";

            if (line1.Length != 44 || line2.Length != 44)
            {
                result.IsValid = false;
                result.ErrorMessage = $"Invalid MRZ line lengths. Line 1: {line1.Length}, Line 2: {line2.Length} (Expected 44 chars each).";
                return result;
            }

            try
            {
                // LINE 1: P<PAKNAME<<SURNAME<<<<<<<<<<<<<<<<<<<<<<<<<<
                result.DocumentType = line1.Substring(0, 2).Replace("<", "");
                result.IssuingCountry = line1.Substring(2, 3).Replace("<", "");

                string namePart = line1.Substring(5, 39);
                string[] nameSplit = namePart.Split(new[] { "<<" }, StringSplitOptions.None);
                if (nameSplit.Length > 0)
                {
                    result.Surname = nameSplit[0].Replace('<', ' ').Trim();
                }
                if (nameSplit.Length > 1)
                {
                    result.GivenNames = nameSplit[1].Replace('<', ' ').Trim();
                }

                // LINE 2: PASSPORT(9) + CHK(1) + NAT(3) + DOB(6) + CHK(1) + SEX(1) + EXP(6) + CHK(1) + OPT(14) + OVERALL_CHK(1)
                string passportRaw = line2.Substring(0, 9);
                char passportCheckDigit = line2[9];
                result.PassportNumber = passportRaw.Replace("<", "").Trim();
                result.PassportNumberCheckValid = ValidateCheckDigit(passportRaw, passportCheckDigit);

                result.Nationality = line2.Substring(10, 3).Replace("<", "");

                string dobRaw = line2.Substring(13, 6);
                char dobCheckDigit = line2[19];
                result.DobCheckValid = ValidateCheckDigit(dobRaw, dobCheckDigit);
                result.DateOfBirth = ParseIcaoDate(dobRaw, isBirthDate: true);

                result.Gender = line2[20].ToString();

                string expiryRaw = line2.Substring(21, 6);
                char expiryCheckDigit = line2[27];
                result.ExpiryCheckValid = ValidateCheckDigit(expiryRaw, expiryCheckDigit);
                result.ExpiryDate = ParseIcaoDate(expiryRaw, isBirthDate: false);

                result.OptionalData = line2.Substring(28, 14).Replace("<", "").Trim();

                char compositeCheckDigit = line2[43];
                // Composite checksum covers: passport(9)+chk(1) + dob(6)+chk(1) + exp(6)+chk(1) + opt(14)+opt_chk(optional)
                string compositePayload = line2.Substring(0, 10) + line2.Substring(13, 7) + line2.Substring(21, 22);
                result.OverallCompositeCheckValid = ValidateCheckDigit(compositePayload, compositeCheckDigit);

                result.IsValid = result.PassportNumberCheckValid && result.DobCheckValid && result.ExpiryCheckValid;
            }
            catch (Exception ex)
            {
                result.IsValid = false;
                result.ErrorMessage = $"Error parsing MRZ: {ex.Message}";
            }

            return result;
        }

        public static int CalculateCheckDigit(string input)
        {
            int sum = 0;
            for (int i = 0; i < input.Length; i++)
            {
                char c = char.ToUpperInvariant(input[i]);
                int val = 0;

                if (c >= '0' && c <= '9')
                    val = c - '0';
                else if (c >= 'A' && c <= 'Z')
                    val = c - 'A' + 10;
                else if (c == '<')
                    val = 0;

                int weight = Weights[i % 3];
                sum += val * weight;
            }

            return sum % 10;
        }

        public static bool ValidateCheckDigit(string input, char checkDigit)
        {
            if (!char.IsDigit(checkDigit)) return false;
            int expected = checkDigit - '0';
            int actual = CalculateCheckDigit(input);
            return expected == actual;
        }

        private static string CleanMrzLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;
            // Uppercase, replace whitespace with '<', filter non-MRZ chars
            string upper = line.Trim().ToUpperInvariant();
            var sb = new StringBuilder();
            foreach (char c in upper)
            {
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '<')
                {
                    sb.Append(c);
                }
                else if (char.IsWhiteSpace(c))
                {
                    sb.Append('<');
                }
            }
            return sb.ToString();
        }

        private static DateTime? ParseIcaoDate(string yymmdd, bool isBirthDate)
        {
            if (yymmdd.Length != 6) return null;
            if (!int.TryParse(yymmdd.Substring(0, 2), out int yy) ||
                !int.TryParse(yymmdd.Substring(2, 2), out int mm) ||
                !int.TryParse(yymmdd.Substring(4, 2), out int dd))
                return null;

            int currentYearTwoDigit = DateTime.Now.Year % 100;
            int century = 2000;

            if (isBirthDate)
            {
                // If yy > current year, born in 1900s
                century = (yy > currentYearTwoDigit) ? 1900 : 2000;
            }
            else
            {
                // Expiry date: usually in 2000s
                century = 2000;
            }

            int fullYear = century + yy;
            try
            {
                return new DateTime(fullYear, mm, dd);
            }
            catch
            {
                return null;
            }
        }
    }
}
