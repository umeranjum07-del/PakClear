using System;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using PakClear.Services;
using GateFeed = PakClear.Services.Console.GateFrameFeed;

namespace PakClear.Services.Camera
{
    /// <summary>
    /// Bridges the shared webcam (CameraService) into the Officer Console's GateFrameFeed,
    /// so every gate tile shows the same live camera feed (one laptop, one camera).
    /// </summary>
    public sealed class ConsoleCameraBridge : IDisposable
    {
        private const int MinFrameIntervalMs = 200;
        private long _lastPublishTick;
        private bool _running;

        public void Start()
        {
            if (_running) return;
            _running = true;
            CameraService.Instance.FrameReady -= OnFrameReady;
            CameraService.Instance.FrameReady += OnFrameReady;
            CameraService.Instance.Start(new ConsoleIdleMode());
        }

        public void Stop()
        {
            if (!_running) return;
            _running = false;
            CameraService.Instance.FrameReady -= OnFrameReady;
            CameraService.Instance.Stop();
        }

        public void Dispose() => Stop();

        private void OnFrameReady(BitmapSource frame)
        {
            long now = Environment.TickCount64;
            if (now - _lastPublishTick < MinFrameIntervalMs) return;
            _lastPublishTick = now;

            try
            {
                var encoder = new JpegBitmapEncoder { QualityLevel = 75 };
                encoder.Frames.Add(BitmapFrame.Create(frame));
                using var ms = new MemoryStream();
                encoder.Save(ms);
                byte[] jpeg = ms.ToArray();

                string[] gateIds = GateSyncService.Instance.Gates.Keys.OrderBy(k => k).ToArray();
                if (gateIds.Length == 0) gateIds = new[] { "Gate 01", "Gate 02", "Gate 03", "Gate 04" };
                foreach (string gateId in gateIds)
                    GateFeed.Publish(gateId, jpeg);
            }
            catch
            {
                // Never let a bad frame crash the console.
            }
        }
    }
}
