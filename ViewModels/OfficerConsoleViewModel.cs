using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using PakClear.Common;
using PakClear.DSA.PriorityQueue;
using PakClear.Models;
using PakClear.Services;
using PakClear.Services.Audit;
using PakClear.Services.Auth;
using PakClear.Services.Benchmark;
using PakClear.Services.Console;

namespace PakClear.ViewModels
{
    public enum OfficerConsoleViewMode
    {
        Dashboard = 0,
        PriorityQueue = 1,
        CaseReview = 2,
        AuditHistory = 3,
        Statistics = 4,
        Users = 5,
        EclWatchlist = 6
    }

    public class GateTileViewModel : ViewModelBase
    {
        public string GateId { get; }

        private string _status = "IDLE";
        public string Status { get => _status; set => SetProperty(ref _status, value); }

        private string _currentPassenger = "—";
        public string CurrentPassenger { get => _currentPassenger; set => SetProperty(ref _currentPassenger, value); }

        private string _passportNumber = "—";
        public string PassportNumber { get => _passportNumber; set => SetProperty(ref _passportNumber, value); }

        private string _flightNumber = "—";
        public string FlightNumber { get => _flightNumber; set => SetProperty(ref _flightNumber, value); }

        private string _statusColor = "#6B7280";
        public string StatusColor { get => _statusColor; set => SetProperty(ref _statusColor, value); }

        private double _lastSimilarityScore;
        public double LastSimilarityScore { get => _lastSimilarityScore; set => SetProperty(ref _lastSimilarityScore, value); }

        private string _lastUpdated = DateTime.Now.ToString("HH:mm:ss");
        public string LastUpdated { get => _lastUpdated; set => SetProperty(ref _lastUpdated, value); }

        private BitmapImage? _liveFrame;
        public BitmapImage? LiveFrame { get => _liveFrame; set => SetProperty(ref _liveFrame, value); }

        private bool _hasSignal;
        public bool HasSignal
        {
            get => _hasSignal;
            set
            {
                if (SetProperty(ref _hasSignal, value))
                {
                    OnPropertyChanged(nameof(NoSignal));
                    OnPropertyChanged(nameof(SignalDotColor));
                }
            }
        }

        public bool NoSignal => !HasSignal;
        public string SignalDotColor => HasSignal ? "#10B981" : "#EF4444";

        public DateTime LastFrameUtc { get; set; } = DateTime.MinValue;

        public GateTileViewModel(GateMonitorItem source)
        {
            GateId = source.GateId;
            Status = source.Status;
            CurrentPassenger = source.CurrentPassenger;
            PassportNumber = source.PassportNumber;
            FlightNumber = source.FlightNumber;
            StatusColor = source.StatusColor;
            LastSimilarityScore = source.LastSimilarityScore;
            LastUpdated = source.LastUpdated;
        }
    }

    public class AuditLogDisplayItem
    {
        public int LogId { get; set; }
        public DateTime Timestamp { get; set; }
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

    public class BarChartItem
    {
        public string Label { get; set; } = string.Empty;
        public int Count { get; set; }
        public double BarWidth { get; set; }
        public string BarColor { get; set; } = "#10B981";
    }

    public class OfficerConsoleViewModel : ViewModelBase
    {
        private readonly IAlertQueue _alertQueue;
        private readonly AuthService _authService;
        private readonly AuditService _auditService;
        private readonly AuditExportService _exportService;
        private readonly UserManagementService _userManagementService;
        private readonly AlertQueueBenchmark _benchmarkService;

        private readonly List<double> _sessionDecisionSeconds = new();

