using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Emgu.CV;
using Emgu.CV.CvEnum;

namespace PakClear.Services.Camera
{
    public sealed class CameraService
    {
        private const int TargetFrameIntervalMs = 40; // ~25 fps
        private const int MaxConsecutiveEmptyFrames = 25;

        public static CameraService Instance { get; } = new CameraService();

        private readonly object _lifecycleLock = new();
        private readonly object _frameLock = new();

        private CancellationTokenSource? _cts;
        private Task? _captureTask;
        private volatile ICameraMode? _currentMode;
        private Mat? _latestFrame;

        public event Action<BitmapSource>? FrameReady;
        public event Action<string>? CameraError;

        private CameraService()
        {
        }

        // Number of windows currently using the camera (Kiosk, Console, ...). The camera stays
        // open until the LAST user releases it, so dual-screen mode (Kiosk + Console) is safe.
        private int _holders;

        /// <summary>Starts (or joins) the shared camera. Safe to call from several windows.</summary>
        public void Acquire(ICameraMode mode)
        {
            ArgumentNullException.ThrowIfNull(mode);

            lock (_lifecycleLock)
            {
                _holders++;

                bool running = _captureTask != null && !_captureTask.IsCompleted;
                if (running)
                {
                    // Camera already open for another window: keep its current mode, only fill a missing one.
                    _currentMode ??= mode;
                }
                else
                {
                    StopInternal(); // clean up a loop that ended by itself (e.g. camera error)
                    _currentMode = mode;
                    _cts = new CancellationTokenSource();
                    var token = _cts.Token;
                    _captureTask = Task.Run(() => CaptureLoop(token), token);
                }
            }
        }

        /// <summary>Leaves the shared camera. The device is closed when no window uses it any more.</summary>
        public void Release()
        {
            lock (_lifecycleLock)
            {
                if (_holders > 0) _holders--;
                if (_holders == 0) StopInternal();
            }
        }

        /// <summary>Switches what the running camera does with each frame (e.g. passport scan, blink check).</summary>
        public void SetMode(ICameraMode mode)
        {
            ArgumentNullException.ThrowIfNull(mode);
            _currentMode = mode;
        }

        // Old API kept so existing callers keep working.
        public void Start(ICameraMode mode) => Acquire(mode);
        public void Stop() => Release();

        public Mat GetLatestFrame()
        {
            lock (_frameLock)
            {
                return _latestFrame is { IsEmpty: false }
                    ? _latestFrame.Clone()
                    : new Mat();
            }
        }

        private void StopInternal()
        {
            if (_cts != null)
            {
                _cts.Cancel();
                try
                {
                    _captureTask?.Wait(TimeSpan.FromSeconds(2));
                }
                catch (AggregateException)
                {
                    // Expected if task observed cancellation or errored during shutdown.
                }
                finally
                {
                    _cts.Dispose();
                    _cts = null;
                    _captureTask = null;
                }
            }

            _currentMode = null;

            lock (_frameLock)
            {
                _latestFrame?.Dispose();
                _latestFrame = null;
            }
        }

        private void CaptureLoop(CancellationToken token)
        {
            VideoCapture? capture = null;
            try
            {
                capture = new VideoCapture(AppSettings.CameraIndex);
                if (!capture.IsOpened)
                {
                    CameraError?.Invoke($"Camera not found at index {AppSettings.CameraIndex}.");
                    return;
                }

                using var frame = new Mat();
                var stopwatch = new Stopwatch();
                int consecutiveEmptyFrames = 0;

                while (!token.IsCancellationRequested)
                {
                    stopwatch.Restart();

                    if (!capture.Read(frame) || frame.IsEmpty)
                    {
                        consecutiveEmptyFrames++;
                        if (consecutiveEmptyFrames >= MaxConsecutiveEmptyFrames)
                        {
                            CameraError?.Invoke($"Camera at index {AppSettings.CameraIndex} stopped delivering frames.");
                            break;
                        }

                        if (token.WaitHandle.WaitOne(TargetFrameIntervalMs))
                            break;

                        continue;
                    }

                    consecutiveEmptyFrames = 0;

                    lock (_frameLock)
                    {
                        _latestFrame?.Dispose();
                        _latestFrame = frame.Clone();
                    }

                    var mode = _currentMode;
                    if (mode != null)
                    {
                        using var modeFrame = frame.Clone();
                        mode.OnFrame(modeFrame);
                    }

                    var bitmap = ToFrozenBitmapSource(frame);
                    if (bitmap != null)
                    {
                        FrameReady?.Invoke(bitmap);
                    }

                    int remainingMs = TargetFrameIntervalMs - (int)stopwatch.ElapsedMilliseconds;
                    if (remainingMs > 0 && token.WaitHandle.WaitOne(remainingMs))
                        break;
                }
            }
            catch (Exception ex)
            {
                CameraError?.Invoke($"Camera error: {ex.Message}");
            }
            finally
            {
                capture?.Dispose();
            }
        }

        private static BitmapSource? ToFrozenBitmapSource(Mat mat)
        {
            if (mat.IsEmpty)
                return null;

            Mat source = mat;
            Mat? temp = null;

            try
            {
                if (mat.Depth != DepthType.Cv8U)
                {
                    temp = new Mat();
                    mat.ConvertTo(temp, DepthType.Cv8U);
                    source = temp;
                }

                PixelFormat format;
                if (source.NumberOfChannels == 1)
                {
                    format = PixelFormats.Gray8;
                }
                else if (source.NumberOfChannels == 3)
                {
                    format = PixelFormats.Bgr24;
                }
                else if (source.NumberOfChannels == 4)
                {
                    format = PixelFormats.Bgra32;
                }
                else
                {
                    var converted = new Mat();
                    CvInvoke.CvtColor(source, converted, ColorConversion.Bgr2Bgra);
                    temp?.Dispose();
                    temp = converted;
                    source = converted;
                    format = PixelFormats.Bgra32;
                }

                if (!source.IsContinuous)
                {
                    var contiguous = source.Clone();
                    temp?.Dispose();
                    temp = contiguous;
                    source = contiguous;
                }

                int stride = source.Step;
                int bufferSize = stride * source.Height;

                var bitmap = BitmapSource.Create(
                    source.Width,
                    source.Height,
                    96,
                    96,
                    format,
                    null,
                    source.DataPointer,
                    bufferSize,
                    stride);

                bitmap.Freeze();
                return bitmap;
            }
            finally
            {
                temp?.Dispose();
            }
        }
    }
}
