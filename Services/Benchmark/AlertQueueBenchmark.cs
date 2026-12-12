using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using PakClear.DSA.PriorityQueue;
using PakClear.Models;
using PakClear.Services.Audit;

namespace PakClear.Services.Benchmark
{
    public class BenchmarkRowResult
    {
        public int Size { get; set; }
        public string SizeDisplay => Size.ToString("N0", CultureInfo.InvariantCulture);

        public double HeapMeanMs { get; set; }
        public double HeapP95Ms { get; set; }
        public int HeapRuns { get; set; }

        public double ListMeanMs { get; set; }
        public double ListP95Ms { get; set; }
        public int ListRuns { get; set; }
        public bool IsListEstimated { get; set; }

        public double SpeedupFactor { get; set; }
        public string Notes { get; set; } = string.Empty;

        public string HeapSummaryDisplay => $"{HeapMeanMs:F2}";
        public string HeapP95Display => $"P95: {HeapP95Ms:F2}";

        public string ListSummaryDisplay => IsListEstimated ? $"{ListMeanMs:N0}*" : $"{ListMeanMs:F2}";
        public string ListP95Display => IsListEstimated ? $"P95: {ListP95Ms:N0}*" : $"P95: {ListP95Ms:F2}";

        public string SpeedupDisplay => SpeedupFactor >= 100
            ? $"{SpeedupFactor:N0}x"
            : $"{SpeedupFactor:F1}x";
    }

    public class MachineEnvironmentInfo
    {
        public string CpuName { get; set; } = "Unknown CPU";
        public int LogicalCores { get; set; }
        public string TotalRam { get; set; } = "Unknown";
        public string OperatingSystem { get; set; } = string.Empty;
        public string DotNetVersion { get; set; } = string.Empty;
        public DateTime TimestampUtc { get; set; }

        public static MachineEnvironmentInfo Capture()
        {
            string cpuName = "Unknown CPU";
            try
            {
                if (OperatingSystemIsWindows())
                {
                    object? regVal = Registry.GetValue(
                        @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                        "ProcessorNameString",
                        null);
                    if (regVal is string s && !string.IsNullOrWhiteSpace(s))
                    {
                        cpuName = s.Trim();
                    }
                }
            }
            catch
            {
                cpuName = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "Unknown CPU";
            }

            long totalRamBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            double totalRamGb = totalRamBytes / (1024.0 * 1024.0 * 1024.0);

            return new MachineEnvironmentInfo
            {
                CpuName = cpuName,
                LogicalCores = Environment.ProcessorCount,
                TotalRam = totalRamBytes > 0 ? $"{totalRamGb:F1} GB" : "Unknown",
                OperatingSystem = $"{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})",
                DotNetVersion = RuntimeInformation.FrameworkDescription,
                TimestampUtc = DateTime.UtcNow
            };
        }

        private static bool OperatingSystemIsWindows() =>
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
    }

    public class BenchmarkReport
    {
        public MachineEnvironmentInfo Machine { get; set; } = new();
        public List<BenchmarkRowResult> Rows { get; set; } = new();
        public string SummarySentence { get; set; } = string.Empty;
    }

    /// <summary>
    /// Benchmarks CustomMaxHeap (AlertPriorityQueueService) vs a naive List&lt;AlertCase&gt;
    /// re-sorted after every insert across 1,000, 10,000, and 100,000 alerts.
    /// </summary>
    public class AlertQueueBenchmark
    {
        private const int ListSampleSizeFor100K = 5_000;

