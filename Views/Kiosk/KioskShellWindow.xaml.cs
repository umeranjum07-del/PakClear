using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PakClear.Services.Camera;
using PakClear.ViewModels;

namespace PakClear.Views.Kiosk
{
    /// <summary>
    /// Passenger kiosk shell: Alsa's welcome screen and screen navigation, driven by the real
    /// KioskViewModel (camera, passport OCR, ECL / biometric screening, officer decisions).
    /// </summary>
    public partial class KioskShellWindow : Window
    {
        private readonly DispatcherTimer _clockTimer;
        private readonly KioskViewModel _vm = new();
        private readonly IPassportScannerService _passportScannerService;
        private readonly IGateSyncService _gateSyncService = new LocalGateSyncService();
        private readonly OfficerDecisionBridge _officerDecisionService;
        private string _currentLanguage = "EN";
        private int _passportScanAttempts;
        private bool _framePending;
        private bool _isFullScreen;
        private LivenessMode? _livenessMode;

        public KioskShellWindow()
        {
            InitializeComponent();
            WindowFit.ToWorkArea(this);

            _passportScannerService = new RealPassportScannerService(_vm);
            _officerDecisionService = new OfficerDecisionBridge(_vm.GateId);

            Focusable = true;

            _clockTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _clockTimer.Tick += ClockTimer_Tick;
            _clockTimer.Start();

            UpdateClock();
            ApplyLanguage("EN");

            Loaded += (_, _) =>
            {
                CameraService.Instance.FrameReady += OnCameraFrame;
                CameraService.Instance.Acquire(new KioskIdleMode());
            };
            Closed += (_, _) =>
            {
                _clockTimer.Stop();
                StopLiveness();
                StopRejectedResetTimer();
                CameraService.Instance.FrameReady -= OnCameraFrame;
                CameraService.Instance.Release();
                _officerDecisionService.Dispose();
            };
        }

        private void OnCameraFrame(System.Windows.Media.Imaging.BitmapSource frame)
        {
            if (_framePending) return;
            _framePending = true;
            Dispatcher.BeginInvoke(() =>
            {
                _framePending = false;
                if (ScreenHost.Content is ICameraFrameConsumer consumer)
                {
                    consumer.SetCameraFrame(frame);
                }
            }, DispatcherPriority.Render);
        }

        private void ClockTimer_Tick(object? sender, EventArgs e)
        {
            UpdateClock();
        }

        private void UpdateClock()
        {
            DateTime now = DateTime.Now;
            TxtClock.Text = now.ToString("hh:mm tt");
            TxtDate.Text = now.ToString("ddd, dd MMM yyyy");
        }

        private void BtnEnglish_Click(object sender, RoutedEventArgs e)
        {
            ApplyLanguage("EN");
        }

        private void BtnUrdu_Click(object sender, RoutedEventArgs e)
        {
            ApplyLanguage("UR");
        }

