using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using PakClear.Models;

namespace PakClear.Common
{
    /// <summary>
    /// Validation outcome reason codes for Module D manifest verification (PRD Section 9 D-7).
    /// </summary>
    public enum ManifestValidationReason
    {
        Valid,
        NotFound,
        WrongGate,
        Cancelled,
        AlreadyBoarded
    }

    /// <summary>
    /// Typed result returned when validating a passenger manifest against an assigned gate.
    /// </summary>
    public class ManifestValidationResult
    {
        public bool IsValid { get; set; }
        public ManifestValidationReason Reason { get; set; }
        public FlightManifest? Manifest { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>
    /// Structured data extracted from a scanned or manually entered boarding pass.
    /// </summary>
    public class BoardingPassData
    {
        public string FlightNumber { get; set; } = string.Empty;
        public string Pnr { get; set; } = string.Empty;
        public string SeatNumber { get; set; } = string.Empty;
        public string PassengerName { get; set; } = string.Empty;
        public string OriginAirport { get; set; } = string.Empty;
        public string DestinationAirport { get; set; } = string.Empty;
        public string RawText { get; set; } = string.Empty;
        public double FlightConfidence { get; set; }
        public double PnrConfidence { get; set; }
        public double SeatConfidence { get; set; }
        public double NameConfidence { get; set; }
        public double OverallConfidence { get; set; }
        public bool UsedManualFallback { get; set; }
        public bool IsBcbpPayload { get; set; }
        public string StatusMessage { get; set; } = string.Empty;
    }

    /// <summary>
    /// Contract for Module D boarding pass OCR and parser (PRD Section 5 &amp; 9).
    /// </summary>
    public interface IBoardingPassReader
    {
        Task<BoardingPassData> ReadAsync(Bitmap boardingPassImage);
    }

    /// <summary>
    /// Contract for Module D manifest lookup and boarding status service (PRD Section 5 &amp; 9).
    /// </summary>
    public interface IManifestService
    {
        (bool Found, FlightManifest? Manifest) FindByPassport(string passportNumber);
        FlightManifest? FindByPnr(string pnr);
        Task SetBoardingStatusAsync(string pnr, string status);
    }

    /// <summary>
    /// Shared event arguments emitted when a flight manifest booking is added, updated, cancelled, or reassigned.
    /// </summary>
    public class ManifestChangedEventArgs : EventArgs
    {
        public string ChangeType { get; set; } = "UPDATED";
        public string Pnr { get; set; } = string.Empty;
        public string FlightNumber { get; set; } = string.Empty;
        public string GateAssigned { get; set; } = string.Empty;
        public string BoardingStatus { get; set; } = string.Empty;
    }
}