        public BenchmarkReport Run(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            MachineEnvironmentInfo machine = MachineEnvironmentInfo.Capture();
            var rows = new List<BenchmarkRowResult>();

            progress?.Report("Warming up JIT...");
            WarmUp();

            // 1. Size 1,000 (small: repeat many times)
            rows.Add(RunSize(
                size: 1_000,
                heapRuns: 30,
                listRuns: 20,
                estimateList: false,
                progress,
                cancellationToken));

            // 2. Size 10,000 (medium: repeat heap 15 times, list 3 times)
            rows.Add(RunSize(
                size: 10_000,
                heapRuns: 15,
                listRuns: 3,
                estimateList: false,
                progress,
                cancellationToken));

            // 3. Size 100,000 (large: heap 5 times; list estimated from 5,000-item sample)
            rows.Add(RunSize(
                size: 100_000,
                heapRuns: 5,
                listRuns: 3,
                estimateList: true,
                progress,
                cancellationToken));

            BenchmarkRowResult row100K = rows[^1];
            string speedupText = row100K.SpeedupFactor >= 100
                ? $"{row100K.SpeedupFactor:N0}"
                : $"{row100K.SpeedupFactor:F1}";

            string summary =
                $"Heap is {speedupText} times faster at 100,000 alerts " +
                $"(Heap: {row100K.HeapMeanMs:F1} ms vs List*: ~{row100K.ListMeanMs:N0} ms; " +
                $"*List at 100,000 is estimated from a {ListSampleSizeFor100K:N0}-alert O(N² log N) sample).";

            progress?.Report("Benchmark complete.");

            return new BenchmarkReport
            {
                Machine = machine,
                Rows = rows,
                SummarySentence = summary
            };
        }

        private static void WarmUp()
        {
            AlertCase[] warm = GenerateAlerts(200, seed: 1);
            RunHeapOnce(warm);
            RunSortedListOnce(warm);
        }

        private static BenchmarkRowResult RunSize(
            int size,
            int heapRuns,
            int listRuns,
            bool estimateList,
            IProgress<string>? progress,
            CancellationToken cancellationToken)
        {
            var heapTimes = new List<double>(heapRuns);
            for (int r = 0; r < heapRuns; r++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report($"Size {size:N0}: Heap run {r + 1}/{heapRuns}...");

                AlertCase[] data = GenerateAlerts(size, seed: 1000 + size + r);
                if (size >= 100_000) GC.Collect();

                heapTimes.Add(RunHeapOnce(data));
            }

            var listTimes = new List<double>(listRuns);
            int actualListSize = estimateList ? ListSampleSizeFor100K : size;

            // Exact O(N^2 log N) scaling ratio when estimating 100,000 from 5,000 sample
            double scaleFactor = estimateList
                ? Math.Pow(size / (double)actualListSize, 2.0) * (Math.Log2(size) / Math.Log2(actualListSize))
                : 1.0;

            for (int r = 0; r < listRuns; r++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string label = estimateList
                    ? $"Size {size:N0}: List sample ({actualListSize:N0}) run {r + 1}/{listRuns}..."
                    : $"Size {size:N0}: List run {r + 1}/{listRuns}...";
                progress?.Report(label);

                AlertCase[] data = GenerateAlerts(actualListSize, seed: 2000 + size + r);
                double measuredMs = RunSortedListOnce(data);
                listTimes.Add(measuredMs * scaleFactor);
            }

            double heapMean = heapTimes.Average();
            double heapP95 = ComputePercentile95(heapTimes);
            double listMean = listTimes.Average();
            double listP95 = ComputePercentile95(listTimes);
            double speedup = listMean / Math.Max(heapMean, 0.001);

            string notes = estimateList
                ? $"List estimated from {actualListSize:N0}-alert sample via O(N^2 log N) scaling"
                : "Direct measurement (insert all + dequeue all)";

            return new BenchmarkRowResult
            {
                Size = size,
                HeapMeanMs = heapMean,
                HeapP95Ms = heapP95,
                HeapRuns = heapRuns,
                ListMeanMs = listMean,
                ListP95Ms = listP95,
                ListRuns = listRuns,
                IsListEstimated = estimateList,
                SpeedupFactor = speedup,
                Notes = notes
            };
        }

        private static double RunHeapOnce(AlertCase[] items)
        {
            var queue = new AlertPriorityQueueService();
            var sw = Stopwatch.StartNew();

            for (int i = 0; i < items.Length; i++)
            {
                queue.Enqueue(items[i]);
            }

            while (queue.DequeueHighest() != null)
            {
            }

            sw.Stop();
            return sw.Elapsed.TotalMilliseconds;
        }

