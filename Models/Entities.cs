using System;

namespace PakClear.Models
{
    public class Passenger
    {
        public int PassengerID { get; set; }
        public string PassportNumber { get; set; } = string.Empty;
        public string CNIC { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Nationality { get; set; } = "PAK";
        public string Gender { get; set; } = "M";
        public DateTime DateOfBirth { get; set; }
        public DateTime PassportExpiry { get; set; }
        public string IssuingCountry { get; set; } = "PAK";
        public string? PhotoUrl { get; set; }
        public float[]? BiometricEmbedding { get; set; }

        public bool IsExpired => DateTime.UtcNow.Date > PassportExpiry.Date;
    }

    public class FlightManifest
    {
        public int ManifestID { get; set; }
        public string FlightNumber { get; set; } = string.Empty;
        public string Airline { get; set; } = string.Empty;
        public string OriginAirport { get; set; } = string.Empty;
        public string DestinationAirport { get; set; } = string.Empty;
        public DateTime DepartureTime { get; set; }
        public string SeatNumber { get; set; } = string.Empty;
        public string PNR { get; set; } = string.Empty;
        public string PassportNumber { get; set; } = string.Empty;
        public string GateAssigned { get; set; } = "Gate A3";
        public string BoardingStatus { get; set; } = "CHECKED_IN";
    }

    public class EclWatchlistEntry
    {
        public int WatchlistID { get; set; }
        public string PassportNumber { get; set; } = string.Empty;
        public string? CNIC { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string OffenseCategory { get; set; } = string.Empty;
        public string IssuingAgency { get; set; } = string.Empty;
        public string FirReference { get; set; } = string.Empty;
        public string RestrictionLevel { get; set; } = "OFFLOAD_AND_DETAIN"; // OFFLOAD_AND_DETAIN, INTERROGATE_ONLY, TRAVEL_BAN
        public string? ReasonNotes { get; set; }
        public DateTime AddedDate { get; set; } = DateTime.UtcNow;
        public bool IsActive { get; set; } = true;
        public string? PhotoUrl { get; set; }
        public string? FaceEmbedding128 { get; set; }
    }

    public enum AlertSeverity
    {
        Info = 10,
        Warning = 40,
        High = 70,
        Critical = 100
    }

    public class AlertCase : IComparable<AlertCase>
    {
        public string CaseId { get; set; } = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        public string GateId { get; set; } = "Gate A3";
        public string PassengerName { get; set; } = string.Empty;
        public string PassportNumber { get; set; } = string.Empty;
        public string FlightNumber { get; set; } = string.Empty;
        public AlertSeverity Severity { get; set; } = AlertSeverity.Warning;
        public int PriorityScore => (int)Severity;
        public string Reason { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public double BiometricScore { get; set; } = 0.0;
        public double FaceDistance { get; set; } = 0.0;
        public string? StoredPhotoPath { get; set; }
        public string? LivePhotoPath { get; set; }
        public string Status { get; set; } = "PENDING_REVIEW"; // PENDING_REVIEW, APPROVED, REJECTED
        public string? OfficerDecisionNotes { get; set; }
        public string? DecidedByBadgeId { get; set; }

        public int CompareTo(AlertCase? other)
        {
            if (other == null) return 1;
            // Higher priority score first (Max-Heap behavior)
            int scoreComparison = other.PriorityScore.CompareTo(this.PriorityScore);
            if (scoreComparison != 0) return scoreComparison;
            // Earlier timestamp first if scores are equal
            return this.Timestamp.CompareTo(other.Timestamp);
        }
    }

    public class GateAuditLog
    {
        public int LogId { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string GateId { get; set; } = string.Empty;
        public string PassportNumber { get; set; } = string.Empty;
        public string PassengerName { get; set; } = string.Empty;
        public string FlightNumber { get; set; } = string.Empty;
        public double BiometricCosineScore { get; set; }
        public string EclStatus { get; set; } = "CLEAR";
        public string ManifestStatus { get; set; } = "CONFIRMED";
        public string FinalDecision { get; set; } = "AUTO_CLEARED";
        public string? OfficerBadgeID { get; set; }
        public string? OfficerNotes { get; set; }
        public string? PreviousHash { get; set; }
        public string Sha256Hash { get; set; } = string.Empty;
    }

    public class UserOfficer
    {
        public int UserID { get; set; }
        public string BadgeID { get; set; } = "FIA-7841";
        public string FullName { get; set; } = "Ahmed Raza";
        public string RankTitle { get; set; } = "Assistant Director FIA";
        public string StationID { get; set; } = "ISB-TERMINAL-1";
        public string Role { get; set; } = "SUPERVISOR";
        public bool IsActive { get; set; } = true;
        public string? Salt { get; set; }
        public int FailedAttempts { get; set; }
        public DateTime? LockedUntil { get; set; }
    }

    public enum GateWorkflowStep
    {
        Idle = 0,
        Welcome = 1,
        ScanPassport = 2,
        TravelDetails = 3,
        CaptureFace = 4,
        Verifying = 5,
        Cleared = 6,
        FlaggedHold = 7,
        ScanError = 8
    }

    public class GateMonitorItem
    {
        public string GateId { get; set; } = "Gate 01";
        public string Status { get; set; } = "IDLE"; // IDLE, PROCESSING, CLEARED, FLAGGED
        public string CurrentPassenger { get; set; } = "—";
        public string PassportNumber { get; set; } = "—";
        public string FlightNumber { get; set; } = "—";
        public string StatusColor { get; set; } = "#10B981"; // Green default
        public string LiveImageThumbnail { get; set; } = string.Empty;
        public double LastSimilarityScore { get; set; } = 0.0;
        public string LastUpdated { get; set; } = DateTime.Now.ToString("HH:mm:ss");
    }
}
