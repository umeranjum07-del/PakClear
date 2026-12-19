using System;
using System.Drawing;

namespace PakClear.Services.Biometrics
{
    /// <summary>Result after processing one video frame.</summary>
    public readonly record struct BlinkSnapshot(bool FaceFound, double Ear, int BlinkCount)
    {
        public bool BlinkDetected => BlinkCount > 0;
    }

    /// <summary>
    /// Real blink (liveness) detector.
    /// Uses the Eye Aspect Ratio (EAR) of the 68 dlib facial landmarks:
    ///   EAR = (|p2-p6| + |p3-p5|) / (2 * |p1-p4|)  per eye, averaged over both eyes.
    /// EAR drops sharply when the eye closes. The last N EAR values are kept in a fixed-size
    /// circular buffer (sliding window); the "eyes open" level is learned from that window so the
    /// detector adapts to every face, camera and lighting condition.
    /// A blink = EAR falls below ~72% of the open level for a few frames and then recovers.
    /// A printed photo never blinks, so it never passes.
    /// </summary>
    public sealed class BlinkDetector
    {
        private const int WindowSize = 30;        // sliding window length (frames)
        private const int MinSamples = 8;         // frames needed to learn the open-eye level
        private const double CloseRatio = 0.72;   // below this fraction of open level = closed
        private const double OpenRatio = 0.86;    // above this fraction of open level = reopened
        private const double MinOpenEar = 0.18;   // ignore faces whose open level is implausibly low
        private const int MaxBlinkFrames = 12;    // closed longer than this is not a blink

        private readonly double[] _window = new double[WindowSize]; // circular buffer
        private int _head;
        private int _count;
        private bool _eyesClosed;
        private int _closedFrames;
        private int _blinkCount;

        public int BlinkCount => _blinkCount;

        public void Reset()
        {
            Array.Clear(_window, 0, _window.Length);
            _head = 0;
            _count = 0;
            _eyesClosed = false;
            _closedFrames = 0;
            _blinkCount = 0;
        }

        /// <summary>Feed the 68 landmarks of the current frame (or null when no face was found).</summary>
        public BlinkSnapshot Update(Point[]? landmarks)
        {
            if (landmarks == null || landmarks.Length < 68)
            {
                _eyesClosed = false;
                _closedFrames = 0;
                return new BlinkSnapshot(false, 0.0, _blinkCount);
            }

            double ear = ComputeEar(landmarks);

            if (_count >= MinSamples)
            {
                double openLevel = OpenEyeLevel();
                if (openLevel >= MinOpenEar)
                {
                    if (!_eyesClosed)
                    {
                        if (ear < openLevel * CloseRatio)
                        {
                            _eyesClosed = true;
                            _closedFrames = 1;
                        }
                    }
                    else if (ear > openLevel * OpenRatio)
                    {
                        if (_closedFrames <= MaxBlinkFrames)
                        {
                            _blinkCount++;
                        }
                        _eyesClosed = false;
                        _closedFrames = 0;
                    }
                    else
                    {
                        _closedFrames++;
                    }
                }
            }

            Push(ear);
            return new BlinkSnapshot(true, ear, _blinkCount);
        }

        public static double ComputeEar(Point[] landmarks)
        {
            double right = EyeAspectRatio(landmarks, 36); // landmarks 36..41
            double left = EyeAspectRatio(landmarks, 42);  // landmarks 42..47
            return (right + left) / 2.0;
        }

        private static double EyeAspectRatio(Point[] p, int start)
        {
            double vertical1 = Distance(p[start + 1], p[start + 5]);
            double vertical2 = Distance(p[start + 2], p[start + 4]);
            double horizontal = Distance(p[start], p[start + 3]);
            return horizontal < 1e-6 ? 0.0 : (vertical1 + vertical2) / (2.0 * horizontal);
        }

        private static double Distance(Point a, Point b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private void Push(double value)
        {
            _window[_head] = value;
            _head = (_head + 1) % WindowSize;
            if (_count < WindowSize) _count++;
        }

        /// <summary>Average of the highest half of the window = typical "eyes open" EAR.</summary>
        private double OpenEyeLevel()
        {
            var copy = new double[_count];
            Array.Copy(_window, copy, _count);
            Array.Sort(copy);
            int half = Math.Max(1, copy.Length / 2);
            double sum = 0.0;
            for (int i = copy.Length - half; i < copy.Length; i++)
            {
                sum += copy[i];
            }
            return sum / half;
        }
    }
}
