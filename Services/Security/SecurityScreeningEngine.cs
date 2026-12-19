using System;
using System.Threading.Tasks;
using PakClear.Database;
using PakClear.DSA.HashTable;
using PakClear.DSA.PriorityQueue;
using PakClear.Models;
using PakClear.Services.Ecl;
using PakClear.Services.Biometrics;
using PakClear.Services.Ocr;

namespace PakClear.Services.Security
{
    public class ScreeningResult
    {
        public bool IsCleared { get; set; }
        public string FinalDecision { get; set; } = "PENDING";
        public MrzParseResult MrzResult { get; set; } = new();
        public bool ManifestFound { get; set; }
        public FlightManifest? Manifest { get; set; }
        public bool IsOnEclWatchlist { get; set; }
        public EclWatchlistEntry? EclEntry { get; set; }
        public BiometricVerificationResult BiometricResult { get; set; } = new();
        public AlertCase? GeneratedAlert { get; set; }
        public string SummaryMessage { get; set; } = string.Empty;
        public long EclLookupMicroseconds { get; set; }
    }

    public class SecurityScreeningEngine
    {
        private readonly EclHashTableService _hashTableService;
        private readonly FaceBiometricService _biometricService;
        private readonly AlertPriorityQueueService _alertQueueService;

        public EclHashTableService HashTableService => _hashTableService;
        public FaceBiometricService BiometricService => _biometricService;
        public AlertPriorityQueueService AlertQueueService => _alertQueueService;

        public SecurityScreeningEngine(
            EclHashTableService hashTableService,
            FaceBiometricService biometricService,
            AlertPriorityQueueService alertQueueService)
        {
            _hashTableService = hashTableService;
            _biometricService = biometricService;
            _alertQueueService = alertQueueService;

            // When the ECL is edited in the Officer Console, reload the in-memory hash table.
            EclChangeNotifier.Changed += OnEclChanged;
        }

        private async void OnEclChanged()
        {
            try
            {
                if (await DatabaseConnection.TestConnectionAsync())
                {
                    var list = await DatabaseConnection.GetAllEclEntriesAsync();
                    _hashTableService.LoadEclData(list);
                }
            }
            catch
            {
                // Keep the previous in-memory list if the reload fails.
            }
        }

        public async Task InitializeAsync()
        {
            // 1. Load ECL data from SQL Server (fallback to TestData if DB offline)
            var eclList = await DatabaseConnection.GetAllEclEntriesAsync();
            if (eclList.Count == 0)
            {
                eclList = TestDataService.GetDefaultEclList();
            }
            _hashTableService.LoadEclData(eclList);

            // 2. Load Manifest data from SQL Server (fallback to TestData)
            var manifestList = await DatabaseConnection.GetAllFlightManifestsAsync();
            if (manifestList.Count == 0)
            {
                manifestList = TestDataService.GetDefaultManifests();
            }
            _hashTableService.LoadManifestData(manifestList);
        }

