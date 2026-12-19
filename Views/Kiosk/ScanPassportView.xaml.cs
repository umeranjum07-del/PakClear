using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace PakClear.Views.Kiosk
{
    public sealed record KioskScanResult(bool IsSuccess, string? FailureReason = null);

    /// <summary>
    /// Abstraction for optical passport reader hardware/OCR service.
    /// </summary>
    public interface IPassportScannerService
    {
        void StartNewSession();
        Task<KioskScanResult> ScanPassportAsync(string languageCode, CancellationToken cancellationToken);
        Task<KioskScanResult> ScanFromFileAsync(string filePath, string languageCode, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Mock scanner service for UI testing without optical scanner hardware.
    /// Exercises both successful scans and failure/retry paths rather than hardcoding success.
    /// </summary>
    public sealed class MockPassportScannerService : IPassportScannerService
    {
        public Task<KioskScanResult> ScanFromFileAsync(string filePath, string languageCode, CancellationToken cancellationToken)
            => ScanPassportAsync(languageCode, cancellationToken);

        private int _sessionNumber;
        private int _attemptInSession;

        public void StartNewSession()
        {
            _sessionNumber++;
            _attemptInSession = 0;
        }

        public async Task<KioskScanResult> ScanPassportAsync(string languageCode, CancellationToken cancellationToken)
        {
            _attemptInSession++;
            await Task.Delay(1350, cancellationToken);

            // Cycle 1: succeeds on attempt 1 (happy path)
            // Cycle 2: fails attempt 1 (glare), succeeds on retry (attempt 2)
            // Cycle 3: fails attempts 1, 2, 3 (tests max 3 attempts -> officer assistance)
            int cycle = ((_sessionNumber - 1) % 3) + 1;

            if (cycle == 1)
            {
                return new KioskScanResult(true);
            }

            if (cycle == 2 && _attemptInSession >= 2)
            {
                return new KioskScanResult(true);
            }

            string reason = _attemptInSession switch
            {
                1 => languageCode == "UR"
                    ? "تصویری صفحے پر روشنی کی چمک (Glare) پائی گئی ہے۔"
                    : "Glare detected on the passport bio-data photo page.",
                2 => languageCode == "UR"
                    ? "تصویر دھندلی ہے — براہ کرم پاسپورٹ شیشے پر ہموار رکھیں۔"
                    : "Blurry image detected — please keep the passport flat and steady.",
                _ => languageCode == "UR"
                    ? "پاسپورٹ کا بارکوڈ (MRZ) واضح طور پر پڑھا نہیں جا سکا۔"
                    : "MRZ barcode could not be read clearly — check alignment and remove any cover."
            };

            return new KioskScanResult(false, reason);
        }
    }

    /// <summary>
    /// Interaction logic for ScanPassportView.xaml (Screen 2: Passport Scanning).
    /// </summary>
    public partial class ScanPassportView : UserControl, ICameraFrameConsumer
    {
        private readonly IPassportScannerService _scannerService;
        private readonly CancellationTokenSource _cts = new();
        private string _languageCode = "EN";
        private bool _isScanning;

        public event EventHandler? BackRequested;
        public event EventHandler? ScanCompleted;
        public event EventHandler<string>? ScanFailed;

        public ScanPassportView() : this("EN", null)
        {
        }

        public ScanPassportView(string languageCode, IPassportScannerService? scannerService = null)
        {
            InitializeComponent();

            _scannerService = scannerService ?? new MockPassportScannerService();

            Unloaded += ScanPassportView_Unloaded;
            ApplyLanguage(languageCode);
        }

        public void SetCameraFrame(ImageSource frame)
        {
            LiveCameraImage.Source = frame;
            if (CameraHost.Visibility != Visibility.Visible)
            {
                CameraHost.Visibility = Visibility.Visible;
            }
        }

        public void ApplyLanguage(string languageCode)
        {
            _languageCode = languageCode;

            if (languageCode == "UR")
            {
                MainContentGrid.FlowDirection = FlowDirection.RightToLeft;
                TxtStep1Label.Text = "پاسپورٹ اسکین";
                TxtStep2Label.Text = "سفری تفصیلات";
                TxtStep3Label.Text = "چہرے کی تصدیق";
                TxtStepBadge.Text = "مرحلہ 1 از 3  •  دستاویز کی تصدیق";
                TxtHeading.Text = "اپنا پاسپورٹ اسکین کریں";
                TxtInstructions.Text = "اپنے پاسپورٹ کا تصویری صفحہ کھولیں اور اسے کیمرے کے سامنے سیدھا اور ساکت رکھیں۔";
                TxtCheck1.Text = "تصویر اور بارکوڈ (MRZ) والا مرکزی صفحہ کھولیں";
                TxtCheck2.Text = "پورا تصویری صفحہ سبز فریم کے اندر رکھیں";
                TxtCheck3.Text = "اسکینر کی لائٹ مکمل ہونے تک پاسپورٹ کو ساکت رکھیں";
                TxtHelpTitle.Text = "اسکینر کی مدد اور ہدایات";
                TxtHelpBody.Text = "اسکین کرنے سے پہلے پاسپورٹ کا کور یا پلاسٹک کا غلاف ہٹا دیں۔ یقینی بنائیں کہ صفحہ بالکل سیدھا اور صاف ہے۔";
                TxtBackButton.Text = "واپس";
                TxtUploadButton.Text = "پاسپورٹ کی تصویر اپ لوڈ کریں";
                TxtScanButton.Text = _isScanning ? "اسکین ہو رہا ہے..." : "پاسپورٹ اسکین کریں";
                TxtScannerStatus.Text = _isScanning
                    ? "بائیو ڈیٹا صفحہ اسکین ہو رہا ہے..."
                    : "کیمرہ تیار ہے — پاسپورٹ دکھائیں";
            }
            else
            {
                MainContentGrid.FlowDirection = FlowDirection.LeftToRight;
                TxtStep1Label.Text = "Scan Passport";
                TxtStep2Label.Text = "Travel Details";
                TxtStep3Label.Text = "Face Verification";
                TxtStepBadge.Text = "STEP 1 OF 3  •  DOCUMENT CAPTURE";
                TxtHeading.Text = "Scan Your Passport";
                TxtInstructions.Text = "Open your passport to the photo bio-data page and hold it flat and steady in front of the camera, inside the green frame.";
                TxtCheck1.Text = "Open to the main page showing your photo and MRZ barcode";
                TxtCheck2.Text = "Keep the whole photo page inside the green frame";
                TxtCheck3.Text = "Hold steady until the scanner indicator confirms capture";
                TxtHelpTitle.Text = "Scanner Help & Tips";
                TxtHelpBody.Text = "Please remove any leather cover or plastic sleeve from your passport before scanning. Ensure the page is flat and clean. If the scan fails, adjust position and retry.";
                TxtBackButton.Text = "Back";
                TxtUploadButton.Text = "Upload passport image";
                TxtScanButton.Text = _isScanning ? "Scanning..." : "Scan Passport";
                TxtScannerStatus.Text = _isScanning
                    ? "READING BIO-DATA PAGE & MRZ..."
                    : "CAMERA READY — SHOW YOUR PASSPORT";
            }
        }

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            _cts.Cancel();
            StopScanAnimation();
            _isScanning = false;
            BackRequested?.Invoke(this, EventArgs.Empty);
        }

        private async void BtnScanPassport_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning)
            {
                return;
            }

            await StartPassportScanAsync();
        }

        private async void BtnUpload_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning)
            {
                return;
            }

            var dialog = new OpenFileDialog
            {
                Title = "Select passport image",
                Filter = "Images (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp"
            };

            if (dialog.ShowDialog() != true)
            {
                return;
            }

            await StartPassportScanAsync(dialog.FileName);
        }

        /// <summary>
        /// Allows immediate demo testing of the ScanErrorView flow via F7 in MainWindow.
        /// </summary>
        public void TriggerSimulatedScanError()
        {
            if (_isScanning)
            {
                return;
            }

            string reason = _languageCode == "UR"
                ? "تصویر دھندلی ہے یا روشنی کی چمک پائی گئی ہے۔"
                : "Blurry image or glare detected on the passport bio-data page.";

            ScanFailed?.Invoke(this, reason);
        }

        private async Task StartPassportScanAsync(string? filePath = null)
        {
            _isScanning = true;
            BtnScanPassport.IsEnabled = false;
            BtnUpload.IsEnabled = false;
            BtnBack.IsEnabled = false;

            ScannerStatusDot.Fill = new SolidColorBrush(Color.FromRgb(245, 158, 11));
            TxtScanButton.Text = _languageCode == "UR" ? "اسکین ہو رہا ہے..." : "Scanning...";
            TxtScannerStatus.Text = _languageCode == "UR"
                ? "بائیو ڈیٹا صفحہ اسکین ہو رہا ہے..."
                : "READING BIO-DATA PAGE & MRZ...";

            StartScanAnimation();

            try
            {
                KioskScanResult result = filePath == null
                    ? await _scannerService.ScanPassportAsync(_languageCode, _cts.Token)
                    : await _scannerService.ScanFromFileAsync(filePath, _languageCode, _cts.Token);

                StopScanAnimation();
                _isScanning = false;
                BtnScanPassport.IsEnabled = true;
                BtnUpload.IsEnabled = true;
                BtnBack.IsEnabled = true;

                if (result.IsSuccess)
                {
                    ScannerStatusDot.Fill = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                    TxtScanButton.Text = _languageCode == "UR" ? "پاسپورٹ اسکین کریں" : "Scan Passport";
                    TxtScannerStatus.Text = _languageCode == "UR"
                        ? "پاسپورٹ کامیابی سے اسکین ہو گیا"
                        : "PASSPORT CAPTURED SUCCESSFULLY";

                    ScanCompleted?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    ScannerStatusDot.Fill = new SolidColorBrush(Color.FromRgb(220, 38, 38));
                    TxtScanButton.Text = _languageCode == "UR" ? "پاسپورٹ اسکین کریں" : "Scan Passport";
                    TxtScannerStatus.Text = _languageCode == "UR"
                        ? "پاسپورٹ اسکین ناکام رہا"
                        : "UNABLE TO READ PASSPORT";

                    ScanFailed?.Invoke(this, result.FailureReason ?? "Unable to read passport.");
                }
            }
            catch (OperationCanceledException)
            {
                StopScanAnimation();
                _isScanning = false;
            }
        }

        private void StartScanAnimation()
        {
            var scanAnimation = new DoubleAnimation
            {
                From = 78,
                To = 372,
                Duration = TimeSpan.FromMilliseconds(650),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };

            ScanBeam.BeginAnimation(Canvas.TopProperty, scanAnimation);
        }

        private void StopScanAnimation()
        {
            ScanBeam.BeginAnimation(Canvas.TopProperty, null);
            Canvas.SetTop(ScanBeam, 194);
        }

        private void ScanPassportView_Unloaded(object sender, RoutedEventArgs e)
        {
            _cts.Cancel();
            _cts.Dispose();
            StopScanAnimation();
        }
    }
}