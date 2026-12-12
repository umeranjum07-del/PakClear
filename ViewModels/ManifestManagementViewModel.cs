using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Input;
using PakClear.Common;
using PakClear.Database.Repositories;
using PakClear.DSA.BTree;
using PakClear.Models;
using PakClear.Services;
using PakClear.Services.Manifest;
using PakClear.Services.Ocr;
using PakClear.Views;

namespace PakClear.ViewModels
{
    public enum ModuleDTab
    {
        ManifestList = 0,
        FlightBoard = 1,
        GateDashboard = 2,
        BoardingPassOcr = 3,
        BTreeInspector = 4
    }

    /// <summary>
    /// MVVM ViewModel for Module D: Flight Manifest, Boarding Pass OCR, Flight Board, Gate Operations, and B-Tree Inspector.
    /// </summary>
    public class ManifestManagementViewModel : ViewModelBase
    {
        private readonly ManifestService _manifestService;
        private readonly IBoardingPassReader _boardingPassReader;
        private readonly Random _rng = new();

        private readonly Dictionary<string, string> _gateOperationalStatus = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Gate A1"] = "Open",
            ["Gate A2"] = "Boarding",
            ["Gate A3"] = "Boarding",
            ["Gate A4"] = "Open"
        };

        private ModuleDTab _activeTab = ModuleDTab.ManifestList;
        public ModuleDTab ActiveTab
        {
            get => _activeTab;
            set
            {
                if (SetProperty(ref _activeTab, value))
                {
                    OnPropertyChanged(nameof(IsManifestTab));
                    OnPropertyChanged(nameof(IsFlightBoardTab));
                    OnPropertyChanged(nameof(IsGateDashboardTab));
                    OnPropertyChanged(nameof(IsBoardingPassOcrTab));
                    OnPropertyChanged(nameof(IsBTreeInspectorTab));
                }
            }
        }

        public bool IsManifestTab => ActiveTab == ModuleDTab.ManifestList;
        public bool IsFlightBoardTab => ActiveTab == ModuleDTab.FlightBoard;
        public bool IsGateDashboardTab => ActiveTab == ModuleDTab.GateDashboard;
        public bool IsBoardingPassOcrTab => ActiveTab == ModuleDTab.BoardingPassOcr;
        public bool IsBTreeInspectorTab => ActiveTab == ModuleDTab.BTreeInspector;

        public bool IsStandaloneMode { get; }

        private string _databaseModeText = "In-Memory Fallback Mode (Offline Ready)";
        public string DatabaseModeText { get => _databaseModeText; set => SetProperty(ref _databaseModeText, value); }

        private string _databaseModeColor = "#F59E0B";
        public string DatabaseModeColor { get => _databaseModeColor; set => SetProperty(ref _databaseModeColor, value); }

