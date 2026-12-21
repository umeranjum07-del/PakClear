using System;
using System.Collections.Concurrent;
using System.Threading;
using PakClear.Models;

namespace PakClear.Services
{
    public class OfficerDecisionEventArgs : EventArgs
    {
        public string GateId { get; set; } = string.Empty;
        public string CaseId { get; set; } = string.Empty;
        public bool Approved { get; set; }
        public string OfficerBadgeId { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;
    }

    public class GateStatusChangeEventArgs : EventArgs
    {
        public string GateId { get; set; } = string.Empty;
        public GateWorkflowStep Step { get; set; }
        public string PassengerName { get; set; } = string.Empty;
        public string PassportNumber { get; set; } = string.Empty;
        public string FlightNumber { get; set; } = string.Empty;
        public double BiometricScore { get; set; }
        public string StatusText { get; set; } = string.Empty;
    }

    public class FrameCapturedEventArgs : EventArgs
    {
        public string GateId { get; set; } = string.Empty;
        public byte[] FrameBytes { get; set; } = Array.Empty<byte>();
        public int Width { get; set; }
        public int Height { get; set; }
        public string Source { get; set; } = "Camera";
        public long SequenceNumber { get; set; }
        public DateTime CapturedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// Real-time Inter-Window Event Bus connecting Passenger Kiosk and FIA Officer Console.
    /// Thread-safe singleton supporting concurrent multi-gate publishers and synchronized dual-window simulation.
    /// </summary>
    public class GateSyncService
    {
        private static readonly Lazy<GateSyncService> _instance =
            new(() => new GateSyncService(), LazyThreadSafetyMode.ExecutionAndPublication);

        public static GateSyncService Instance => _instance.Value;

        private readonly ConcurrentDictionary<string, object> _gateLocks = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, FrameCapturedEventArgs> _latestFrames = new(StringComparer.OrdinalIgnoreCase);
        private long _frameSequence;

        // Active state of all gates (e.g. Gate 01, Gate 02, Gate 03, Gate 04)
        public ConcurrentDictionary<string, GateMonitorItem> Gates { get; } = new(StringComparer.OrdinalIgnoreCase);

        public event EventHandler<GateStatusChangeEventArgs>? GateStatusChanged;
        public event EventHandler<AlertCase>? NewAlertDispatched;
        public event EventHandler<OfficerDecisionEventArgs>? OfficerDecisionReceived;
        public event EventHandler<FrameCapturedEventArgs>? FrameCaptured;

        private GateSyncService()
        {
            // Initialize 4 airport gates
            InitializeGates();
        }

        private void InitializeGates()
        {
            Gates["Gate 01"] = new GateMonitorItem { GateId = "Gate 01", Status = "CLEARED", CurrentPassenger = "Umer Anjum", PassportNumber = "PK2048593", FlightNumber = "PK 785", StatusColor = "#10B981" };
            Gates["Gate 02"] = new GateMonitorItem { GateId = "Gate 02", Status = "CLEARED", CurrentPassenger = "Khizra Liaqat", PassportNumber = "PK3948201", FlightNumber = "EK 601", StatusColor = "#10B981" };
            Gates["Gate 03"] = new GateMonitorItem { GateId = "Gate 03", Status = "IDLE", CurrentPassenger = "—", PassportNumber = "—", FlightNumber = "—", StatusColor = "#6B7280" };
            Gates["Gate 04"] = new GateMonitorItem { GateId = "Gate 04", Status = "CLEARED", CurrentPassenger = "Alsa Amir", PassportNumber = "PK4829103", FlightNumber = "QR 615", StatusColor = "#10B981" };

            foreach (var gateId in Gates.Keys)
            {
                _gateLocks.TryAdd(gateId, new object());
            }
        }

