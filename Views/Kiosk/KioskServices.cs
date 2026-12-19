using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using PakClear.ViewModels;
using EventArgsOfficer = PakClear.Services.OfficerDecisionEventArgs;

namespace PakClear.Views.Kiosk
{
    /// <summary>Screens that show the live camera implement this so the shell can feed them frames.</summary>
    public interface ICameraFrameConsumer
    {
        void SetCameraFrame(ImageSource frame);
    }

    internal static class KioskText
    {
        public static string LocalizeError(string error, string languageCode)
        {
            if (languageCode != "UR")
            {
                return error;
            }

            if (error.Contains("expired", StringComparison.OrdinalIgnoreCase))
                return "پاسپورٹ کی میعاد ختم ہو چکی ہے۔";
            if (error.Contains("checksum", StringComparison.OrdinalIgnoreCase))
                return "پاسپورٹ کے ڈیٹا کی جانچ ناکام رہی۔";
            if (error.Contains("No face", StringComparison.OrdinalIgnoreCase))
                return "چہرہ نہیں ملا۔ براہ کرم کیمرے کی طرف سیدھا دیکھیں۔";
            return "پاسپورٹ پڑھا نہیں جا سکا۔ براہ کرم دوبارہ کوشش کریں۔";
        }
    }

    /// <summary>Real passport reader: webcam capture or an uploaded image, read with PassportAnalyzer.</summary>
    public sealed class RealPassportScannerService : IPassportScannerService
    {
        private readonly KioskViewModel _vm;

        public RealPassportScannerService(KioskViewModel vm)
        {
            _vm = vm;
        }

        public void StartNewSession()
        {
            _vm.ResetWorkflow();
            _vm.StartVerificationCommand.Execute(null);
        }

        public async Task<KioskScanResult> ScanPassportAsync(string languageCode, CancellationToken cancellationToken)
        {
            return ToResult(await _vm.ScanPassportFromCameraAsync(), languageCode);
        }

        public async Task<KioskScanResult> ScanFromFileAsync(string filePath, string languageCode, CancellationToken cancellationToken)
        {
            return ToResult(await _vm.ScanPassportFromFileAsync(filePath), languageCode);
        }

        private static KioskScanResult ToResult(string? error, string languageCode)
        {
            return error == null
                ? new KioskScanResult(true)
                : new KioskScanResult(false, KioskText.LocalizeError(error, languageCode));
        }
    }

    /// <summary>Real screening: ECL watchlist, flight manifest and face verification via SecurityScreeningEngine.</summary>
    public sealed class RealScreeningService : IScreeningService
    {
        private readonly KioskViewModel _vm;

        public RealScreeningService(KioskViewModel vm)
        {
            _vm = vm;
        }

        public async Task<ScreeningOutcome> VerifyPassengerAsync(
            IProgress<VerificationStepProgress> progress,
            CancellationToken cancellationToken)
        {
            var steps = new Progress<int>(step => progress.Report(new VerificationStepProgress(step, step * 25)));
            bool cleared = await _vm.RunScreeningAsync(steps);
            return cleared ? ScreeningOutcome.AUTO_CLEARED : ScreeningOutcome.FLAGGED_HOLD;
        }
    }

    /// <summary>Delivers the FIA officer's decision (from the Console) to the kiosk hold screen.</summary>
    public sealed class OfficerDecisionBridge : IOfficerDecisionService, IDisposable
    {
        private readonly string _gateId;

        public event EventHandler<OfficerDecision>? DecisionReceived;
        public OfficerDecision CurrentDecision { get; private set; } = OfficerDecision.Pending;

        public OfficerDecisionBridge(string gateId)
        {
            _gateId = gateId;
            PakClear.Services.GateSyncService.Instance.OfficerDecisionReceived += OnOfficerDecision;
        }

        public void ResetPending()
        {
            CurrentDecision = OfficerDecision.Pending;
        }

        public void SubmitDecision(OfficerDecision decision)
        {
            CurrentDecision = decision;
            DecisionReceived?.Invoke(this, decision);
        }

        private void OnOfficerDecision(object? sender, EventArgsOfficer e)
        {
            if (!string.Equals(e.GateId, _gateId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            OfficerDecision decision = e.Approved ? OfficerDecision.Approved : OfficerDecision.Rejected;
            Application.Current?.Dispatcher.Invoke(() => SubmitDecision(decision));
        }

        public void Dispose()
        {
            PakClear.Services.GateSyncService.Instance.OfficerDecisionReceived -= OnOfficerDecision;
        }
    }
}