        private static double RunSortedListOnce(AlertCase[] items)
        {
            var list = new List<AlertCase>(items.Length);
            var sw = Stopwatch.StartNew();

            for (int i = 0; i < items.Length; i++)
            {
                list.Add(items[i]);
                list.Sort(); // Re-sort after every insert: O(N log N) per insert -> O(N^2 log N) total
            }

            while (list.Count > 0)
            {
                // AlertCase.CompareTo places highest priority at index 0
                list.RemoveAt(0);
            }

            sw.Stop();
            return sw.Elapsed.TotalMilliseconds;
        }

        private static AlertCase[] GenerateAlerts(int count, int seed)
        {
            var rng = new Random(seed);
            var severities = new[]
            {
                AlertSeverity.Info,
                AlertSeverity.Warning,
                AlertSeverity.High,
                AlertSeverity.Critical
            };

            DateTime baseTime = new(2026, 12, 3, 10, 0, 0);
            var items = new AlertCase[count];

            for (int i = 0; i < count; i++)
            {
                items[i] = new AlertCase
                {
                    CaseId = $"BM-{i:D6}",
                    Severity = severities[rng.Next(severities.Length)],
                    Timestamp = baseTime.AddMilliseconds(rng.Next(0, 3_600_000))
                };
            }

            return items;
        }

        public static double ComputePercentile95(IReadOnlyList<double> samples)
        {
            if (samples.Count == 0) return 0;
            if (samples.Count == 1) return samples[0];

            var sorted = samples.OrderBy(x => x).ToList();
            double position = 0.95 * (sorted.Count - 1);
            int lowerIndex = (int)Math.Floor(position);
            int upperIndex = (int)Math.Ceiling(position);

            if (lowerIndex == upperIndex)
                return sorted[lowerIndex];

            double fraction = position - lowerIndex;
            return sorted[lowerIndex] + fraction * (sorted[upperIndex] - sorted[lowerIndex]);
        }

        public void ExportToCsv(string filePath, BenchmarkReport report)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("File path is required.", nameof(filePath));
            if (report == null)
                throw new ArgumentNullException(nameof(report));

            var sb = new StringBuilder();

            // Machine Information Section
            sb.AppendLine("MachineInfoKey,MachineInfoValue");
            sb.AppendLine($"CPU,{AuditExportService.EscapeCsv(report.Machine.CpuName)}");
            sb.AppendLine($"LogicalCores,{report.Machine.LogicalCores.ToString(CultureInfo.InvariantCulture)}");
            sb.AppendLine($"TotalRAM,{AuditExportService.EscapeCsv(report.Machine.TotalRam)}");
            sb.AppendLine($"OperatingSystem,{AuditExportService.EscapeCsv(report.Machine.OperatingSystem)}");
            sb.AppendLine($"DotNetVersion,{AuditExportService.EscapeCsv(report.Machine.DotNetVersion)}");
            sb.AppendLine($"DateUTC,{AuditExportService.EscapeCsv(report.Machine.TimestampUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))}");
            sb.AppendLine();

            // Results Table
            sb.AppendLine("Size,HeapMeanMs,HeapP95Ms,HeapRuns,ListMeanMs,ListP95Ms,ListRuns,ListEstimated,SpeedupFactor,Notes");
            foreach (var row in report.Rows)
            {
                sb.AppendLine(string.Join(",",
                    row.Size.ToString(CultureInfo.InvariantCulture),
                    row.HeapMeanMs.ToString("F3", CultureInfo.InvariantCulture),
                    row.HeapP95Ms.ToString("F3", CultureInfo.InvariantCulture),
                    row.HeapRuns.ToString(CultureInfo.InvariantCulture),
                    row.ListMeanMs.ToString("F3", CultureInfo.InvariantCulture),
                    row.ListP95Ms.ToString("F3", CultureInfo.InvariantCulture),
                    row.ListRuns.ToString(CultureInfo.InvariantCulture),
                    row.IsListEstimated ? "YES" : "NO",
                    row.SpeedupFactor.ToString("F2", CultureInfo.InvariantCulture),
                    AuditExportService.EscapeCsv(row.Notes)));
            }

            sb.AppendLine();
            sb.AppendLine($"Summary,{AuditExportService.EscapeCsv(report.SummarySentence)}");

            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
    }
}