        public void NotifyGateProgress(string gateId, GateWorkflowStep step, string passengerName, string passportNumber, string flightNumber, double bioScore = 0.0, string statusText = "")
        {
            string safeGateId = string.IsNullOrWhiteSpace(gateId) ? "Gate 01" : gateId.Trim();
            var item = Gates.GetOrAdd(safeGateId, id => new GateMonitorItem { GateId = id });
            var gateLock = _gateLocks.GetOrAdd(safeGateId, _ => new object());

            string safePassenger = passengerName ?? string.Empty;
            string safePassport = passportNumber ?? string.Empty;
            string safeFlight = flightNumber ?? string.Empty;
            string safeStatusText = statusText ?? string.Empty;

            GateStatusChangeEventArgs args;

            lock (gateLock)
            {
                item.CurrentPassenger = string.IsNullOrWhiteSpace(safePassenger) ? "—" : safePassenger;
                item.PassportNumber = string.IsNullOrWhiteSpace(safePassport) ? "—" : safePassport;
                item.FlightNumber = string.IsNullOrWhiteSpace(safeFlight) ? "—" : safeFlight;
                item.LastSimilarityScore = bioScore;
                item.LastUpdated = DateTime.Now.ToString("HH:mm:ss");

                switch (step)
                {
                    case GateWorkflowStep.Idle:
                    case GateWorkflowStep.Welcome:
                        item.Status = "IDLE";
                        item.StatusColor = "#6B7280";
                        break;
                    case GateWorkflowStep.ScanPassport:
                    case GateWorkflowStep.TravelDetails:
                    case GateWorkflowStep.CaptureFace:
                    case GateWorkflowStep.Verifying:
                        item.Status = "PROCESSING";
                        item.StatusColor = "#3B82F6"; // Blue
                        break;
                    case GateWorkflowStep.Cleared:
                        item.Status = "CLEARED";
                        item.StatusColor = "#10B981"; // Green
                        break;
                    case GateWorkflowStep.FlaggedHold:
                        item.Status = "FLAGGED - HOLD";
                        item.StatusColor = "#EF4444"; // Red
                        break;
                    case GateWorkflowStep.ScanError:
                        item.Status = "SCAN ERROR";
                        item.StatusColor = "#F59E0B"; // Amber
                        break;
                }

                args = new GateStatusChangeEventArgs
                {
                    GateId = safeGateId,
                    Step = step,
                    PassengerName = safePassenger,
                    PassportNumber = safePassport,
                    FlightNumber = safeFlight,
                    BiometricScore = bioScore,
                    StatusText = safeStatusText
                };
            }

            Volatile.Read(ref GateStatusChanged)?.Invoke(this, args);
        }

        public void DispatchAlert(AlertCase alert)
        {
            if (alert == null) throw new ArgumentNullException(nameof(alert));
            Volatile.Read(ref NewAlertDispatched)?.Invoke(this, alert);
        }

        public void SendOfficerDecision(string gateId, string caseId, bool approved, string officerBadgeId, string notes)
        {
            var args = new OfficerDecisionEventArgs
            {
                GateId = gateId ?? string.Empty,
                CaseId = caseId ?? string.Empty,
                Approved = approved,
                OfficerBadgeId = officerBadgeId ?? string.Empty,
                Notes = notes ?? string.Empty
            };

            var handlers = Volatile.Read(ref OfficerDecisionReceived);
            if (handlers == null) return;
            foreach (EventHandler<OfficerDecisionEventArgs> handler in handlers.GetInvocationList())
            {
                try
                {
                    handler(this, args);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"GateSyncService handler error: {ex.Message}");
                }
            }
        }

        public void NotifyFrameCaptured(string gateId, byte[]? frameBytes, int width = 0, int height = 0, string source = "Camera")
        {
            string safeGateId = string.IsNullOrWhiteSpace(gateId) ? "Gate 01" : gateId.Trim();
            byte[] clonedBytes = frameBytes is { Length: > 0 } ? (byte[])frameBytes.Clone() : Array.Empty<byte>();
            long seq = Interlocked.Increment(ref _frameSequence);

            var args = new FrameCapturedEventArgs
            {
                GateId = safeGateId,
                FrameBytes = clonedBytes,
                Width = width,
                Height = height,
                Source = string.IsNullOrWhiteSpace(source) ? "Camera" : source,
                SequenceNumber = seq,
                CapturedAt = DateTime.UtcNow
            };

            _latestFrames[safeGateId] = args;
            Volatile.Read(ref FrameCaptured)?.Invoke(this, args);
        }

        public bool TryGetLatestFrame(string gateId, out FrameCapturedEventArgs? frame)
        {
            if (string.IsNullOrWhiteSpace(gateId))
            {
                frame = null;
                return false;
            }

            return _latestFrames.TryGetValue(gateId.Trim(), out frame);
        }

        public GateMonitorItem? GetGateSnapshot(string gateId)
        {
            if (string.IsNullOrWhiteSpace(gateId)) return null;

            string safeGateId = gateId.Trim();
            if (!Gates.TryGetValue(safeGateId, out var item)) return null;

            var gateLock = _gateLocks.GetOrAdd(safeGateId, _ => new object());
            lock (gateLock)
            {
                return new GateMonitorItem
                {
                    GateId = item.GateId,
                    Status = item.Status,
                    CurrentPassenger = item.CurrentPassenger,
                    PassportNumber = item.PassportNumber,
                    FlightNumber = item.FlightNumber,
                    StatusColor = item.StatusColor,
                    LiveImageThumbnail = item.LiveImageThumbnail,
                    LastSimilarityScore = item.LastSimilarityScore,
                    LastUpdated = item.LastUpdated
                };
            }
        }
    }
}