using System;
using System.Text.RegularExpressions;
using PakClear.Models;

namespace PakClear.Services.Ecl
{
    public static class EclValidator
    {
        public static readonly string[] RestrictionLevels = { "OFFLOAD_AND_DETAIN", "INTERROGATE_ONLY", "TRAVEL_BAN" };

        private static readonly Regex PassportRegex = new("^[A-Z0-9]{6,12}$", RegexOptions.Compiled);
        private static readonly Regex CnicRegex = new(@"^(\d{5}-\d{7}-\d|\d{13})$", RegexOptions.Compiled);

        /// <summary>Trims and normalises the entry in place. Returns the first problem found, or null when valid.</summary>
        public static string? Validate(EclWatchlistEntry e)
        {
            e.PassportNumber = (e.PassportNumber ?? string.Empty).Trim().ToUpperInvariant();
            e.FullName = (e.FullName ?? string.Empty).Trim();
            e.OffenseCategory = (e.OffenseCategory ?? string.Empty).Trim();
            e.IssuingAgency = (e.IssuingAgency ?? string.Empty).Trim();
            e.FirReference = (e.FirReference ?? string.Empty).Trim();
            e.RestrictionLevel = (e.RestrictionLevel ?? string.Empty).Trim().ToUpperInvariant();
            e.CNIC = string.IsNullOrWhiteSpace(e.CNIC) ? null : e.CNIC.Trim();
            e.ReasonNotes = string.IsNullOrWhiteSpace(e.ReasonNotes) ? null : e.ReasonNotes.Trim();

            if (e.PassportNumber.Length == 0) return "Passport number is required.";
            if (!PassportRegex.IsMatch(e.PassportNumber)) return "Passport number must be 6 to 12 letters or digits (for example PK1234567).";
            if (e.FullName.Length == 0) return "Full name is required.";
            if (e.FullName.Length > 150) return "Full name is too long (150 characters at most).";
            if (e.CNIC != null && !CnicRegex.IsMatch(e.CNIC)) return "CNIC must look like 12345-1234567-1 (or 13 digits).";
            if (e.OffenseCategory.Length == 0) return "Offense category is required.";
            if (e.IssuingAgency.Length == 0) return "Issuing agency is required.";
            if (e.FirReference.Length == 0) return "FIR / case reference is required.";
            if (Array.IndexOf(RestrictionLevels, e.RestrictionLevel) < 0)
                return "Restriction level must be OFFLOAD_AND_DETAIN, INTERROGATE_ONLY or TRAVEL_BAN.";
            return null;
        }
    }
}
