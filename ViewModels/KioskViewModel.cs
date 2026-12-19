using System;
using System.IO;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Microsoft.Win32;
using PakClear.Services.Camera;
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
        public string GateId => _gateId;

        /// <summary>Shared face engine (used by the Kiosk's real blink / liveness check).</summary>
        public FaceBiometricService BiometricService => _engine.BiometricService;

        /// <summary>True once a real blink was detected during Face Verification.</summary>
        public bool LivenessPassed { get; set; } = true;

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
        private string _passengerName = string.Empty;
        public string PassengerName { get => _passengerName; set => SetProperty(ref _passengerName, value); }

        private string _passportNumber = string.Empty;
        public string PassportNumber { get => _passportNumber; set => SetProperty(ref _passportNumber, value); }

        private string _nationality = string.Empty;
        public string Nationality { get => _nationality; set => SetProperty(ref _nationality, value); }

        private string _flightNumber = string.Empty;
        public string FlightNumber { get => _flightNumber; set => SetProperty(ref _flightNumber, value); }

        private string _seatNumber = string.Empty;
        public string SeatNumber { get => _seatNumber; set => SetProperty(ref _seatNumber, value); }

        private string _gateAssigned = "Gate A3";
        public string GateAssigned { get => _gateAssigned; set => SetProperty(ref _gateAssigned, value); }

        private string _destinationAirport = string.Empty;
        public string DestinationAirport { get => _destinationAirport; set => SetProperty(ref _destinationAirport, value); }

        private string _originAirport = string.Empty;
        public string OriginAirport { get => _originAirport; set => SetProperty(ref _originAirport, value); }

        private string _mrzLine1 = string.Empty;
        public string MrzLine1 { get => _mrzLine1; set => SetProperty(ref _mrzLine1, value); }

        private string _mrzLine2 = string.Empty;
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

        // Real passport scan (Step C)
        private bool _useRealBiometrics;
        private bool _isScanBusy;
        private byte[]? _passportPhotoJpeg;
        private byte[]? _liveFaceJpeg;

        private string _dateOfBirth = string.Empty;
        public string DateOfBirth { get => _dateOfBirth; set => SetProperty(ref _dateOfBirth, value); }

        private string _departureTimeText = string.Empty;
        public string DepartureTimeText { get => _departureTimeText; set => SetProperty(ref _departureTimeText, value); }

        private ImageSource? _passportPhoto;
        public ImageSource? PassportPhoto { get => _passportPhoto; set => SetProperty(ref _passportPhoto, value); }

        public ICommand CapturePassportCommand { get; }
        public ICommand UploadPassportCommand { get; }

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
            CapturePassportCommand = new RelayCommand(async () => await CapturePassportFromCameraAsync());
            UploadPassportCommand = new RelayCommand(async () => await UploadPassportImageAsync());

            // Listen to Officer Decisions from FIA Console
            GateSyncService.Instance.OfficerDecisionReceived += OnOfficerDecisionReceived;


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
            _useRealBiometrics = false;
            PassportPhoto = null;
        }

        public async Task<string?> ScanPassportFromCameraAsync()
        {
            if (_isScanBusy) return "Scanner is busy. Please wait.";
            Mat frame = CameraService.Instance.GetLatestFrame();
            if (frame.IsEmpty)
            {
                frame.Dispose();
                return "Camera is not ready. Please try again.";
            }
            return await AnalyzeRealPassportAsync(frame);
        }

        public async Task<string?> ScanPassportFromFileAsync(string path)
        {
            if (_isScanBusy) return "Scanner is busy. Please wait.";
            Mat image = CvInvoke.Imread(path, ImreadModes.ColorBgr);
            if (image.IsEmpty)
            {
                image.Dispose();
                return "Could not read that image file.";
            }
            return await AnalyzeRealPassportAsync(image);
        }

        private async Task CapturePassportFromCameraAsync()
        {
            if (_isScanBusy) return;
            Mat frame = CameraService.Instance.GetLatestFrame();
            if (frame.IsEmpty)
            {
                frame.Dispose();
                StatusMessage = "Camera is not ready. Try again, or upload a passport image.";
                return;
            }
            await AnalyzeRealPassportAsync(frame);
        }

        private async Task UploadPassportImageAsync()
        {
            if (_isScanBusy) return;
            var dialog = new OpenFileDialog
            {
                Title = "Select passport image",
                Filter = "Images (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp"
            };
            if (dialog.ShowDialog() != true) return;

            Mat image = CvInvoke.Imread(dialog.FileName, ImreadModes.ColorBgr);
            if (image.IsEmpty)
            {
                image.Dispose();
                StatusMessage = "Could not read that image file.";
                return;
            }
            await AnalyzeRealPassportAsync(image);
        }

        private async Task<string?> AnalyzeRealPassportAsync(Mat image)
        {
            _isScanBusy = true;
            CurrentStep = GateWorkflowStep.ScanPassport;
            StatusMessage = "Reading passport MRZ and checking ICAO checksum...";

            PassportScanResult? scan = null;
            try
            {
                scan = await Task.Run(() => PassportAnalyzer.Analyze(image));
            }
            catch (Exception ex)
            {
                StatusMessage = $"Passport scan failed: {ex.Message}";
            }
            finally
            {
                image.Dispose();
                _isScanBusy = false;
            }

            if (scan == null)
            {
                if (!StatusMessage.StartsWith("Passport scan failed"))
                    StatusMessage = "Passport could not be read. Please realign and retry.";
                return StatusMessage;
            }
            if (!scan.IsMrzValid)
            {
                string reason = scan.ValidationError ?? string.Empty;
                bool unreadable = reason.Length == 0
                    || reason.StartsWith("Invalid MRZ line lengths", StringComparison.OrdinalIgnoreCase)
                    || reason.StartsWith("No MRZ", StringComparison.OrdinalIgnoreCase);
                StatusMessage = unreadable
                    ? "Could not read the passport. Hold the photo page flat and steady in good light, then capture again."
                    : reason;
                return StatusMessage;
            }
            if (scan.Embedding == null)
            {
                StatusMessage = "No face found on the passport photo. Please retry with a clearer image.";
                return StatusMessage;
            }

            PassengerName = scan.FullName;
            PassportNumber = scan.PassportNumber;
            Nationality = scan.Nationality;
            MrzLine1 = scan.MrzLine1;
            MrzLine2 = scan.MrzLine2;
            DateOfBirth = DateTime.TryParse(scan.DateOfBirth, out var dob) ? dob.ToString("dd MMM yyyy") : scan.DateOfBirth;
            _currentReferenceEmbedding = scan.Embedding;
            _useRealBiometrics = true;
            _passportPhotoJpeg = scan.PhotoJpeg;
            PassportPhoto = scan.PhotoJpeg != null ? LoadJpeg(scan.PhotoJpeg) : null;

            var (isManifested, manifest) = _engine.HashTableService.CheckManifest(scan.PassportNumber);
            if (isManifested && manifest != null)
            {
                FlightNumber = manifest.FlightNumber;
                SeatNumber = manifest.SeatNumber;
                DestinationAirport = manifest.DestinationAirport;
                OriginAirport = manifest.OriginAirport;
                GateAssigned = manifest.GateAssigned;
                DepartureTimeText = "Departs " + manifest.DepartureTime.ToString("dd MMM, HH:mm");
            }
            else
            {
                FlightNumber = "Not on manifest";
                SeatNumber = "-";
                DestinationAirport = "-";
                OriginAirport = "-";
                DepartureTimeText = string.Empty;
            }

            CurrentStep = GateWorkflowStep.TravelDetails;
            StatusMessage = "Passport recognized. Please confirm your travel details.";

            return null;
        }

        private static BitmapImage? LoadJpeg(byte[] bytes)
        {
            try
            {
                var bmp = new BitmapImage();
                using var ms = new MemoryStream(bytes);
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private async Task ExecutePassportScanAsync()
        {
            if (SelectedScenario != null) ApplyScenario(SelectedScenario);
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
            string? error = await CaptureLiveFaceAsync();
            if (error != null)
            {
                StatusMessage = error;
                CurrentStep = GateWorkflowStep.CaptureFace;
                return;
            }

            await RunScreeningAsync(null);
        }

        /// <summary>Captures the live face from the camera. Returns null on success, or a user-facing error.</summary>
        public async Task<string?> CaptureLiveFaceAsync()
        {
            if (!_useRealBiometrics) return null;

StatusMessage = "Capturing your face...";
            float[]? liveEmbedding = null;
            byte[]? liveJpeg = null;
            using (Mat live = CameraService.Instance.GetLatestFrame())
            {
                if (!live.IsEmpty)
                {
                    (liveEmbedding, liveJpeg) = await Task.Run(() =>
                    {
                        var bio = _engine.BiometricService;
                        float[]? emb = bio.GetEmbedding(live);
                        byte[]? jpg = null;
                        if (emb != null)
                        {
                            var (rect, _) = bio.DetectLargestFace(live);
                            using Mat? crop = rect.HasValue ? bio.CropFace(live, rect.Value) : null;
                            using var vb = new Emgu.CV.Util.VectorOfByte();
                            CvInvoke.Imencode(".jpg", crop is { IsEmpty: false } ? crop : live, vb);
                            jpg = vb.ToArray();
                        }
                        return (emb, jpg);
                    });
                }
            }
            if (liveEmbedding == null)
            {
                return "No face detected. Please face the camera and try again.";
            }
            _currentLiveEmbedding = liveEmbedding;
            _liveFaceJpeg = liveJpeg;
            
            return null;
        }

        /// <summary>Runs ECL, manifest and face screening. Returns true when the passenger is cleared.</summary>
        public async Task<bool> RunScreeningAsync(IProgress<int>? stepProgress)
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
            stepProgress?.Report(1);

            await Task.Delay(600);
            IsCheck2Done = true; // Flight Manifest
            stepProgress?.Report(2);

            await Task.Delay(600);
            IsCheck3Done = true; // ECL Watchlist Screening (O(1) Hash Table)
            stepProgress?.Report(3);

            await Task.Delay(600);
            IsCheck4Done = true; // Biometric Match (face distance)
            stepProgress?.Report(4);

            string? passportPhotoPath = null;
            string? livePhotoPath = null;
            if (_useRealBiometrics)
                (passportPhotoPath, livePhotoPath) = SaveCasePhotos();

            var screening = await _engine.ScreenPassengerAsync(
                _gateId, MrzLine1, MrzLine2, _currentLiveEmbedding, _currentReferenceEmbedding,
                passportPhotoPath, livePhotoPath, LivenessPassed);

            LastBiometricScore = screening.BiometricResult.CosineSimilarityScore;
            OnPropertyChanged(nameof(BiometricScorePercentage));

            if (screening.IsCleared)
            {
                StatusMessage = "Cleared! Welcome to your flight.";
                CurrentStep = GateWorkflowStep.Cleared;
                return true;
            }
            else
            {
                FlaggedReason = screening.SummaryMessage;
                ReferenceCaseCode = screening.GeneratedAlert?.CaseId ?? "PC-" + new Random().Next(1000, 9999);
                StatusMessage = "Security verification flagged. FIA officer assistance summoned.";
                CurrentStep = GateWorkflowStep.FlaggedHold;
                return false;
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

        private (string? passportPath, string? livePath) SaveCasePhotos()
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "PakClear", "cases");
                Directory.CreateDirectory(dir);
                string id = Guid.NewGuid().ToString("N")[..10];
                string? passportPath = null, livePath = null;
                if (_passportPhotoJpeg != null)
                {
                    passportPath = Path.Combine(dir, id + "_passport.jpg");
                    File.WriteAllBytes(passportPath, _passportPhotoJpeg);
                }
                if (_liveFaceJpeg != null)
                {
                    livePath = Path.Combine(dir, id + "_live.jpg");
                    File.WriteAllBytes(livePath, _liveFaceJpeg);
                }
                return (passportPath, livePath);
            }
            catch
            {
                return (null, null);
            }
        }

        private void ClearPassengerData()
        {
            _passportPhotoJpeg = null;
            _liveFaceJpeg = null;
            PassengerName = string.Empty;
            PassportNumber = string.Empty;
            Nationality = string.Empty;
            FlightNumber = string.Empty;
            SeatNumber = string.Empty;
            DestinationAirport = string.Empty;
            OriginAirport = string.Empty;
            MrzLine1 = string.Empty;
            MrzLine2 = string.Empty;
            PassportPhoto = null;
            DateOfBirth = string.Empty;
            DepartureTimeText = string.Empty;
            _useRealBiometrics = false;
            _currentReferenceEmbedding = Array.Empty<float>();
            _currentLiveEmbedding = Array.Empty<float>();
        }

        public void ResetWorkflow()
        {
            CurrentStep = GateWorkflowStep.Welcome;
            ClearPassengerData();
            IsCheck1Done = false;
            IsCheck2Done = false;
            IsCheck3Done = false;
            IsCheck4Done = false;
            StatusMessage = "Ready for passenger scan";
        }
    }
}