        private void ApplyLanguage(string langCode)
        {
            _currentLanguage = langCode;

            Brush activeBg = new SolidColorBrush(Color.FromRgb(236, 253, 245));
            Brush activeBorder = new SolidColorBrush(Color.FromRgb(5, 150, 105));
            Brush activeFg = new SolidColorBrush(Color.FromRgb(6, 95, 70));

            Brush inactiveBg = new SolidColorBrush(Color.FromRgb(248, 250, 252));
            Brush inactiveBorder = new SolidColorBrush(Color.FromRgb(203, 213, 225));
            Brush inactiveFg = new SolidColorBrush(Color.FromRgb(51, 65, 85));

            if (langCode == "UR")
            {
                BtnUrdu.Background = activeBg;
                BtnUrdu.BorderBrush = activeBorder;
                BtnUrdu.Foreground = activeFg;

                BtnEnglish.Background = inactiveBg;
                BtnEnglish.BorderBrush = inactiveBorder;
                BtnEnglish.Foreground = inactiveFg;

                LeftContentStack.FlowDirection = FlowDirection.RightToLeft;
                TxtKioskTag.Text = "خودکار امیگریشن کلیئرنس کیوسک";
                TxtWelcomeHeading.Text = "پاک کلیئر میں خوش آمدید";
                TxtInstructions.Text = "براہ کرم اپنا پاسپورٹ تیار رکھیں۔ روانگی گیٹ پر جانے سے پہلے اپنی سفری تفصیلات اور شناخت کی تصدیق کے لیے اسکرین پر دیے گئے آسان مراحل مکمل کریں۔";
                TxtStep1Badge.Text = "1. پاسپورٹ اسکین";
                TxtStep2Badge.Text = "2. سفری تفصیلات";
                TxtStep3Badge.Text = "3. چہرے کی تصدیق";
                TxtStartVerification.Text = "تصدیق شروع کریں";
                TxtIllustrationBadge.Text = "ای-پاسپورٹ اسمارٹ گیٹ";
                TxtIllustrationSub.Text = "تیز اور محفوظ بائیومیٹرک تصدیق";
                TxtFooterNote.Text = "مدد درکار ہے؟ براہ کرم قریبی ایئرپورٹ امیگریشن آفیسر سے رابطہ کریں۔";

                TxtPlaceholderTitle.Text = "نتیجہ اسکرین (اگلی اسکرین)";
                TxtPlaceholderSubtitle.Text = "تصدیق مکمل ہونے کے بعد اگلی اسکرین یہاں لوڈ ہوگی۔";
                TxtSelectedLangInfo.Text = "منتخب زبان: اردو (Urdu)";
                TxtBackBtn.Text = "خوش آمدید اسکرین پر واپس جائیں";
            }
            else
            {
                BtnEnglish.Background = activeBg;
                BtnEnglish.BorderBrush = activeBorder;
                BtnEnglish.Foreground = activeFg;

                BtnUrdu.Background = inactiveBg;
                BtnUrdu.BorderBrush = inactiveBorder;
                BtnUrdu.Foreground = inactiveFg;

                LeftContentStack.FlowDirection = FlowDirection.LeftToRight;
                TxtKioskTag.Text = "SELF-SERVICE IMMIGRATION CLEARANCE";
                TxtWelcomeHeading.Text = "Welcome to PakClear";
                TxtInstructions.Text = "Please have your passport ready. Follow the quick on-screen verification steps to confirm your travel details and identity before proceeding to the departure gate.";
                TxtStep1Badge.Text = "1. Scan Passport";
                TxtStep2Badge.Text = "2. Travel Details";
                TxtStep3Badge.Text = "3. Face Verification";
                TxtStartVerification.Text = "Start Verification";
                TxtIllustrationBadge.Text = "E-PASSPORT SMART GATE";
                TxtIllustrationSub.Text = "Fast biometric border verification";
                TxtFooterNote.Text = "Need assistance? Please contact a nearby airport immigration officer.";

                TxtPlaceholderTitle.Text = "Result Screen (Next Screen)";
                TxtPlaceholderSubtitle.Text = "The next result screen will load here once verification finishes.";
                TxtSelectedLangInfo.Text = "Active Session Language: English";
                TxtBackBtn.Text = "← Back to Welcome";
            }
        }

        private void RestoreWindowKeyboardFocus()
        {
            Dispatcher.BeginInvoke(() =>
            {
                Focus();
                Keyboard.Focus(this);
            }, DispatcherPriority.Input);
        }

        private void ShowWelcomeScreen()
        {
            StopLiveness();
            StopRejectedResetTimer();
            _passportScanAttempts = 0;
            _vm.ResetWorkflow();
            NextScreenPlaceholderView.Visibility = Visibility.Collapsed;
            ScreenHost.Visibility = Visibility.Collapsed;
            ScreenHost.Content = null;
            WelcomeScreenView.Visibility = Visibility.Visible;
            RestoreWindowKeyboardFocus();
        }

