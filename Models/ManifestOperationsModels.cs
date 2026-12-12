using System;

namespace PakClear.Models
{
    /// <summary>
    /// Aggregated departure row displayed in the Module D Flight Board (ordered by Min-Heap).
    /// </summary>
    public class FlightDepartureItem : IComparable<FlightDepartureItem>
    {
        public string FlightNumber { get; set; } = string.Empty;
        public string Airline { get; set; } = string.Empty;
        public string OriginAirport { get; set; } = string.Empty;
        public string DestinationAirport { get; set; } = string.Empty;
        public DateTime DepartureTime { get; set; }
        public string GateAssigned { get; set; } = "Gate A3";
        public int TotalBookings { get; set; }
        public int BoardedCount { get; set; }
        public int CheckedInCount { get; set; }
        public int CancelledCount { get; set; }

        public string RouteDisplay => $"{OriginAirport} → {DestinationAirport}";
        public string BoardingProgress => $"{BoardedCount} / {Math.Max(0, TotalBookings - CancelledCount)}";
        public string CountdownDisplay
        {
            get
            {
                var diff = DepartureTime - DateTime.UtcNow;
                if (diff.TotalMinutes < 0) return "Departed";
                if (diff.TotalHours >= 1) return $"{(int)diff.TotalHours}h {diff.Minutes}m";
                return $"{Math.Max(0, (int)diff.TotalMinutes)}m";
            }
        }

        public int CompareTo(FlightDepartureItem? other)
        {
            if (other == null) return -1;
            int timeCmp = DepartureTime.CompareTo(other.DepartureTime);
            if (timeCmp != 0) return timeCmp;
            return string.Compare(FlightNumber, other.FlightNumber, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Represents a passenger waiting in a physical gate FIFO queue on the Gate Dashboard.
    /// </summary>
    public class GateQueuePassenger
    {
        public string PassportNumber { get; set; } = string.Empty;
        public string PassengerName { get; set; } = string.Empty;
        public string Pnr { get; set; } = string.Empty;
        public string FlightNumber { get; set; } = string.Empty;
        public DateTime EnqueuedAt { get; set; } = DateTime.Now;
    }

    /// <summary>
    /// Represents live operational status for a single departure gate on the Module D Gate Dashboard.
    /// </summary>
    public class GateOperationCard
    {
        public string GateId { get; set; } = "Gate A1";
        public string AssignedFlight { get; set; } = "—";
        public string Route { get; set; } = "—";
        public string GateStatus { get; set; } = "Open"; // Open, Boarding, Closed, Delayed
        public string StatusColor { get; set; } = "#10B981";
        public int QueueLength { get; set; }
        public string NextPassenger { get; set; } = "—";
        public int BoardedCount { get; set; }
        public int ExpectedCount { get; set; }
        public string BoardingCountDisplay => $"{BoardedCount} / {ExpectedCount}";
    }
}