        private readonly ConcurrentDictionary<string, long> _lastFrameTickByGate = new(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer? _noSignalTimer;

        private int _uiAlertRefreshPending;
        private long _lastAlertSoundTickMs;

        private CancellationTokenSource? _flashCts;
        private CancellationTokenSource? _toastCts;

        // STANDALONE TEST: Simulator & Benchmark cancellation
        private CancellationTokenSource? _simulatorCts;
        private CancellationTokenSource? _benchmarkCts;
        private BenchmarkReport? _lastBenchmarkReport;

        // STANDALONE TEST: Controls visibility of the standalone Alert Generator & test harness panel
        private bool _isStandaloneMode;
        public bool IsStandaloneMode
        {
            get => _isStandaloneMode;
            set => SetProperty(ref _isStandaloneMode, value);
        }

        // Login State
        private bool _isLoggedIn;
        public bool IsLoggedIn
        {
            get => _isLoggedIn;
            set
            {
                if (SetProperty(ref _isLoggedIn, value))
                {
                    RaiseDecisionStateChanged();
                    RaiseExportStateChanged();
                }
            }
        }

        private bool _isLoginBusy;
        public bool IsLoginBusy
        {
            get => _isLoginBusy;
            set
            {
                if (SetProperty(ref _isLoginBusy, value))
                {
                    OnPropertyChanged(nameof(IsNotLoginBusy));
                }
            }
        }
        public bool IsNotLoginBusy => !IsLoginBusy;

        private string _loginBadgeId = string.Empty;
        public string LoginBadgeId { get => _loginBadgeId; set => SetProperty(ref _loginBadgeId, value); }

        private string _loginPassword = string.Empty;
        public string LoginPassword { get => _loginPassword; set => SetProperty(ref _loginPassword, value); }

        private string _loginErrorMessage = string.Empty;
        public string LoginErrorMessage
        {
            get => _loginErrorMessage;
            set
            {
                if (SetProperty(ref _loginErrorMessage, value))
                {
                    OnPropertyChanged(nameof(HasLoginError));
                }
            }
        }
        public bool HasLoginError => !string.IsNullOrWhiteSpace(LoginErrorMessage);

        // Logged-in Officer Profile & Role Gating
        private string _currentBadgeId = string.Empty;
        public string CurrentBadgeId { get => _currentBadgeId; set => SetProperty(ref _currentBadgeId, value); }

        private string _officerName = string.Empty;
        public string OfficerName
        {
            get => _officerName;
            set
            {
                if (SetProperty(ref _officerName, value))
                {
                    OnPropertyChanged(nameof(OfficerInitials));
                }
            }
        }

        private string _officerRank = string.Empty;
        public string OfficerRank { get => _officerRank; set => SetProperty(ref _officerRank, value); }

        private string _stationId = string.Empty;
        public string StationId { get => _stationId; set => SetProperty(ref _stationId, value); }

        private string _currentRole = string.Empty;
        public string CurrentRole
        {
            get => _currentRole;
            set
            {
                if (SetProperty(ref _currentRole, value))
                {
                    OnPropertyChanged(nameof(CanViewStatistics));
                    OnPropertyChanged(nameof(CanManageUsers));
                    OnPropertyChanged(nameof(CanManageEcl));
                    OnPropertyChanged(nameof(CanExportAudit));
                    OnPropertyChanged(nameof(RoleDisplay));
                    RaiseExportStateChanged();
                }
            }
        }

        /// <summary>Human-friendly role name for the sidebar (SUPERVISOR -> Supervisor, ...).</summary>
        public string RoleDisplay => (CurrentRole ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "SUPERVISOR" => "Supervisor",
            "BORDER_OFFICER" => "Border Officer",
            "ADMIN" => "Administrator",
            "" => string.Empty,
            var other => other.Replace('_', ' ')
        };

        public bool CanViewStatistics =>
            string.Equals(CurrentRole, "SUPERVISOR", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(CurrentRole, "ADMIN", StringComparison.OrdinalIgnoreCase);

        public bool CanManageUsers =>
            string.Equals(CurrentRole, "ADMIN", StringComparison.OrdinalIgnoreCase);

        /// <summary>ECL (Exit Control List) maintenance is a supervisory task: Supervisor and Admin only.</summary>
        public bool CanManageEcl =>
            string.Equals(CurrentRole, "SUPERVISOR", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(CurrentRole, "ADMIN", StringComparison.OrdinalIgnoreCase);

        public bool CanExportAudit =>
            string.Equals(CurrentRole, "SUPERVISOR", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(CurrentRole, "ADMIN", StringComparison.OrdinalIgnoreCase);

        public string OfficerInitials
        {
            get
            {
                if (string.IsNullOrWhiteSpace(OfficerName)) return "??";
                var parts = OfficerName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 1) return parts[0][..1].ToUpperInvariant();
                return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
            }
        }

        // Navigation View Mode
        private OfficerConsoleViewMode _viewMode = OfficerConsoleViewMode.Dashboard;
        public OfficerConsoleViewMode ViewMode
        {
            get => _viewMode;
            set
            {
                if (SetProperty(ref _viewMode, value))
                {
                    OnPropertyChanged(nameof(IsDashboardView));
                    OnPropertyChanged(nameof(IsPriorityQueueView));
                    OnPropertyChanged(nameof(IsCaseReviewView));
                    OnPropertyChanged(nameof(IsAuditHistoryView));
                    OnPropertyChanged(nameof(IsStatisticsView));
                    OnPropertyChanged(nameof(IsUsersView));
                    OnPropertyChanged(nameof(IsEclView));
                }
            }
        }

        public bool IsDashboardView => ViewMode == OfficerConsoleViewMode.Dashboard;
        public bool IsPriorityQueueView => ViewMode == OfficerConsoleViewMode.PriorityQueue;
        public bool IsCaseReviewView => ViewMode == OfficerConsoleViewMode.CaseReview;
        public bool IsAuditHistoryView => ViewMode == OfficerConsoleViewMode.AuditHistory;
        public bool IsStatisticsView => ViewMode == OfficerConsoleViewMode.Statistics && CanViewStatistics;
        public bool IsUsersView => ViewMode == OfficerConsoleViewMode.Users && CanManageUsers;
        public bool IsEclView => ViewMode == OfficerConsoleViewMode.EclWatchlist && CanManageEcl;

        // ECL watchlist section (created when a Supervisor/Admin opens it, dropped on logout)
        private EclManagementViewModel? _eclManager;
        public EclManagementViewModel? EclManager
        {
            get => _eclManager;
            private set => SetProperty(ref _eclManager, value);
        }

        private void DisposeEclManager()
        {
            EclManager?.CancelBackgroundWork();
            EclManager = null;
        }

        // Top KPI Counters
        private int _activeGatesCount = 4;
        public int ActiveGatesCount { get => _activeGatesCount; set => SetProperty(ref _activeGatesCount, value); }

        private int _totalClearedToday = 1420;
        public int TotalClearedToday { get => _totalClearedToday; set => SetProperty(ref _totalClearedToday, value); }

        private int _underReviewCount;
        public int UnderReviewCount { get => _underReviewCount; set => SetProperty(ref _underReviewCount, value); }

        private int _totalFlaggedCount;
        public int TotalFlaggedCount { get => _totalFlaggedCount; set => SetProperty(ref _totalFlaggedCount, value); }

        private string _avgProcessingTime = "11.2s";
        public string AvgProcessingTime { get => _avgProcessingTime; set => SetProperty(ref _avgProcessingTime, value); }

        // Critical Alert Notifications
        private bool _isPriorityButtonFlashing;
        public bool IsPriorityButtonFlashing { get => _isPriorityButtonFlashing; set => SetProperty(ref _isPriorityButtonFlashing, value); }

        private bool _isCriticalToastVisible;
        public bool IsCriticalToastVisible { get => _isCriticalToastVisible; set => SetProperty(ref _isCriticalToastVisible, value); }

        private string _criticalToastTitle = string.Empty;
        public string CriticalToastTitle { get => _criticalToastTitle; set => SetProperty(ref _criticalToastTitle, value); }

        private string _criticalToastMessage = string.Empty;
        public string CriticalToastMessage { get => _criticalToastMessage; set => SetProperty(ref _criticalToastMessage, value); }

        // STANDALONE TEST: Top alert display, Frame Simulator, Concurrency Test & Benchmark
        private string _topAlertSummary = "Queue is empty";
        public string TopAlertSummary { get => _topAlertSummary; set => SetProperty(ref _topAlertSummary, value); }

        private bool _isFrameSimulatorRunning;
        public bool IsFrameSimulatorRunning
        {
            get => _isFrameSimulatorRunning;
            set
            {
                if (SetProperty(ref _isFrameSimulatorRunning, value))
                {
                    OnPropertyChanged(nameof(FrameSimulatorButtonText));
                }
            }
        }
        public string FrameSimulatorButtonText => IsFrameSimulatorRunning ? "Stop Frame Simulator" : "Start Frame Simulator";

        private bool _isConcurrencyTestBusy;
        public bool IsConcurrencyTestBusy
        {
            get => _isConcurrencyTestBusy;
            set
            {
                if (SetProperty(ref _isConcurrencyTestBusy, value))
                {
                    OnPropertyChanged(nameof(IsNotConcurrencyTestBusy));
                    RunConcurrencyTestCommand?.RaiseCanExecuteChanged();
                }
            }
        }
        public bool IsNotConcurrencyTestBusy => !IsConcurrencyTestBusy;

        private bool _hasConcurrencyResult;
        public bool HasConcurrencyResult
        {
            get => _hasConcurrencyResult;
            set
            {
                if (SetProperty(ref _hasConcurrencyResult, value))
                {
                    OnPropertyChanged(nameof(ConcurrencyPassedBanner));
                    OnPropertyChanged(nameof(ConcurrencyFailedBanner));
                }
            }
        }

        private bool _concurrencyTestPassed;
        public bool ConcurrencyTestPassed
        {
            get => _concurrencyTestPassed;
            set
            {
                if (SetProperty(ref _concurrencyTestPassed, value))
                {
                    OnPropertyChanged(nameof(ConcurrencyPassedBanner));
                    OnPropertyChanged(nameof(ConcurrencyFailedBanner));
                }
            }
        }

        public bool ConcurrencyPassedBanner => HasConcurrencyResult && ConcurrencyTestPassed;
        public bool ConcurrencyFailedBanner => HasConcurrencyResult && !ConcurrencyTestPassed;

        private string _concurrencyAlertsResultText = string.Empty;
        public string ConcurrencyAlertsResultText { get => _concurrencyAlertsResultText; set => SetProperty(ref _concurrencyAlertsResultText, value); }

        private string _concurrencyAuditResultText = string.Empty;
        public string ConcurrencyAuditResultText { get => _concurrencyAuditResultText; set => SetProperty(ref _concurrencyAuditResultText, value); }

        private string _concurrencyChainResultText = string.Empty;
        public string ConcurrencyChainResultText { get => _concurrencyChainResultText; set => SetProperty(ref _concurrencyChainResultText, value); }

        private string _concurrencyOverallResultText = string.Empty;
        public string ConcurrencyOverallResultText { get => _concurrencyOverallResultText; set => SetProperty(ref _concurrencyOverallResultText, value); }

        // STANDALONE TEST: Benchmark Properties
        public ObservableCollection<BenchmarkRowResult> BenchmarkRows { get; } = new();

        private bool _isBenchmarkBusy;
        public bool IsBenchmarkBusy
        {
            get => _isBenchmarkBusy;
            set
            {
                if (SetProperty(ref _isBenchmarkBusy, value))
                {
                    OnPropertyChanged(nameof(IsNotBenchmarkBusy));
                    OnPropertyChanged(nameof(CanExportBenchmark));
                    RunBenchmarkCommand?.RaiseCanExecuteChanged();
                    ExportBenchmarkCsvCommand?.RaiseCanExecuteChanged();
                }
            }
        }
        public bool IsNotBenchmarkBusy => !IsBenchmarkBusy;

        private bool _hasBenchmarkResults;
        public bool HasBenchmarkResults
        {
            get => _hasBenchmarkResults;
            set
            {
                if (SetProperty(ref _hasBenchmarkResults, value))
                {
                    OnPropertyChanged(nameof(CanExportBenchmark));
                    ExportBenchmarkCsvCommand?.RaiseCanExecuteChanged();
                }
            }
        }

        public bool CanExportBenchmark => HasBenchmarkResults && !IsBenchmarkBusy;

        private string _benchmarkProgressText = string.Empty;
        public string BenchmarkProgressText
        {
            get => _benchmarkProgressText;
            set
            {
                if (SetProperty(ref _benchmarkProgressText, value))
                {
                    OnPropertyChanged(nameof(HasBenchmarkProgress));
                }
            }
        }
        public bool HasBenchmarkProgress => !string.IsNullOrWhiteSpace(BenchmarkProgressText);

        private string _benchmarkSummarySentence = string.Empty;
        public string BenchmarkSummarySentence { get => _benchmarkSummarySentence; set => SetProperty(ref _benchmarkSummarySentence, value); }

        private string _benchmarkExportStatusMessage = string.Empty;
        public string BenchmarkExportStatusMessage
        {
            get => _benchmarkExportStatusMessage;
            set
            {
                if (SetProperty(ref _benchmarkExportStatusMessage, value))
                {
                    OnPropertyChanged(nameof(HasBenchmarkExportStatus));
                }
            }
        }
        public bool HasBenchmarkExportStatus => !string.IsNullOrWhiteSpace(BenchmarkExportStatusMessage);

        // Multi-Gate Monitoring Items
        public ObservableCollection<GateTileViewModel> MonitoredGates { get; } = new();

        // Priority Alert Queue
        public ObservableCollection<AlertCase> ActiveAlerts { get; } = new();

        // Active Case Review
        private AlertCase? _selectedAlert;
        public AlertCase? SelectedAlert
        {
            get => _selectedAlert;
            set
            {
                if (SetProperty(ref _selectedAlert, value))
                {
                    OnPropertyChanged(nameof(HasSelectedAlert));
                    OnPropertyChanged(nameof(NoSelectedAlert));
                    OnPropertyChanged(nameof(IsEclAlert));
                    OnPropertyChanged(nameof(FormattedBiometricScore));
                    OnPropertyChanged(nameof(FaceDistanceBrush));
                    OnPropertyChanged(nameof(LivenessText));
                    OnPropertyChanged(nameof(LivenessBrush));
                    OnPropertyChanged(nameof(HasLivePhoto));
                    OnPropertyChanged(nameof(NoLivePhoto));
                    OnPropertyChanged(nameof(HasStoredPhoto));
                    OnPropertyChanged(nameof(NoStoredPhoto));
                    OnPropertyChanged(nameof(SelectedAlertEclStatus));
                    OnPropertyChanged(nameof(SelectedAlertEclDetails));
                    OnPropertyChanged(nameof(SelectedAlertManifestStatus));
                    RaiseDecisionStateChanged();
                }
            }
        }

        public bool HasSelectedAlert => SelectedAlert != null;
        public bool NoSelectedAlert => SelectedAlert == null;
        public bool IsEclAlert => IsAlertEcl(SelectedAlert);
        public string FormattedBiometricScore => SelectedAlert == null
            ? "—"
            : SelectedAlert.FaceDistance > 0
                ? $"{SelectedAlert.FaceDistance:F2}  ({(SelectedAlert.FaceDistance <= AppSettings.MatchDistanceThreshold ? "MATCH" : "MISMATCH")})"
                : "Not measured";

        // Colour of the face-distance value: green = match, red = mismatch, grey = no measurement.
        public string FaceDistanceBrush => SelectedAlert == null || SelectedAlert.FaceDistance <= 0
            ? "#94A3B8"
            : (SelectedAlert.FaceDistance <= AppSettings.MatchDistanceThreshold ? "#34D399" : "#EF4444");

        // The threshold text always follows the single value in AppSettings.
        public string ThresholdText => $"Clearance threshold: distance at most {AppSettings.MatchDistanceThreshold:F2}";

        private bool LivenessFailed => SelectedAlert != null &&
            SelectedAlert.Reason.Contains("Liveness", StringComparison.OrdinalIgnoreCase);
        public string LivenessText => LivenessFailed ? "Liveness: Failed ✗" : "Liveness: Passed ✓";
        public string LivenessBrush => LivenessFailed ? "#EF4444" : "#34D399";

        public bool HasLivePhoto => PhotoExists(SelectedAlert?.LivePhotoPath);
        public bool NoLivePhoto => !HasLivePhoto;
        public bool HasStoredPhoto => PhotoExists(SelectedAlert?.StoredPhotoPath);
        public bool NoStoredPhoto => !HasStoredPhoto;
        private static bool PhotoExists(string? path) => !string.IsNullOrWhiteSpace(path) && File.Exists(path);

        public string SelectedAlertEclStatus =>
            SelectedAlert == null ? "—" : (IsAlertEcl(SelectedAlert) ? "ECL_MATCH_FLAGGED" : "CLEAR");

        public string SelectedAlertEclDetails =>
            SelectedAlert == null
                ? "No alert selected."
                : (IsAlertEcl(SelectedAlert)
                    ? SelectedAlert.Details
                    : "CLEAR — No Exit Control List (ECL) match on record.");

        public string SelectedAlertManifestStatus =>
            SelectedAlert == null ? "—" : DetermineManifestStatus(SelectedAlert);

        private string _officerNotesInput = string.Empty;
        public string OfficerNotesInput
        {
            get => _officerNotesInput;
            set
            {
                if (SetProperty(ref _officerNotesInput, value))
                {
                    if (HasDecisionError && (_officerNotesInput?.Trim().Length ?? 0) >= 10)
                    {
                        DecisionErrorMessage = string.Empty;
                    }
                }
            }
        }

        private bool _isDecisionBusy;
        public bool IsDecisionBusy
        {
            get => _isDecisionBusy;
            set
            {
                if (SetProperty(ref _isDecisionBusy, value))
                {
                    RaiseDecisionStateChanged();
                }
            }
        }

        public bool CanExecuteDecision => IsLoggedIn && SelectedAlert != null && !IsDecisionBusy;

        private string _decisionErrorMessage = string.Empty;
        public string DecisionErrorMessage
        {
            get => _decisionErrorMessage;
            set
            {
                if (SetProperty(ref _decisionErrorMessage, value))
                {
                    OnPropertyChanged(nameof(HasDecisionError));
                }
            }
        }
        public bool HasDecisionError => !string.IsNullOrWhiteSpace(DecisionErrorMessage);

        private string _decisionSuccessMessage = string.Empty;
        public string DecisionSuccessMessage
        {
            get => _decisionSuccessMessage;
            set
            {
                if (SetProperty(ref _decisionSuccessMessage, value))
                {
                    OnPropertyChanged(nameof(HasDecisionSuccess));
                }
            }
        }
        public bool HasDecisionSuccess => !string.IsNullOrWhiteSpace(DecisionSuccessMessage);

        // Audit History
        public ObservableCollection<AuditLogDisplayItem> AuditLogs { get; } = new();

        private AuditLogDisplayItem? _selectedAuditLog;
        public AuditLogDisplayItem? SelectedAuditLog
        {
            get => _selectedAuditLog;
            set
            {
                if (SetProperty(ref _selectedAuditLog, value))
                {
                    OnPropertyChanged(nameof(HasSelectedAuditLog));
                    OnPropertyChanged(nameof(NoSelectedAuditLog));
                }
            }
        }
        public bool HasSelectedAuditLog => SelectedAuditLog != null;
        public bool NoSelectedAuditLog => SelectedAuditLog == null;

        public IReadOnlyList<string> FilterGateOptions { get; } = new[]
        {
            "All Gates",
            "Gate 01",
            "Gate 02",
            "Gate 03",
            "Gate 04",
            "Gate A1",
            "Gate A2",
            "Gate A3",
            "Gate A4"
        };

        public IReadOnlyList<string> FilterDecisionOptions { get; } = new[]
        {
            "All Decisions",
            "AUTO_CLEARED",
            "OFFICER_OVERRIDE_APPROVED",
            "OFFICER_REJECTED",
            "ECL_INTERCEPT_DETAIN",
            "SYSTEM_SCAN_ERROR"
        };

        private DateTime? _filterDateFrom;
        public DateTime? FilterDateFrom { get => _filterDateFrom; set => SetProperty(ref _filterDateFrom, value); }

        private DateTime? _filterDateTo;
        public DateTime? FilterDateTo { get => _filterDateTo; set => SetProperty(ref _filterDateTo, value); }

        private string _selectedFilterGate = "All Gates";
        public string SelectedFilterGate { get => _selectedFilterGate; set => SetProperty(ref _selectedFilterGate, value); }

        private string _selectedFilterDecision = "All Decisions";
        public string SelectedFilterDecision { get => _selectedFilterDecision; set => SetProperty(ref _selectedFilterDecision, value); }

        private string _filterPassportNumber = string.Empty;
        public string FilterPassportNumber { get => _filterPassportNumber; set => SetProperty(ref _filterPassportNumber, value); }

        private string _filterOfficerBadge = string.Empty;
        public string FilterOfficerBadge { get => _filterOfficerBadge; set => SetProperty(ref _filterOfficerBadge, value); }

        private bool _isVerifyChainBusy;
        public bool IsVerifyChainBusy
        {
            get => _isVerifyChainBusy;
            set
            {
                if (SetProperty(ref _isVerifyChainBusy, value))
                {
                    OnPropertyChanged(nameof(IsNotVerifyChainBusy));
                    VerifyChainCommand?.RaiseCanExecuteChanged();
                }
            }
        }
        public bool IsNotVerifyChainBusy => !IsVerifyChainBusy;

        private bool _hasVerifyChainResult;
        public bool HasVerifyChainResult
        {
            get => _hasVerifyChainResult;
            set
            {
                if (SetProperty(ref _hasVerifyChainResult, value))
                {
                    OnPropertyChanged(nameof(ShowValidChainBanner));
                    OnPropertyChanged(nameof(ShowBrokenChainBanner));
                }
            }
        }

        private bool _isVerifyChainValid;
        public bool IsVerifyChainValid
        {
            get => _isVerifyChainValid;
            set
            {
                if (SetProperty(ref _isVerifyChainValid, value))
                {
                    OnPropertyChanged(nameof(ShowValidChainBanner));
                    OnPropertyChanged(nameof(ShowBrokenChainBanner));
                }
            }
        }

        public bool ShowValidChainBanner => HasVerifyChainResult && IsVerifyChainValid;
        public bool ShowBrokenChainBanner => HasVerifyChainResult && !IsVerifyChainValid;

        private string _verifyChainResultMessage = string.Empty;
        public string VerifyChainResultMessage { get => _verifyChainResultMessage; set => SetProperty(ref _verifyChainResultMessage, value); }

        private bool _isExportBusy;
        public bool IsExportBusy
        {
            get => _isExportBusy;
            set
            {
                if (SetProperty(ref _isExportBusy, value))
                {
                    RaiseExportStateChanged();
                }
            }
        }

        public bool CanExecuteExport => IsLoggedIn && CanExportAudit && !IsExportBusy;

        private string _exportSuccessMessage = string.Empty;
        public string ExportSuccessMessage
        {
            get => _exportSuccessMessage;
            set
            {
                if (SetProperty(ref _exportSuccessMessage, value))
                {
                    OnPropertyChanged(nameof(HasExportSuccess));
                }
            }
        }
        public bool HasExportSuccess => !string.IsNullOrWhiteSpace(ExportSuccessMessage);

        private string _auditLoadErrorMessage = string.Empty;
        public string AuditLoadErrorMessage
        {
            get => _auditLoadErrorMessage;
            set
            {
                if (SetProperty(ref _auditLoadErrorMessage, value))
                {
                    OnPropertyChanged(nameof(HasAuditLoadError));
                }
            }
        }
        public bool HasAuditLoadError => !string.IsNullOrWhiteSpace(AuditLoadErrorMessage);

        // Statistics Screen
        private int _statAutoClearedCount;
        public int StatAutoClearedCount { get => _statAutoClearedCount; set => SetProperty(ref _statAutoClearedCount, value); }

        private int _statRejectedCount;
        public int StatRejectedCount { get => _statRejectedCount; set => SetProperty(ref _statRejectedCount, value); }

        private int _statEclHitsCount;
        public int StatEclHitsCount { get => _statEclHitsCount; set => SetProperty(ref _statEclHitsCount, value); }

        private int _statOverridesCount;
        public int StatOverridesCount { get => _statOverridesCount; set => SetProperty(ref _statOverridesCount, value); }

        private string _statAvgDecisionTime = "N/A";
        public string StatAvgDecisionTime { get => _statAvgDecisionTime; set => SetProperty(ref _statAvgDecisionTime, value); }

        private int _statTotalEventsCount;
        public int StatTotalEventsCount { get => _statTotalEventsCount; set => SetProperty(ref _statTotalEventsCount, value); }

        public ObservableCollection<BarChartItem> GateChartBars { get; } = new();
        public ObservableCollection<BarChartItem> HourlyChartBars { get; } = new();

        // Users Screen
        public ObservableCollection<UserAccountItem> UsersList { get; } = new();

        private UserAccountItem? _selectedUser;
        public UserAccountItem? SelectedUser
        {
            get => _selectedUser;
            set
            {
                if (SetProperty(ref _selectedUser, value))
                {
                    OnPropertyChanged(nameof(HasSelectedUser));
                    OnPropertyChanged(nameof(ToggleUserActiveButtonText));
                    RaiseUserActionStateChanged();
                }
            }
        }

        public bool HasSelectedUser => SelectedUser != null && CanManageUsers && !IsUserActionBusy;
        public string ToggleUserActiveButtonText => (SelectedUser?.IsActive ?? true) ? "Deactivate" : "Activate";

        public IReadOnlyList<string> RoleOptions { get; } = new[]
        {
            "BORDER_OFFICER",
            "SUPERVISOR",
            "ADMIN"
        };

        private string _newOfficerBadgeId = string.Empty;
        public string NewOfficerBadgeId { get => _newOfficerBadgeId; set => SetProperty(ref _newOfficerBadgeId, value); }

        private string _newOfficerFullName = string.Empty;
        public string NewOfficerFullName { get => _newOfficerFullName; set => SetProperty(ref _newOfficerFullName, value); }

        private string _newOfficerRankTitle = string.Empty;
        public string NewOfficerRankTitle { get => _newOfficerRankTitle; set => SetProperty(ref _newOfficerRankTitle, value); }

        private string _newOfficerRole = "BORDER_OFFICER";
        public string NewOfficerRole { get => _newOfficerRole; set => SetProperty(ref _newOfficerRole, value); }

        private string _newOfficerPassword = string.Empty;
        public string NewOfficerPassword { get => _newOfficerPassword; set => SetProperty(ref _newOfficerPassword, value); }

        private string _resetUserPasswordInput = string.Empty;
        public string ResetUserPasswordInput { get => _resetUserPasswordInput; set => SetProperty(ref _resetUserPasswordInput, value); }

        private bool _isUserActionBusy;
        public bool IsUserActionBusy
        {
            get => _isUserActionBusy;
            set
            {
                if (SetProperty(ref _isUserActionBusy, value))
                {
                    OnPropertyChanged(nameof(IsNotUserActionBusy));
                    OnPropertyChanged(nameof(HasSelectedUser));
                    RaiseUserActionStateChanged();
                }
            }
        }
        public bool IsNotUserActionBusy => !IsUserActionBusy;

        private string _userActionErrorMessage = string.Empty;
        public string UserActionErrorMessage
        {
            get => _userActionErrorMessage;
            set
            {
                if (SetProperty(ref _userActionErrorMessage, value))
                {
                    OnPropertyChanged(nameof(HasUserActionError));
                }
            }
        }
        public bool HasUserActionError => !string.IsNullOrWhiteSpace(UserActionErrorMessage);

        private string _userActionSuccessMessage = string.Empty;
        public string UserActionSuccessMessage
        {
            get => _userActionSuccessMessage;
            set
            {
                if (SetProperty(ref _userActionSuccessMessage, value))
                {
                    OnPropertyChanged(nameof(HasUserActionSuccess));
                }
            }
        }
        public bool HasUserActionSuccess => !string.IsNullOrWhiteSpace(UserActionSuccessMessage);

        // Full-screen view of a single gate camera (click a gate tile to open, Esc / Back to close)
        private GateTileViewModel? _focusedGate;
        public GateTileViewModel? FocusedGate
        {
            get => _focusedGate;
            set
            {
                if (SetProperty(ref _focusedGate, value))
                {
                    OnPropertyChanged(nameof(IsGateFocused));
                    OnPropertyChanged(nameof(IsGateGridVisible));
                }
            }
        }
        public bool IsGateFocused => _focusedGate != null;
        public bool IsGateGridVisible => _focusedGate == null;
        public ICommand FocusGateCommand { get; }
        public ICommand ExitGateFocusCommand { get; }

        // Commands
        public ICommand LoginCommand { get; }
        public ICommand LogoutCommand { get; }
        public ICommand SwitchViewCommand { get; }
        public ICommand ReviewCaseCommand { get; }
        public RelayCommand AllowClearanceOverrideCommand { get; }
        public RelayCommand FlagAndRejectCommand { get; }
        public ICommand RefreshAuditLogsCommand { get; }
        public ICommand ApplyAuditFilterCommand { get; }
        public ICommand ClearAuditFilterCommand { get; }
        public RelayCommand VerifyChainCommand { get; }
        public RelayCommand ExportCsvCommand { get; }
        public RelayCommand ExportPdfCommand { get; }
        public ICommand RefreshStatisticsCommand { get; }
        public ICommand RefreshUsersCommand { get; }
        public RelayCommand AddOfficerCommand { get; }
        public RelayCommand ToggleUserActiveCommand { get; }
        public RelayCommand ResetUserPasswordCommand { get; }
        public RelayCommand UnlockUserCommand { get; }
        public ICommand DismissToastCommand { get; }

        // STANDALONE TEST commands
        public ICommand InjectCriticalAlertCommand { get; }
        public ICommand InjectHighAlertCommand { get; }
        public ICommand InjectMediumAlertCommand { get; }
        public ICommand InjectLowAlertCommand { get; }
        public ICommand Flood200AlertsCommand { get; }
        public ICommand ClearQueueCommand { get; }
        public RelayCommand RunConcurrencyTestCommand { get; }
        public ICommand ToggleFrameSimulatorCommand { get; }
        public RelayCommand RunBenchmarkCommand { get; }
        public RelayCommand ExportBenchmarkCsvCommand { get; }

        public OfficerConsoleViewModel()
            : this(
                new AuthService(),
                new AuditService(),
                new AlertPriorityQueueService(),
                new AuditExportService(),
                new UserManagementService(),
                new AlertQueueBenchmark())
        {
        }

        public OfficerConsoleViewModel(
            AuthService authService,
            AuditService auditService,
            IAlertQueue alertQueue,
            AuditExportService? exportService = null,
            UserManagementService? userManagementService = null,
            AlertQueueBenchmark? benchmarkService = null)
        {
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
            _alertQueue = alertQueue ?? throw new ArgumentNullException(nameof(alertQueue));
            _exportService = exportService ?? new AuditExportService();
            _userManagementService = userManagementService ?? new UserManagementService();
            _benchmarkService = benchmarkService ?? new AlertQueueBenchmark();

            LoginCommand = new RelayCommand(() => _ = ExecuteLoginAsync(), () => !IsLoginBusy);
            LogoutCommand = new RelayCommand(ExecuteLogout);
            SwitchViewCommand = new RelayCommand(ExecuteSwitchView);
            FocusGateCommand = new RelayCommand(param =>
            {
                if (param is GateTileViewModel gate)
                {
                    FocusedGate = gate;
                }
            });
            ExitGateFocusCommand = new RelayCommand(() => FocusedGate = null);

            ReviewCaseCommand = new RelayCommand(param =>
            {
                if (param is AlertCase alert)
                {
                    DecisionErrorMessage = string.Empty;
                    DecisionSuccessMessage = string.Empty;
                    SelectedAlert = alert;
                    ViewMode = OfficerConsoleViewMode.CaseReview;
                }
            });

            AllowClearanceOverrideCommand = new RelayCommand(
                () => _ = ExecuteDecisionAsync(approved: true),
                () => CanExecuteDecision);

            FlagAndRejectCommand = new RelayCommand(
                () => _ = ExecuteDecisionAsync(approved: false),
                () => CanExecuteDecision);

            RefreshAuditLogsCommand = new RelayCommand(() => _ = LoadAuditLogsAsync());
            ApplyAuditFilterCommand = new RelayCommand(() => _ = LoadAuditLogsAsync());
            ClearAuditFilterCommand = new RelayCommand(() => _ = ClearAuditFiltersAsync());
            VerifyChainCommand = new RelayCommand(() => _ = ExecuteVerifyChainAsync(), () => IsNotVerifyChainBusy);
            ExportCsvCommand = new RelayCommand(() => _ = ExecuteExportCsvAsync(), () => CanExecuteExport);
            ExportPdfCommand = new RelayCommand(() => _ = ExecuteExportPdfAsync(), () => CanExecuteExport);

            RefreshStatisticsCommand = new RelayCommand(() => _ = LoadStatisticsAsync());

            RefreshUsersCommand = new RelayCommand(() => _ = LoadUsersAsync());
            AddOfficerCommand = new RelayCommand(() => _ = ExecuteAddOfficerAsync(), () => CanManageUsers && !IsUserActionBusy);
            ToggleUserActiveCommand = new RelayCommand(() => _ = ExecuteToggleUserActiveAsync(), () => HasSelectedUser);
            ResetUserPasswordCommand = new RelayCommand(() => _ = ExecuteResetUserPasswordAsync(), () => HasSelectedUser);
            UnlockUserCommand = new RelayCommand(() => _ = ExecuteUnlockUserAsync(), () => HasSelectedUser);

            DismissToastCommand = new RelayCommand(() => IsCriticalToastVisible = false);

            // STANDALONE TEST commands
            InjectCriticalAlertCommand = new RelayCommand(() => _ = InjectSingleAlertAsync(AlertSeverity.Critical));
            InjectHighAlertCommand = new RelayCommand(() => _ = InjectSingleAlertAsync(AlertSeverity.High));
            InjectMediumAlertCommand = new RelayCommand(() => _ = InjectSingleAlertAsync(AlertSeverity.Warning));
            InjectLowAlertCommand = new RelayCommand(() => _ = InjectSingleAlertAsync(AlertSeverity.Info));
            Flood200AlertsCommand = new RelayCommand(() => _ = ExecuteFlood200AlertsAsync());
            ClearQueueCommand = new RelayCommand(ExecuteClearQueue);
            RunConcurrencyTestCommand = new RelayCommand(() => _ = ExecuteConcurrencyTestAsync(), () => IsNotConcurrencyTestBusy);
            ToggleFrameSimulatorCommand = new RelayCommand(ToggleFrameSimulator);
            RunBenchmarkCommand = new RelayCommand(() => _ = ExecuteRunBenchmarkAsync(), () => IsNotBenchmarkBusy);
            ExportBenchmarkCsvCommand = new RelayCommand(ExecuteExportBenchmarkCsv, () => CanExportBenchmark);

            foreach (var gate in GateSyncService.Instance.Gates.Values.OrderBy(g => g.GateId))
            {
                MonitoredGates.Add(new GateTileViewModel(gate));
            }

            GateSyncService.Instance.GateStatusChanged += OnGateStatusChanged;
            GateSyncService.Instance.NewAlertDispatched += OnNewAlertDispatched;
            GateFrameFeed.FrameCaptured += OnFrameCaptured;

            if (Application.Current?.Dispatcher != null)
            {
                _noSignalTimer = new DispatcherTimer(DispatcherPriority.Normal, Application.Current.Dispatcher)
                {
                    Interval = TimeSpan.FromMilliseconds(500)
                };
                _noSignalTimer.Tick += OnNoSignalTimerTick;
                _noSignalTimer.Start();
            }

            SeedInitialAlerts();
            _ = LoadAuditLogsAsync();
        }

        private void ExecuteSwitchView(object? param)
        {
            if (param is not string str || !Enum.TryParse<OfficerConsoleViewMode>(str, out var mode))
                return;

            if (mode == OfficerConsoleViewMode.Statistics && !CanViewStatistics)
                return;

            if (mode == OfficerConsoleViewMode.Users && !CanManageUsers)
                return;

            if (mode == OfficerConsoleViewMode.EclWatchlist && !CanManageEcl)
                return;

            FocusedGate = null;

            // "Review next case": the sidebar item opens the highest-priority pending alert.
            if (mode == OfficerConsoleViewMode.CaseReview &&
                (SelectedAlert == null || SelectedAlert.Status != "PENDING_REVIEW"))
            {
                AlertCase? next = _alertQueue.Peek();
                if (next != null)
                {
                    DecisionErrorMessage = string.Empty;
                    DecisionSuccessMessage = string.Empty;
                }
                SelectedAlert = next;
            }

            ViewMode = mode;

            if (mode == OfficerConsoleViewMode.AuditHistory)
            {
                _ = LoadAuditLogsAsync();
            }
            else if (mode == OfficerConsoleViewMode.Statistics)
            {
                _ = LoadStatisticsAsync();
            }
            else if (mode == OfficerConsoleViewMode.Users)
            {
                _ = LoadUsersAsync();
            }
            else if (mode == OfficerConsoleViewMode.EclWatchlist)
            {
                if (EclManager == null)
                    EclManager = new EclManagementViewModel(CurrentBadgeId);
                else
                    _ = EclManager.LoadAsync();
            }
        }

        public void Cleanup()
        {
            GateSyncService.Instance.GateStatusChanged -= OnGateStatusChanged;
            GateSyncService.Instance.NewAlertDispatched -= OnNewAlertDispatched;
            GateFrameFeed.FrameCaptured -= OnFrameCaptured;
            _noSignalTimer?.Stop();
            StopFrameSimulator();
            _benchmarkCts?.Cancel();
            DisposeEclManager();
            _flashCts?.Cancel();
            _toastCts?.Cancel();
        }

        private void OnNoSignalTimerTick(object? sender, EventArgs e)
        {
            DateTime nowUtc = DateTime.UtcNow;
            foreach (var gate in MonitoredGates)
            {
                if (gate.HasSignal && (nowUtc - gate.LastFrameUtc).TotalSeconds >= 3.0)
                {
                    gate.HasSignal = false;
                    gate.LiveFrame = null;
                }
            }
        }

        private void OnFrameCaptured(string gateId, byte[] jpegBytes)
        {
            if (string.IsNullOrWhiteSpace(gateId) || jpegBytes == null || jpegBytes.Length == 0)
                return;

            long nowMs = Environment.TickCount64;
            long lastMs = _lastFrameTickByGate.GetOrAdd(gateId, 0L);
            if (nowMs - lastMs < 190)
                return;

            _lastFrameTickByGate[gateId] = nowMs;

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null) return;

            dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                BitmapImage? frozenImage = DecodeFrozenBitmap(jpegBytes);
                if (frozenImage == null) return;

                GateTileViewModel? tile = MonitoredGates.FirstOrDefault(
                    g => string.Equals(g.GateId, gateId, StringComparison.OrdinalIgnoreCase));

                if (tile == null)
                {
                    tile = new GateTileViewModel(new GateMonitorItem { GateId = gateId });
                    MonitoredGates.Add(tile);
                }

                tile.LiveFrame = frozenImage;
                tile.LastFrameUtc = DateTime.UtcNow;
                tile.HasSignal = true;
            }));
        }

