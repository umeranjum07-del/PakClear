using System;
using System.Collections.Generic;
using System.Diagnostics;
using PakClear.Models;

namespace PakClear.DSA.HashTable
{
    /// <summary>
    /// Educational Custom Hash Table Implementation for DSA Defense.
    /// Demonstrates Separate Chaining (Linked Buckets) and O(1) average lookup complexity.
    /// Developed for Sir Sultan evaluation (UET Institute of Data Science).
    /// </summary>
    public class CustomHashTable<TKey, TValue> where TKey : notnull
    {
        private class HashNode
        {
            public TKey Key { get; set; }
            public TValue Value { get; set; }
            public HashNode? Next { get; set; }

            public HashNode(TKey key, TValue value)
            {
                Key = key;
                Value = value;
            }
        }

        private HashNode?[] _buckets;
        private int _capacity;
        private int _count;
        private const double LoadFactorThreshold = 0.75;

        public int Count => _count;
        public int Capacity => _capacity;
        public double LoadFactor => (double)_count / _capacity;

        public CustomHashTable(int initialCapacity = 31)
        {
            _capacity = initialCapacity;
            _buckets = new HashNode?[_capacity];
            _count = 0;
        }

        private int GetBucketIndex(TKey key)
        {
            int hashCode = key.GetHashCode();
            // Bitwise AND to remove sign bit and modulo by capacity
            return (hashCode & 0x7FFFFFFF) % _capacity;
        }

        public void Insert(TKey key, TValue value)
        {
            if (LoadFactor >= LoadFactorThreshold)
            {
                Resize(_capacity * 2 + 1);
            }

            int index = GetBucketIndex(key);
            HashNode? current = _buckets[index];

            while (current != null)
            {
                if (current.Key.Equals(key))
                {
                    current.Value = value; // Update existing
                    return;
                }
                current = current.Next;
            }

            // Insert at head of chain (O(1))
            var newNode = new HashNode(key, value) { Next = _buckets[index] };
            _buckets[index] = newNode;
            _count++;
        }

        public bool TryGet(TKey key, out TValue? value)
        {
            int index = GetBucketIndex(key);
            HashNode? current = _buckets[index];

            while (current != null)
            {
                if (current.Key.Equals(key))
                {
                    value = current.Value;
                    return true;
                }
                current = current.Next;
            }

            value = default;
            return false;
        }

        public void Clear()
        {
            _buckets = new HashNode?[_capacity];
            _count = 0;
        }

        public bool ContainsKey(TKey key)
        {
            return TryGet(key, out _);
        }

        private void Resize(int newCapacity)
        {
            var oldBuckets = _buckets;
            _capacity = newCapacity;
            _buckets = new HashNode?[newCapacity];
            _count = 0;

            foreach (var head in oldBuckets)
            {
                var current = head;
                while (current != null)
                {
                    Insert(current.Key, current.Value);
                    current = current.Next;
                }
            }
        }
    }

    /// <summary>
    /// Production Hash Table Service providing O(1) constant-time screening
    /// for Exit Control List (ECL) watchlists and Flight Manifests.
    /// </summary>
    public class EclHashTableService
    {
        // Primary O(1) Hash Table structures
        private readonly Dictionary<string, EclWatchlistEntry> _eclTable;
        private readonly Dictionary<string, FlightManifest> _manifestTable;
        private readonly CustomHashTable<string, EclWatchlistEntry> _educationalEclTable;

        public int EclEntryCount => _eclTable.Count;
        public int ManifestEntryCount => _manifestTable.Count;

        public EclHashTableService()
        {
            // Case-insensitive passport key hashing
            _eclTable = new Dictionary<string, EclWatchlistEntry>(StringComparer.OrdinalIgnoreCase);
            _manifestTable = new Dictionary<string, FlightManifest>(StringComparer.OrdinalIgnoreCase);
            _educationalEclTable = new CustomHashTable<string, EclWatchlistEntry>(67);
        }

        public void LoadEclData(IEnumerable<EclWatchlistEntry> entries)
        {
            _eclTable.Clear();
            _educationalEclTable.Clear();
            foreach (var entry in entries)
            {
                if (entry.IsActive)
                {
                    _eclTable[entry.PassportNumber.Trim()] = entry;
                    _educationalEclTable.Insert(entry.PassportNumber.Trim(), entry);
                }
            }
        }

        public void LoadManifestData(IEnumerable<FlightManifest> manifests)
        {
            _manifestTable.Clear();
            foreach (var manifest in manifests)
            {
                _manifestTable[manifest.PassportNumber.Trim()] = manifest;
            }
        }

        /// <summary>
        /// O(1) Lookup against Exit Control List.
        /// Returns Watchlist entry if passenger is flagged, null if clear.
        /// </summary>
        public (bool IsFlagged, EclWatchlistEntry? Entry, long LookupMicroseconds) CheckEclWatchlist(string passportNumber)
        {
            if (string.IsNullOrWhiteSpace(passportNumber))
                return (false, null, 0);

            var sw = Stopwatch.StartNew();
            bool isFlagged = _eclTable.TryGetValue(passportNumber.Trim(), out var entry);
            sw.Stop();

            long microSecs = (long)(sw.Elapsed.TotalMilliseconds * 1000);
            return (isFlagged, entry, microSecs);
        }

        /// <summary>
        /// O(1) Lookup against Flight Manifest.
        /// </summary>
        public (bool IsManifested, FlightManifest? Manifest) CheckManifest(string passportNumber)
        {
            if (string.IsNullOrWhiteSpace(passportNumber))
                return (false, null);

            bool isManifested = _manifestTable.TryGetValue(passportNumber.Trim(), out var manifest);
            return (isManifested, manifest);
        }
    }
}
