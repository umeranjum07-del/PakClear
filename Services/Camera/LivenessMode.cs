using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using Emgu.CV;
using PakClear.Services.Biometrics;

namespace PakClear.Services.Camera
{
    /// <summary>
    /// Camera mode for the Kiosk "Face Verification" step: finds the face and its landmarks in the live
    /// video and runs the BlinkDetector. Heavy work happens on a worker thread, so the camera stays smooth.
    /// </summary>
    public sealed class LivenessMode : ICameraMode, IDisposable
    {
        private const int DetectionWidth = 480; // frames are shrunk for fast face detection

        private readonly FaceBiometricService _biometrics;
        private readonly BlinkDetector _detector = new();
        private readonly object _pendingLock = new();
        private readonly AutoResetEvent _frameSignal = new(false);
        private readonly CancellationTokenSource _cts = new();
        private Mat? _pending;
        private volatile bool _disposed;

        /// <summary>Raised on a background thread after every analysed frame.</summary>
        public event Action<BlinkSnapshot>? Updated;

        public string Name => "Liveness";
        public string GuideText => "Look at the camera and blink once";

        public LivenessMode(FaceBiometricService biometrics)
        {
            _biometrics = biometrics ?? throw new ArgumentNullException(nameof(biometrics));
            Task.Factory.StartNew(WorkerLoop, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        // Called by CameraService on its capture thread. The frame is disposed after this returns,
        // so we keep our own (shrunk) copy and only the newest one.
        public void OnFrame(Mat frame)
        {
            if (_disposed || frame == null || frame.IsEmpty) return;

            Mat small;
            try
            {
                if (frame.Width > DetectionWidth)
                {
                    double scale = DetectionWidth / (double)frame.Width;
                    small = new Mat();
                    CvInvoke.Resize(frame, small, new Size(DetectionWidth, (int)Math.Round(frame.Height * scale)));
                }
                else
                {
                    small = frame.Clone();
                }
            }
            catch
            {
                return;
            }

            lock (_pendingLock)
            {
                _pending?.Dispose();
                _pending = small;
            }

            try
            {
                _frameSignal.Set();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void WorkerLoop()
        {
            var token = _cts.Token;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    if (!_frameSignal.WaitOne(200)) continue;

                    Mat? frame;
                    lock (_pendingLock)
                    {
                        frame = _pending;
                        _pending = null;
                    }
                    if (frame == null) continue;

                    using (frame)
                    {
                        try
                        {
                            var (face, landmarks) = _biometrics.DetectLargestFace(frame);
                            BlinkSnapshot snapshot = _detector.Update(face.HasValue ? landmarks : null);
                            if (!token.IsCancellationRequested)
                            {
                                Updated?.Invoke(snapshot);
                            }
                        }
                        catch (Exception)
                        {
                            // A single bad frame must never stop the liveness check.
                        }
                    }
                }
            }
            finally
            {
                lock (_pendingLock)
                {
                    _pending?.Dispose();
                    _pending = null;
                }
                _frameSignal.Dispose();
                _cts.Dispose();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Updated = null;
            _cts.Cancel();
        }
    }
}