        private string _statusMessage = "Module D ready. B-Tree and Min-Heap indexes synchronized.";
        public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }

        // Summary KPIs
        private int _totalBookingsCount;
        public int TotalBookingsCount { get => _totalBookingsCount; set => SetProperty(ref _totalBookingsCount, value); }

        private int _checkedInCount;
        public int CheckedInCount { get => _checkedInCount; set => SetProperty(ref _checkedInCount, value); }

        private int _boardedCount;
        public int BoardedCount { get => _boardedCount; set => SetProperty(ref _boardedCount, value); }

        private int _cancelledCount;
        public int CancelledCount { get => _cancelledCount; set => SetProperty(ref _cancelledCount, value); }

        // Manifest List & Filters
        public ObservableCollection<FlightManifest> FilteredManifests { get; } = new();
        public ObservableCollection<string> GateFilterOptions { get; } = new() { "All Gates", "Gate A1", "Gate A2", "Gate A3", "Gate A4" };
        public ObservableCollection<string> StatusFilterOptions { get; } = new() { "All Statuses", "CHECKED_IN", "GATE_HOLD", "BOARDED", "CANCELLED" };
        public ObservableCollection<string> EditableGateOptions { get; } = new() { "Gate A1", "Gate A2", "Gate A3", "Gate A4" };
        public ObservableCollection<string> EditableStatusOptions { get; } = new() { "CHECKED_IN", "GATE_HOLD", "BOARDED", "CANCELLED" };
        public ObservableCollection<string> GateOperationalStatuses { get; } = new() { "Open", "Boarding", "Closed", "Delayed" };

        private string _searchQuery = string.Empty;
        public string SearchQuery
        {
            get => _searchQuery;
            set
            {
                if (SetProperty(ref _searchQuery, value))
                    ApplyManifestFilter();
            }
        }

        private string _selectedGateFilter = "All Gates";
        public string SelectedGateFilter
        {
            get => _selectedGateFilter;
            set
            {
                if (SetProperty(ref _selectedGateFilter, value))
                    ApplyManifestFilter();
            }
        }

        private string _selectedStatusFilter = "All Statuses";
        public string SelectedStatusFilter
        {
            get => _selectedStatusFilter;
            set
            {
                if (SetProperty(ref _selectedStatusFilter, value))
                    ApplyManifestFilter();
            }
        }

        private FlightManifest? _selectedManifest;
        public FlightManifest? SelectedManifest
        {
            get => _selectedManifest;
            set
            {
                if (SetProperty(ref _selectedManifest, value) && value != null)
                {
                    PopulateFormFromManifest(value);
                }
            }
        }

        // Add / Edit Booking Form
        private int _formManifestId;
        public int FormManifestId
        {
            get => _formManifestId;
            set
            {
                if (SetProperty(ref _formManifestId, value))
                    OnPropertyChanged(nameof(IsEditingExisting));
            }
        }

        public bool IsEditingExisting => FormManifestId > 0;

        private string _formFlightNumber = "PK 301";
        public string FormFlightNumber { get => _formFlightNumber; set => SetProperty(ref _formFlightNumber, value); }

        private string _formAirline = "Pakistan International Airlines";
        public string FormAirline { get => _formAirline; set => SetProperty(ref _formAirline, value); }

        private string _formOriginAirport = "KHI";
        public string FormOriginAirport { get => _formOriginAirport; set => SetProperty(ref _formOriginAirport, value); }

        private string _formDestinationAirport = "ISB";
        public string FormDestinationAirport { get => _formDestinationAirport; set => SetProperty(ref _formDestinationAirport, value); }

        private string _formSeatNumber = "14B";
        public string FormSeatNumber { get => _formSeatNumber; set => SetProperty(ref _formSeatNumber, value); }

        private string _formPnr = string.Empty;
        public string FormPnr { get => _formPnr; set => SetProperty(ref _formPnr, value); }

        private string _formPassportNumber = "PK1029384";
        public string FormPassportNumber { get => _formPassportNumber; set => SetProperty(ref _formPassportNumber, value); }

        private string _formGateAssigned = "Gate A3";
        public string FormGateAssigned { get => _formGateAssigned; set => SetProperty(ref _formGateAssigned, value); }

        private string _formBoardingStatus = "CHECKED_IN";
        public string FormBoardingStatus { get => _formBoardingStatus; set => SetProperty(ref _formBoardingStatus, value); }

        private string _formDepartureTimeText = DateTime.UtcNow.AddMinutes(90).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        public string FormDepartureTimeText { get => _formDepartureTimeText; set => SetProperty(ref _formDepartureTimeText, value); }

        private string _formValidationMessage = string.Empty;
        public string FormValidationMessage
        {
            get => _formValidationMessage;
            set
            {
                if (SetProperty(ref _formValidationMessage, value))
                    OnPropertyChanged(nameof(HasValidationError));
            }
        }
        public bool HasValidationError => !string.IsNullOrWhiteSpace(FormValidationMessage);

        // Flight Board (Min-Heap)
        public ObservableCollection<FlightDepartureItem> NextFiveDepartures { get; } = new();
        public ObservableCollection<FlightDepartureItem> AllDepartures { get; } = new();

        // Gate Dashboard
        public ObservableCollection<GateOperationCard> GateCards { get; } = new();
        public ObservableCollection<GateQueuePassenger> SelectedGateQueue { get; } = new();
        public ObservableCollection<string> AvailableFlights { get; } = new();

        private GateOperationCard? _selectedGateCard;
        public GateOperationCard? SelectedGateCard
        {
            get => _selectedGateCard;
            set
            {
                if (SetProperty(ref _selectedGateCard, value))
                    RefreshSelectedGateQueue();
            }
        }

        private string _reassignFlightNumber = "PK 301";
        public string ReassignFlightNumber { get => _reassignFlightNumber; set => SetProperty(ref _reassignFlightNumber, value); }

        private string _reassignTargetGate = "Gate A3";
        public string ReassignTargetGate { get => _reassignTargetGate; set => SetProperty(ref _reassignTargetGate, value); }

        private string _selectedGateOperationalStatus = "Open";
        public string SelectedGateOperationalStatus { get => _selectedGateOperationalStatus; set => SetProperty(ref _selectedGateOperationalStatus, value); }

        // B-Tree Inspector
        private int _bTreeHeight;
        public int BTreeHeight { get => _bTreeHeight; set => SetProperty(ref _bTreeHeight, value); }

        private int _bTreeNodeCount;
        public int BTreeNodeCount { get => _bTreeNodeCount; set => SetProperty(ref _bTreeNodeCount, value); }

        private int _bTreeKeyCount;
        public int BTreeKeyCount { get => _bTreeKeyCount; set => SetProperty(ref _bTreeKeyCount, value); }

        private string _bTreeInvariantStatus = "Not checked";
        public string BTreeInvariantStatus { get => _bTreeInvariantStatus; set => SetProperty(ref _bTreeInvariantStatus, value); }

        private string _bTreeTraceQuery = "PKR982";
        public string BTreeTraceQuery { get => _bTreeTraceQuery; set => SetProperty(ref _bTreeTraceQuery, value); }

        private string _bTreeTraceSummary = "Enter a 6-character PNR and click Trace Lookup.";
        public string BTreeTraceSummary { get => _bTreeTraceSummary; set => SetProperty(ref _bTreeTraceSummary, value); }

        public ObservableCollection<BTreeTraceStep> BTreeTraceSteps { get; } = new();

        private string _benchmarkSummary = "Run the 100,000-record benchmark to compare B-Tree vs Linear Scan vs SortedDictionary.";
        public string BenchmarkSummary { get => _benchmarkSummary; set => SetProperty(ref _benchmarkSummary, value); }

        // Boarding Pass OCR (wired completely in Step 4)
        private string _ocrImagePath = string.Empty;
        public string OcrImagePath { get => _ocrImagePath; set => SetProperty(ref _ocrImagePath, value); }

        private string _ocrExtractedFlight = string.Empty;
        public string OcrExtractedFlight { get => _ocrExtractedFlight; set => SetProperty(ref _ocrExtractedFlight, value); }

        private string _ocrExtractedPnr = string.Empty;
        public string OcrExtractedPnr { get => _ocrExtractedPnr; set => SetProperty(ref _ocrExtractedPnr, value); }

        private string _ocrExtractedSeat = string.Empty;
        public string OcrExtractedSeat { get => _ocrExtractedSeat; set => SetProperty(ref _ocrExtractedSeat, value); }

        private string _ocrExtractedName = string.Empty;
        public string OcrExtractedName { get => _ocrExtractedName; set => SetProperty(ref _ocrExtractedName, value); }

        private string _ocrConfidenceSummary = "No boarding pass scanned yet.";
        public string OcrConfidenceSummary { get => _ocrConfidenceSummary; set => SetProperty(ref _ocrConfidenceSummary, value); }

        private string _ocrRawText = string.Empty;
        public string OcrRawText { get => _ocrRawText; set => SetProperty(ref _ocrRawText, value); }

        private string _ocrMatchedManifestSummary = "No manifest match run yet.";
        public string OcrMatchedManifestSummary { get => _ocrMatchedManifestSummary; set => SetProperty(ref _ocrMatchedManifestSummary, value); }

        private bool _ocrNeedsManualFallback;
        public bool OcrNeedsManualFallback { get => _ocrNeedsManualFallback; set => SetProperty(ref _ocrNeedsManualFallback, value); }

        private string _bcbpSampleInput = "M1KHAN/AYESHA         EPKR982 KHIISBPK 0301 142Y014B0001 100";
        public string BcbpSampleInput { get => _bcbpSampleInput; set => SetProperty(ref _bcbpSampleInput, value); }

        // Commands
        public ICommand SwitchTabCommand { get; }
        public ICommand RefreshDataCommand { get; }
        public ICommand NewBookingCommand { get; }
        public ICommand SaveBookingCommand { get; }
        public ICommand CancelBookingCommand { get; }
        public ICommand MarkBoardedCommand { get; }
        public ICommand SimulatePassengersCommand { get; }
        public ICommand ProcessNextAtGateCommand { get; }
        public ICommand ReassignGateCommand { get; }
        public ICommand UpdateGateStatusCommand { get; }
        public ICommand OpenGateDashboardWindowCommand { get; }
        public ICommand TracePnrCommand { get; }
        public ICommand ValidateBTreeCommand { get; }
        public ICommand RunBTreeBenchmarkCommand { get; }
        public ICommand ScanBoardingPassFileCommand { get; }
        public ICommand ParseRawBoardingPassCommand { get; }
        public ICommand ApplyManualBoardingPassCommand { get; }
        public ICommand LoadSampleBoardingPassCommand { get; }

        public ManifestService ManifestService => _manifestService;

        public ManifestManagementViewModel()
            : this(standaloneMode: false, manifestService: null, boardingPassReader: null)
        {
        }

        public ManifestManagementViewModel(
            bool standaloneMode,
            ManifestService? manifestService = null,
            IBoardingPassReader? boardingPassReader = null)
        {
            IsStandaloneMode = standaloneMode;
            _boardingPassReader = boardingPassReader ?? new BoardingPassReader();

            if (manifestService != null)
            {
                _manifestService = manifestService;
            }
            else
            {
                var repo = new ManifestRepository(seedDefaultFallback: true);
                if (standaloneMode)
                {
                    repo.SeedGeneratedBookings(5000);
                }
                _manifestService = new ManifestService(repo);
            }

            SwitchTabCommand = new RelayCommand(param =>
            {
                if (param is string tabName && Enum.TryParse<ModuleDTab>(tabName, out var tab))
                {
                    ActiveTab = tab;
                }
            });

            RefreshDataCommand = new RelayCommand(async () => await RefreshAllAsync());
            NewBookingCommand = new RelayCommand(ClearBookingForm);
            SaveBookingCommand = new RelayCommand(async () => await SaveBookingAsync());
            CancelBookingCommand = new RelayCommand(async () => await CancelSelectedBookingAsync());
            MarkBoardedCommand = new RelayCommand(async () => await MarkSelectedBoardedAsync());
            SimulatePassengersCommand = new RelayCommand(SimulateArrivingPassengers);
            ProcessNextAtGateCommand = new RelayCommand(async () => await ProcessNextPassengerAtSelectedGateAsync());
            ReassignGateCommand = new RelayCommand(async () => await ReassignFlightGateAsync());
            UpdateGateStatusCommand = new RelayCommand(UpdateSelectedGateStatus);
            OpenGateDashboardWindowCommand = new RelayCommand(OpenGateDashboardWindow);
            TracePnrCommand = new RelayCommand(ExecutePnrTrace);
            ValidateBTreeCommand = new RelayCommand(ExecuteBTreeValidation);
            RunBTreeBenchmarkCommand = new RelayCommand(ExecuteBenchmark);

            ScanBoardingPassFileCommand = new RelayCommand(async param => await ExecuteScanBoardingPassFileAsync(param as string));
            ParseRawBoardingPassCommand = new RelayCommand(ExecuteParseRawBoardingPass);
            ApplyManualBoardingPassCommand = new RelayCommand(ApplyManualBoardingPassToMatch);
            LoadSampleBoardingPassCommand = new RelayCommand(ExecuteLoadSampleBoardingPass);

            _manifestService.ManifestChanged += (_, _) =>
            {
                App.Current?.Dispatcher.Invoke(RefreshViewsFromService);
            };

            RefreshViewsFromService();
            SeedInitialGateQueues();
            ExecuteBTreeValidation();
            ExecutePnrTrace();
        }

        public async Task RefreshAllAsync()
        {
            await _manifestService.ReloadAsync();
            App.Current?.Dispatcher.Invoke(RefreshViewsFromService);
            StatusMessage = "Manifest records, B-Tree index, and Min-Heap departure board refreshed.";
        }

        private void RefreshViewsFromService()
        {
            var all = _manifestService.GetAllCachedManifests();

            DatabaseModeText = _manifestService.Repository.IsUsingFallback
                ? "In-Memory Fallback Active (SQL LocalDB Offline)"
                : "Connected to SQL Server LocalDB (PakClearDB)";
            DatabaseModeColor = _manifestService.Repository.IsUsingFallback ? "#F59E0B" : "#10B981";

            TotalBookingsCount = all.Count;
            CheckedInCount = all.Count(m => m.BoardingStatus is "CHECKED_IN" or "GATE_HOLD");
            BoardedCount = all.Count(m => m.BoardingStatus == "BOARDED");
            CancelledCount = all.Count(m => m.BoardingStatus == "CANCELLED");

            ApplyManifestFilter();
            RefreshFlightBoard();
            RefreshGateDashboard(all);
            RefreshBTreeStats();
        }

        private void ApplyManifestFilter()
        {
            var all = _manifestService.GetAllCachedManifests();
            string q = (SearchQuery ?? string.Empty).Trim();

            IEnumerable<FlightManifest> query = all;

            if (!string.IsNullOrEmpty(q))
            {
                query = query.Where(m =>
                    m.PNR.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    m.PassportNumber.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    m.FlightNumber.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    m.SeatNumber.Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            if (SelectedGateFilter != "All Gates")
            {
                query = query.Where(m => ManifestService.GatesMatch(m.GateAssigned, SelectedGateFilter));
            }

            if (SelectedStatusFilter != "All Statuses")
            {
                query = query.Where(m => m.BoardingStatus.Equals(SelectedStatusFilter, StringComparison.OrdinalIgnoreCase));
            }

            FilteredManifests.Clear();
            foreach (var item in query.Take(250))
            {
                FilteredManifests.Add(item);
            }
        }

        private void RefreshFlightBoard()
        {
            var top5 = _manifestService.GetNextDepartures(5);
            NextFiveDepartures.Clear();
            foreach (var d in top5)
                NextFiveDepartures.Add(d);

            var allDeps = _manifestService.GetAllScheduledDepartures();
            AllDepartures.Clear();
            AvailableFlights.Clear();
            foreach (var d in allDeps)
            {
                AllDepartures.Add(d);
                AvailableFlights.Add(d.FlightNumber);
            }

            if (AvailableFlights.Count > 0 && !AvailableFlights.Contains(ReassignFlightNumber))
            {
                ReassignFlightNumber = AvailableFlights[0];
            }
        }

        private void RefreshGateDashboard(List<FlightManifest> all)
        {
            string? selectedGateId = SelectedGateCard?.GateId;
            GateCards.Clear();

            string[] gates = { "Gate A1", "Gate A2", "Gate A3", "Gate A4" };
            foreach (var gateId in gates)
            {
                var gateFlights = all
                    .Where(m => ManifestService.GatesMatch(m.GateAssigned, gateId) && m.BoardingStatus != "CANCELLED")
                    .OrderBy(m => m.DepartureTime)
                    .ToList();

                var activeFlight = gateFlights.FirstOrDefault();
                var queue = _manifestService.GetGateQueue(gateId);
                queue.TryPeek(out var nextPax);

                string opStatus = _gateOperationalStatus.TryGetValue(gateId, out var st) ? st : "Open";
                string statusColor = opStatus switch
                {
                    "Open" => "#10B981",
                    "Boarding" => "#3B82F6",
                    "Delayed" => "#F59E0B",
                    "Closed" => "#EF4444",
                    _ => "#64748B"
                };

                var card = new GateOperationCard
                {
                    GateId = gateId,
                    AssignedFlight = activeFlight?.FlightNumber ?? "Unassigned",
                    Route = activeFlight != null ? $"{activeFlight.OriginAirport} → {activeFlight.DestinationAirport}" : "—",
                    GateStatus = opStatus,
                    StatusColor = statusColor,
                    QueueLength = queue.Count,
                    NextPassenger = nextPax != null ? $"{nextPax.PassengerName} ({nextPax.Pnr})" : "Queue empty",
                    BoardedCount = gateFlights.Count(m => m.BoardingStatus == "BOARDED"),
                    ExpectedCount = gateFlights.Count
                };
                GateCards.Add(card);
            }

            SelectedGateCard = GateCards.FirstOrDefault(g => g.GateId == selectedGateId) ?? GateCards.FirstOrDefault();
            RefreshSelectedGateQueue();
        }

        private void RefreshSelectedGateQueue()
        {
            SelectedGateQueue.Clear();
            if (SelectedGateCard == null) return;

            SelectedGateOperationalStatus = SelectedGateCard.GateStatus;
            foreach (var pax in _manifestService.GetGateQueue(SelectedGateCard.GateId).Snapshot())
            {
                SelectedGateQueue.Add(pax);
            }
        }

        private void SeedInitialGateQueues()
        {
            var initial = _manifestService.GetAllCachedManifests()
                .Where(m => m.BoardingStatus is "CHECKED_IN" or "GATE_HOLD")
                .Take(8)
                .ToList();

            foreach (var m in initial)
            {
                _manifestService.EnqueuePassengerAtGate(m.GateAssigned, new GateQueuePassenger
                {
                    PassportNumber = m.PassportNumber,
                    PassengerName = $"Passenger {m.PassportNumber}",
                    Pnr = m.PNR,
                    FlightNumber = m.FlightNumber,
                    EnqueuedAt = DateTime.Now
                });
            }

            RefreshGateDashboard(_manifestService.GetAllCachedManifests());
        }

        private void PopulateFormFromManifest(FlightManifest m)
        {
            FormManifestId = m.ManifestID;
            FormFlightNumber = m.FlightNumber;
            FormAirline = m.Airline;
            FormOriginAirport = m.OriginAirport;
            FormDestinationAirport = m.DestinationAirport;
            FormSeatNumber = m.SeatNumber;
            FormPnr = m.PNR;
            FormPassportNumber = m.PassportNumber;
            FormGateAssigned = ManifestService.CanonicalGateName(m.GateAssigned);
            FormBoardingStatus = m.BoardingStatus;
            FormDepartureTimeText = m.DepartureTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            FormValidationMessage = string.Empty;
        }

        private void ClearBookingForm()
        {
            SelectedManifest = null;
            FormManifestId = 0;
            FormFlightNumber = "PK 301";
            FormAirline = "Pakistan International Airlines";
            FormOriginAirport = "KHI";
            FormDestinationAirport = "ISB";
            FormSeatNumber = "15A";
            FormPnr = string.Empty;
            FormPassportNumber = "PK1029384";
            FormGateAssigned = "Gate A3";
            FormBoardingStatus = "CHECKED_IN";
            FormDepartureTimeText = DateTime.UtcNow.AddMinutes(90).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            FormValidationMessage = string.Empty;
        }

        private async Task SaveBookingAsync()
        {
            FormValidationMessage = string.Empty;

            string pnr = (FormPnr ?? string.Empty).Trim().ToUpperInvariant();
            string seat = (FormSeatNumber ?? string.Empty).Trim().ToUpperInvariant();
            string passport = (FormPassportNumber ?? string.Empty).Trim().ToUpperInvariant();
            string flight = (FormFlightNumber ?? string.Empty).Trim().ToUpperInvariant();

            if (!Regex.IsMatch(pnr, @"^[A-Z0-9]{6}$"))
            {
                FormValidationMessage = "PNR must be exactly 6 alphanumeric characters (e.g., PKR982).";
                return;
            }

            if (!Regex.IsMatch(seat, @"^\d{2}[A-F]$"))
            {
                FormValidationMessage = "Seat must match NNL format (e.g., 14B or 03A).";
                return;
            }

            if (string.IsNullOrWhiteSpace(flight))
            {
                FormValidationMessage = "Flight number is required (e.g., PK 301).";
                return;
            }

            if (!DateTime.TryParseExact(
                    FormDepartureTimeText.Trim(),
                    new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm:ss" },
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var departureUtc))
            {
                FormValidationMessage = "Departure time must use yyyy-MM-dd HH:mm (UTC) format.";
                return;
            }

            if (departureUtc <= DateTime.UtcNow)
            {
                FormValidationMessage = "Departure time must be in the future.";
                return;
            }

            bool passportExists = await _manifestService.Repository.PassengerExistsAsync(passport);
            if (!passportExists)
            {
                FormValidationMessage = $"Passport '{passport}' does not exist in PASSENGERS registry.";
                return;
            }

            var entity = new FlightManifest
            {
                ManifestID = FormManifestId,
                FlightNumber = flight,
                Airline = FormAirline.Trim(),
                OriginAirport = FormOriginAirport.Trim().ToUpperInvariant(),
                DestinationAirport = FormDestinationAirport.Trim().ToUpperInvariant(),
                DepartureTime = departureUtc,
                SeatNumber = seat,
                PNR = pnr,
                PassportNumber = passport,
                GateAssigned = FormGateAssigned,
                BoardingStatus = FormBoardingStatus
            };

            try
            {
                if (IsEditingExisting)
                {
                    await _manifestService.Repository.UpdateAsync(entity);
                    StatusMessage = $"Updated booking {entity.PNR} ({entity.FlightNumber}, {entity.GateAssigned}).";
                }
                else
                {
                    await _manifestService.Repository.InsertAsync(entity);
                    StatusMessage = $"Created booking {entity.PNR} ({entity.FlightNumber}, {entity.GateAssigned}).";
                }

                await _manifestService.ReloadAsync();
                RefreshViewsFromService();
            }
            catch (Exception ex)
            {
                FormValidationMessage = ex.Message;
            }
        }

        private async Task CancelSelectedBookingAsync()
        {
            string pnr = SelectedManifest?.PNR ?? FormPnr;
            if (string.IsNullOrWhiteSpace(pnr))
            {
                FormValidationMessage = "Select a booking or enter a PNR to cancel.";
                return;
            }

            await _manifestService.SetBoardingStatusAsync(pnr, "CANCELLED");
            RefreshViewsFromService();
            StatusMessage = $"Booking {pnr.ToUpperInvariant()} cancelled (BoardingStatus = CANCELLED).";
        }

        private async Task MarkSelectedBoardedAsync()
        {
            string pnr = SelectedManifest?.PNR ?? FormPnr;
            if (string.IsNullOrWhiteSpace(pnr))
            {
                FormValidationMessage = "Select a booking to mark BOARDED.";
                return;
            }

            await _manifestService.SetBoardingStatusAsync(pnr, "BOARDED");
            RefreshViewsFromService();
            StatusMessage = $"Booking {pnr.ToUpperInvariant()} marked BOARDED.";
        }

        private void SimulateArrivingPassengers()
        {
            string[] gates = { "Gate A1", "Gate A2", "Gate A3", "Gate A4" };
            string[] sampleNames =
            {
                "Ayesha Khan", "Bilal Ahmed", "Fatima Tariq", "Zainab Malik",
                "Hamza Siddiqui", "Sara Qureshi", "Usman Farooq", "Hina Javed"
            };
            string[] defaultFlights = { "PK 301", "EK 601", "QR 615", "PK 785" };

            var allManifests = _manifestService.GetAllCachedManifests();
            var candidates = allManifests
                .Where(m => m.BoardingStatus is "CHECKED_IN" or "GATE_HOLD")
                .ToList();

            var alreadyQueuedPnrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var gate in gates)
            {
                foreach (var pax in _manifestService.GetGateQueue(gate).Snapshot())
                {
                    alreadyQueuedPnrs.Add(pax.Pnr);
                }
            }

            var unqueuedCandidates = candidates
                .Where(m => !alreadyQueuedPnrs.Contains(m.PNR))
                .OrderBy(_ => _rng.Next())
                .ToList();

            int pushed = 0;

            // Push random unqueued manifest passengers first across random gates
            foreach (var sample in unqueuedCandidates.Take(4))
            {
                string targetGate = ManifestService.CanonicalGateName(sample.GateAssigned);
                _manifestService.EnqueuePassengerAtGate(targetGate, new GateQueuePassenger
                {
                    PassportNumber = sample.PassportNumber,
                    PassengerName = $"Traveler {sample.PNR}",
                    Pnr = sample.PNR,
                    FlightNumber = sample.FlightNumber,
                    EnqueuedAt = DateTime.Now
                });
                alreadyQueuedPnrs.Add(sample.PNR);
                pushed++;
            }

            // Guarantee random arrivals across the 4 gate queues even if all seeded bookings are already queued
            int targetTotal = 6;
            while (pushed < targetTotal)
            {
                int gateIndex = _rng.Next(gates.Length);
                string gateId = gates[gateIndex];
                string flightForGate = allManifests
                    .FirstOrDefault(m => ManifestService.GatesMatch(m.GateAssigned, gateId) && m.BoardingStatus != "CANCELLED")
                    ?.FlightNumber ?? defaultFlights[gateIndex];

                string randomPnr = GenerateRandomPnr(alreadyQueuedPnrs);
                alreadyQueuedPnrs.Add(randomPnr);

                _manifestService.EnqueuePassengerAtGate(gateId, new GateQueuePassenger
                {
                    PassportNumber = $"PK{_rng.Next(1000000, 9999999)}",
                    PassengerName = sampleNames[_rng.Next(sampleNames.Length)],
                    Pnr = randomPnr,
                    FlightNumber = flightForGate,
                    EnqueuedAt = DateTime.Now
                });
                pushed++;
            }

            RefreshGateDashboard(allManifests);
            StatusMessage = $"Simulated {pushed} random passengers arriving across gate FIFO queues.";
        }

        private string GenerateRandomPnr(HashSet<string> usedPnrs)
        {
            const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZ";
            const string digits = "23456789";

            for (int attempt = 0; attempt < 25; attempt++)
            {
                string pnr = new string(new[]
                {
                    letters[_rng.Next(letters.Length)],
                    letters[_rng.Next(letters.Length)],
                    letters[_rng.Next(letters.Length)],
                    digits[_rng.Next(digits.Length)],
                    digits[_rng.Next(digits.Length)],
                    digits[_rng.Next(digits.Length)]
                });

                if (!usedPnrs.Contains(pnr))
                    return pnr;
            }

            return $"SIM{_rng.Next(100, 999)}";
        }

        private async Task ProcessNextPassengerAtSelectedGateAsync()
        {
            if (SelectedGateCard == null) return;
            var next = _manifestService.DequeueNextPassengerAtGate(SelectedGateCard.GateId);
            if (next == null)
            {
                StatusMessage = $"{SelectedGateCard.GateId} FIFO queue is already empty.";
                return;
            }

            var booking = _manifestService.FindByPnr(next.Pnr);
            if (booking != null && booking.BoardingStatus is "CHECKED_IN" or "GATE_HOLD")
            {
                await _manifestService.SetBoardingStatusAsync(next.Pnr, "BOARDED");
            }

            GateSyncService.Instance.NotifyGateProgress(
                SelectedGateCard.GateId,
                GateWorkflowStep.Cleared,
                next.PassengerName,
                next.PassportNumber,
                next.FlightNumber,
                0.95,
                $"Boarded from {SelectedGateCard.GateId} queue");

            RefreshViewsFromService();
            StatusMessage = $"Dequeued and boarded {next.PassengerName} ({next.Pnr}) at {SelectedGateCard.GateId}.";
        }

        private async Task ReassignFlightGateAsync()
        {
            if (string.IsNullOrWhiteSpace(ReassignFlightNumber) || string.IsNullOrWhiteSpace(ReassignTargetGate))
                return;

            int count = await _manifestService.Repository.ReassignFlightGateAsync(ReassignFlightNumber, ReassignTargetGate);
            await _manifestService.ReloadAsync();
            RefreshViewsFromService();
            StatusMessage = $"Reassigned {ReassignFlightNumber} ({count} bookings) to {ReassignTargetGate}.";
        }

        private void UpdateSelectedGateStatus()
        {
            if (SelectedGateCard == null) return;
            _gateOperationalStatus[SelectedGateCard.GateId] = SelectedGateOperationalStatus;
            RefreshGateDashboard(_manifestService.GetAllCachedManifests());
            StatusMessage = $"{SelectedGateCard.GateId} status updated to {SelectedGateOperationalStatus}.";
        }

        private void OpenGateDashboardWindow()
        {
            var win = new GateDashboardWindow(this);
            win.Show();
        }

        private void RefreshBTreeStats()
        {
            BTreeHeight = _manifestService.PnrTreeHeight;
            BTreeNodeCount = _manifestService.PnrTreeNodeCount;
            BTreeKeyCount = _manifestService.IndexedBookingCount;
        }

        private void ExecutePnrTrace()
        {
            var trace = _manifestService.TracePnrLookup(BTreeTraceQuery);
            BTreeTraceSteps.Clear();
            foreach (var step in trace.Steps)
            {
                BTreeTraceSteps.Add(step);
            }

            BTreeTraceSummary = trace.Found && trace.Value != null
                ? $"FOUND '{trace.Value.PNR}' -> {trace.Value.FlightNumber}, Seat {trace.Value.SeatNumber}, {trace.Value.GateAssigned} ({trace.Value.BoardingStatus}) in {trace.ElapsedMicroseconds:F2} us ({trace.Steps.Count} nodes visited)."
                : $"MISS for PNR '{BTreeTraceQuery.Trim().ToUpperInvariant()}' in {trace.ElapsedMicroseconds:F2} us ({trace.Steps.Count} nodes visited).";
        }

        private void ExecuteBTreeValidation()
        {
            var (ok, report) = _manifestService.ValidateBTreeInvariants();
            BTreeInvariantStatus = ok ? $"VALID: {report}" : $"INVALID: {report}";
        }

        private void ExecuteBenchmark()
        {
            var res = _manifestService.RunLookupBenchmark(recordCount: 100_000, iterations: 1000);
            BenchmarkSummary =
                $"N={res.RecordCount:N0} | B-Tree (t=3): {res.BTreeAverageMicroseconds:F2} us avg (p95: {res.BTreeP95Microseconds:F2} us) | " +
                $"SortedDictionary: {res.SortedDictionaryAverageMicroseconds:F2} us avg | " +
                $"Linear Scan: {res.LinearScanAverageMicroseconds:F2} us avg ({res.SpeedupVsLinear:F1}x speedup).";
        }

        protected virtual async Task ExecuteScanBoardingPassFileAsync(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                OcrNeedsManualFallback = true;
                OcrConfidenceSummary = "Select a valid boarding pass image file or enter fields manually.";
                return;
            }

            try
            {
                using var bmp = new Bitmap(filePath);
                var data = await _boardingPassReader.ReadAsync(bmp);
                ApplyBoardingPassData(data);
            }
            catch (Exception ex)
            {
                OcrNeedsManualFallback = true;
                OcrConfidenceSummary = $"Failed to open image ({ex.Message}). Manual entry fallback active.";
            }
        }

        protected virtual void ExecuteParseRawBoardingPass()
        {
            var reader = _boardingPassReader as BoardingPassReader ?? new BoardingPassReader();
            var data = reader.ParseText(OcrRawText);
            ApplyBoardingPassData(data);
        }

        private void ApplyBoardingPassData(BoardingPassData data)
        {
            if (!string.IsNullOrWhiteSpace(data.FlightNumber)) OcrExtractedFlight = data.FlightNumber;
            if (!string.IsNullOrWhiteSpace(data.Pnr)) OcrExtractedPnr = data.Pnr;
            if (!string.IsNullOrWhiteSpace(data.SeatNumber)) OcrExtractedSeat = data.SeatNumber;
            if (!string.IsNullOrWhiteSpace(data.PassengerName)) OcrExtractedName = data.PassengerName;
            if (!string.IsNullOrWhiteSpace(data.RawText)) OcrRawText = data.RawText;

            OcrNeedsManualFallback = data.UsedManualFallback;
            OcrConfidenceSummary =
                $"{data.StatusMessage} | Overall: {data.OverallConfidence:P0} " +
                $"(Flight: {data.FlightConfidence:P0}, PNR: {data.PnrConfidence:P0}, Seat: {data.SeatConfidence:P0}, Name: {data.NameConfidence:P0})";

            ApplyManualBoardingPassToMatch();
        }

        protected virtual void ApplyManualBoardingPassToMatch()
        {
            if (string.IsNullOrWhiteSpace(OcrExtractedPnr))
            {
                OcrMatchedManifestSummary = "Enter a 6-character PNR to match against the manifest B-Tree.";
                return;
            }

            var match = _manifestService.FindByPnr(OcrExtractedPnr);
            if (match != null)
            {
                OcrMatchedManifestSummary =
                    $"MATCHED in B-Tree: PNR {match.PNR} | Flight {match.FlightNumber} ({match.OriginAirport}->{match.DestinationAirport}) | " +
                    $"Seat {match.SeatNumber} | Passport {match.PassportNumber} | Gate {match.GateAssigned} | Status {match.BoardingStatus}";
                StatusMessage = $"Manual/OCR PNR {match.PNR} matched in O(log N) B-Tree.";
            }
            else
            {
                OcrMatchedManifestSummary = $"NO MANIFEST RECORD found for PNR '{OcrExtractedPnr.Trim().ToUpperInvariant()}'.";
            }
        }

        protected virtual void ExecuteLoadSampleBoardingPass()
        {
            OcrRawText = BcbpSampleInput;
            ExecuteParseRawBoardingPass();
        }
    }
}