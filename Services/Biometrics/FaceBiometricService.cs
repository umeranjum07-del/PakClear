using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using DlibDotNet;
using DlibDotNet.Dnn;
using Emgu.CV;
using Emgu.CV.CvEnum;
using DlibPoint = DlibDotNet.Point;
using DlibRect = DlibDotNet.Rectangle;
using DrawingPoint = System.Drawing.Point;
using DrawingRect = System.Drawing.Rectangle;
using DrawingSize = System.Drawing.Size;

namespace PakClear.Services.Biometrics
{
    public readonly record struct MatchResult(
        double Distance,
        double Cosine,
        double CenteredCosine,
        bool IsMatch);

    public class BiometricVerificationResult
    {
        public bool IsMatch { get; set; }
        public double CosineSimilarityScore { get; set; }
        public double Distance { get; set; }
        public double CenteredCosine { get; set; }
        public double Threshold { get; set; } = AppSettings.MatchDistanceThreshold;
        public bool LivenessPassed { get; set; }
        public bool BlinkDetected { get; set; }
        public string QualityAssessment { get; set; } = "Optimal Lighting & Position";
        public string FeedbackMessage { get; set; } = string.Empty;
    }

    /// <summary>
    /// AI Biometric Verification Engine.
    /// Implements 128-dimensional facial embedding vector comparisons via Cosine Similarity,
    /// backed by Emgu.CV and DlibDotNet (HOG frontal detector, 68-landmark alignment, ResNet-v1).
    /// Developed by Umer Anjum Khan (2025-APC-74).
    /// </summary>
    public class FaceBiometricService
    {
        public const double DefaultThreshold = AppSettings.CosineThreshold;
        public static readonly float[] MeanEmbedding = new float[128];
        private const int MaxImageSide = 800;
        private const string ShapePredictorModelFile = "shape_predictor_68_face_landmarks.dat";
        private const string FaceRecognitionModelFile = "dlib_face_recognition_resnet_model_v1.dat";
        private const string DiagnosticLogPath = @"D:\test\facetest.log";

        private static readonly object _nativeLock = new();
        private static readonly object _logLock = new();

        private static FrontalFaceDetector? _faceDetector;
        private static ShapePredictor? _shapePredictor;
        private static LossMetric? _faceEncoder;

        public static bool EnableDiagnosticLogging { get; set; }

        private readonly Random _rand = new();

        public static void ResetDiagnosticLog()
        {
            lock (_logLock)
            {
                try
                {
                    string? dir = Path.GetDirectoryName(DiagnosticLogPath);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);
                    File.WriteAllText(DiagnosticLogPath, string.Empty);
                }
                catch
                {
                    // Ignore logging failures
                }
            }
        }

        public static void LogDiagnostic(string message)
        {
            if (!EnableDiagnosticLogging)
                return;

            lock (_logLock)
            {
                try
                {
                    string? dir = Path.GetDirectoryName(DiagnosticLogPath);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);

                    using var fs = new FileStream(DiagnosticLogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    using var sw = new StreamWriter(fs) { AutoFlush = true };
                    sw.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [T{Environment.CurrentManagedThreadId}] {message}");
                    sw.Flush();
                    fs.Flush(true);
                }
                catch
                {
                    // Ignore logging failures
                }
            }
        }

        private static string GetModelPath(string fileName)
        {
            string fullPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Models", fileName);
            if (!File.Exists(fullPath))
                throw new FileNotFoundException($"Missing required Dlib model file '{fileName}' at '{fullPath}'.", fullPath);
            return fullPath;
        }

        private static FrontalFaceDetector GetDetectorLocked(string tag)
        {
            if (_faceDetector == null)
            {
                LogDiagnostic($"[{tag}] BEFORE face detector load");
                _faceDetector = Dlib.GetFrontalFaceDetector();
                LogDiagnostic($"[{tag}] AFTER face detector load");
            }
            return _faceDetector;
        }

        private static ShapePredictor GetPredictorLocked(string tag)
        {
            if (_shapePredictor == null)
            {
                string modelPath = GetModelPath(ShapePredictorModelFile);
                LogDiagnostic($"[{tag}] BEFORE shape predictor load ({modelPath})");
                _shapePredictor = ShapePredictor.Deserialize(modelPath);
                LogDiagnostic($"[{tag}] AFTER shape predictor load");
            }
            return _shapePredictor;
        }

