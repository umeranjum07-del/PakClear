using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using PakClear.DSA.HashTable;
using PakClear.Models;

namespace PakClear.Services.Ecl
{
    public sealed class BenchmarkResult
    {
        public int N { get; init; }
        public double HashMicros { get; init; }
        public double LinearMicros { get; init; }
        public int HashLookups { get; init; }
        public int LinearLookups { get; init; }
        public double Speedup => HashMicros > 0 ? LinearMicros / HashMicros : 0;
    }

    /// <summary>Compares the project's chained hash table (O(1) average) with a linear scan of a List (O(N)).</summary>
    public static class EclBenchmarkService
    {
        public static readonly int[] Sizes = { 1_000, 10_000, 100_000, 1_000_000 };
        private const int HashLookupCount = 10_000;

        public static Task<List<BenchmarkResult>> RunAsync(IProgress<(int Percent, string Text)> progress, CancellationToken cancellationToken)
        {
            return Task.Run(() =>
            {
                var results = new List<BenchmarkResult>();
                for (int i = 0; i < Sizes.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int n = Sizes[i];
                    progress.Report((i * 100 / Sizes.Length, $"Building {n:N0} records and timing lookups..."));
                    results.Add(RunOne(n));
                }
                progress.Report((100, "Benchmark finished."));
                return results;
            }, cancellationToken);
        }

        private static BenchmarkResult RunOne(int n)
        {
            var entries = new List<EclWatchlistEntry>(n);
            var table = new CustomHashTable<string, EclWatchlistEntry>(67);

            for (int i = 0; i < n; i++)
            {
                var e = new EclWatchlistEntry { PassportNumber = "BM" + i.ToString("D8"), FullName = "Synthetic" };
                entries.Add(e);
                table.Insert(e.PassportNumber, e);
            }

            // 50% existing passports, 50% missing ones (fixed seed so runs are comparable)
            var rng = new Random(2026);
            var keys = new string[HashLookupCount];
            for (int j = 0; j < keys.Length; j++)
            {
                keys[j] = (j % 2 == 0)
                    ? "BM" + rng.Next(n).ToString("D8")
                    : "ZZ" + rng.Next(n).ToString("D8");
            }

            int found = 0;

            // warm-up so the JIT does not distort the first measurement
            for (int j = 0; j < 200; j++)
            {
                if (table.TryGet(keys[j], out _)) found++;
            }

            var sw = Stopwatch.StartNew();
            for (int j = 0; j < keys.Length; j++)
            {
                if (table.TryGet(keys[j], out _)) found++;
            }
            sw.Stop();
            double hashMicros = sw.Elapsed.TotalMilliseconds * 1000.0 / keys.Length;

            // Linear scan is O(N): use fewer lookups at large N so the run finishes (the result is an average per lookup).
            int linearLookups = Math.Clamp(100_000_000 / n, 50, HashLookupCount);
            sw.Restart();
            for (int j = 0; j < linearLookups; j++)
            {
                string key = keys[j];
                for (int k = 0; k < entries.Count; k++)
                {
                    if (string.Equals(entries[k].PassportNumber, key, StringComparison.Ordinal))
                    {
                        found++;
                        break;
                    }
                }
            }
            sw.Stop();
            double linearMicros = sw.Elapsed.TotalMilliseconds * 1000.0 / linearLookups;

            GC.KeepAlive(found);
            return new BenchmarkResult
            {
                N = n,
                HashMicros = hashMicros,
                LinearMicros = linearMicros,
                HashLookups = keys.Length,
                LinearLookups = linearLookups
            };
        }
    }
}