        private void ShowScreen(System.Windows.Controls.UserControl view)
        {
            WelcomeScreenView.Visibility = Visibility.Collapsed;
            NextScreenPlaceholderView.Visibility = Visibility.Collapsed;
            ScreenHost.Content = view;
            ScreenHost.Visibility = Visibility.Visible;
            RestoreWindowKeyboardFocus();
        }

        private void ShowScanPassportScreen()
        {
            var view = new ScanPassportView(_currentLanguage, _passportScannerService);
            view.BackRequested += ScanPassportView_BackRequested;
            view.ScanCompleted += ScanPassportView_ScanCompleted;
            view.ScanFailed += ScanPassportView_ScanFailed;
            ShowScreen(view);
        }

        private void ShowScanErrorScreen(string reason, int attemptNumber)
        {
            var view = new ScanErrorView(_currentLanguage, reason, attemptNumber);
            view.RetryRequested += ScanErrorView_RetryRequested;
            ShowScreen(view);
        }

        private void ShowTravelDetailsScreen()
        {
            var view = new TravelDetailsView(_currentLanguage, _vm);
            view.RescanRequested += TravelDetailsView_RescanRequested;
            view.ConfirmRequested += TravelDetailsView_ConfirmRequested;
            ShowScreen(view);
        }

        private void ShowCaptureFaceScreen()
        {
            var view = new CaptureFaceView(_currentLanguage);
            view.BackRequested += CaptureFaceView_BackRequested;
            view.ContinueRequested += CaptureFaceView_ContinueRequested;
            ShowScreen(view);
            StartLiveness(view);
        }

        /// <summary>Starts the real blink (liveness) check on the live camera for the Face Verification step.</summary>
        private void StartLiveness(CaptureFaceView view)
        {
            StopLiveness();
            _vm.LivenessPassed = false;

            var mode = new LivenessMode(_vm.BiometricService);
            mode.Updated += snapshot =>
            {
                if (snapshot.BlinkDetected)
                {
                    _vm.LivenessPassed = true;
                }

                Dispatcher.BeginInvoke(() => view.SetLiveness(snapshot.FaceFound, snapshot.BlinkDetected), DispatcherPriority.Render);
            };

            _livenessMode = mode;
            CameraService.Instance.SetMode(mode);
        }

        private void StopLiveness()
        {
            if (_livenessMode == null) return;

            CameraService.Instance.SetMode(new KioskIdleMode());
            _livenessMode.Dispose();
            _livenessMode = null;
        }

        private void ShowVerifyingScreen()
        {
            var view = new VerifyingView(_currentLanguage, new RealScreeningService(_vm));
            view.ScreeningCleared += VerifyingView_ScreeningCleared;
            view.ScreeningFlaggedHold += VerifyingView_ScreeningFlaggedHold;
            ShowScreen(view);
        }

        private void ShowClearedScreen()
        {
            var view = new ClearedView(_currentLanguage, _gateSyncService, isApprovedClearance: true);
            view.ReturnToWelcomeRequested += ClearedView_ReturnToWelcomeRequested;
            ShowScreen(view);
        }

        private void ShowFlaggedHoldScreen()
        {
            var view = new FlaggedHoldView(_currentLanguage, _gateSyncService, _officerDecisionService);
            view.OfficerApproved += FlaggedHoldView_OfficerApproved;
            view.OfficerRejected += FlaggedHoldView_OfficerRejected;
            ShowScreen(view);
        }

        private void BtnStartVerification_Click(object sender, RoutedEventArgs e)
        {
            _passportScanAttempts = 0;
            _passportScannerService.StartNewSession();
            ShowScanPassportScreen();
        }

        private void ScanPassportView_BackRequested(object? sender, EventArgs e)
        {
            ShowWelcomeScreen();
        }

        private void ScanPassportView_ScanCompleted(object? sender, EventArgs e)
        {
            ShowTravelDetailsScreen();
        }

