using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using PakClear.DSA.HashTable;
using PakClear.DSA.PriorityQueue;
using PakClear.Models;
using PakClear.Services;
using PakClear.Services.Biometrics;
using PakClear.Services.Ocr;
using PakClear.Services.Security;

namespace PakClear.ViewModels
{
    public class KioskViewModel : ViewModelBase
    {
        private readonly SecurityScreeningEngine _engine;
        private readonly string _gateId = "Gate A3";

        // Workflow state
        private GateWorkflowStep _currentStep = GateWorkflowStep.Welcome;
        public GateWorkflowStep CurrentStep
        {
            get => _currentStep;
            set
            {
                if (SetProperty(ref _currentStep, value))
                {
                    OnPropertyChanged(nameof(IsWelcomeStep));
                    OnPropertyChanged(nameof(IsScanPassportStep));
                    OnPropertyChanged(nameof(IsTravelDetailsStep));
                    OnPropertyChanged(nameof(IsCaptureFaceStep));
                    OnPropertyChanged(nameof(IsVerifyingStep));
                    OnPropertyChanged(nameof(IsClearedStep));
                    OnPropertyChanged(nameof(IsFlaggedStep));
                    OnPropertyChanged(nameof(IsScanErrorStep));

                    GateSyncService.Instance.NotifyGateProgress(
                        _gateId, _currentStep, PassengerName, PassportNumber, FlightNumber, _lastBiometricScore, StatusMessage);
                }
            }
        }

        public bool IsWelcomeStep => CurrentStep == GateWorkflowStep.Welcome;
        public bool IsScanPassportStep => CurrentStep == GateWorkflowStep.ScanPassport;
        public bool IsTravelDetailsStep => CurrentStep == GateWorkflowStep.TravelDetails;
        public bool IsCaptureFaceStep => CurrentStep == GateWorkflowStep.CaptureFace;
        public bool IsVerifyingStep => CurrentStep == GateWorkflowStep.Verifying;
        public bool IsClearedStep => CurrentStep == GateWorkflowStep.Cleared;
        public bool IsFlaggedStep => CurrentStep == GateWorkflowStep.FlaggedHold;
        public bool IsScanErrorStep => CurrentStep == GateWorkflowStep.ScanError;

        // Passenger info
        private string _passengerName = "Ayesha Khan";
        public string PassengerName { get => _passengerName; set => SetProperty(ref _passengerName, value); }

        private string _passportNumber = "PK1029384";
        public string PassportNumber { get => _passportNumber; set => SetProperty(ref _passportNumber, value); }

        private string _nationality = "Pakistani (PAK)";
        public string Nationality { get => _nationality; set => SetProperty(ref _nationality, value); }

        private string _flightNumber = "PK 301";
        public string FlightNumber { get => _flightNumber; set => SetProperty(ref _flightNumber, value); }

        private string _seatNumber = "14B";
        public string SeatNumber { get => _seatNumber; set => SetProperty(ref _seatNumber, value); }

        private string _gateAssigned = "Gate A3";
        public string GateAssigned { get => _gateAssigned; set => SetProperty(ref _gateAssigned, value); }

        private string _destinationAirport = "ISB";
        public string DestinationAirport { get => _destinationAirport; set => SetProperty(ref _destinationAirport, value); }

        private string _originAirport = "KHI";
        public string OriginAirport { get => _originAirport; set => SetProperty(ref _originAirport, value); }

        private string _mrzLine1 = "P<PAK<<AYESHA<KHAN<<<<<<<<<<<<<<<<<<<<<<<<<<";
        public string MrzLine1 { get => _mrzLine1; set => SetProperty(ref _mrzLine1, value); }

        private string _mrzLine2 = "PK10293840PAK9804142F3005202<<<<<<<<<<<<<<06";
        public string MrzLine2 { get => _mrzLine2; set => SetProperty(ref _mrzLine2, value); }

        // Live Verification Checklist
        private bool _isCheck1Done; // Passport Authenticity
        public bool IsCheck1Done { get => _isCheck1Done; set => SetProperty(ref _isCheck1Done, value); }

