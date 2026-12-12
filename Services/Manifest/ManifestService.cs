using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PakClear.Common;
using PakClear.Database.Repositories;
using PakClear.DSA.BTree;
using PakClear.DSA.MinHeap;
using PakClear.DSA.Queue;
using PakClear.Models;

namespace PakClear.Services.Manifest
{
    /// <summary>
    /// Benchmark metrics comparing Module D B-Tree lookup against Linear Scan and SortedDictionary.
    /// </summary>
    public class BTreeBenchmarkResult
    {
        public int RecordCount { get; set; }
        public double BTreeAverageMicroseconds { get; set; }
        public double BTreeP95Microseconds { get; set; }
        public double LinearScanAverageMicroseconds { get; set; }
        public double SortedDictionaryAverageMicroseconds { get; set; }
        public double SpeedupVsLinear { get; set; }
    }

    /// <summary>
    /// Module D Manifest &amp; Gate Operations Service implementing <see cref="IManifestService"/>.
    /// Backed by two hand-written B-Trees (PNR and Passport), a Min-Heap for next departures,
    /// per-gate linked-list FIFO queues, and <see cref="ManifestRepository"/>.
    /// </summary>
    public class ManifestService : IManifestService
    {
        private readonly ManifestRepository _repository;
        private readonly BTree<string, FlightManifest> _pnrTree = new(minimumDegree: 3);
        private readonly BTree<string, List<FlightManifest>> _passportTree = new(minimumDegree: 3);
        private readonly CustomMinHeap<FlightDepartureItem> _departureHeap = new();
        private readonly object _indexLock = new();

        // Fixed 4-gate FIFO queues (no built-in Dictionary used in DSA path)
        private readonly (string GateId, CustomFifoQueue<GateQueuePassenger> Queue)[] _gateQueues =
        {
            ("Gate A1", new CustomFifoQueue<GateQueuePassenger>()),
            ("Gate A2", new CustomFifoQueue<GateQueuePassenger>()),
            ("Gate A3", new CustomFifoQueue<GateQueuePassenger>()),
            ("Gate A4", new CustomFifoQueue<GateQueuePassenger>())
        };

        private List<FlightManifest> _cachedManifests = new();

        public ManifestRepository Repository => _repository;
        public int PnrTreeHeight => _pnrTree.Height;
        public int PnrTreeNodeCount => _pnrTree.NodeCount;
        public int IndexedBookingCount => _pnrTree.Count;

        public event EventHandler<ManifestChangedEventArgs>? ManifestChanged;

        public ManifestService(ManifestRepository? repository = null)
        {
            _repository = repository ?? new ManifestRepository();
            _repository.ManifestChanged += OnRepositoryManifestChanged;
            RebuildIndexesFromRecords(_repository.GetAllAsync().GetAwaiter().GetResult());
        }

        private async void OnRepositoryManifestChanged(object? sender, ManifestChangedEventArgs e)
        {
            await ReloadAsync().ConfigureAwait(false);
            ManifestChanged?.Invoke(this, e);
        }

        public async Task ReloadAsync(CancellationToken cancellationToken = default)
        {
            var records = await _repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
            RebuildIndexesFromRecords(records);
        }

