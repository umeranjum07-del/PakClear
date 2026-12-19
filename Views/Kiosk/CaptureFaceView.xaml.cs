using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace PakClear.Views.Kiosk
{
    /// <summary>
    /// Interaction logic for CaptureFaceView.xaml (Screen 4: Face Verification / Capture Face).
    /// Uses a mock camera preview placeholder and mock blink indicator until camera services are connected.
    /// </summary>
    public partial class CaptureFaceView : UserControl, ICameraFrameConsumer
    {
        private readonly DispatcherTimer _mockBlinkTimer;
        private string _languageCode = "EN";
        private bool _blinkDetected;

        /// <summary>
        /// Raised when the passenger taps Back to return to TravelDetailsView.
        /// </summary>
        public event EventHandler? BackRequested;

        /// <summary>
        /// Raised when the passenger taps Continue to proceed to the Verifying screen.
        /// </summary>
        public event EventHandler? ContinueRequested;

        public CaptureFaceView() : this("EN")
        {
        }

        public CaptureFaceView(string languageCode)
        {
            InitializeComponent();

            // Mock timer simulates detecting a blink after 2.5 seconds for demo convenience
            _mockBlinkTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(2500)
            };
            _mockBlinkTimer.Tick += MockBlinkTimer_Tick;

            Unloaded += CaptureFaceView_Unloaded;

            ApplyLanguage(languageCode);
            SetBlinkState(false);
            _mockBlinkTimer.Start();
        }

        public void SetCameraFrame(ImageSource frame)
        {
            LiveCameraImage.Source = frame;
            if (LiveCameraImage.Visibility != Visibility.Visible)
            {
                LiveCameraImage.Visibility = Visibility.Visible;
            }
        }

        public void SetBusy(bool isBusy)
        {
            BtnContinue.IsEnabled = !isBusy;
        }

        public void ShowMessage(string message)
        {
            TxtCameraPlaceholderNote.Text = message;
            TxtCameraPlaceholderNote.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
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
                TxtStepBadge.Text = "مرحلہ 3 از 3  •  بائیومیٹرک تصدیق";
                TxtHeading.Text = "چہرے کی تصدیق";
                TxtLookInstruction.Text = "براہ کرم براہِ راست کیمرے کی طرف دیکھیں";
                TxtBlinkStatusLabel.Text = "پلک جھپکنے کی حیثیت (فرضی جانچ)";
                TxtSimulateBlink.Text = _blinkDetected ? "دوبارہ ٹیسٹ کریں" : "پلک ٹیسٹ (فرضی)";
                TxtTipsTitle.Text = "چہرہ درست رکھنے کی ہدایات";
                TxtTip1.Text = "• چشمہ، ٹوپی یا ماسک اتار دیں";
                TxtTip2.Text = "• اپنا چہرہ دائیں جانب بیضوی دائرے کے اندر رکھیں";
                TxtTip3.Text = "• سر سیدھا رکھیں اور اشارہ ملنے پر پلک جھپکیں";
                TxtBackButton.Text = "واپس";
                TxtContinueButton.Text = "جاری رکھیں";
                TxtCameraBadge.Text = "لائیو کیمرہ";
                TxtBlinkPrompt.Text = "براہ کرم پلک جھپکیں";
                TxtCameraPlaceholderNote.Text = "کیمرے کی طرف سیدھا دیکھیں اور چہرہ بیضوی دائرے میں رکھیں";
            }
            else
            {
                MainContentGrid.FlowDirection = FlowDirection.LeftToRight;
                TxtStep1Label.Text = "Scan Passport";
                TxtStep2Label.Text = "Travel Details";
                TxtStep3Label.Text = "Face Verification";
                TxtStepBadge.Text = "STEP 3 OF 3  •  BIOMETRIC LIVENESS CHECK";
                TxtHeading.Text = "Face Verification";
                TxtLookInstruction.Text = "Please look directly at the camera";
                TxtBlinkStatusLabel.Text = "Blink Indicator (Mock Liveness)";
                TxtSimulateBlink.Text = _blinkDetected ? "Reset Mock" : "Simulate Blink";
                TxtTipsTitle.Text = "Face Positioning Guide & Tips";
                TxtTip1.Text = "• Remove sunglasses, hats, or face masks";
                TxtTip2.Text = "• Center your face inside the oval guide on the right";
                TxtTip3.Text = "• Keep your head straight and blink naturally when prompted";
                TxtBackButton.Text = "Back";
                TxtContinueButton.Text = "Continue";
                TxtCameraBadge.Text = "LIVE CAMERA";
                TxtBlinkPrompt.Text = "Please blink";
                TxtCameraPlaceholderNote.Text = "Look straight at the camera and keep your face inside the oval";
            }

            UpdateBlinkStatusText();
        }

        private void MockBlinkTimer_Tick(object? sender, EventArgs e)
        {
            _mockBlinkTimer.Stop();
            SetBlinkState(true);
        }

        private void SetBlinkState(bool detected)
        {
            _blinkDetected = detected;

            if (detected)
            {
                BlinkStatusCard.Background = new SolidColorBrush(Color.FromRgb(236, 253, 245));   // #ECFDF5
                BlinkStatusCard.BorderBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));   // #10B981
                BlinkStatusDot.Fill = new SolidColorBrush(Color.FromRgb(16, 185, 129));           // #10B981
                TxtBlinkStatusValue.Foreground = new SolidColorBrush(Color.FromRgb(6, 95, 70));   // #065F46
                OvalGuide.Stroke = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                OvalGuide.StrokeDashArray = null;
            }
            else
            {
                BlinkStatusCard.Background = new SolidColorBrush(Color.FromRgb(255, 251, 235));   // #FFFBEB
                BlinkStatusCard.BorderBrush = new SolidColorBrush(Color.FromRgb(252, 211, 77));   // #FCD34D
                BlinkStatusDot.Fill = new SolidColorBrush(Color.FromRgb(245, 158, 11));           // #F59E0B
                TxtBlinkStatusValue.Foreground = new SolidColorBrush(Color.FromRgb(180, 83, 9));  // #B45309
                OvalGuide.Stroke = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                OvalGuide.StrokeDashArray = new DoubleCollection { 8, 6 };
            }

            if (_languageCode == "UR")
            {
                TxtSimulateBlink.Text = detected ? "دوبارہ ٹیسٹ کریں" : "پلک ٹیسٹ (فرضی)";
            }
            else
            {
                TxtSimulateBlink.Text = detected ? "Reset Mock" : "Simulate Blink";
            }

            UpdateBlinkStatusText();
        }

        private void UpdateBlinkStatusText()
        {
            if (_languageCode == "UR")
            {
                TxtBlinkStatusValue.Text = _blinkDetected ? "تصدیق شدہ (Detected)" : "زیر التواء (Pending)";
            }
            else
            {
                TxtBlinkStatusValue.Text = _blinkDetected ? "Detected" : "Pending";
            }
        }

        private void BtnSimulateBlink_Click(object sender, RoutedEventArgs e)
        {
            _mockBlinkTimer.Stop();
            SetBlinkState(!_blinkDetected);
        }

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            _mockBlinkTimer.Stop();
            BackRequested?.Invoke(this, EventArgs.Empty);
        }

        private void BtnContinue_Click(object sender, RoutedEventArgs e)
        {
            _mockBlinkTimer.Stop();
            ContinueRequested?.Invoke(this, EventArgs.Empty);
        }

        private void CaptureFaceView_Unloaded(object sender, RoutedEventArgs e)
        {
            _mockBlinkTimer.Stop();
        }
    }
}