        public async Task<ScreeningResult> ScreenPassengerAsync(
            string gateId,
            string mrzLine1,
            string mrzLine2,
            float[] liveFaceEmbedding,
            float[] referenceFaceEmbedding,
            string? passportPhotoPath = null,
            string? livePhotoPath = null,
            bool livenessPassed = true)
        {
            var result = new ScreeningResult();

            // STEP 1: ICAO Doc 9303 MRZ Parsing & Check Digit Verification
            result.MrzResult = IcaoMrzParser.ParseTd3(mrzLine1, mrzLine2);
            if (!result.MrzResult.IsValid)
            {
                result.IsCleared = false;
                result.FinalDecision = "SYSTEM_SCAN_ERROR";
                result.SummaryMessage = $"MRZ Validation Error: {result.MrzResult.ErrorMessage}";

                var alert = new AlertCase
                {
                    GateId = gateId,
                    StoredPhotoPath = passportPhotoPath,
                    LivePhotoPath = livePhotoPath,
                    PassportNumber = result.MrzResult.PassportNumber,
                    PassengerName = result.MrzResult.FullName,
                    Severity = AlertSeverity.Warning,
                    Reason = "MRZ Checksum Failure",
                    Details = result.MrzResult.ErrorMessage
                };
                result.GeneratedAlert = alert;
                _alertQueueService.EnqueueAlert(alert);
                GateSyncService.Instance.DispatchAlert(alert);
                return result;
            }

            string passportNo = result.MrzResult.PassportNumber;

            // STEP 2: O(1) Manifest Lookup via Hash Table
            var (isManifested, manifest) = _hashTableService.CheckManifest(passportNo);
            result.ManifestFound = isManifested;
            result.Manifest = manifest;

            // STEP 3: O(1) ECL Watchlist Screening via Hash Table
            var (isOnEcl, eclEntry, lookupTime) = _hashTableService.CheckEclWatchlist(passportNo);
            result.IsOnEclWatchlist = isOnEcl;
            result.EclEntry = eclEntry;
            result.EclLookupMicroseconds = lookupTime;

            // STEP 4: Facial Biometric Verification (Cosine Similarity)
            result.BiometricResult = _biometricService.VerifyFaceMatch(liveFaceEmbedding, referenceFaceEmbedding, simulateBlink: livenessPassed);

            // EVALUATION LOGIC
            if (result.IsOnEclWatchlist && result.EclEntry != null)
            {
                // CRITICAL THREAT: ECL Hit
                result.IsCleared = false;
                result.FinalDecision = "ECL_INTERCEPT_DETAIN";
                result.SummaryMessage = $"CRITICAL: Intercept order on Exit Control List by {result.EclEntry.IssuingAgency}. Offense: {result.EclEntry.OffenseCategory}.";

                var alert = new AlertCase
                {
                    GateId = gateId,
                    StoredPhotoPath = passportPhotoPath,
                    LivePhotoPath = livePhotoPath,
                    PassportNumber = passportNo,
                    PassengerName = result.MrzResult.FullName,
                    FlightNumber = manifest?.FlightNumber ?? "UNKNOWN",
                    Severity = AlertSeverity.Critical,
                    BiometricScore = result.BiometricResult.CosineSimilarityScore,
                    FaceDistance = result.BiometricResult.Distance,
                    Reason = "EXIT CONTROL LIST (ECL) MATCH",
                    Details = $"Issuing Agency: {result.EclEntry.IssuingAgency} | FIR: {result.EclEntry.FirReference} | Category: {result.EclEntry.OffenseCategory} | Action: {result.EclEntry.RestrictionLevel}"
                };
                result.GeneratedAlert = alert;
                _alertQueueService.EnqueueAlert(alert);
                GateSyncService.Instance.DispatchAlert(alert);
            }
            else if (!result.BiometricResult.LivenessPassed)
            {
                // Liveness (blink) check was not completed: never clear the passenger automatically.
                result.IsCleared = false;
                result.FinalDecision = "OFFICER_REJECTED";
                result.SummaryMessage = "Liveness check was not completed (no blink detected).";

                var alert = new AlertCase
                {
                    GateId = gateId,
                    StoredPhotoPath = passportPhotoPath,
                    LivePhotoPath = livePhotoPath,
                    PassportNumber = passportNo,
                    PassengerName = result.MrzResult.FullName,
                    FlightNumber = manifest?.FlightNumber ?? "UNKNOWN",
                    Severity = AlertSeverity.High,
                    BiometricScore = result.BiometricResult.CosineSimilarityScore,
                    FaceDistance = result.BiometricResult.Distance,
                    Reason = "Liveness Check Failed",
                    Details = "No natural blink was detected during face verification."
                };
                result.GeneratedAlert = alert;
                _alertQueueService.EnqueueAlert(alert);
                GateSyncService.Instance.DispatchAlert(alert);
            }
            else if (!result.BiometricResult.IsMatch)
            {
                // HIGH THREAT: Biometric Divergence (Euclidean distance above threshold)
                result.IsCleared = false;
                result.FinalDecision = "OFFICER_REJECTED";
                result.SummaryMessage = $"Biometric divergence detected. Face distance: {result.BiometricResult.Distance:F2} (limit {AppSettings.MatchDistanceThreshold:F2}).";

                var alert = new AlertCase
                {
                    GateId = gateId,
                    StoredPhotoPath = passportPhotoPath,
                    LivePhotoPath = livePhotoPath,
                    PassportNumber = passportNo,
                    PassengerName = result.MrzResult.FullName,
                    FlightNumber = manifest?.FlightNumber ?? "UNKNOWN",
                    Severity = AlertSeverity.High,
                    BiometricScore = result.BiometricResult.CosineSimilarityScore,
                    FaceDistance = result.BiometricResult.Distance,
                    Reason = "Biometric Similarity Below Threshold",
                    Details = $"Face distance {result.BiometricResult.Distance:F3} exceeds limit {AppSettings.MatchDistanceThreshold:F2}. Live capture does not match passport photo."
                };
                result.GeneratedAlert = alert;
                _alertQueueService.EnqueueAlert(alert);
                GateSyncService.Instance.DispatchAlert(alert);
            }
            else if (!result.ManifestFound)
            {
                // MEDIUM ISSUE: Manifest Missing
                result.IsCleared = false;
                result.FinalDecision = "OFFICER_REJECTED";
                result.SummaryMessage = "Passenger not found on active flight manifest for this terminal gate.";

                var alert = new AlertCase
                {
                    GateId = gateId,
                    StoredPhotoPath = passportPhotoPath,
                    LivePhotoPath = livePhotoPath,
                    PassportNumber = passportNo,
                    PassengerName = result.MrzResult.FullName,
                    FlightNumber = "NO_MANIFEST",
                    Severity = AlertSeverity.Warning,
                    BiometricScore = result.BiometricResult.CosineSimilarityScore,
                    FaceDistance = result.BiometricResult.Distance,
                    Reason = "Missing Flight Manifest",
                    Details = "No checked-in boarding pass record found for current airport departure wave."
                };
                result.GeneratedAlert = alert;
                _alertQueueService.EnqueueAlert(alert);
                GateSyncService.Instance.DispatchAlert(alert);
            }
            else
            {
                // FULL SUCCESS: Auto Clearance
                result.IsCleared = true;
                result.FinalDecision = "AUTO_CLEARED";
                result.SummaryMessage = "All identity, watchlist, flight manifest, and biometric checks confirmed.";
            }

            // STEP 5: Persist Tamper-Evident SHA-256 Audit Log
            var log = new GateAuditLog
            {
                GateId = gateId,
                PassportNumber = passportNo,
                PassengerName = result.MrzResult.FullName,
                FlightNumber = manifest?.FlightNumber ?? "UNKNOWN",
                BiometricCosineScore = result.BiometricResult.CosineSimilarityScore,
                EclStatus = result.IsOnEclWatchlist ? "ECL_MATCH_FLAGGED" : "CLEAR",
                ManifestStatus = result.ManifestFound ? "CONFIRMED" : "DISCREPANCY",
                FinalDecision = result.FinalDecision,
                OfficerNotes = result.SummaryMessage
            };

            await DatabaseConnection.InsertAuditLogAsync(log);

            return result;
        }
    }
}