        private void ScanPassportView_ScanFailed(object? sender, string reason)
        {
            _passportScanAttempts++;
            ShowScanErrorScreen(reason, _passportScanAttempts);
        }

        private void ScanErrorView_RetryRequested(object? sender, EventArgs e)
        {
            ShowScanPassportScreen();
        }

        private void TravelDetailsView_RescanRequested(object? sender, EventArgs e)
        {
            _passportScanAttempts = 0;
            _passportScannerService.StartNewSession();
            ShowScanPassportScreen();
        }

        private void TravelDetailsView_ConfirmRequested(object? sender, EventArgs e)
        {
            _vm.ConfirmTravelDetailsCommand.Execute(null);
            ShowCaptureFaceScreen();
        }

        private void CaptureFaceView_BackRequested(object? sender, EventArgs e)
        {
            StopLiveness();
            ShowTravelDetailsScreen();
        }

        private async void CaptureFaceView_ContinueRequested(object? sender, EventArgs e)
        {
            var view = sender as CaptureFaceView;
            view?.SetBusy(true);
            StopLiveness(); // release the face detector before capturing the verification photo

            string? error = await _vm.CaptureLiveFaceAsync();
            if (error != null)
            {
                view?.SetBusy(false);
                view?.ShowMessage(KioskText.LocalizeError(error, _currentLanguage));
                return;
            }

            ShowVerifyingScreen();
        }

        private void VerifyingView_ScreeningCleared(object? sender, EventArgs e)
        {
            ShowClearedScreen();
        }

        private void VerifyingView_ScreeningFlaggedHold(object? sender, EventArgs e)
        {
            ShowFlaggedHoldScreen();
        }

        private void ClearedView_ReturnToWelcomeRequested(object? sender, EventArgs e)
        {
            ShowWelcomeScreen();
        }

        private void FlaggedHoldView_OfficerApproved(object? sender, EventArgs e)
        {
            ShowClearedScreen();
        }

        private DispatcherTimer? _rejectedResetTimer;

        private void FlaggedHoldView_OfficerRejected(object? sender, EventArgs e)
        {
            // The passenger is told to go to the immigration counter. After 45 seconds the kiosk
            // resets itself for the next traveller (staff can still reset it earlier with F12).
            StopRejectedResetTimer();
            _rejectedResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
            _rejectedResetTimer.Tick += (_, _) =>
            {
                StopRejectedResetTimer();
                if (ScreenHost.Content is FlaggedHoldView)
                {
                    ShowWelcomeScreen();
                }
            };
            _rejectedResetTimer.Start();
        }

        private void StopRejectedResetTimer()
        {
            _rejectedResetTimer?.Stop();
            _rejectedResetTimer = null;
        }

        private void BtnBackToWelcome_Click(object sender, RoutedEventArgs e)
        {
            ShowWelcomeScreen();
        }

        private void Shell_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;

            if (key == Key.F11)
            {
                ToggleFullScreen();
                e.Handled = true;
                return;
            }

            if (key == Key.Escape && _isFullScreen)
            {
                ToggleFullScreen();
                e.Handled = true;
                return;
            }

            // Staff reset (kiosk operator) for the hold / error screens.
            bool isResetShortcut =
                key == Key.F12 ||
                key == Key.Home ||
                (key == Key.R && Keyboard.Modifiers == ModifierKeys.Control);

            if (isResetShortcut &&
                (ScreenHost.Content is FlaggedHoldView || ScreenHost.Content is ScanErrorView))
            {
                ShowWelcomeScreen();
                e.Handled = true;
            }
        }

        private void ToggleFullScreen()
        {
            _isFullScreen = !_isFullScreen;
            if (_isFullScreen)
            {
                WindowStyle = WindowStyle.None;
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowStyle = WindowStyle.SingleBorderWindow;
                WindowState = WindowState.Normal;
            }
        }
    }
}
