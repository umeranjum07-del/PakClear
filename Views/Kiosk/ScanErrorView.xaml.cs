using System;
using System.Windows;
using System.Windows.Controls;

namespace PakClear.Views.Kiosk
{
    /// <summary>
    /// Interaction logic for ScanErrorView.xaml (Screen 8: Scan Error / Retry).
    /// Enforces a maximum of 3 scan attempts before asking the passenger to seek officer assistance.
    /// </summary>
    public partial class ScanErrorView : UserControl
    {
        public const int MaxScanAttempts = 3;

        private string _languageCode = "EN";
        private string _errorReason = string.Empty;
        private int _attemptNumber = 1;

        /// <summary>
        /// Raised when the passenger taps Retry Scan (available for attempts 1 and 2).
        /// </summary>
        public event EventHandler? RetryRequested;

        public ScanErrorView() : this("EN", null, 1)
        {
        }

        public ScanErrorView(string languageCode, string? errorReason, int attemptNumber)
        {
            InitializeComponent();

            _errorReason = string.IsNullOrWhiteSpace(errorReason) ? string.Empty : errorReason.Trim();
            _attemptNumber = Math.Clamp(attemptNumber, 1, MaxScanAttempts);

            ApplyLanguage(languageCode);
            UpdateAttemptState();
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
                TxtAttemptBadge.Text = $"کوشش {_attemptNumber} از {MaxScanAttempts}";
                TxtHeading.Text = "پاسپورٹ اسکین نہیں ہو سکا";
                TxtMessage.Text = "آپ کا پاسپورٹ درست طریقے سے اسکین نہیں ہو سکا۔ براہ کرم پاسپورٹ رکھنے کا طریقہ چیک کریں اور دوبارہ کوشش کریں۔";
                TxtReasonLabel.Text = "مسئلے کی وجہ";
                TxtErrorReason.Text = string.IsNullOrEmpty(_errorReason)
                    ? "تصویری صفحہ دھندلا ہے یا روشنی کی چمک موجود ہے۔"
                    : _errorReason;
                TxtTipsTitle.Text = "دوبارہ کوشش سے پہلے:";
                TxtTip1.Text = "• پاسپورٹ کا کور یا پلاسٹک کا غلاف ہٹا دیں";
                TxtTip2.Text = "• تصویری صفحہ شیشے پر بالکل سیدھا اور ہموار رکھیں";
                TxtTip3.Text = "• اسکین مکمل ہونے تک پاسپورٹ کو ہلائیں نہیں";
                TxtOfficerTitle.Text = "براہ کرم آفیسر سے مدد حاصل کریں";
                TxtOfficerMessage.Text = $"زیادہ سے زیادہ {MaxScanAttempts} کوششیں مکمل ہو چکی ہیں۔ براہ کرم دستی مدد کے لیے قریبی امیگریشن آفیسر سے رابطہ کریں۔";
                TxtRetryButton.Text = "دوبارہ اسکین کریں";
                TxtScannerBanner.Text = "آپٹیکل اسکینر  •  دوبارہ اسکین درکار";
                TxtScannerBadge.Text = "اسکین معیار مکمل نہ ہو سکا";
                TxtScannerHint.Text = "پاسپورٹ کا صفحہ شیشے پر سیدھا رکھیں";
            }
            else
            {
                MainContentGrid.FlowDirection = FlowDirection.LeftToRight;
                TxtStep1Label.Text = "Scan Passport";
                TxtStep2Label.Text = "Travel Details";
                TxtStep3Label.Text = "Face Verification";
                TxtAttemptBadge.Text = $"SCAN ATTEMPT {_attemptNumber} OF {MaxScanAttempts}";
                TxtHeading.Text = "Unable to Scan Passport";
                TxtMessage.Text = "Your passport could not be scanned properly. Please check the page placement and try again.";
                TxtReasonLabel.Text = "Detected Issue";
                TxtErrorReason.Text = string.IsNullOrEmpty(_errorReason)
                    ? "Blurry image or glare detected on the passport bio-data page."
                    : _errorReason;
                TxtTipsTitle.Text = "Before you retry:";
                TxtTip1.Text = "• Remove any passport cover or plastic sleeve";
                TxtTip2.Text = "• Press the photo bio-data page flat against the glass";
                TxtTip3.Text = "• Keep the passport steady until the scan finishes";
                TxtOfficerTitle.Text = "Please Seek Officer Assistance";
                TxtOfficerMessage.Text = $"Maximum scan attempts ({MaxScanAttempts} of {MaxScanAttempts}) reached. Please ask a nearby immigration officer for assistance.";
                TxtRetryButton.Text = "Retry Scan";
                TxtScannerBanner.Text = "OPTICAL READER  •  RESCAN REQUIRED";
                TxtScannerBadge.Text = "IMAGE QUALITY CHECK FAILED";
                TxtScannerHint.Text = "Flatten passport page on reader glass";
            }
        }

        private void UpdateAttemptState()
        {
            bool maxAttemptsReached = _attemptNumber >= MaxScanAttempts;

            if (maxAttemptsReached)
            {
                RetryTipsCard.Visibility = Visibility.Collapsed;
                BtnRetryScan.Visibility = Visibility.Collapsed;
                OfficerAssistanceCard.Visibility = Visibility.Visible;
            }
            else
            {
                RetryTipsCard.Visibility = Visibility.Visible;
                BtnRetryScan.Visibility = Visibility.Visible;
                OfficerAssistanceCard.Visibility = Visibility.Collapsed;
            }
        }

        private void BtnRetryScan_Click(object sender, RoutedEventArgs e)
        {
            if (_attemptNumber >= MaxScanAttempts)
            {
                return;
            }

            RetryRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}