        private static LossMetric GetEncoderLocked(string tag)
        {
            if (_faceEncoder == null)
            {
                string modelPath = GetModelPath(FaceRecognitionModelFile);
                LogDiagnostic($"[{tag}] BEFORE recognition model load ({modelPath})");
                _faceEncoder = LossMetric.Deserialize(modelPath);
                LogDiagnostic($"[{tag}] AFTER recognition model load");
            }
            return _faceEncoder;
        }

        private sealed class PinnedDlibImage : IDisposable
        {
            private readonly Mat _continuousRgbMat;
            private readonly byte[] _pixelBuffer;
            private GCHandle _pinnedHandle;
            private bool _disposed;

            public Array2D<RgbPixel> DlibImage { get; }
            public double Scale { get; }

            public PinnedDlibImage(
                Array2D<RgbPixel> dlibImage,
                double scale,
                Mat continuousRgbMat,
                byte[] pixelBuffer,
                GCHandle pinnedHandle)
            {
                DlibImage = dlibImage;
                Scale = scale;
                _continuousRgbMat = continuousRgbMat;
                _pixelBuffer = pixelBuffer;
                _pinnedHandle = pinnedHandle;
            }

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;

                DlibImage.Dispose();
                if (_pinnedHandle.IsAllocated)
                    _pinnedHandle.Free();
                _continuousRgbMat.Dispose();
                GC.KeepAlive(_pixelBuffer);
            }
        }

        private static PinnedDlibImage CreatePinnedDlibImageLocked(Mat frame, string tag)
        {
            Mat? resizedMat = null;
            Mat? depthMat = null;
            Mat? rgbMat = null;
            Mat? continuousRgb = null;
            GCHandle pinnedHandle = default;
            Array2D<RgbPixel>? dlibImage = null;

            try
            {
                int origWidth = frame.Cols;
                int origHeight = frame.Rows;
                int maxSide = Math.Max(origWidth, origHeight);
                double scale = 1.0;
                Mat working = frame;

                if (maxSide > MaxImageSide)
                {
                    scale = (double)MaxImageSide / maxSide;
                    int targetWidth = Math.Clamp((int)Math.Round(origWidth * scale), 1, MaxImageSide);
                    int targetHeight = Math.Clamp((int)Math.Round(origHeight * scale), 1, MaxImageSide);
                    resizedMat = new Mat();
                    LogDiagnostic($"[{tag}] BEFORE resize ({origWidth}x{origHeight} -> {targetWidth}x{targetHeight})");
                    CvInvoke.Resize(frame, resizedMat, new DrawingSize(targetWidth, targetHeight), 0, 0, Inter.Area);
                    LogDiagnostic($"[{tag}] AFTER resize ({resizedMat.Cols}x{resizedMat.Rows})");
                    scale = (double)resizedMat.Cols / origWidth;
                    working = resizedMat;
                }
                else
                {
                    LogDiagnostic($"[{tag}] BEFORE resize (max side {maxSide} <= {MaxImageSide}, skipping)");
                    LogDiagnostic($"[{tag}] AFTER resize (kept {origWidth}x{origHeight})");
                }

                if (working.Depth != DepthType.Cv8U)
                {
                    depthMat = new Mat();
                    working.ConvertTo(depthMat, DepthType.Cv8U);
                    working = depthMat;
                }

                rgbMat = new Mat();
                LogDiagnostic($"[{tag}] BEFORE color conversion (channels={working.NumberOfChannels}, depth={working.Depth}, {working.Cols}x{working.Rows})");
                switch (working.NumberOfChannels)
                {
                    case 3:
                        CvInvoke.CvtColor(working, rgbMat, ColorConversion.Bgr2Rgb);
                        break;
                    case 4:
                        CvInvoke.CvtColor(working, rgbMat, ColorConversion.Bgra2Rgb);
                        break;
                    case 1:
                        CvInvoke.CvtColor(working, rgbMat, ColorConversion.Gray2Rgb);
                        break;
                    default:
                        throw new NotSupportedException($"Unsupported Mat channel count: {working.NumberOfChannels}.");
                }

                continuousRgb = rgbMat.Clone();
                LogDiagnostic($"[{tag}] AFTER color conversion (channels={continuousRgb.NumberOfChannels}, depth={continuousRgb.Depth}, {continuousRgb.Cols}x{continuousRgb.Rows}, step={continuousRgb.Step}, continuous={continuousRgb.IsContinuous})");

                int width = continuousRgb.Cols;
                int height = continuousRgb.Rows;
                int stride = continuousRgb.Step;
                if (width <= 0 || height <= 0 || stride < width * 3)
                    throw new InvalidOperationException($"Invalid converted Mat geometry: {width}x{height}, step={stride}.");

                byte[] pixelBuffer = new byte[stride * height];
                if (continuousRgb.IsContinuous)
                {
                    Marshal.Copy(continuousRgb.DataPointer, pixelBuffer, 0, pixelBuffer.Length);
                }
                else
                {
                    for (int row = 0; row < height; row++)
                    {
                        IntPtr rowPtr = IntPtr.Add(continuousRgb.DataPointer, row * stride);
                        Marshal.Copy(rowPtr, pixelBuffer, row * stride, stride);
                    }
                }
                GC.KeepAlive(continuousRgb);

                pinnedHandle = GCHandle.Alloc(pixelBuffer, GCHandleType.Pinned);

                LogDiagnostic($"[{tag}] BEFORE dlib image creation (width={width}, height={height}, stride={stride})");
                dlibImage = Dlib.LoadImageData<RgbPixel>(
                    ImagePixelFormat.Rgb,
                    pixelBuffer,
                    (uint)height,
                    (uint)width,
                    (uint)stride);
                LogDiagnostic($"[{tag}] AFTER dlib image creation ({dlibImage.Columns}x{dlibImage.Rows})");

                var result = new PinnedDlibImage(dlibImage, scale, continuousRgb, pixelBuffer, pinnedHandle);
                continuousRgb = null;
                pinnedHandle = default;
                dlibImage = null;
                return result;
            }
            finally
            {
                dlibImage?.Dispose();
                if (pinnedHandle.IsAllocated)
                    pinnedHandle.Free();
                continuousRgb?.Dispose();
                rgbMat?.Dispose();
                depthMat?.Dispose();
                resizedMat?.Dispose();
            }
        }

        private static DlibRect[] DetectDlibFacesLocked(Array2D<RgbPixel> dlibImage, string tag)
        {
            var detector = GetDetectorLocked(tag);
            LogDiagnostic($"[{tag}] BEFORE face detector run");
            DlibRect[] faces = detector.Operator(dlibImage);
            LogDiagnostic($"[{tag}] AFTER face detector run (faces={faces.Length})");
            return faces;
        }

        private static DlibRect? PickLargestDlibFace(DlibRect[] faces)
        {
            if (faces.Length == 0)
                return null;

            DlibRect largest = faces[0];
            ulong maxArea = (ulong)largest.Width * largest.Height;
            for (int i = 1; i < faces.Length; i++)
            {
                ulong area = (ulong)faces[i].Width * faces[i].Height;
                if (area > maxArea)
                {
                    maxArea = area;
                    largest = faces[i];
                }
            }
            return largest;
        }

        private static DrawingRect ToDrawingRectangle(DlibRect rect, double scale, int maxWidth, int maxHeight)
        {
            if (scale <= 0.0 || Math.Abs(scale - 1.0) < 1e-9)
                return new DrawingRect(rect.Left, rect.Top, (int)rect.Width, (int)rect.Height);

            double inv = 1.0 / scale;
            int x = Math.Clamp((int)Math.Round(rect.Left * inv), 0, maxWidth);
            int y = Math.Clamp((int)Math.Round(rect.Top * inv), 0, maxHeight);
            int w = Math.Max(1, (int)Math.Round(rect.Width * inv));
            int h = Math.Max(1, (int)Math.Round(rect.Height * inv));
            return new DrawingRect(x, y, w, h);
        }

        /// <summary>
        /// Detects all frontal faces in an Emgu.CV Mat frame.
        /// </summary>
        public List<DrawingRect> DetectFaces(Mat frame)
        {
            var results = new List<DrawingRect>();
            if (frame == null || frame.IsEmpty)
                return results;

            lock (_nativeLock)
            {
                using var pinned = CreatePinnedDlibImageLocked(frame, "DetectFaces");
                DlibRect[] faces = DetectDlibFacesLocked(pinned.DlibImage, "DetectFaces");
                for (int i = 0; i < faces.Length; i++)
                {
                    results.Add(ToDrawingRectangle(faces[i], pinned.Scale, frame.Cols, frame.Rows));
                }
            }
            return results;
        }

        /// <summary>
        /// Detects the largest face and its 68 facial landmarks in an Emgu.CV Mat frame.
        /// </summary>
        public (DrawingRect? face, DrawingPoint[]? landmarks) DetectLargestFace(Mat frame)
        {
            if (frame == null || frame.IsEmpty)
                return (null, null);

            lock (_nativeLock)
            {
                using var pinned = CreatePinnedDlibImageLocked(frame, "DetectLargestFace");
                DlibRect? largest = PickLargestDlibFace(DetectDlibFacesLocked(pinned.DlibImage, "DetectLargestFace"));
                if (largest is null)
                    return (null, null);

                var predictor = GetPredictorLocked("DetectLargestFace");
                LogDiagnostic("[DetectLargestFace] BEFORE shape predictor run");
                using FullObjectDetection shape = predictor.Detect(pinned.DlibImage, largest.Value);
                LogDiagnostic($"[DetectLargestFace] AFTER shape predictor run (parts={shape.Parts})");

                double inv = pinned.Scale > 0.0 && Math.Abs(pinned.Scale - 1.0) >= 1e-9 ? 1.0 / pinned.Scale : 1.0;
                var landmarks = new DrawingPoint[shape.Parts];
                for (uint i = 0; i < shape.Parts; i++)
                {
                    DlibPoint pt = shape.GetPart(i);
                    landmarks[i] = new DrawingPoint(
                        (int)Math.Round(pt.X * inv),
                        (int)Math.Round(pt.Y * inv));
                }

                return (ToDrawingRectangle(largest.Value, pinned.Scale, frame.Cols, frame.Rows), landmarks);
            }
        }

        private static float[]? GetEmbeddingFromDlibImageLocked(Array2D<RgbPixel> dlibImage, string tag)
        {
            DlibRect? largest = PickLargestDlibFace(DetectDlibFacesLocked(dlibImage, tag));
            if (largest is null)
                return null;

            var predictor = GetPredictorLocked(tag);
            LogDiagnostic($"[{tag}] BEFORE shape predictor run");
            using FullObjectDetection shape = predictor.Detect(dlibImage, largest.Value);
            LogDiagnostic($"[{tag}] AFTER shape predictor run (parts={shape.Parts})");

            var encoder = GetEncoderLocked(tag);

            LogDiagnostic($"[{tag}] BEFORE compute descriptor");
            using ChipDetails chipDetails = Dlib.GetFaceChipDetails(shape, 150, 0.25);
            using Array2D<RgbPixel> faceChip = Dlib.ExtractImageChip<RgbPixel>(dlibImage, chipDetails, InterpolationTypes.Bilinear);
            using var faceMatrix = new Matrix<RgbPixel>(faceChip);
            using var descriptors = encoder.Operator(faceMatrix);
            if (descriptors.Count == 0)
            {
                LogDiagnostic($"[{tag}] AFTER compute descriptor (descriptors=0)");
                return null;
            }

            using var descriptor = descriptors[0];
            float[] embedding = descriptor.ToArray();
            LogDiagnostic($"[{tag}] AFTER compute descriptor (dim={embedding.Length})");
            return embedding;
        }

        /// <summary>
        /// Computes a 128-d face embedding for the largest detected face, or null if no face is found.
        /// </summary>
        public float[]? GetEmbedding(Mat frame)
        {
            if (frame == null || frame.IsEmpty)
                return null;

            lock (_nativeLock)
            {
                using var pinned = CreatePinnedDlibImageLocked(frame, "Emgu->Dlib");
                return GetEmbeddingFromDlibImageLocked(pinned.DlibImage, "Emgu->Dlib");
            }
        }

        /// <summary>
        /// Diagnostic helper that loads an image via Dlib.LoadImage and runs the same detect/embedding path.
        /// </summary>
        public float[]? GetEmbeddingFromDlibLoader(string imagePath, string tag = "Dlib.LoadImage")
        {
            if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
                throw new FileNotFoundException($"Image not found: {imagePath}", imagePath);

            lock (_nativeLock)
            {
                LogDiagnostic($"[{tag}] BEFORE dlib image creation (Dlib.LoadImage<RgbPixel>: {imagePath})");
                using Array2D<RgbPixel> dlibImage = Dlib.LoadImage<RgbPixel>(imagePath);
                LogDiagnostic($"[{tag}] AFTER dlib image creation ({dlibImage.Columns}x{dlibImage.Rows})");
                return GetEmbeddingFromDlibImageLocked(dlibImage, tag);
            }
        }

        /// <summary>
        /// Crops the face region from the frame with optional pixel padding, clamped to frame bounds.
        /// </summary>
        public Mat? CropFace(Mat frame, DrawingRect face, int padding = 20)
        {
            if (frame == null || frame.IsEmpty || face.Width <= 0 || face.Height <= 0)
                return null;

            int x1 = Math.Max(0, face.X - padding);
            int y1 = Math.Max(0, face.Y - padding);
            int x2 = Math.Min(frame.Cols, face.Right + padding);
            int y2 = Math.Min(frame.Rows, face.Bottom + padding);
            if (x2 <= x1 || y2 <= y1)
                return null;

            var roi = new DrawingRect(x1, y1, x2 - x1, y2 - y1);
            using var subMat = new Mat(frame, roi);
            return subMat.Clone();
        }

        private static void ValidateEmbeddingPair(float[] a, float[] b)
        {
            if (a == null || b == null || a.Length == 0 || b.Length == 0)
                throw new ArgumentException("Vectors must not be null or empty.");
        }

        private static bool HasMeanEmbedding()
        {
            if (MeanEmbedding.Length < 128)
                return false;

            for (int i = 0; i < MeanEmbedding.Length; i++)
            {
                if (MeanEmbedding[i] != 0f)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Computes Euclidean (L2) distance between two 128-d face embedding vectors.
        /// </summary>
        public double EuclideanDistance(float[] a, float[] b)
        {
            ValidateEmbeddingPair(a, b);
            int len = Math.Min(a.Length, b.Length);
            double sumSquares = 0.0;

            for (int i = 0; i < len; i++)
            {
                double diff = a[i] - b[i];
                sumSquares += diff * diff;
            }

            return Math.Sqrt(sumSquares);
        }

        /// <summary>
        /// Subtracts the configured dataset mean embedding from both vectors and computes cosine similarity.
        /// Falls back to plain cosine similarity when MeanEmbedding is still all zeros.
        /// </summary>
        public double CenteredCosine(float[] a, float[] b)
        {
            ValidateEmbeddingPair(a, b);
            if (!HasMeanEmbedding())
                return ComputeCosineSimilarity(a, b);

            int len = Math.Min(a.Length, Math.Min(b.Length, MeanEmbedding.Length));
            double dotProduct = 0.0;
            double normA = 0.0;
            double normB = 0.0;

            for (int i = 0; i < len; i++)
            {
                double ca = a[i] - MeanEmbedding[i];
                double cb = b[i] - MeanEmbedding[i];
                dotProduct += ca * cb;
                normA += ca * ca;
                normB += cb * cb;
            }

            if (normA <= 0.0 || normB <= 0.0)
                return 0.0;

            return Math.Clamp(dotProduct / (Math.Sqrt(normA) * Math.Sqrt(normB)), -1.0, 1.0);
        }

        /// <summary>
        /// Compares two 128-d embeddings using Euclidean distance, raw cosine, and centered cosine.
        /// </summary>
        public MatchResult Compare(float[] a, float[] b)
        {
            double distance = EuclideanDistance(a, b);
            double cosine = ComputeCosineSimilarity(a, b);
            double centeredCosine = CenteredCosine(a, b);
            bool isMatch = distance <= AppSettings.MatchDistanceThreshold;

            Debug.WriteLine($"[FaceBiometricService] Distance: {distance:F4}, Cosine: {cosine:F4}, CenteredCosine: {centeredCosine:F4}, IsMatch: {isMatch}");
            return new MatchResult(distance, cosine, centeredCosine, isMatch);
        }

        /// <summary>
        /// Computes Cosine Similarity between two 128-d face embedding vectors.
        /// Formula: S_C = (u . v) / (||u|| * ||v||)
        /// Range: -1.0 to 1.0 (typical normalized face embeddings: 0.0 to 1.0)
        /// </summary>
        public double ComputeCosineSimilarity(float[] vectorU, float[] vectorV)
        {
            ValidateEmbeddingPair(vectorU, vectorV);

            int len = Math.Min(vectorU.Length, vectorV.Length);
            double dotProduct = 0.0;
            double normU = 0.0;
            double normV = 0.0;

            for (int i = 0; i < len; i++)
            {
                dotProduct += vectorU[i] * vectorV[i];
                normU += vectorU[i] * vectorU[i];
                normV += vectorV[i] * vectorV[i];
            }

            if (normU <= 0.0 || normV <= 0.0)
                return 0.0;

            double similarity = dotProduct / (Math.Sqrt(normU) * Math.Sqrt(normV));
            return Math.Clamp(similarity, 0.0, 1.0);
        }

        /// <summary>
        /// Verifies live face embedding against stored passport/NADRA reference embedding.
        /// </summary>
        public BiometricVerificationResult VerifyFaceMatch(float[] liveEmbedding, float[] storedEmbedding, bool simulateBlink = true)
        {
            MatchResult match = Compare(liveEmbedding, storedEmbedding);
            bool isMatch = match.IsMatch;

            return new BiometricVerificationResult
            {
                CosineSimilarityScore = Math.Round(match.Cosine, 3),
                Distance = Math.Round(match.Distance, 4),
                CenteredCosine = Math.Round(match.CenteredCosine, 4),
                IsMatch = isMatch,
                Threshold = AppSettings.MatchDistanceThreshold,
                LivenessPassed = simulateBlink,
                BlinkDetected = simulateBlink,
                QualityAssessment = match.Distance <= 0.45 ? "High Confidence Match" :
                                    isMatch ? "Acceptable Match" : "Significant Feature Divergence",
                FeedbackMessage = isMatch
                    ? "Biometric Identity Confirmed."
                    : $"Biometric Distance Exceeds Threshold ({AppSettings.MatchDistanceThreshold:F2})."
            };
        }

        /// <summary>
        /// Generates deterministic 128-d synthetic vector based on seed/identity string,
        /// with optional noise to simulate camera lighting/angle variations.
        /// </summary>
        public float[] GenerateEmbedding(string identityKey, double noiseFactor = 0.05)
        {
            int seed = identityKey.GetHashCode();
            var prng = new Random(seed);
            float[] vector = new float[128];
            float sumSquares = 0f;

            for (int i = 0; i < 128; i++)
            {
                // Box-Muller gaussian noise
                double u1 = 1.0 - prng.NextDouble();
                double u2 = 1.0 - prng.NextDouble();
                double randStdNormal = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);

                if (noiseFactor > 0)
                {
                    double noise = (_rand.NextDouble() * 2 - 1) * noiseFactor;
                    randStdNormal += noise;
                }

                vector[i] = (float)randStdNormal;
                sumSquares += vector[i] * vector[i];
            }

            // Normalize vector to unit length
            float norm = (float)Math.Sqrt(sumSquares);
            for (int i = 0; i < 128; i++)
            {
                vector[i] /= norm;
            }

            return vector;
        }

        /// <summary>
        /// Generates an intentionally mismatched vector (e.g. impostor trying to use another passport).
        /// </summary>
        public float[] GenerateImpostorEmbedding()
        {
            return GenerateEmbedding("IMPOSTOR_" + Guid.NewGuid().ToString("N"));
        }
    }
}