        private bool _isCheck2Done; // Flight Manifest Status
        public bool IsCheck2Done { get => _isCheck2Done; set => SetProperty(ref _isCheck2Done, value); }

        private bool _isCheck3Done; // ECL Watchlist Screening
        public bool IsCheck3Done { get => _isCheck3Done; set => SetProperty(ref _isCheck3Done, value); }

        private bool _isCheck4Done; // Facial Biometrics
        public bool IsCheck4Done { get => _isCheck4Done; set => SetProperty(ref _isCheck4Done, value); }

        private string _statusMessage = "Ready for passenger scan";
        public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }

        private ImageSource? _cameraFrame;
        public ImageSource? CameraFrame { get => _cameraFrame; set => SetProperty(ref _cameraFrame, value); }

        private string _flaggedReason = "Additional officer inspection required";
        public string FlaggedReason { get => _flaggedReason; set => SetProperty(ref _flaggedReason, value); }

        private string _referenceCaseCode = "PC-1042";
        public string ReferenceCaseCode { get => _referenceCaseCode; set => SetProperty(ref _referenceCaseCode, value); }

        private double _lastBiometricScore = 0.94;
        public double LastBiometricScore { get => _lastBiometricScore; set => SetProperty(ref _lastBiometricScore, value); }

        public string BiometricScorePercentage => $"{Math.Round(_lastBiometricScore * 100, 1)}%";

        // Scenarios list for testing
        public ObservableCollection<TestScenario> TestScenarios { get; } = new();
        private TestScenario? _selectedScenario;
        public TestScenario? SelectedScenario
        {
            get => _selectedScenario;
            set
            {
                if (SetProperty(ref _selectedScenario, value) && value != null)
                {
                    ApplyScenario(value);
                }
            }
        }

        // Active Embeddings
        private float[] _currentLiveEmbedding = Array.Empty<float>();
        private float[] _currentReferenceEmbedding = Array.Empty<float>();

        // Commands
        public ICommand StartVerificationCommand { get; }
        public ICommand ScanPassportCommand { get; }
        public ICommand ConfirmTravelDetailsCommand { get; }
        public ICommand CaptureFaceCommand { get; }
        public ICommand ResetCommand { get; }
        public ICommand RetryCommand { get; }
        public ICommand SimulateManualScanCommand { get; }

        public KioskViewModel()
        {
            var hashService = new EclHashTableService();
            var bioService = new FaceBiometricService();
            var alertQueue = new AlertPriorityQueueService();
            _engine = new SecurityScreeningEngine(hashService, bioService, alertQueue);

            // Initialize test scenarios
            foreach (var sc in TestDataService.GetScenarios())
            {
                TestScenarios.Add(sc);
            }

            StartVerificationCommand = new RelayCommand(() => CurrentStep = GateWorkflowStep.ScanPassport);
            ScanPassportCommand = new RelayCommand(async () => await ExecutePassportScanAsync());
            ConfirmTravelDetailsCommand = new RelayCommand(() => CurrentStep = GateWorkflowStep.CaptureFace);
            CaptureFaceCommand = new RelayCommand(async () => await ExecuteFaceCaptureAndVerifyAsync());
            ResetCommand = new RelayCommand(ResetWorkflow);
            RetryCommand = new RelayCommand(() => CurrentStep = GateWorkflowStep.ScanPassport);
            SimulateManualScanCommand = new RelayCommand(async () => await ExecutePassportScanAsync());

            // Listen to Officer Decisions from FIA Console
            GateSyncService.Instance.OfficerDecisionReceived += OnOfficerDecisionReceived;

            // Load default scenario (Legitimate traveler)
            if (TestScenarios.Count > 0)
            {
                SelectedScenario = TestScenarios[0];
            }

            _ = InitializeAsync();
        }

        private async Task InitializeAsync()
        {
            await _engine.InitializeAsync();
        }

