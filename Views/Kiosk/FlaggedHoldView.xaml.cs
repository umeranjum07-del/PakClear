using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PakClear.Views.Kiosk
{
    public enum OfficerDecision
    {
        Pending,
        Approved,
        Rejected
    }

    /// <summary>
    /// Abstraction connecting the kiosk hold screen to the officer decision workflow.
    /// Neither approves nor rejects automatically until an officer decision is submitted.
    /// </summary>
    public interface IOfficerDecisionService
    {
        event EventHandler<OfficerDecision>? DecisionReceived;
        OfficerDecision CurrentDecision { get; }
        void ResetPending();
        void SubmitDecision(OfficerDecision decision);
    }

    /// <summary>
    /// Default officer decision service that remains Pending until an officer approves or rejects.
    /// </summary>
    public sealed class OfficerDecisionService : IOfficerDecisionService
    {
        public event EventHandler<OfficerDecision>? DecisionReceived;
        public OfficerDecision CurrentDecision { get; private set; } = OfficerDecision.Pending;

        public void ResetPending()
        {
            CurrentDecision = OfficerDecision.Pending;
        }

        public void SubmitDecision(OfficerDecision decision)
        {
            CurrentDecision = decision;
            DecisionReceived?.Invoke(this, decision);
        }
    }

    /// <summary>
    /// Interaction logic for FlaggedHoldView.xaml (Screen 7: Flagged Hold / Officer Assistance Required).
    /// </summary>
    public partial class FlaggedHoldView : UserControl
    {
        private readonly IGateSyncService _gateSyncService;
        private readonly IOfficerDecisionService _officerDecisionService;
        private readonly CancellationTokenSource _cts = new();
        private string _languageCode = "EN";
        private bool _isRejectedState;

        /// <summary>
        /// Raised when the officer approves clearance so MainWindow follows the approved Cleared flow.
        /// </summary>
        public event EventHandler? OfficerApproved;

        /// <summary>
        /// Raised when the officer rejects clearance so the kiosk remains in the rejected/hold state.
        /// </summary>
        public event EventHandler? OfficerRejected;

        public FlaggedHoldView() : this("EN", null, null)
        {
        }

        public FlaggedHoldView(
            string languageCode,
            IGateSyncService? gateSyncService = null,
            IOfficerDecisionService? officerDecisionService = null)
        {
            InitializeComponent();

            _gateSyncService = gateSyncService ?? new LocalGateSyncService();
            _officerDecisionService = officerDecisionService ?? new OfficerDecisionService();

            Loaded += FlaggedHoldView_Loaded;
            Unloaded += FlaggedHoldView_Unloaded;

            ApplyLanguage(languageCode);
        }

        public void ApplyLanguage(string languageCode)
        {
            _languageCode = languageCode;

            if (_isRejectedState)
            {
                ApplyRejectedVisuals();
                return;
            }

            if (languageCode == "UR")
            {
                MainContentGrid.FlowDirection = FlowDirection.RightToLeft;
                TxtStep1Label.Text = "پاسپورٹ اسکین";
                TxtStep2Label.Text = "سفری تفصیلات";
                TxtStep3Label.Text = "آفیسر کی معاونت";
                TxtStatusPill.Text = "اضافی رہنمائی درکار";
                TxtHeading.Text = "براہ کرم آفیسر کا انتظار کریں";
                TxtMessage.Text = "آپ کی تصدیق کے لیے اضافی رہنمائی درکار ہے۔ ایک آفیسر جلد آپ کی مدد کرے گا۔";
                TxtWaitingStatus.Text = "آفیسر کے فیصلے کا انتظار جاری ہے...";
                TxtGuidanceTitle.Text = "آگے کیا کرنا ہے";
                TxtGuidanceBody.Text = "براہ کرم اپنا پاسپورٹ تیار رکھتے ہوئے اسی کیوسک کے پاس تشریف رکھیں۔ امیگریشن آفیسر کو اطلاع دے دی گئی ہے اور وہ جلد پہنچیں گے۔";
                TxtGateBanner.Text = "ای-گیٹ ہولڈ  •  آفیسر کا جائزہ";
                TxtGateLedStatus.Text = "GATE LOCKED";
                TxtGateStatusBadge.Text = "گیٹ کی حیثیت: بند (ہولڈ)";
                TxtGateNote.Text = "براہ کرم گیٹ کے دروازوں کو زبردستی کھولنے کی کوشش نہ کریں۔";
            }
            else
            {
                MainContentGrid.FlowDirection = FlowDirection.LeftToRight;
                TxtStep1Label.Text = "Scan Passport";
                TxtStep2Label.Text = "Travel Details";
                TxtStep3Label.Text = "Officer Assistance";
                TxtStatusPill.Text = "ASSISTANCE REQUIRED";
                TxtHeading.Text = "Please Wait for an Officer";
                TxtMessage.Text = "Your verification requires additional assistance. An officer will assist you shortly.";
                TxtWaitingStatus.Text = "Waiting for officer decision...";
                TxtGuidanceTitle.Text = "What to do next";
                TxtGuidanceBody.Text = "Please remain near this kiosk with your passport ready. An immigration officer has been notified and will assist you shortly.";
                TxtGateBanner.Text = "E-GATE ON HOLD  •  OFFICER REVIEW";
                TxtGateLedStatus.Text = "GATE LOCKED";
                TxtGateStatusBadge.Text = "GATE STATUS: CLOSED (HOLD)";
                TxtGateNote.Text = "Do not push through the gate doors.";
            }
        }

        private async void FlaggedHoldView_Loaded(object sender, RoutedEventArgs e)
        {
            _officerDecisionService.ResetPending();
            _officerDecisionService.DecisionReceived += OfficerDecisionService_DecisionReceived;

            try
            {
                // Keep gate explicitly closed via LocalGateSyncService while awaiting officer review
                await _gateSyncService.UpdateGateStatusAsync(GateState.Closed, _cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            StartWaitingAnimation();
        }

        private void OfficerDecisionService_DecisionReceived(object? sender, OfficerDecision decision)
        {
            Dispatcher.InvokeAsync(() => ApplyOfficerDecision(decision));
        }

        public async void ApplyOfficerDecision(OfficerDecision decision)
        {
            if (decision == OfficerDecision.Approved)
            {
                StopWaitingAnimation();
                OfficerApproved?.Invoke(this, EventArgs.Empty);
            }
            else if (decision == OfficerDecision.Rejected)
            {
                _isRejectedState = true;
                StopWaitingAnimation();

                try
                {
                    await _gateSyncService.UpdateGateStatusAsync(GateState.Closed);
                }
                catch
                {
                    // Safe guard
                }

                ApplyRejectedVisuals();
                OfficerRejected?.Invoke(this, EventArgs.Empty);
            }
        }

        private void ApplyRejectedVisuals()
        {
            WaitingPanel.Visibility = Visibility.Collapsed;
            WaitingCard.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));   // #FEF2F2
            WaitingCard.BorderBrush = new SolidColorBrush(Color.FromRgb(252, 165, 165));  // #FCA5A5
            TxtWaitingStatus.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28)); // #B91C1C

            StatusPillBorder.Background = new SolidColorBrush(Color.FromRgb(254, 226, 226));
            StatusPillBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(248, 113, 113));
            TxtStatusPill.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));

            if (_languageCode == "UR")
            {
                MainContentGrid.FlowDirection = FlowDirection.RightToLeft;
                TxtStatusPill.Text = "آفیسر کی ہدایت درکار";
                TxtHeading.Text = "براہ کرم آفیسر کے ساتھ تشریف لے جائیں";
                TxtMessage.Text = "اس کیوسک سے کلیئرنس مکمل نہیں ہو سکی۔ براہ کرم امیگریشن آفیسر کی ہدایات پر عمل کریں۔";
                TxtWaitingStatus.Text = "گیٹ بند رہے گا۔ براہ کرم امیگریشن کاؤنٹر پر جائیں۔";
                TxtGateStatusBadge.Text = "گیٹ کی حیثیت: بند (منظوری نہیں ملی)";
            }
            else
            {
                MainContentGrid.FlowDirection = FlowDirection.LeftToRight;
                TxtStatusPill.Text = "OFFICER ASSISTANCE";
                TxtHeading.Text = "Please Follow Officer Instructions";
                TxtMessage.Text = "Clearance could not be completed at this automated gate. Please step forward with the immigration officer for assistance.";
                TxtWaitingStatus.Text = "Gate remains closed. Please proceed to the immigration counter.";
                TxtGateStatusBadge.Text = "GATE STATUS: CLOSED (HOLD ACTIVE)";
            }
        }

        private void StartWaitingAnimation()
        {
            var anim1 = new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(550))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };
            var anim2 = new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(550))
            {
                BeginTime = TimeSpan.FromMilliseconds(180),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };
            var anim3 = new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(550))
            {
                BeginTime = TimeSpan.FromMilliseconds(360),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };

            Dot1.BeginAnimation(OpacityProperty, anim1);
            Dot2.BeginAnimation(OpacityProperty, anim2);
            Dot3.BeginAnimation(OpacityProperty, anim3);
        }

        private void StopWaitingAnimation()
        {
            Dot1.BeginAnimation(OpacityProperty, null);
            Dot2.BeginAnimation(OpacityProperty, null);
            Dot3.BeginAnimation(OpacityProperty, null);
        }

        private void FlaggedHoldView_Unloaded(object sender, RoutedEventArgs e)
        {
            _officerDecisionService.DecisionReceived -= OfficerDecisionService_DecisionReceived;
            _cts.Cancel();
            _cts.Dispose();
            StopWaitingAnimation();
        }
    }
}