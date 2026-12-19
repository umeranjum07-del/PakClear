using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PakClear.Views.Kiosk
{
    /// <summary>
    /// Interaction logic for CaptureFaceView.xaml (Face Verification step).
    /// The blink indicator is driven by the real liveness detector (see LivenessMode / BlinkDetector):
    /// Continue stays disabled until a genuine blink has been detected in the live camera feed.
    /// </summary>
    public partial class CaptureFaceView : UserControl, ICameraFrameConsumer
    {
        private string _languageCode = "EN";
        private bool _blinkDetected;
        private bool _faceFound;

        /// <summary>Raised when the passenger taps Back to return to TravelDetailsView.</summary>
        public event EventHandler? BackRequested;

        /// <summary>Raised when the passenger taps Continue to proceed to the Verifying screen.</summary>
        public event EventHandler? ContinueRequested;

        public CaptureFaceView() : this("EN")
        {
        }

        public CaptureFaceView(string languageCode)
        {
            InitializeComponent();

            // The old "Simulate Blink" test button is not part of the real flow any more.
            BtnSimulateBlink.Visibility = Visibility.Collapsed;
            BtnContinue.IsEnabled = false;

            ApplyLanguage(languageCode);
            SetBlinkState(false);
            UpdateLivenessPrompt();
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
            BtnContinue.IsEnabled = !isBusy && _blinkDetected;
        }

        public void ShowMessage(string message)
        {
            TxtCameraPlaceholderNote.Text = message;
            TxtCameraPlaceholderNote.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
        }

        /// <summary>Called (on the UI thread) with the latest result of the real blink detector.</summary>
        public void SetLiveness(bool faceFound, bool blinkDetected)
        {
            _faceFound = faceFound;

            if (blinkDetected && !_blinkDetected)
            {
                SetBlinkState(true);
                BtnContinue.IsEnabled = true;
            }

            UpdateLivenessPrompt();
        }

        private string T(string english, string urdu)
        {
            return _languageCode == "UR" ? urdu : english;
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
                TxtBlinkStatusLabel.Text = "زندہ ہونے کی جانچ (پلک جھپکنا)";
                TxtTipsTitle.Text = "چہرہ درست رکھنے کی ہدایات";
                TxtTip1.Text = "• چشمہ، ٹوپی یا ماسک اتار دیں";
                TxtTip2.Text = "• اپنا چہرہ دائیں جانب بیضوی دائرے کے اندر رکھیں";
                TxtTip3.Text = "• سر سیدھا رکھیں اور اشارہ ملنے پر پلک جھپکیں";
                TxtBackButton.Text = "واپس";
                TxtContinueButton.Text = "جاری رکھیں";
                TxtCameraBadge.Text = "لائیو کیمرہ";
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
                TxtBlinkStatusLabel.Text = "Liveness Check (Blink)";
                TxtTipsTitle.Text = "Face Positioning Guide & Tips";
                TxtTip1.Text = "• Remove sunglasses, hats, or face masks";
                TxtTip2.Text = "• Center your face inside the oval guide on the right";
                TxtTip3.Text = "• Keep your head straight and blink naturally when prompted";
                TxtBackButton.Text = "Back";
                TxtContinueButton.Text = "Continue";
                TxtCameraBadge.Text = "LIVE CAMERA";
            }

            UpdateBlinkStatusText();
            UpdateLivenessPrompt();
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

            UpdateBlinkStatusText();
        }

        private void UpdateBlinkStatusText()
        {
            TxtBlinkStatusValue.Text = _blinkDetected
                ? T("Verified", "تصدیق شدہ")
                : T("Waiting for blink", "پلک جھپکنے کا انتظار");
        }

        private void UpdateLivenessPrompt()
        {
            if (_blinkDetected)
            {
                TxtBlinkPrompt.Text = T("Liveness confirmed", "زندہ ہونے کی تصدیق ہو گئی");
                TxtCameraPlaceholderNote.Text = T("Thank you. Press Continue to finish verification.", "شکریہ۔ تصدیق مکمل کرنے کے لیے جاری رکھیں دبائیں۔");
            }
            else if (!_faceFound)
            {
                TxtBlinkPrompt.Text = T("Face not detected", "چہرہ نہیں ملا");
                TxtCameraPlaceholderNote.Text = T("Move closer and keep your face inside the oval", "قریب آئیں اور چہرہ بیضوی دائرے میں رکھیں");
            }
            else
            {
                TxtBlinkPrompt.Text = T("Please blink", "براہ کرم پلک جھپکیں");
                TxtCameraPlaceholderNote.Text = T("Look straight at the camera and blink once, slowly", "کیمرے کی طرف سیدھا دیکھیں اور ایک بار آہستہ پلک جھپکیں");
            }

            TxtCameraPlaceholderNote.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
        }

        // Kept so the existing XAML (Click="BtnSimulateBlink_Click") still compiles; the button is hidden.
        private void BtnSimulateBlink_Click(object sender, RoutedEventArgs e)
        {
        }

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            BackRequested?.Invoke(this, EventArgs.Empty);
        }

        private void BtnContinue_Click(object sender, RoutedEventArgs e)
        {
            ContinueRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