        private static BitmapImage? DecodeFrozenBitmap(byte[] jpegBytes)
        {
            try
            {
                using var ms = new MemoryStream(jpegBytes);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bitmap.StreamSource = ms;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch
            {
                return null;
            }
        }

        private void RaiseDecisionStateChanged()
        {
            OnPropertyChanged(nameof(CanExecuteDecision));
            AllowClearanceOverrideCommand?.RaiseCanExecuteChanged();
            FlagAndRejectCommand?.RaiseCanExecuteChanged();
        }

        private void RaiseExportStateChanged()
        {
            OnPropertyChanged(nameof(CanExecuteExport));
            ExportCsvCommand?.RaiseCanExecuteChanged();
            ExportPdfCommand?.RaiseCanExecuteChanged();
        }

        private void RaiseUserActionStateChanged()
        {
            AddOfficerCommand?.RaiseCanExecuteChanged();
            ToggleUserActiveCommand?.RaiseCanExecuteChanged();
            ResetUserPasswordCommand?.RaiseCanExecuteChanged();
            UnlockUserCommand?.RaiseCanExecuteChanged();
        }

        private static bool IsAlertEcl(AlertCase? alert)
        {
            if (alert == null) return false;
            return alert.Severity == AlertSeverity.Critical ||
                   alert.Reason.Contains("ECL", StringComparison.OrdinalIgnoreCase) ||
                   alert.CaseId.StartsWith("ECL", StringComparison.OrdinalIgnoreCase);
        }

        private static string DetermineManifestStatus(AlertCase alert)
        {
            if (alert.Reason.Contains("Manifest", StringComparison.OrdinalIgnoreCase) ||
                alert.Reason.Contains("Booking", StringComparison.OrdinalIgnoreCase) ||
                alert.Reason.Contains("Discrepancy", StringComparison.OrdinalIgnoreCase) ||
                alert.Details.Contains("no booking", StringComparison.OrdinalIgnoreCase))
            {
                return "DISCREPANCY";
            }
            return "CONFIRMED";
        }

        private async Task ExecuteLoginAsync()
        {
            if (IsLoginBusy) return;

            IsLoginBusy = true;
            LoginErrorMessage = string.Empty;

            try
            {
                AuthResult result = await _authService.LoginAsync(LoginBadgeId, LoginPassword);

                if (result.IsSuccess && result.Officer != null)
                {
                    CurrentBadgeId = result.Officer.BadgeID;
                    OfficerName = result.Officer.FullName;
                    OfficerRank = result.Officer.RankTitle;
                    StationId = result.Officer.StationID;
                    CurrentRole = result.Officer.Role;
                    LoginPassword = string.Empty;
                    LoginErrorMessage = string.Empty;
                    DecisionErrorMessage = string.Empty;
                    DecisionSuccessMessage = string.Empty;
                    ExportSuccessMessage = string.Empty;
                    UserActionErrorMessage = string.Empty;
                    UserActionSuccessMessage = string.Empty;
                    ViewMode = OfficerConsoleViewMode.Dashboard;
                    IsLoggedIn = true;

                    RaiseUserActionStateChanged();
                    await LoadAuditLogsAsync();
                }
                else
                {
                    LoginErrorMessage = result.ErrorMessage;
                    LoginPassword = string.Empty;
                }
            }
            catch (Exception ex)
            {
                LoginErrorMessage = $"Login error: {ex.Message}";
            }
            finally
            {
                IsLoginBusy = false;
            }
        }

        private void ExecuteLogout()
        {
            StopFrameSimulator();
            _benchmarkCts?.Cancel();
            DisposeEclManager();
            FocusedGate = null;
            IsLoggedIn = false;
            IsCriticalToastVisible = false;
            IsPriorityButtonFlashing = false;
            HasVerifyChainResult = false;
            VerifyChainResultMessage = string.Empty;
            ExportSuccessMessage = string.Empty;
            AuditLoadErrorMessage = string.Empty;
            UserActionErrorMessage = string.Empty;
            UserActionSuccessMessage = string.Empty;
            NewOfficerPassword = string.Empty;
            ResetUserPasswordInput = string.Empty;
            SelectedUser = null;
            UsersList.Clear();
            CurrentBadgeId = string.Empty;
            OfficerName = string.Empty;
            OfficerRank = string.Empty;
            StationId = string.Empty;
            CurrentRole = string.Empty;
            LoginBadgeId = string.Empty;
            LoginPassword = string.Empty;
            LoginErrorMessage = string.Empty;
            OfficerNotesInput = string.Empty;
            DecisionErrorMessage = string.Empty;
            DecisionSuccessMessage = string.Empty;
            ViewMode = OfficerConsoleViewMode.Dashboard;
            RaiseUserActionStateChanged();
        }

        private void SeedInitialAlerts()
        {
            var baseTime = DateTime.Now.AddMinutes(-5);

            var eclAlert = new AlertCase
            {
                CaseId = "ECL-4412",
                GateId = "Gate A3",
                PassengerName = "Tariq Mehmood",
                PassportNumber = "PK9918234",
                FlightNumber = "PK 785 (ISB -> LHR)",
                Severity = AlertSeverity.Critical,
                Timestamp = baseTime,
                BiometricScore = 0.942,
                Reason = "EXIT CONTROL LIST (ECL) MATCH",
                Details = "Supreme Court / NAB FIR-4412/2024. Offense: Financial Crime & Money Laundering. Action: OFFLOAD AND DETAIN."
            };

            var bioAlert = new AlertCase
            {
                CaseId = "BIO-1089",
                GateId = "Gate A1",
                PassengerName = "Unknown Impostor (claiming Umer Anjum)",
                PassportNumber = "PK2048593",
                FlightNumber = "PK 785 (ISB -> LHR)",
                Severity = AlertSeverity.High,
                Timestamp = baseTime.AddSeconds(20),
                BiometricScore = 0.541,
                Reason = "Biometric Similarity Below Threshold (54.1%)",
                Details = "Cosine similarity divergence exceeds 0.25 tolerance. Secondary passport inspection mandated."
            };

            var manifestAlert = new AlertCase
            {
                CaseId = "MNF-3021",
                GateId = "Gate A4",
                PassengerName = "Alsa Amir",
                PassportNumber = "PK4829103",
                FlightNumber = "QR 615",
                Severity = AlertSeverity.Warning,
                Timestamp = baseTime.AddSeconds(40),
                BiometricScore = 0.910,
                Reason = "Gate Manifest Discrepancy",
                Details = "Passenger ticket is assigned to Terminal 2 Gate B4, but attempted clearance at Terminal 1 Gate A4."
            };

            _alertQueue.Enqueue(eclAlert);
            _alertQueue.Enqueue(bioAlert);
            _alertQueue.Enqueue(manifestAlert);

            RefreshAlertsList();
            SelectedAlert = _alertQueue.Peek();
        }

        private void RefreshAlertsList()
        {
            IReadOnlyList<AlertCase> snapshot = _alertQueue.Snapshot();

            ActiveAlerts.Clear();
            foreach (var alert in snapshot)
            {
                ActiveAlerts.Add(alert);
            }

            UnderReviewCount = _alertQueue.Count;
            TotalFlaggedCount = snapshot.Count(x => x.Severity == AlertSeverity.Critical);

            AlertCase? top = _alertQueue.Peek();
            TopAlertSummary = top != null
                ? $"Top Alert: [{top.Severity} ({top.PriorityScore})] {top.CaseId} — {top.PassengerName} | {top.GateId} | {top.Timestamp:HH:mm:ss.fff}"
                : "Top Alert: Queue is empty";
        }

        private static void RunOnUiThread(Action action)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                dispatcher.Invoke(action);
            }
        }

