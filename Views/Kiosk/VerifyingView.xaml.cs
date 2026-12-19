using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PakClear.Views.Kiosk
{
    public enum ScreeningOutcome
    {
        AUTO_CLEARED,
        FLAGGED_HOLD
    }

    public sealed record VerificationStepProgress(int StepIndex, int PercentComplete);

    /// <summary>
    /// Abstraction for the PakClear backend screening engine.
    /// Replace MockScreeningService with your real API/biometric service later.
    /// </summary>
    public interface IScreeningService
    {
        Task<ScreeningOutcome> VerifyPassengerAsync(
            IProgress<VerificationStepProgress> progress,
            CancellationToken cancellationToken);
    }

    /// <summary>
    /// Clearly identified mock screening service for UI testing only.
    /// Does not perform real passport, facial, or security verification,
    /// and alternates AUTO_CLEARED / FLAGGED_HOLD rather than hardcoding PASSED.
    /// </summary>
    public sealed class MockScreeningService : IScreeningService
    {
        private static int _mockRunCounter;

        public async Task<ScreeningOutcome> VerifyPassengerAsync(
            IProgress<VerificationStepProgress> progress,
            CancellationToken cancellationToken)
        {
            progress.Report(new VerificationStepProgress(1, 25));
            await Task.Delay(950, cancellationToken);

            progress.Report(new VerificationStepProgress(2, 50));
            await Task.Delay(950, cancellationToken);

            progress.Report(new VerificationStepProgress(3, 75));
            await Task.Delay(950, cancellationToken);

            progress.Report(new VerificationStepProgress(4, 100));
            await Task.Delay(950, cancellationToken);

            int runNumber = Interlocked.Increment(ref _mockRunCounter);
            return runNumber % 2 == 1 ? ScreeningOutcome.AUTO_CLEARED : ScreeningOutcome.FLAGGED_HOLD;
        }
    }

    /// <summary>
    /// Interaction logic for VerifyingView.xaml (Screen 5: Verification in Progress).
    /// </summary>
    public partial class VerifyingView : UserControl
    {
        private readonly IScreeningService _screeningService;
        private readonly CancellationTokenSource _cts = new();
        private string _languageCode = "EN";
        private bool _hasStarted;

        /// <summary>
        /// Raised only when the screening engine returns AUTO_CLEARED.
        /// </summary>
        public event EventHandler? ScreeningCleared;

        /// <summary>
        /// Raised when the screening engine returns FLAGGED_HOLD.
        /// </summary>
        public event EventHandler? ScreeningFlaggedHold;

        public VerifyingView() : this("EN", null)
        {
        }

        public VerifyingView(string languageCode, IScreeningService? screeningService = null)
        {
            InitializeComponent();

            _screeningService = screeningService ?? new MockScreeningService();

            Loaded += VerifyingView_Loaded;
            Unloaded += VerifyingView_Unloaded;

            ApplyLanguage(languageCode);
        }

        public void ApplyLanguage(string languageCode)
        {
            _languageCode = languageCode;

            if (languageCode == "UR")
            {
                MainContentGrid.FlowDirection = FlowDirection.RightToLeft;
                TxtStep1Label.Text = "پاسپورٹ اسکین";
                TxtStep2Label.Text = "سفری تفصیلات";
                TxtStep3Label.Text = "تصدیق";
                TxtBadge.Text = "خودکار کلیئرنس کی جانچ";
                TxtHeading.Text = "آپ کی معلومات کی تصدیق ہو رہی ہے";
                TxtPleaseWait.Text = "براہ کرم انتظار کریں۔ کیوسک سے نہ جائیں۔";
                TxtChecklistTitle.Text = "تصدیق کے مراحل";
                Step1Text.Text = "پاسپورٹ کی معلومات کی جانچ";
                Step2Text.Text = "چہرے کی تصدیق";
                Step3Text.Text = "سفری تفصیلات کی جانچ";
                Step4Text.Text = "سیکیورٹی اسکریننگ کی تکمیل";
                TxtWaitCaption.Text = "آپ کا کلیئرنس نتیجہ چند لمحوں میں خود بخود اسکرین پر آ جائے گا۔";
                TxtActiveStatus.Text = "پاسپورٹ کی معلومات کی جانچ ہو رہی ہے...";
            }
            else
            {
                MainContentGrid.FlowDirection = FlowDirection.LeftToRight;
                TxtStep1Label.Text = "Scan Passport";
                TxtStep2Label.Text = "Travel Details";
                TxtStep3Label.Text = "Verification";
                TxtBadge.Text = "AUTOMATED CLEARANCE CHECK";
                TxtHeading.Text = "Verifying Your Information";
                TxtPleaseWait.Text = "Please wait. Do not leave the kiosk.";
                TxtChecklistTitle.Text = "VERIFICATION STEPS";
                Step1Text.Text = "Checking passport information";
                Step2Text.Text = "Verifying face";
                Step3Text.Text = "Checking travel details";
                Step4Text.Text = "Completing security screening";
                TxtWaitCaption.Text = "Your clearance result will appear automatically in a few moments.";
                TxtActiveStatus.Text = "Checking passport information...";
            }
        }

        private async void VerifyingView_Loaded(object sender, RoutedEventArgs e)
        {
            if (_hasStarted)
            {
                return;
            }

            _hasStarted = true;
            StartSpinnerAnimation();
            await RunVerificationAsync();
        }

        private async Task RunVerificationAsync()
        {
            var progress = new Progress<VerificationStepProgress>(update =>
            {
                UpdateStepVisuals(update.StepIndex, update.PercentComplete);
            });

            try
            {
                ScreeningOutcome outcome = await _screeningService.VerifyPassengerAsync(progress, _cts.Token);

                MarkAllStepsCompleted();
                await Task.Delay(450, _cts.Token);

                StopSpinnerAnimation();

                if (outcome == ScreeningOutcome.AUTO_CLEARED)
                {
                    ScreeningCleared?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    ScreeningFlaggedHold?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (OperationCanceledException)
            {
                StopSpinnerAnimation();
            }
        }

        private void UpdateStepVisuals(int activeStep, int percent)
        {
            TxtPercent.Text = $"{percent}%";

            ApplyRowState(Step1Row, Step1Circle, Step1Num, Step1State, "1", activeStep > 1 ? StepVisualState.Completed : activeStep == 1 ? StepVisualState.Active : StepVisualState.Waiting);
            ApplyRowState(Step2Row, Step2Circle, Step2Num, Step2State, "2", activeStep > 2 ? StepVisualState.Completed : activeStep == 2 ? StepVisualState.Active : StepVisualState.Waiting);
            ApplyRowState(Step3Row, Step3Circle, Step3Num, Step3State, "3", activeStep > 3 ? StepVisualState.Completed : activeStep == 3 ? StepVisualState.Active : StepVisualState.Waiting);
            ApplyRowState(Step4Row, Step4Circle, Step4Num, Step4State, "4", activeStep > 4 ? StepVisualState.Completed : activeStep == 4 ? StepVisualState.Active : StepVisualState.Waiting);

            TxtActiveStatus.Text = activeStep switch
            {
                1 => _languageCode == "UR" ? "پاسپورٹ کی معلومات کی جانچ ہو رہی ہے..." : "Checking passport information...",
                2 => _languageCode == "UR" ? "چہرے کی تصدیق ہو رہی ہے..." : "Verifying face...",
                3 => _languageCode == "UR" ? "سفری تفصیلات کی جانچ ہو رہی ہے..." : "Checking travel details...",
                _ => _languageCode == "UR" ? "سیکیورٹی اسکریننگ مکمل کی جا رہی ہے..." : "Completing security screening..."
            };
        }

        private void MarkAllStepsCompleted()
        {
            TxtPercent.Text = "100%";
            ApplyRowState(Step1Row, Step1Circle, Step1Num, Step1State, "1", StepVisualState.Completed);
            ApplyRowState(Step2Row, Step2Circle, Step2Num, Step2State, "2", StepVisualState.Completed);
            ApplyRowState(Step3Row, Step3Circle, Step3Num, Step3State, "3", StepVisualState.Completed);
            ApplyRowState(Step4Row, Step4Circle, Step4Num, Step4State, "4", StepVisualState.Completed);

            TxtActiveStatus.Text = _languageCode == "UR"
                ? "تصدیق کا عمل مکمل ہو گیا"
                : "Verification checks completed";
        }

        private void ApplyRowState(
            Border rowBorder,
            Border circle,
            TextBlock circleText,
            TextBlock stateText,
            string stepNumber,
            StepVisualState state)
        {
            switch (state)
            {
                case StepVisualState.Active:
                    rowBorder.Background = new SolidColorBrush(Color.FromRgb(236, 253, 245));
                    rowBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(5, 150, 105));
                    circle.Background = new SolidColorBrush(Color.FromRgb(5, 150, 105));
                    circleText.Text = stepNumber;
                    circleText.Foreground = Brushes.White;
                    stateText.Text = _languageCode == "UR" ? "جاری ہے" : "In Progress";
                    stateText.Foreground = new SolidColorBrush(Color.FromRgb(5, 150, 105));
                    break;

                case StepVisualState.Completed:
                    rowBorder.Background = Brushes.White;
                    rowBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(167, 243, 208));
                    circle.Background = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                    circleText.Text = "✓";
                    circleText.Foreground = Brushes.White;
                    stateText.Text = _languageCode == "UR" ? "مکمل" : "Done";
                    stateText.Foreground = new SolidColorBrush(Color.FromRgb(4, 120, 87));
                    break;

                default:
                    rowBorder.Background = Brushes.White;
                    rowBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240));
                    circle.Background = new SolidColorBrush(Color.FromRgb(226, 232, 240));
                    circleText.Text = stepNumber;
                    circleText.Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105));
                    stateText.Text = _languageCode == "UR" ? "انتظار" : "Waiting";
                    stateText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
                    break;
            }
        }

        private void StartSpinnerAnimation()
        {
            var rotateAnimation = new DoubleAnimation
            {
                From = 0,
                To = 360,
                Duration = TimeSpan.FromMilliseconds(1100),
                RepeatBehavior = RepeatBehavior.Forever
            };

            SpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, rotateAnimation);
        }

        private void StopSpinnerAnimation()
        {
            SpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        }

        private void VerifyingView_Unloaded(object sender, RoutedEventArgs e)
        {
            _cts.Cancel();
            _cts.Dispose();
            StopSpinnerAnimation();
        }

        private enum StepVisualState
        {
            Waiting,
            Active,
            Completed
        }
    }
}