        public void RebuildIndexesFromRecords(IEnumerable<FlightManifest> records)
        {
            var list = records.ToList();
            lock (_indexLock)
            {
                _cachedManifests = list;
                _pnrTree.Clear();
                _passportTree.Clear();
                _departureHeap.Clear();

                // Aggregate flights without built-in Dictionary using sorted list/grouping
                var flightGroups = new List<FlightDepartureItem>();

                foreach (var m in list)
                {
                    string pnrKey = NormalizeKey(m.PNR);
                    if (!string.IsNullOrEmpty(pnrKey))
                    {
                        _pnrTree.Insert(pnrKey, m);
                    }

                    string passportKey = NormalizeKey(m.PassportNumber);
                    if (!string.IsNullOrEmpty(passportKey))
                    {
                        if (_passportTree.TrySearch(passportKey, out var existingList) && existingList != null)
                        {
                            existingList.Add(m);
                        }
                        else
                        {
                            _passportTree.Insert(passportKey, new List<FlightManifest> { m });
                        }
                    }

                    if (!string.Equals(m.BoardingStatus, "CANCELLED", StringComparison.OrdinalIgnoreCase))
                    {
                        var group = flightGroups.FirstOrDefault(f =>
                            f.FlightNumber.Equals(m.FlightNumber, StringComparison.OrdinalIgnoreCase));
                        if (group == null)
                        {
                            group = new FlightDepartureItem
                            {
                                FlightNumber = m.FlightNumber,
                                Airline = m.Airline,
                                OriginAirport = m.OriginAirport,
                                DestinationAirport = m.DestinationAirport,
                                DepartureTime = m.DepartureTime,
                                GateAssigned = m.GateAssigned
                            };
                            flightGroups.Add(group);
                        }
                        else if (m.DepartureTime < group.DepartureTime)
                        {
                            group.DepartureTime = m.DepartureTime;
                        }

                        group.TotalBookings++;
                        if (string.Equals(m.BoardingStatus, "BOARDED", StringComparison.OrdinalIgnoreCase))
                            group.BoardedCount++;
                        else
                            group.CheckedInCount++;
                    }
                }

                foreach (var fg in flightGroups)
                {
                    _departureHeap.Insert(fg);
                }
            }
        }