        private void ScheduleCoalescedAlertUiRefresh(AlertCase? latestAlert)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null)
            {
                RefreshAlertsList();
                return;
            }

            if (Interlocked.Exchange(ref _uiAlertRefreshPending, 1) == 0)
            {
                dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    Interlocked.Exchange(ref _uiAlertRefreshPending, 0);
                    RefreshAlertsList();
                    if (ViewMode != OfficerConsoleViewMode.CaseReview || SelectedAlert == null)
                    {
                        SelectedAlert = _alertQueue.Peek();
                    }
                }));
            }

            if (latestAlert != null && latestAlert.Severity == AlertSeverity.Critical)
            {
                dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    TriggerCriticalAlertNotification(latestAlert);
                }));
            }
        }

        private void OnNewAlertDispatched(object? sender, AlertCase alert)
        {
            if (alert == null) return;

            _alertQueue.Enqueue(alert);
            ScheduleCoalescedAlertUiRefresh(alert);
        }

        private void TriggerCriticalAlertNotification(AlertCase alert)
        {
            long nowMs = Environment.TickCount64;
            long prevSoundMs = Interlocked.Read(ref _lastAlertSoundTickMs);
            if (nowMs - prevSoundMs >= 1000 &&
                Interlocked.CompareExchange(ref _lastAlertSoundTickMs, nowMs, prevSoundMs) == prevSoundMs)
            {
                try
                {
                    SystemSounds.Exclamation.Play();
                }
                catch
                {
                    // Ignore if audio device is unavailable
                }
            }

            _ = FlashPriorityButtonAsync();
            _ = ShowCriticalToastAsync(alert);
        }

        private async Task FlashPriorityButtonAsync()
        {
            _flashCts?.Cancel();
            var cts = new CancellationTokenSource();
            _flashCts = cts;

            try
            {
                for (int i = 0; i < 3; i++)
                {
                    IsPriorityButtonFlashing = true;
                    await Task.Delay(280, cts.Token);
                    IsPriorityButtonFlashing = false;
                    await Task.Delay(220, cts.Token);
                }
            }
            catch (TaskCanceledException)
            {
            }
            finally
            {
                if (_flashCts == cts)
                {
                    IsPriorityButtonFlashing = false;
                }
            }
        }

        private async Task ShowCriticalToastAsync(AlertCase alert)
        {
            _toastCts?.Cancel();
            var cts = new CancellationTokenSource();
            _toastCts = cts;

            CriticalToastTitle = $"CRITICAL ALERT — {alert.GateId}";
            CriticalToastMessage = $"{alert.PassengerName} ({alert.PassportNumber})\n{alert.Reason}";
            IsCriticalToastVisible = true;

            try
            {
                await Task.Delay(4000, cts.Token);
                IsCriticalToastVisible = false;
            }
            catch (TaskCanceledException)
            {
            }
        }

        private void OnGateStatusChanged(object? sender, GateStatusChangeEventArgs e)
        {
            var dispatcher = Application.Current?.Dispatcher;
            Action update = () =>
            {
                var existing = MonitoredGates.FirstOrDefault(
                    g => string.Equals(g.GateId, e.GateId, StringComparison.OrdinalIgnoreCase));

                if (existing == null)
                {
                    existing = new GateTileViewModel(new GateMonitorItem { GateId = e.GateId });
                    MonitoredGates.Add(existing);
                }

                existing.CurrentPassenger = string.IsNullOrWhiteSpace(e.PassengerName) ? "—" : e.PassengerName;
                existing.PassportNumber = string.IsNullOrWhiteSpace(e.PassportNumber) ? "—" : e.PassportNumber;
                existing.FlightNumber = string.IsNullOrWhiteSpace(e.FlightNumber) ? "—" : e.FlightNumber;
                existing.LastSimilarityScore = e.BiometricScore;
                existing.LastUpdated = DateTime.Now.ToString("HH:mm:ss");

                switch (e.Step)
                {
                    case GateWorkflowStep.Idle:
                    case GateWorkflowStep.Welcome:
                        existing.Status = "IDLE";
                        existing.StatusColor = "#6B7280";
                        break;
                    case GateWorkflowStep.ScanPassport:
                    case GateWorkflowStep.TravelDetails:
                    case GateWorkflowStep.CaptureFace:
                    case GateWorkflowStep.Verifying:
                        existing.Status = "PROCESSING";
                        existing.StatusColor = "#3B82F6";
                        break;
                    case GateWorkflowStep.Cleared:
                        existing.Status = "CLEARED";
                        existing.StatusColor = "#10B981";
                        TotalClearedToday++;
                        break;
                    case GateWorkflowStep.FlaggedHold:
                        existing.Status = "FLAGGED - HOLD";
                        existing.StatusColor = "#EF4444";
                        break;
                    case GateWorkflowStep.ScanError:
                        existing.Status = "SCAN ERROR";
                        existing.StatusColor = "#F59E0B";
                        break;
                }
            };

            if (dispatcher == null || dispatcher.CheckAccess())
            {
                update();
            }
            else
            {
                dispatcher.BeginInvoke(DispatcherPriority.Normal, update);
            }
        }

        private async Task ExecuteDecisionAsync(bool approved)
        {
            if (!IsLoggedIn || SelectedAlert == null || IsDecisionBusy)
                return;

            string notes = (OfficerNotesInput ?? string.Empty).Trim();
            if (notes.Length < 10)
            {
                DecisionSuccessMessage = string.Empty;
                DecisionErrorMessage = "Note must be at least 10 characters";
                return;
            }

            IsDecisionBusy = true;
            DecisionErrorMessage = string.Empty;
            DecisionSuccessMessage = string.Empty;

            AlertCase decidedAlert = SelectedAlert;

            try
            {
                bool isEcl = IsAlertEcl(decidedAlert);
                string finalDecision = approved
                    ? "OFFICER_OVERRIDE_APPROVED"
                    : (isEcl ? "ECL_INTERCEPT_DETAIN" : "OFFICER_REJECTED");

                DateTime decidedAtUtc = DateTime.UtcNow;
                var auditEntry = new GateAuditLog
                {
                    Timestamp = decidedAtUtc,
                    GateId = decidedAlert.GateId,
                    PassportNumber = decidedAlert.PassportNumber,
                    PassengerName = decidedAlert.PassengerName,
                    FlightNumber = decidedAlert.FlightNumber,
                    BiometricCosineScore = decidedAlert.BiometricScore,
                    EclStatus = isEcl ? "ECL_MATCH_FLAGGED" : "CLEAR",
                    ManifestStatus = DetermineManifestStatus(decidedAlert),
                    FinalDecision = finalDecision,
                    OfficerBadgeID = CurrentBadgeId,
                    OfficerNotes = notes
                };

                GateAuditLog savedLog = await _auditService.AppendAsync(auditEntry);

                double decisionSecs = (decidedAtUtc - AuditHasher.NormalizeToUtc(decidedAlert.Timestamp)).TotalSeconds;
                if (decisionSecs >= 0 && decisionSecs <= 86400)
                {
                    _sessionDecisionSeconds.Add(decisionSecs);
                }

                GateSyncService.Instance.SendOfficerDecision(
                    decidedAlert.GateId,
                    decidedAlert.CaseId,
                    approved,
                    CurrentBadgeId,
                    notes);

                _alertQueue.Remove(decidedAlert);

                RefreshAlertsList();
                OfficerNotesInput = string.Empty;
                SelectedAlert = _alertQueue.Peek();

                DecisionSuccessMessage =
                    $"Decision saved ({finalDecision}) for {decidedAlert.PassengerName} [Audit Log #{savedLog.LogId}].";

                await LoadAuditLogsAsync();
            }
            catch (Exception ex)
            {
                DecisionErrorMessage = $"Could not save decision: {ex.Message}";
            }
            finally
            {
                IsDecisionBusy = false;
            }
        }

        public async Task LoadAuditLogsAsync()
        {
            try
            {
                AuditLoadErrorMessage = string.Empty;

                var filter = new AuditLogFilter
                {
                    DateFrom = FilterDateFrom,
                    DateTo = FilterDateTo,
                    GateId = SelectedFilterGate,
                    FinalDecision = SelectedFilterDecision,
                    PassportNumber = FilterPassportNumber,
                    OfficerBadgeId = FilterOfficerBadge
                };

                var records = await Task.Run(() => _auditService.QueryLogsAsync(filter, 500));

                RunOnUiThread(() =>
                {
                    int? previousSelectedId = SelectedAuditLog?.LogId;
                    AuditLogs.Clear();

                    foreach (var rec in records)
                    {
                        var log = rec.Log;
                        string hash = log.Sha256Hash ?? string.Empty;
                        AuditLogs.Add(new AuditLogDisplayItem
                        {
                            LogId = log.LogId,
                            Timestamp = log.Timestamp,
                            GateId = log.GateId,
                            PassportNumber = log.PassportNumber,
                            PassengerName = log.PassengerName,
                            FlightNumber = log.FlightNumber,
                            BiometricCosineScore = log.BiometricCosineScore,
                            FinalDecision = log.FinalDecision,
                            OfficerBadgeID = string.IsNullOrWhiteSpace(log.OfficerBadgeID) ? "—" : log.OfficerBadgeID,
                            OfficerNotes = string.IsNullOrWhiteSpace(log.OfficerNotes) ? "—" : log.OfficerNotes,
                            ShortHash = hash.Length <= 10 ? hash : hash[..10],
                            FullHash = hash,
                            PreviousHash = rec.PreviousHash
                        });
                    }

                    SelectedAuditLog = previousSelectedId.HasValue
                        ? AuditLogs.FirstOrDefault(x => x.LogId == previousSelectedId.Value)
                        : null;
                });
            }
            catch (Exception ex)
            {
                AuditLoadErrorMessage = $"Failed to load audit logs: {ex.Message}";
            }
        }

        private Task ClearAuditFiltersAsync()
        {
            FilterDateFrom = null;
            FilterDateTo = null;
            SelectedFilterGate = "All Gates";
            SelectedFilterDecision = "All Decisions";
            FilterPassportNumber = string.Empty;
            FilterOfficerBadge = string.Empty;
            return LoadAuditLogsAsync();
        }

        private async Task ExecuteVerifyChainAsync()
        {
            if (IsVerifyChainBusy) return;

            IsVerifyChainBusy = true;
            HasVerifyChainResult = false;
            AuditLoadErrorMessage = string.Empty;

            try
            {
                var (valid, firstBrokenId) = await Task.Run(() => _auditService.VerifyChainAsync());
                int totalRecords = await Task.Run(() => _auditService.GetTotalCountAsync());

                IsVerifyChainValid = valid;
                VerifyChainResultMessage = valid
                    ? $"CHAIN VALID - {totalRecords} records verified"
                    : $"CHAIN BROKEN at LogID {firstBrokenId}";
                HasVerifyChainResult = true;
            }
            catch (Exception ex)
            {
                IsVerifyChainValid = false;
                VerifyChainResultMessage = $"CHAIN VERIFICATION ERROR: {ex.Message}";
                HasVerifyChainResult = true;
            }
            finally
            {
                IsVerifyChainBusy = false;
            }
        }

        private List<AuditExportRow> BuildExportRowsSnapshot()
        {
            return AuditLogs.Select(item => new AuditExportRow
            {
                LogId = item.LogId,
                TimestampUtc = item.Timestamp,
                GateId = item.GateId,
                PassportNumber = item.PassportNumber,
                PassengerName = item.PassengerName,
                FlightNumber = item.FlightNumber,
                BiometricCosineScore = item.BiometricCosineScore,
                FinalDecision = item.FinalDecision,
                OfficerBadgeID = item.OfficerBadgeID,
                OfficerNotes = item.OfficerNotes,
                ShortHash = item.ShortHash,
                FullHash = item.FullHash,
                PreviousHash = item.PreviousHash
            }).ToList();
        }

        private async Task ExecuteExportCsvAsync()
        {
            if (!CanExecuteExport) return;

            ExportSuccessMessage = string.Empty;
            AuditLoadErrorMessage = string.Empty;

            var dialog = new SaveFileDialog
            {
                Title = "Export Audit Logs to CSV",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                DefaultExt = ".csv",
                FileName = $"AuditReport_{DateTime.Now:yyyy-MM-dd}.csv"
            };

            if (dialog.ShowDialog() != true)
                return;

            IsExportBusy = true;
            try
            {
                List<AuditExportRow> rows = BuildExportRowsSnapshot();
                string filePath = dialog.FileName;

                await Task.Run(() => _exportService.ExportToCsv(filePath, rows));

                ExportSuccessMessage = $"CSV exported ({rows.Count} rows) to: {filePath}";
            }
            catch (Exception ex)
            {
                AuditLoadErrorMessage = $"CSV export failed: {ex.Message}";
            }
            finally
            {
                IsExportBusy = false;
            }
        }

        private async Task ExecuteExportPdfAsync()
        {
            if (!CanExecuteExport) return;

            ExportSuccessMessage = string.Empty;
            AuditLoadErrorMessage = string.Empty;

            var dialog = new SaveFileDialog
            {
                Title = "Export Audit Report to PDF",
                Filter = "PDF files (*.pdf)|*.pdf|All files (*.*)|*.*",
                DefaultExt = ".pdf",
                FileName = $"AuditReport_{DateTime.Now:yyyy-MM-dd}.pdf"
            };

            if (dialog.ShowDialog() != true)
                return;

            IsExportBusy = true;
            try
            {
                List<AuditExportRow> rows = BuildExportRowsSnapshot();
                string filePath = dialog.FileName;

                var (valid, firstBrokenId) = await Task.Run(() => _auditService.VerifyChainAsync());
                int totalRecords = await Task.Run(() => _auditService.GetTotalCountAsync());

                var metadata = new AuditPdfMetadata
                {
                    OfficerName = OfficerName,
                    OfficerBadgeId = CurrentBadgeId,
                    OfficerRole = CurrentRole,
                    IsChainValid = valid,
                    FirstBrokenLogId = firstBrokenId,
                    TotalChainRecords = totalRecords
                };

                await Task.Run(() => _exportService.ExportToPdf(filePath, rows, metadata));

                ExportSuccessMessage = $"PDF report exported ({rows.Count} rows) to: {filePath}";
            }
            catch (Exception ex)
            {
                AuditLoadErrorMessage = $"PDF export failed: {ex.Message}";
            }
            finally
            {
                IsExportBusy = false;
            }
        }

        // Statistics
        public async Task LoadStatisticsAsync()
        {
            if (!CanViewStatistics) return;

            try
            {
                List<GateAuditLog> logs = await Task.Run(() => _auditService.GetAllLogsForStatsAsync());

                int passed = logs.Count(l => string.Equals(l.FinalDecision, "AUTO_CLEARED", StringComparison.OrdinalIgnoreCase));
                int flagged = logs.Count(l => string.Equals(l.FinalDecision, "OFFICER_REJECTED", StringComparison.OrdinalIgnoreCase));
                int eclHits = logs.Count(l => string.Equals(l.FinalDecision, "ECL_INTERCEPT_DETAIN", StringComparison.OrdinalIgnoreCase));
                int overrides = logs.Count(l => string.Equals(l.FinalDecision, "OFFICER_OVERRIDE_APPROVED", StringComparison.OrdinalIgnoreCase));

                string avgDecision = _sessionDecisionSeconds.Count > 0
                    ? $"{_sessionDecisionSeconds.Average():F1}s"
                    : "N/A";

                var gateGroups = logs
                    .GroupBy(l => string.IsNullOrWhiteSpace(l.GateId) ? "Unknown" : l.GateId)
                    .OrderBy(g => g.Key)
                    .Select(g => new { Label = g.Key, Count = g.Count() })
                    .ToList();

                int maxGateCount = gateGroups.Count > 0 ? gateGroups.Max(x => x.Count) : 0;
                const double maxBarWidth = 220.0;

                var gateBars = gateGroups.Select(g => new BarChartItem
                {
                    Label = g.Label,
                    Count = g.Count,
                    BarWidth = maxGateCount > 0 ? Math.Max(8.0, (g.Count / (double)maxGateCount) * maxBarWidth) : 0,
                    BarColor = "#10B981"
                }).ToList();

                var hourGroups = logs
                    .GroupBy(l => l.Timestamp.Hour)
                    .OrderBy(g => g.Key)
                    .Select(g => new { Label = $"{g.Key:D2}:00 UTC", Count = g.Count() })
                    .ToList();

                int maxHourCount = hourGroups.Count > 0 ? hourGroups.Max(x => x.Count) : 0;
                var hourBars = hourGroups.Select(h => new BarChartItem
                {
                    Label = h.Label,
                    Count = h.Count,
                    BarWidth = maxHourCount > 0 ? Math.Max(8.0, (h.Count / (double)maxHourCount) * maxBarWidth) : 0,
                    BarColor = "#38BDF8"
                }).ToList();

                RunOnUiThread(() =>
                {
                    StatTotalEventsCount = logs.Count;
                    StatAutoClearedCount = passed;
                    StatRejectedCount = flagged;
                    StatEclHitsCount = eclHits;
                    StatOverridesCount = overrides;
                    StatAvgDecisionTime = avgDecision;

                    GateChartBars.Clear();
                    foreach (var bar in gateBars) GateChartBars.Add(bar);

                    HourlyChartBars.Clear();
                    foreach (var bar in hourBars) HourlyChartBars.Add(bar);
                });
            }
            catch (Exception ex)
            {
                AuditLoadErrorMessage = $"Failed to load statistics: {ex.Message}";
            }
        }

        // User Management
        public async Task LoadUsersAsync()
        {
            if (!CanManageUsers) return;

            try
            {
                UserActionErrorMessage = string.Empty;
                var users = await Task.Run(() => _userManagementService.GetAllUsersAsync());

                RunOnUiThread(() =>
                {
                    int? previousSelectedId = SelectedUser?.UserID;
                    UsersList.Clear();
                    foreach (var u in users)
                    {
                        UsersList.Add(u);
                    }

                    SelectedUser = previousSelectedId.HasValue
                        ? UsersList.FirstOrDefault(u => u.UserID == previousSelectedId.Value)
                        : null;
                });
            }
            catch (Exception ex)
            {
                UserActionErrorMessage = $"Failed to load users: {ex.Message}";
            }
        }

        private async Task ExecuteAddOfficerAsync()
        {
            if (!CanManageUsers || IsUserActionBusy) return;

            UserActionErrorMessage = string.Empty;
            UserActionSuccessMessage = string.Empty;

            if (string.IsNullOrWhiteSpace(NewOfficerBadgeId) ||
                string.IsNullOrWhiteSpace(NewOfficerFullName) ||
                string.IsNullOrWhiteSpace(NewOfficerRankTitle) ||
                string.IsNullOrWhiteSpace(NewOfficerRole))
            {
                UserActionErrorMessage = "Please fill in Badge ID, Full Name, Rank, and Role.";
                return;
            }

            if (string.IsNullOrWhiteSpace(NewOfficerPassword) || NewOfficerPassword.Length < 6)
            {
                UserActionErrorMessage = "Password must be at least 6 characters.";
                return;
            }

            IsUserActionBusy = true;
            try
            {
                string badge = NewOfficerBadgeId.Trim();
                await _userManagementService.AddOfficerAsync(
                    badge,
                    NewOfficerFullName,
                    NewOfficerRankTitle,
                    NewOfficerRole,
                    NewOfficerPassword);

                NewOfficerBadgeId = string.Empty;
                NewOfficerFullName = string.Empty;
                NewOfficerRankTitle = string.Empty;
                NewOfficerRole = "BORDER_OFFICER";
                NewOfficerPassword = string.Empty;

                await LoadUsersAsync();
                UserActionSuccessMessage = $"Officer '{badge}' added with PBKDF2 salted password.";
            }
            catch (Exception ex)
            {
                UserActionErrorMessage = ex.Message;
            }
            finally
            {
                IsUserActionBusy = false;
            }
        }

        private async Task ExecuteToggleUserActiveAsync()
        {
            if (!CanManageUsers || SelectedUser == null || IsUserActionBusy) return;

            UserActionErrorMessage = string.Empty;
            UserActionSuccessMessage = string.Empty;

            if (SelectedUser.IsActive &&
                string.Equals(SelectedUser.BadgeID, CurrentBadgeId, StringComparison.OrdinalIgnoreCase))
            {
                UserActionErrorMessage = "You cannot deactivate your own logged-in admin account.";
                return;
            }

            IsUserActionBusy = true;
            try
            {
                UserAccountItem target = SelectedUser;
                bool newState = !target.IsActive;
                await _userManagementService.SetUserActiveAsync(target.UserID, newState);

                await LoadUsersAsync();
                UserActionSuccessMessage = $"Officer '{target.BadgeID}' is now {(newState ? "Active" : "Deactivated")}.";
            }
            catch (Exception ex)
            {
                UserActionErrorMessage = $"Failed to update account status: {ex.Message}";
            }
            finally
            {
                IsUserActionBusy = false;
            }
        }

        private async Task ExecuteResetUserPasswordAsync()
        {
            if (!CanManageUsers || SelectedUser == null || IsUserActionBusy) return;

            UserActionErrorMessage = string.Empty;
            UserActionSuccessMessage = string.Empty;

            if (string.IsNullOrWhiteSpace(ResetUserPasswordInput) || ResetUserPasswordInput.Length < 6)
            {
                UserActionErrorMessage = "New password must be at least 6 characters.";
                return;
            }

            IsUserActionBusy = true;
            try
            {
                UserAccountItem target = SelectedUser;
                await _userManagementService.ResetPasswordAsync(target.UserID, ResetUserPasswordInput);
                ResetUserPasswordInput = string.Empty;

                await LoadUsersAsync();
                UserActionSuccessMessage = $"Password reset and lockout cleared for '{target.BadgeID}'.";
            }
            catch (Exception ex)
            {
                UserActionErrorMessage = $"Failed to reset password: {ex.Message}";
            }
            finally
            {
                IsUserActionBusy = false;
            }
        }

        private async Task ExecuteUnlockUserAsync()
        {
            if (!CanManageUsers || SelectedUser == null || IsUserActionBusy) return;

            UserActionErrorMessage = string.Empty;
            UserActionSuccessMessage = string.Empty;

            IsUserActionBusy = true;
            try
            {
                UserAccountItem target = SelectedUser;
                await _userManagementService.UnlockUserAsync(target.UserID);

                await LoadUsersAsync();
                UserActionSuccessMessage = $"Account unlocked for '{target.BadgeID}'.";
            }
            catch (Exception ex)
            {
                UserActionErrorMessage = $"Failed to unlock account: {ex.Message}";
            }
            finally
            {
                IsUserActionBusy = false;
            }
        }

        // =====================================================================
        // STANDALONE TEST: Alert Generator, Concurrency, Frame Simulator, Benchmark
        // =====================================================================

        // STANDALONE TEST
        private Task InjectSingleAlertAsync(AlertSeverity severity)
        {
            return Task.Run(() =>
            {
                AlertCase alert = severity switch
                {
                    AlertSeverity.Critical => new AlertCase
                    {
                        CaseId = $"ECL-{Random.Shared.Next(1000, 9999)}",
                        GateId = "Gate 03",
                        PassengerName = "Farooq Cheema",
                        PassportNumber = "PK8827361",
                        FlightNumber = "PK 301",
                        Severity = AlertSeverity.Critical,
                        Timestamp = DateTime.Now,
                        BiometricScore = 0.910,
                        Reason = "EXIT CONTROL LIST (ECL) MATCH",
                        Details = "Interpol Red Notice INTERPOL-RD-2023-889. Agency: Interpol / FIA Anti-Narcotics. Action: OFFLOAD_AND_DETAIN."
                    },
                    AlertSeverity.High => new AlertCase
                    {
                        CaseId = $"BIO-{Random.Shared.Next(1000, 9999)}",
                        GateId = "Gate 01",
                        PassengerName = "Impostor Suspect (PK2048593)",
                        PassportNumber = "PK2048593",
                        FlightNumber = "PK 785",
                        Severity = AlertSeverity.High,
                        Timestamp = DateTime.Now,
                        BiometricScore = 0.520,
                        Reason = "Biometric Face Mismatch (52.0% < 75%)",
                        Details = "128-d cosine similarity failed verification threshold. Manual officer inspection required."
                    },
                    AlertSeverity.Warning => new AlertCase
                    {
                        CaseId = $"MNF-{Random.Shared.Next(1000, 9999)}",
                        GateId = "Gate 04",
                        PassengerName = "Alsa Amir",
                        PassportNumber = "PK4829103",
                        FlightNumber = "QR 615",
                        Severity = AlertSeverity.Warning,
                        Timestamp = DateTime.Now,
                        BiometricScore = 0.920,
                        Reason = "Manifest Discrepancy — No Booking at Gate 04",
                        Details = "Passenger has no valid QR 615 boarding record at this gate. Refer to airline desk."
                    },
                    _ => new AlertCase
                    {
                        CaseId = $"OCR-{Random.Shared.Next(1000, 9999)}",
                        GateId = "Gate 02",
                        PassengerName = "Khizra Liaqat",
                        PassportNumber = "PK3948201",
                        FlightNumber = "EK 601",
                        Severity = AlertSeverity.Info,
                        Timestamp = DateTime.Now,
                        BiometricScore = 0.935,
                        Reason = "OCR Checksum Warning — Low MRZ Contrast",
                        Details = "Passport MRZ required second OCR pass due to glare. Verify document visually."
                    }
                };

                GateSyncService.Instance.DispatchAlert(alert);
            });
        }

        // STANDALONE TEST
        private async Task ExecuteFlood200AlertsAsync()
        {
            var severities = new[]
            {
                AlertSeverity.Info,
                AlertSeverity.Warning,
                AlertSeverity.High,
                AlertSeverity.Critical
            };

            var tasks = new Task[4];
            for (int g = 0; g < 4; g++)
            {
                int gateNum = g + 1;
                tasks[g] = Task.Run(() =>
                {
                    for (int i = 0; i < 50; i++)
                    {
                        var severity = severities[Random.Shared.Next(severities.Length)];
                        int secondsAgo = Random.Shared.Next(1, 3600);

                        var alert = new AlertCase
                        {
                            CaseId = $"FLD-G{gateNum}-{i + 1:D2}-{Random.Shared.Next(100, 999)}",
                            GateId = $"Gate 0{gateNum}",
                            PassengerName = $"Flood Passenger {gateNum}-{i + 1}",
                            PassportNumber = $"PK{Random.Shared.Next(1000000, 9999999)}",
                            FlightNumber = "PK 301",
                            Severity = severity,
                            Timestamp = DateTime.Now.AddSeconds(-secondsAgo),
                            BiometricScore = Math.Round(0.45 + Random.Shared.NextDouble() * 0.50, 3),
                            Reason = $"[STANDALONE TEST] {severity} flood alert from Gate 0{gateNum}",
                            Details = "Generated by Standalone Flood 200 alerts button."
                        };

                        _alertQueue.Enqueue(alert);
                    }
                });
            }

            await Task.WhenAll(tasks);
            RunOnUiThread(() =>
            {
                RefreshAlertsList();
                SelectedAlert = _alertQueue.Peek();
            });
        }

        // STANDALONE TEST
        private void ExecuteClearQueue()
        {
            while (_alertQueue.DequeueHighest() != null)
            {
            }

            RefreshAlertsList();
            SelectedAlert = null;
        }

        // STANDALONE TEST
        private async Task ExecuteConcurrencyTestAsync()
        {
            if (IsConcurrencyTestBusy) return;

            IsConcurrencyTestBusy = true;
            HasConcurrencyResult = false;
            ConcurrencyAlertsResultText = "Running 4-gate threads...";
            ConcurrencyAuditResultText = string.Empty;
            ConcurrencyChainResultText = string.Empty;
            ConcurrencyOverallResultText = string.Empty;

            string runTag = $"CON-{Guid.NewGuid():N}"[..10].ToUpperInvariant();
            int eventsDeliveredToBus = 0;
            int auditRowsInserted = 0;
            int queueCountBefore = _alertQueue.Count;
            int auditCountBefore = await Task.Run(() => _auditService.GetTotalCountAsync());

            void BusObserver(object? s, AlertCase a)
            {
                if (a.CaseId.StartsWith(runTag, StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref eventsDeliveredToBus);
                }
            }

            GateSyncService.Instance.NewAlertDispatched += BusObserver;

            try
            {
                var severities = new[]
                {
                    AlertSeverity.Info,
                    AlertSeverity.Warning,
                    AlertSeverity.High,
                    AlertSeverity.Critical
                };

                Task[] gateThreads = new Task[4];
                for (int g = 0; g < 4; g++)
                {
                    int gateNum = g + 1;
                    string gateId = $"Gate 0{gateNum}";

                    gateThreads[g] = Task.Run(async () =>
                    {
                        for (int i = 0; i < 50; i++)
                        {
                            await Task.Delay(Random.Shared.Next(1, 15)).ConfigureAwait(false);

                            var severity = severities[Random.Shared.Next(severities.Length)];
                            string passport = $"PK{gateNum}{i:D2}{Random.Shared.Next(1000, 9999)}";
                            string passenger = $"Gate{gateNum} Traveler #{i + 1}";
                            double score = Math.Round(0.50 + Random.Shared.NextDouble() * 0.48, 3);

                            var alert = new AlertCase
                            {
                                CaseId = $"{runTag}-G{gateNum}-{i + 1:D2}",
                                GateId = gateId,
                                PassengerName = passenger,
                                PassportNumber = passport,
                                FlightNumber = $"PK 30{gateNum}",
                                Severity = severity,
                                Timestamp = DateTime.Now.AddMilliseconds(-Random.Shared.Next(1, 5000)),
                                BiometricScore = score,
                                Reason = $"[STANDALONE TEST] Concurrency test {severity}",
                                Details = "Generated by 4-Gate Concurrency Test."
                            };

                            GateSyncService.Instance.NotifyGateProgress(
                                gateId,
                                GateWorkflowStep.Cleared,
                                passenger,
                                passport,
                                $"PK 30{gateNum}",
                                score,
                                "Concurrency Test");

                            GateSyncService.Instance.DispatchAlert(alert);

                            var auditEntry = new GateAuditLog
                            {
                                Timestamp = DateTime.UtcNow,
                                GateId = gateId,
                                PassportNumber = passport,
                                PassengerName = passenger,
                                FlightNumber = $"PK 30{gateNum}",
                                BiometricCosineScore = score,
                                EclStatus = severity == AlertSeverity.Critical ? "ECL_MATCH_FLAGGED" : "CLEAR",
                                ManifestStatus = "CONFIRMED",
                                FinalDecision = severity == AlertSeverity.Critical ? "ECL_INTERCEPT_DETAIN" : "AUTO_CLEARED",
                                OfficerBadgeID = CurrentBadgeId,
                                OfficerNotes = $"Concurrency test {runTag} {gateId} row {i + 1}"
                            };

                            GateAuditLog saved = await _auditService.AppendAsync(auditEntry).ConfigureAwait(false);
                            if (saved.LogId > 0)
                            {
                                Interlocked.Increment(ref auditRowsInserted);
                            }
                        }
                    });
                }

                await Task.WhenAll(gateThreads);

                if (Application.Current?.Dispatcher != null)
                {
                    await Application.Current.Dispatcher.InvokeAsync(RefreshAlertsList, DispatcherPriority.Background);
                }

                int totalAlertsEnqueued = _alertQueue.Count - queueCountBefore;
                int auditCountAfter = await Task.Run(() => _auditService.GetTotalCountAsync());
                int totalAuditRowsAdded = auditCountAfter - auditCountBefore;
                var (chainValid, firstBrokenId) = await Task.Run(() => _auditService.VerifyChainAsync());

                bool passed = totalAlertsEnqueued == 200 &&
                              eventsDeliveredToBus == 200 &&
                              totalAuditRowsAdded == 200 &&
                              auditRowsInserted == 200 &&
                              chainValid;

                ConcurrencyTestPassed = passed;
                ConcurrencyAlertsResultText = $"Total Alerts Enqueued: {totalAlertsEnqueued} / 200 (Bus: {eventsDeliveredToBus}/200)";
                ConcurrencyAuditResultText = $"Total Audit Rows Added: {totalAuditRowsAdded} / 200";
                ConcurrencyChainResultText = chainValid
                    ? "Verify Chain: VALID"
                    : $"Verify Chain: BROKEN at LogID {firstBrokenId}";
                ConcurrencyOverallResultText = passed
                    ? "No events lost: PASS"
                    : "No events lost: FAIL";
                HasConcurrencyResult = true;

                await LoadAuditLogsAsync();
                if (CanViewStatistics)
                {
                    await LoadStatisticsAsync();
                }
            }
            catch (Exception ex)
            {
                ConcurrencyTestPassed = false;
                ConcurrencyAlertsResultText = "Test encountered an error.";
                ConcurrencyAuditResultText = ex.Message;
                ConcurrencyChainResultText = "Verify Chain: ERROR";
                ConcurrencyOverallResultText = "No events lost: FAIL";
                HasConcurrencyResult = true;
            }
            finally
            {
                GateSyncService.Instance.NewAlertDispatched -= BusObserver;
                IsConcurrencyTestBusy = false;
            }
        }

        // STANDALONE TEST: Benchmark
        private async Task ExecuteRunBenchmarkAsync()
        {
            if (IsBenchmarkBusy) return;

            _benchmarkCts?.Cancel();
            var cts = new CancellationTokenSource();
            _benchmarkCts = cts;

            IsBenchmarkBusy = true;
            HasBenchmarkResults = false;
            BenchmarkExportStatusMessage = string.Empty;
            BenchmarkSummarySentence = string.Empty;
            BenchmarkRows.Clear();
            BenchmarkProgressText = "Starting benchmark...";

            var progress = new Progress<string>(msg => BenchmarkProgressText = msg);

            try
            {
                BenchmarkReport report = await Task.Run(
                    () => _benchmarkService.Run(progress, cts.Token),
                    cts.Token);

                _lastBenchmarkReport = report;
                BenchmarkRows.Clear();
                foreach (var row in report.Rows)
                {
                    BenchmarkRows.Add(row);
                }

                BenchmarkSummarySentence = report.SummarySentence;
                HasBenchmarkResults = true;
                BenchmarkProgressText = string.Empty;
            }
            catch (OperationCanceledException)
            {
                BenchmarkProgressText = "Benchmark cancelled.";
            }
            catch (Exception ex)
            {
                BenchmarkProgressText = $"Benchmark failed: {ex.Message}";
            }
            finally
            {
                IsBenchmarkBusy = false;
            }
        }

        // STANDALONE TEST: Export Benchmark CSV
        private void ExecuteExportBenchmarkCsv()
        {
            if (_lastBenchmarkReport == null || !CanExportBenchmark) return;

            BenchmarkExportStatusMessage = string.Empty;

            var dialog = new SaveFileDialog
            {
                Title = "Export Benchmark Report to CSV",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                DefaultExt = ".csv",
                FileName = $"AlertQueueBenchmark_{DateTime.Now:yyyy-MM-dd}.csv"
            };

            if (dialog.ShowDialog() != true)
                return;

            try
            {
                _benchmarkService.ExportToCsv(dialog.FileName, _lastBenchmarkReport);
                BenchmarkExportStatusMessage = $"Saved benchmark CSV to: {dialog.FileName}";
            }
            catch (Exception ex)
            {
                BenchmarkExportStatusMessage = $"Export failed: {ex.Message}";
            }
        }

        // STANDALONE TEST: Frame Simulator
        private void ToggleFrameSimulator()
        {
            if (IsFrameSimulatorRunning)
            {
                StopFrameSimulator();
            }
            else
            {
                StartFrameSimulator();
            }
        }

        private void StartFrameSimulator()
        {
            StopFrameSimulator();

            var cts = new CancellationTokenSource();
            _simulatorCts = cts;
            IsFrameSimulatorRunning = true;

            _ = Task.Run(async () =>
            {
                string[] gates = { "Gate 01", "Gate 02", "Gate 03", "Gate 04" };
                Color[] gateColors =
                {
                    Color.FromArgb(6, 95, 70),
                    Color.FromArgb(30, 58, 138),
                    Color.FromArgb(76, 29, 149),
                    Color.FromArgb(120, 53, 15)
                };

                List<byte[]> assetFrames = LoadTestAssetFrames();
                int frameTick = 0;

                try
                {
                    while (!cts.Token.IsCancellationRequested)
                    {
                        for (int i = 0; i < gates.Length; i++)
                        {
                            byte[] jpegBytes = assetFrames.Count > 0
                                ? assetFrames[(frameTick + i) % assetFrames.Count]
                                : GenerateSyntheticJpegFrame(gates[i], gateColors[i], frameTick + 1);

                            GateFrameFeed.Publish(gates[i], jpegBytes);
                        }

                        frameTick++;
                        await Task.Delay(200, cts.Token);
                    }
                }
                catch (TaskCanceledException)
                {
                }
            }, cts.Token);
        }

        private void StopFrameSimulator()
        {
            _simulatorCts?.Cancel();
            _simulatorCts = null;
            IsFrameSimulatorRunning = false;
        }

        private static List<byte[]> LoadTestAssetFrames()
        {
            var frames = new List<byte[]>();
            string[] candidateDirs =
            {
                Path.Combine(AppContext.BaseDirectory, "TestAssets", "faces"),
                Path.Combine(Directory.GetCurrentDirectory(), "TestAssets", "faces"),
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "TestAssets", "faces"))
            };

            foreach (string dir in candidateDirs)
            {
                if (!Directory.Exists(dir)) continue;

                foreach (string file in Directory.EnumerateFiles(dir))
                {
                    string ext = Path.GetExtension(file);
                    if (string.Equals(ext, ".jpg", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ext, ".jpeg", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            frames.Add(File.ReadAllBytes(file));
                        }
                        catch
                        {
                        }
                    }
                }

                if (frames.Count > 0) break;
            }

            return frames;
        }

        private static byte[] GenerateSyntheticJpegFrame(string gateId, Color bgColor, int frameNumber)
        {
            using var bmp = new Bitmap(320, 200);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(bgColor);

            using var borderPen = new Pen(Color.FromArgb(16, 185, 129), 2);
            g.DrawRectangle(borderPen, 8, 8, 304, 184);

            using var reticlePen = new Pen(Color.FromArgb(180, 52, 211, 153), 2) { DashStyle = DashStyle.Dash };
            g.DrawEllipse(reticlePen, 118, 42, 84, 105);

            using var titleFont = new Font("Segoe UI", 14, System.Drawing.FontStyle.Bold);
            using var infoFont = new Font("Consolas", 10, System.Drawing.FontStyle.Regular);
            using var whiteBrush = new SolidBrush(Color.White);
            using var accentBrush = new SolidBrush(Color.FromArgb(167, 243, 208));

            g.DrawString(gateId.ToUpperInvariant(), titleFont, whiteBrush, 18, 16);
            g.DrawString($"LIVE {DateTime.Now:HH:mm:ss.fff}", infoFont, accentBrush, 18, 158);
            g.DrawString($"FRAME #{frameNumber}", infoFont, whiteBrush, 210, 158);

            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Jpeg);
            return ms.ToArray();
        }
    }
}