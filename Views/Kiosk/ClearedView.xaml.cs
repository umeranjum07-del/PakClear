using System;
using System.IO;
using System.Media;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace PakClear.Views.Kiosk
{
    public enum GateState
    {
        Closed,
        Opening,
        Open
    }

    /// <summary>
    /// Synchronizes physical or simulated e-Gate hardware state.
    /// </summary>
    public interface IGateSyncService
    {
        GateState CurrentState { get; }
        Task UpdateGateStatusAsync(GateState newState, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Default LocalGateSyncService implementation for kiosk UI and hardware integration.
    /// </summary>
    public sealed class LocalGateSyncService : IGateSyncService
    {
        public GateState CurrentState { get; private set; } = GateState.Closed;

        public Task UpdateGateStatusAsync(GateState newState, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CurrentState = newState;
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Interaction logic for ClearedView.xaml (Screen 6: Cleared / PASSED).
    /// </summary>
    public partial class ClearedView : UserControl
    {
        private readonly IGateSyncService _gateSyncService;
        private readonly DispatcherTimer _autoReturnTimer;
        private readonly CancellationTokenSource _cts = new();
        private readonly bool _isApprovedClearance;
        private string _languageCode = "EN";
        private int _secondsRemaining = 6;
        private bool _sequenceStarted;

        /// <summary>
        /// Raised after 6 seconds to automatically return to the Welcome Screen.
        /// </summary>
        public event EventHandler? ReturnToWelcomeRequested;

        public ClearedView() : this("EN", null, true)
        {
        }

        public ClearedView(string languageCode, IGateSyncService? gateSyncService = null, bool isApprovedClearance = true)
        {
            InitializeComponent();

            _gateSyncService = gateSyncService ?? new LocalGateSyncService();
            _isApprovedClearance = isApprovedClearance;

            _autoReturnTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _autoReturnTimer.Tick += AutoReturnTimer_Tick;

            Loaded += ClearedView_Loaded;
            Unloaded += ClearedView_Unloaded;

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
                TxtStep3Label.Text = "تصدیق کامیاب";
                TxtHeading.Text = "PASSED";
                TxtVerifiedMsg.Text = "آپ کی شناخت کی کامیابی سے تصدیق ہو گئی ہے۔";
                TxtPassportStatus.Text = "پاسپورٹ کی تصدیق";
                TxtPassportDone.Text = "مکمل";
                TxtFaceStatus.Text = "چہرے کی تصدیق";
                TxtFaceDone.Text = "مکمل";
                TxtTravelStatus.Text = "سفری معلومات";
                TxtTravelDone.Text = "تصدیق شدہ";
                TxtClearedToProceed.Text = "آپ کو آگے بڑھنے کی اجازت ہے۔";
                TxtGateBanner.Text = "خودکار ای-گیٹ  •  اجازت منظور";
                TxtGateLedStatus.Text = "GATE OPEN";
                TxtProceedGate.Text = "براہ کرم گیٹ سے آگے تشریف لے جائیں۔";
            }
            else
            {
                MainContentGrid.FlowDirection = FlowDirection.LeftToRight;
                TxtStep1Label.Text = "Scan Passport";
                TxtStep2Label.Text = "Travel Details";
                TxtStep3Label.Text = "Verification Passed";
                TxtHeading.Text = "PASSED";
                TxtVerifiedMsg.Text = "Your identity has been successfully verified.";
                TxtPassportStatus.Text = "Passport verification";
                TxtPassportDone.Text = "Completed";
                TxtFaceStatus.Text = "Face verification";
                TxtFaceDone.Text = "Completed";
                TxtTravelStatus.Text = "Travel information";
                TxtTravelDone.Text = "Verified";
                TxtClearedToProceed.Text = "You are cleared to proceed.";
                TxtGateBanner.Text = "AUTOMATED E-GATE  •  ACCESS GRANTED";
                TxtGateLedStatus.Text = "GATE OPEN";
                TxtProceedGate.Text = "Please proceed through the gate.";
            }

            UpdateCountdownLabel();
        }

        private async void ClearedView_Loaded(object sender, RoutedEventArgs e)
        {
            if (_sequenceStarted || !_isApprovedClearance)
            {
                return;
            }

            _sequenceStarted = true;
            await StartApprovedSequenceAsync();
        }

        private async Task StartApprovedSequenceAsync()
        {
            try
            {
                // 1. Update gate status to Opening via LocalGateSyncService
                await _gateSyncService.UpdateGateStatusAsync(GateState.Opening, _cts.Token);
                UpdateGateSyncBadge(GateState.Opening);

                // 2. Trigger success animations & chime
                StartSuccessAnimations();
                PlaySuccessChimeAsync();

                // 3. Mark gate Open after door slide finishes
                await Task.Delay(1050, _cts.Token);
                await _gateSyncService.UpdateGateStatusAsync(GateState.Open, _cts.Token);
                UpdateGateSyncBadge(GateState.Open);

                // 4. Start 6-second auto-return countdown
                _secondsRemaining = 6;
                UpdateCountdownLabel();
                _autoReturnTimer.Start();
            }
            catch (OperationCanceledException)
            {
                // Screen unloaded before sequence finished
            }
        }

        private async void AutoReturnTimer_Tick(object? sender, EventArgs e)
        {
            _secondsRemaining--;
            UpdateCountdownLabel();

            if (_secondsRemaining <= 0)
            {
                _autoReturnTimer.Stop();

                try
                {
                    await _gateSyncService.UpdateGateStatusAsync(GateState.Closed, _cts.Token);
                }
                catch (OperationCanceledException)
                {
                    // Ignore if already unloading
                }

                ReturnToWelcomeRequested?.Invoke(this, EventArgs.Empty);
            }
        }

        private void UpdateCountdownLabel()
        {
            int displaySeconds = Math.Max(0, _secondsRemaining);
            TxtAutoReturn.Text = _languageCode == "UR"
                ? $"خوش آمدید اسکرین پر واپسی {displaySeconds} سیکنڈ میں..."
                : $"Returning to Welcome screen in {displaySeconds}s...";
        }

        private void UpdateGateSyncBadge(GateState state)
        {
            if (_languageCode == "UR")
            {
                TxtGateSyncStatus.Text = state switch
                {
                    GateState.Opening => "گیٹ: کھل رہا ہے",
                    GateState.Open => "گیٹ: کھلا ہے",
                    _ => "گیٹ: بند"
                };
            }
            else
            {
                TxtGateSyncStatus.Text = state switch
                {
                    GateState.Opening => "GATE: OPENING",
                    GateState.Open => "GATE: OPEN",
                    _ => "GATE: CLOSED"
                };
            }
        }

        private void StartSuccessAnimations()
        {
            var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };

            // Checkmark gentle pop-in
            var scaleAnim = new DoubleAnimation(0.85, 1.0, TimeSpan.FromMilliseconds(450))
            {
                EasingFunction = easeOut
            };
            SuccessCheckScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            SuccessCheckScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);

            // E-Gate left & right turnstile doors retracting smoothly
            var leftDoorAnim = new DoubleAnimation(0, -98, TimeSpan.FromMilliseconds(1050))
            {
                EasingFunction = easeOut
            };
            var rightDoorAnim = new DoubleAnimation(0, 98, TimeSpan.FromMilliseconds(1050))
            {
                EasingFunction = easeOut
            };

            LeftDoorTransform.BeginAnimation(TranslateTransform.XProperty, leftDoorAnim);
            RightDoorTransform.BeginAnimation(TranslateTransform.XProperty, rightDoorAnim);

            // Directional pathway arrows gentle pulse
            var arrowPulse = new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(650))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };
            GateArrowsPanel.BeginAnimation(OpacityProperty, arrowPulse);
        }

        private void StopAllAnimations()
        {
            SuccessCheckScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            SuccessCheckScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            LeftDoorTransform.BeginAnimation(TranslateTransform.XProperty, null);
            RightDoorTransform.BeginAnimation(TranslateTransform.XProperty, null);
            GateArrowsPanel.BeginAnimation(OpacityProperty, null);
        }

        private void PlaySuccessChimeAsync()
        {
            // Synthesize a soft 2-tone airport chime in memory (no external .wav dependency)
            _ = Task.Run(() =>
            {
                try
                {
                    byte[] wavBytes = BuildTwoToneChimeWav();
                    using var stream = new MemoryStream(wavBytes);
                    using var player = new SoundPlayer(stream);
                    player.PlaySync();
                }
                catch
                {
                    try
                    {
                        SystemSounds.Asterisk.Play();
                    }
                    catch
                    {
                        // Ignore audio failures on headless systems without sound hardware
                    }
                }
            });
        }

        private static byte[] BuildTwoToneChimeWav()
        {
            const int sampleRate = 22050;
            const double durationSeconds = 0.55;
            int totalSamples = (int)(sampleRate * durationSeconds);
            int splitSample = (int)(sampleRate * 0.18);

            using var ms = new MemoryStream();
            using var writer = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

            int byteRate = sampleRate * 2;
            int dataSize = totalSamples * 2;

            // WAV Header
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataSize);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(sampleRate);
            writer.Write(byteRate);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataSize);

            // Note 1: C6 (1046.5 Hz), Note 2: E6 (1318.5 Hz) with smooth fade envelope
            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / sampleRate;
                double freq = i < splitSample ? 1046.5 : 1318.5;
                double localT = i < splitSample ? t : (double)(i - splitSample) / sampleRate;
                double envelope = Math.Exp(-localT * 6.5) * 0.25;
                short sample = (short)(Math.Sin(2.0 * Math.PI * freq * t) * envelope * short.MaxValue);
                writer.Write(sample);
            }

            writer.Flush();
            return ms.ToArray();
        }

        private async void ClearedView_Unloaded(object sender, RoutedEventArgs e)
        {
            _autoReturnTimer.Stop();
            _cts.Cancel();
            _cts.Dispose();
            StopAllAnimations();

            try
            {
                await _gateSyncService.UpdateGateStatusAsync(GateState.Closed);
            }
            catch
            {
                // Safe cleanup on unload
            }
        }
    }
}