        public (bool Found, FlightManifest? Manifest) FindByPassport(string passportNumber)
        {
            string key = NormalizeKey(passportNumber);
            if (string.IsNullOrEmpty(key)) return (false, null);

            lock (_indexLock)
            {
                if (_passportTree.TrySearch(key, out var list) && list != null && list.Count > 0)
                {
                    var preferred = list
                        .OrderBy(m => string.Equals(m.BoardingStatus, "CANCELLED", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                        .ThenByDescending(m => m.DepartureTime)
                        .First();
                    return (true, preferred);
                }
                return (false, null);
            }
        }

        public List<FlightManifest> FindAllByPassport(string passportNumber)
        {
            string key = NormalizeKey(passportNumber);
            if (string.IsNullOrEmpty(key)) return new List<FlightManifest>();

            lock (_indexLock)
            {
                if (_passportTree.TrySearch(key, out var list) && list != null)
                    return new List<FlightManifest>(list);
                return new List<FlightManifest>();
            }
        }

        public FlightManifest? FindByPnr(string pnr)
        {
            string key = NormalizeKey(pnr);
            if (string.IsNullOrEmpty(key)) return null;

            lock (_indexLock)
            {
                return _pnrTree.TrySearch(key, out var manifest) ? manifest : null;
            }
        }

        public BTreeSearchTraceResult<FlightManifest> TracePnrLookup(string pnr)
        {
            string key = NormalizeKey(pnr);
            lock (_indexLock)
            {
                return _pnrTree.SearchWithTrace(key);
            }
        }

        public (bool IsValid, string Report) ValidateBTreeInvariants()
        {
            lock (_indexLock)
            {
                var pnrCheck = _pnrTree.Validate();
                var passCheck = _passportTree.Validate();
                bool ok = pnrCheck.IsValid && passCheck.IsValid;
                return (ok, $"PNR Tree: {pnrCheck.Report} | Passport Tree: {passCheck.Report}");
            }
        }

        public async Task SetBoardingStatusAsync(string pnr, string status)
        {
            var updated = await _repository.UpdateBoardingStatusViaSpAsync(pnr, status).ConfigureAwait(false);
            if (updated == null)
                throw new InvalidOperationException($"Booking with PNR '{pnr}' was not found.");
            await ReloadAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// Validates manifest eligibility at a given gate (PRD Section 9 D-7).
        /// </summary>
        public ManifestValidationResult ValidateForGate(string passportNumber, string gateId)
        {
            var bookings = FindAllByPassport(passportNumber);
            if (bookings.Count == 0)
            {
                return new ManifestValidationResult
                {
                    IsValid = false,
                    Reason = ManifestValidationReason.NotFound,
                    Message = $"No flight manifest booking found for passport '{passportNumber}'."
                };
            }

            // Prefer active non-cancelled booking matching gate if multiple exist
            var matchingGateBooking = bookings.FirstOrDefault(b =>
                GatesMatch(b.GateAssigned, gateId) &&
                !b.BoardingStatus.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase));

            var primary = matchingGateBooking ?? bookings
                .OrderBy(b => b.BoardingStatus.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenByDescending(b => b.DepartureTime)
                .First();

            if (primary.BoardingStatus.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase))
            {
                return new ManifestValidationResult
                {
                    IsValid = false,
                    Reason = ManifestValidationReason.Cancelled,
                    Manifest = primary,
                    Message = $"Booking {primary.PNR} on {primary.FlightNumber} has been CANCELLED."
                };
            }

            if (primary.BoardingStatus.Equals("BOARDED", StringComparison.OrdinalIgnoreCase))
            {
                return new ManifestValidationResult
                {
                    IsValid = false,
                    Reason = ManifestValidationReason.AlreadyBoarded,
                    Manifest = primary,
                    Message = $"Passenger with PNR {primary.PNR} has ALREADY_BOARDED flight {primary.FlightNumber}."
                };
            }

            if (!GatesMatch(primary.GateAssigned, gateId))
            {
                return new ManifestValidationResult
                {
                    IsValid = false,
                    Reason = ManifestValidationReason.WrongGate,
                    Manifest = primary,
                    Message = $"Wrong gate: flight {primary.FlightNumber} (PNR {primary.PNR}) is assigned to {primary.GateAssigned}, not {gateId}."
                };
            }

            if (primary.BoardingStatus is "CHECKED_IN" or "GATE_HOLD")
            {
                return new ManifestValidationResult
                {
                    IsValid = true,
                    Reason = ManifestValidationReason.Valid,
                    Manifest = primary,
                    Message = $"Confirmed on {primary.FlightNumber} (PNR {primary.PNR}, Seat {primary.SeatNumber}, {primary.GateAssigned})."
                };
            }

            return new ManifestValidationResult
            {
                IsValid = false,
                Reason = ManifestValidationReason.NotFound,
                Manifest = primary,
                Message = $"Unsupported boarding status '{primary.BoardingStatus}'."
            };
        }

        /// <summary>
        /// Returns the next k non-departed flights ordered by DepartureTime using the custom Min-Heap in O(k log N).
        /// </summary>
        public List<FlightDepartureItem> GetNextDepartures(int k = 5, DateTime? referenceUtc = null)
        {
            DateTime cutoff = referenceUtc ?? DateTime.UtcNow;
            var allOrdered = _departureHeap.PeekTopK(_departureHeap.Count);
            return allOrdered
                .Where(d => d.DepartureTime >= cutoff)
                .Take(k)
                .ToList();
        }

        public List<FlightDepartureItem> GetAllScheduledDepartures()
        {
            return _departureHeap.PeekTopK(_departureHeap.Count);
        }

        public CustomFifoQueue<GateQueuePassenger> GetGateQueue(string gateId)
        {
            string canonical = CanonicalGateName(gateId);
            foreach (var entry in _gateQueues)
            {
                if (entry.GateId.Equals(canonical, StringComparison.OrdinalIgnoreCase))
                    return entry.Queue;
            }
            return _gateQueues[0].Queue;
        }

        public void EnqueuePassengerAtGate(string gateId, GateQueuePassenger passenger)
        {
            GetGateQueue(gateId).Enqueue(passenger);
        }

        public GateQueuePassenger? DequeueNextPassengerAtGate(string gateId)
        {
            return GetGateQueue(gateId).TryDequeue(out var p) ? p : null;
        }

        public List<FlightManifest> GetAllCachedManifests()
        {
            lock (_indexLock)
            {
                return new List<FlightManifest>(_cachedManifests);
            }
        }

        public BTreeBenchmarkResult RunLookupBenchmark(int recordCount = 100_000, int iterations = 1000)
        {
            var tree = new BTree<string, int>(minimumDegree: 3);
            var list = new List<(string Key, int Value)>(recordCount);
            var sortedDict = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var keys = new string[recordCount];

            for (int i = 0; i < recordCount; i++)
            {
                string key = $"P{i:D6}";
                keys[i] = key;
                tree.Insert(key, i);
                list.Add((key, i));
                sortedDict[key] = i;
            }

            var rng = new Random(42);
            var probes = new string[iterations];
            for (int i = 0; i < iterations; i++)
            {
                probes[i] = keys[rng.Next(recordCount)];
            }

            // Warmup
            tree.TrySearch(probes[0], out _);
            sortedDict.TryGetValue(probes[0], out _);

            var btreeTimes = new double[iterations];
            var linearTimes = new double[Math.Min(iterations, 50)];
            var sdTimes = new double[iterations];

            for (int i = 0; i < iterations; i++)
            {
                long t0 = Stopwatch.GetTimestamp();
                tree.TrySearch(probes[i], out _);
                long t1 = Stopwatch.GetTimestamp();
                btreeTimes[i] = (t1 - t0) * 1_000_000.0 / Stopwatch.Frequency;

                long s0 = Stopwatch.GetTimestamp();
                sortedDict.TryGetValue(probes[i], out _);
                long s1 = Stopwatch.GetTimestamp();
                sdTimes[i] = (s1 - s0) * 1_000_000.0 / Stopwatch.Frequency;
            }

            for (int i = 0; i < linearTimes.Length; i++)
            {
                string target = probes[i];
                long l0 = Stopwatch.GetTimestamp();
                for (int j = 0; j < list.Count; j++)
                {
                    if (string.Equals(list[j].Key, target, StringComparison.Ordinal))
                        break;
                }
                long l1 = Stopwatch.GetTimestamp();
                linearTimes[i] = (l1 - l0) * 1_000_000.0 / Stopwatch.Frequency;
            }

            Array.Sort(btreeTimes);
            double btreeMean = btreeTimes.Average();
            double btreeP95 = btreeTimes[(int)(btreeTimes.Length * 0.95)];
            double linearMean = linearTimes.Average();
            double sdMean = sdTimes.Average();

            return new BTreeBenchmarkResult
            {
                RecordCount = recordCount,
                BTreeAverageMicroseconds = btreeMean,
                BTreeP95Microseconds = btreeP95,
                LinearScanAverageMicroseconds = linearMean,
                SortedDictionaryAverageMicroseconds = sdMean,
                SpeedupVsLinear = btreeMean > 0 ? linearMean / btreeMean : 0
            };
        }

        public static string CanonicalGateName(string gateId)
        {
            string norm = (gateId ?? string.Empty).Trim().ToUpperInvariant();
            return norm switch
            {
                "GATE 01" or "GATE A1" or "A1" or "01" => "Gate A1",
                "GATE 02" or "GATE A2" or "A2" or "02" => "Gate A2",
                "GATE 03" or "GATE A3" or "A3" or "03" => "Gate A3",
                "GATE 04" or "GATE A4" or "A4" or "04" => "Gate A4",
                _ => string.IsNullOrWhiteSpace(gateId) ? "Gate A1" : gateId.Trim()
            };
        }

        public static bool GatesMatch(string gateA, string gateB)
        {
            return string.Equals(CanonicalGateName(gateA), CanonicalGateName(gateB), StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeKey(string value)
        {
            return (value ?? string.Empty).Trim().ToUpperInvariant();
        }
    }
}
