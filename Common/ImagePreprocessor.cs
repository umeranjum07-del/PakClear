using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PakClear.Common
{
    /// <summary>
    /// Image preprocessing helpers for document OCR (grayscale conversion and Otsu adaptive thresholding).
    /// Uses fast LockBits pixel buffers without external native dependencies.
    /// </summary>
    public static class ImagePreprocessor
    {
        /// <summary>
        /// Converts a source bitmap to 8-bit luminance grayscale (stored in 24bpp RGB for broad Tesseract/WPF compatibility).
        /// </summary>
        public static Bitmap ToGrayscale(Bitmap source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));

            var dest = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
            using var normalized = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(normalized))
            {
                g.DrawImage(source, 0, 0, source.Width, source.Height);
            }

            var rect = new Rectangle(0, 0, normalized.Width, normalized.Height);
            var srcData = normalized.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            var dstData = dest.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);

            try
            {
                int bytes = Math.Abs(srcData.Stride) * normalized.Height;
                byte[] buffer = new byte[bytes];
                Marshal.Copy(srcData.Scan0, buffer, 0, bytes);

                for (int y = 0; y < normalized.Height; y++)
                {
                    int rowOffset = y * srcData.Stride;
                    for (int x = 0; x < normalized.Width; x++)
                    {
                        int idx = rowOffset + x * 3;
                        byte b = buffer[idx];
                        byte g = buffer[idx + 1];
                        byte r = buffer[idx + 2];
                        byte gray = (byte)(0.299 * r + 0.587 * g + 0.114 * b);
                        buffer[idx] = gray;
                        buffer[idx + 1] = gray;
                        buffer[idx + 2] = gray;
                    }
                }

                Marshal.Copy(buffer, 0, dstData.Scan0, bytes);
            }
            finally
            {
                normalized.UnlockBits(srcData);
                dest.UnlockBits(dstData);
            }

            return dest;
        }

        /// <summary>
        /// Applies Otsu global binarization to a bitmap (converting to grayscale first).
        /// </summary>
        public static Bitmap ApplyOtsuThreshold(Bitmap source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));

            using var gray = ToGrayscale(source);
            var rect = new Rectangle(0, 0, gray.Width, gray.Height);
            var srcData = gray.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            var dest = new Bitmap(gray.Width, gray.Height, PixelFormat.Format24bppRgb);
            var dstData = dest.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);

            try
            {
                int bytes = Math.Abs(srcData.Stride) * gray.Height;
                byte[] buffer = new byte[bytes];
                Marshal.Copy(srcData.Scan0, buffer, 0, bytes);

                int[] histogram = new int[256];
                int totalPixels = gray.Width * gray.Height;

                for (int y = 0; y < gray.Height; y++)
                {
                    int rowOffset = y * srcData.Stride;
                    for (int x = 0; x < gray.Width; x++)
                    {
                        byte lum = buffer[rowOffset + x * 3];
                        histogram[lum]++;
                    }
                }

                int threshold = ComputeOtsuThreshold(histogram, totalPixels);

                for (int y = 0; y < gray.Height; y++)
                {
                    int rowOffset = y * srcData.Stride;
                    for (int x = 0; x < gray.Width; x++)
                    {
                        int idx = rowOffset + x * 3;
                        byte bin = buffer[idx] > threshold ? (byte)255 : (byte)0;
                        buffer[idx] = bin;
                        buffer[idx + 1] = bin;
                        buffer[idx + 2] = bin;
                    }
                }

                Marshal.Copy(buffer, 0, dstData.Scan0, bytes);
            }
            finally
            {
                gray.UnlockBits(srcData);
                dest.UnlockBits(dstData);
            }

            return dest;
        }

        /// <summary>
        /// Standard OCR preprocessing pipeline: grayscale conversion followed by Otsu binarization.
        /// </summary>
        public static Bitmap PreprocessForOcr(Bitmap source)
        {
            return ApplyOtsuThreshold(source);
        }

        private static int ComputeOtsuThreshold(int[] histogram, int totalPixels)
        {
            if (totalPixels <= 0) return 128;

            double sum = 0;
            for (int t = 0; t < 256; t++)
                sum += t * histogram[t];

            double sumB = 0;
            int weightB = 0;
            double maxVariance = -1;
            int threshold = 128;

            for (int t = 0; t < 256; t++)
            {
                weightB += histogram[t];
                if (weightB == 0) continue;

                int weightF = totalPixels - weightB;
                if (weightF == 0) break;

                sumB += t * histogram[t];
                double meanB = sumB / weightB;
                double meanF = (sum - sumB) / weightF;

                double betweenVariance = (double)weightB * weightF * (meanB - meanF) * (meanB - meanF);
                if (betweenVariance > maxVariance)
                {
                    maxVariance = betweenVariance;
                    threshold = t;
                }
            }

            return threshold;
        }
    }
}