        private void ApplyScenario(TestScenario scenario)
        {
            PassengerName = scenario.Passenger.FullName;
            PassportNumber = scenario.Passenger.PassportNumber;
            Nationality = $"{scenario.Passenger.Nationality} (Pakistani)";
            FlightNumber = scenario.Manifest.FlightNumber;
            SeatNumber = scenario.Manifest.SeatNumber;
            DestinationAirport = scenario.Manifest.DestinationAirport;
            OriginAirport = scenario.Manifest.OriginAirport;
            MrzLine1 = scenario.MrzLine1;
            MrzLine2 = scenario.MrzLine2;
            _currentReferenceEmbedding = scenario.ReferenceEmbedding;
            _currentLiveEmbedding = scenario.LiveEmbedding;
        }

        private async Task ExecutePassportScanAsync()
        {
            CurrentStep = GateWorkflowStep.ScanPassport;
            StatusMessage = "Reading passport MRZ and verifying ICAO checksum...";
            await Task.Delay(800); // realistic sensor simulation

            // Parse MRZ
            var mrz = IcaoMrzParser.ParseTd3(MrzLine1, MrzLine2);
            if (!mrz.IsValid)
            {
                StatusMessage = "Passport read failed. Please realign passport with reader.";
                CurrentStep = GateWorkflowStep.ScanError;
                return;
            }

            PassengerName = mrz.FullName;
            PassportNumber = mrz.PassportNumber;
            Nationality = mrz.Nationality;

            CurrentStep = GateWorkflowStep.TravelDetails;
            StatusMessage = "Passport recognized. Please confirm your travel details.";
        }

        private async Task ExecuteFaceCaptureAndVerifyAsync()
        {
            CurrentStep = GateWorkflowStep.Verifying;
            StatusMessage = "Processing border screening and facial biometric verification...";

            IsCheck1Done = false;
            IsCheck2Done = false;
            IsCheck3Done = false;
            IsCheck4Done = false;

            // Progressive check animation
            await Task.Delay(600);
            IsCheck1Done = true; // Passport Authenticity

            await Task.Delay(600);
            IsCheck2Done = true; // Flight Manifest

            await Task.Delay(600);
            IsCheck3Done = true; // ECL Watchlist Screening (O(1) Hash Table)

            await Task.Delay(600);
            IsCheck4Done = true; // Biometric Match (Cosine Similarity)

            var screening = await _engine.ScreenPassengerAsync(
                _gateId, MrzLine1, MrzLine2, _currentLiveEmbedding, _currentReferenceEmbedding);

            LastBiometricScore = screening.BiometricResult.CosineSimilarityScore;
            OnPropertyChanged(nameof(BiometricScorePercentage));

            if (screening.IsCleared)
            {
                StatusMessage = "Cleared! Welcome to your flight.";
                CurrentStep = GateWorkflowStep.Cleared;
            }
            else
            {
                FlaggedReason = screening.SummaryMessage;
                ReferenceCaseCode = screening.GeneratedAlert?.CaseId ?? "PC-" + new Random().Next(1000, 9999);
                StatusMessage = "Security verification flagged. FIA officer assistance summoned.";
                CurrentStep = GateWorkflowStep.FlaggedHold;
            }
        }

        private void OnOfficerDecisionReceived(object? sender, OfficerDecisionEventArgs e)
        {
            if (e.GateId == _gateId)
            {
                App.Current?.Dispatcher.Invoke(() =>
                {
                    if (e.Approved)
                    {
                        StatusMessage = $"Officer Override Approved (Badge: {e.OfficerBadgeId}). Gate Opened.";
                        CurrentStep = GateWorkflowStep.Cleared;
                    }
                    else
                    {
                        StatusMessage = $"Officer Decision: Rejected / Escort En Route (Notes: {e.Notes})";
                        CurrentStep = GateWorkflowStep.FlaggedHold;
                    }
                });
            }
        }

        public void ResetWorkflow()
        {
            CurrentStep = GateWorkflowStep.Welcome;
            IsCheck1Done = false;
            IsCheck2Done = false;
            IsCheck3Done = false;
            IsCheck4Done = false;
            StatusMessage = "Ready for passenger scan";
        }
    }
}
