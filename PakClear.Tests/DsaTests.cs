using System;
using System.Collections.Generic;
using System.Linq;
using PakClear.DSA.BTree;
using PakClear.DSA.HashTable;
using PakClear.DSA.MinHeap;
using PakClear.DSA.PriorityQueue;
using PakClear.DSA.Queue;
using PakClear.Models;

namespace PakClear.Tests;

public class DsaTests
{
    private sealed class CollidingKey : IEquatable<CollidingKey>
    {
        public string Value { get; }
        public CollidingKey(string value) => Value = value;
        public override int GetHashCode() => 42; // forced collision into one bucket
        public override bool Equals(object? obj) => Equals(obj as CollidingKey);
        public bool Equals(CollidingKey? other) => other != null && Value == other.Value;
    }

    // -------------------------------------------------------------------------
    // CustomHashTable
    // (Note: CustomHashTable has no Remove method in the current public API.)
    // -------------------------------------------------------------------------

    [Fact]
    public void CustomHashTable_InsertUpdateTryGetContainsClear_WorkCorrectly()
    {
        // Arrange
        var table = new CustomHashTable<string, int>(initialCapacity: 5);

        // Act & Assert - insert & lookup
        table.Insert("A", 1);
        table.Insert("B", 2);
        Assert.Equal(2, table.Count);
        Assert.True(table.ContainsKey("A"));
        Assert.False(table.ContainsKey("MISSING"));
        Assert.True(table.TryGet("A", out int valA));
        Assert.Equal(1, valA);
        Assert.False(table.TryGet("MISSING", out _));

        // Update existing key
        table.Insert("A", 99);
        Assert.Equal(2, table.Count);
        Assert.True(table.TryGet("A", out int updatedA));
        Assert.Equal(99, updatedA);

        // Clear
        table.Clear();
        Assert.Equal(0, table.Count);
        Assert.False(table.ContainsKey("A"));
        Assert.False(table.TryGet("B", out _));
    }

    [Fact]
    public void CustomHashTable_ForcedCollisions_AllKeysRetrievableAndUpdatable()
    {
        // Arrange
        var table = new CustomHashTable<CollidingKey, int>(initialCapacity: 7);

        // Act
        for (int i = 0; i < 200; i++)
            table.Insert(new CollidingKey($"K{i}"), i);
        table.Insert(new CollidingKey("K100"), 10_000);

        // Assert
        Assert.Equal(200, table.Count);
        for (int i = 0; i < 200; i++)
        {
            Assert.True(table.TryGet(new CollidingKey($"K{i}"), out int actual));
            Assert.Equal(i == 100 ? 10_000 : i, actual);
        }
        Assert.False(table.TryGet(new CollidingKey("NOPE"), out _));
    }

    [Fact]
    public void CustomHashTable_ResizeWith10500Keys_PreservesAllEntries()
    {
        // Arrange
        const int count = 10_500;
        var table = new CustomHashTable<string, int>(initialCapacity: 31);

        // Act
        for (int i = 0; i < count; i++)
            table.Insert($"PK{i:D7}", i);

        // Assert
        Assert.Equal(count, table.Count);
        Assert.True(table.Capacity > count);
        for (int i = 0; i < count; i++)
        {
            Assert.True(table.TryGet($"PK{i:D7}", out int val));
            Assert.Equal(i, val);
        }
    }

    [Fact]
    public void CustomHashTable_RandomizedOperations_MatchDictionaryReference()
    {
        // Arrange
        var rng = new Random(12345);
        var table = new CustomHashTable<int, string>(initialCapacity: 11);
        var reference = new Dictionary<int, string>();

        // Act & Assert
        for (int step = 0; step < 3000; step++)
        {
            int op = rng.Next(100);
            int key = rng.Next(0, 400);

            if (op < 55)
            {
                string val = $"V{step}";
                table.Insert(key, val);
                reference[key] = val;
            }
            else if (op < 97)
            {
                bool expectedFound = reference.TryGetValue(key, out string? expectedVal);
                bool actualFound = table.TryGet(key, out string? actualVal);
                Assert.Equal(expectedFound, actualFound);
                Assert.Equal(expectedFound, table.ContainsKey(key));
                if (expectedFound)
                    Assert.Equal(expectedVal, actualVal);
            }
            else
            {
                table.Clear();
                reference.Clear();
            }

            Assert.Equal(reference.Count, table.Count);
        }
    }

    // -------------------------------------------------------------------------
    // BTree
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void BTree_RandomizedOperations_MatchSortedDictionaryAndKeepInvariants(int degree)
    {
        // Arrange
        var rng = new Random(2026 + degree);
        var tree = new BTree<int, string>(minimumDegree: degree);
        var reference = new SortedDictionary<int, string>();

        // Act & Assert
        for (int step = 0; step < 1500; step++)
        {
            int op = rng.Next(100);
            int key = rng.Next(0, 250);

            if (op < 50)
            {
                string val = $"V{step}";
                tree.Insert(key, val);
                reference[key] = val;
            }
            else if (op < 80)
            {
                bool expected = reference.Remove(key);
                bool actual = tree.Delete(key);
                Assert.Equal(expected, actual);
            }
            else if (op < 98)
            {
                bool expected = reference.TryGetValue(key, out string? expVal);
                bool actual = tree.TrySearch(key, out string? actVal);
                Assert.Equal(expected, actual);
                if (expected) Assert.Equal(expVal, actVal);
            }
            else
            {
                tree.Clear();
                reference.Clear();
            }

            Assert.Equal(reference.Count, tree.Count);

            if (step % 50 == 0)
            {
                var (isValid, report) = tree.Validate();
                Assert.True(isValid, report);
            }
        }

        var (finalValid, finalReport) = tree.Validate();
        Assert.True(finalValid, finalReport);

        var actualOrder = tree.InOrderTraverse();
        var expectedOrder = reference.Select(kv => (kv.Key, kv.Value)).ToList();
        Assert.Equal(expectedOrder, actualOrder);
    }

    [Fact]
    public void BTree_SearchWithTrace_ReturnsStepsForHitAndMiss()
    {
        // Arrange
        var tree = new BTree<string, int>(minimumDegree: 3);
        for (int i = 0; i < 40; i++)
            tree.Insert($"PK{i:D4}", i);

        // Act
        var hit = tree.SearchWithTrace("PK0020");
        var miss = tree.SearchWithTrace("PK9999");

        // Assert
        Assert.True(hit.Found);
        Assert.Equal(20, hit.Value);
        Assert.NotEmpty(hit.Steps);
        Assert.False(miss.Found);
        Assert.NotEmpty(miss.Steps);
    }

    // -------------------------------------------------------------------------
    // CustomMinHeap
    // -------------------------------------------------------------------------

    [Fact]
    public void CustomMinHeap_EmptyAndPeekTopK_BehaveCorrectly()
    {
        // Arrange
        var heap = new CustomMinHeap<int>();
        Assert.False(heap.TryPeek(out _));
        Assert.Throws<InvalidOperationException>(() => heap.ExtractMin());

        int[] values = { 42, 7, 19, 3, 25, 3, 100 };
        foreach (int v in values) heap.Insert(v);

        // Act
        List<int> top3 = heap.PeekTopK(3);

        // Assert (non-destructive)
        Assert.Equal(new[] { 3, 3, 7 }, top3);
        Assert.Equal(values.Length, heap.Count);
        Assert.True(heap.TryPeek(out int min));
        Assert.Equal(3, min);

        heap.Clear();
        Assert.Equal(0, heap.Count);
    }

    [Fact]
    public void CustomMinHeap_RandomizedOperations_MatchPriorityQueueReference()
    {
        // Arrange
        var rng = new Random(999);
        var heap = new CustomMinHeap<int>(initialCapacity: 4);
        var reference = new PriorityQueue<int, int>();

        // Act & Assert
        for (int step = 0; step < 2000; step++)
        {
            int op = rng.Next(100);
            if (op < 60)
            {
                int val = rng.Next(-500, 500);
                heap.Insert(val);
                reference.Enqueue(val, val);
            }
            else if (op < 90 && reference.Count > 0)
            {
                Assert.Equal(reference.Dequeue(), heap.ExtractMin());
            }
            else
            {
                bool expectedPeek = reference.TryPeek(out int expMin, out _);
                bool actualPeek = heap.TryPeek(out int actMin);
                Assert.Equal(expectedPeek, actualPeek);
                if (expectedPeek) Assert.Equal(expMin, actMin);
            }

            Assert.Equal(reference.Count, heap.Count);
        }

        while (reference.Count > 0)
        {
            Assert.Equal(reference.Dequeue(), heap.ExtractMin());
        }
    }

    // -------------------------------------------------------------------------
    // CustomFifoQueue
    // -------------------------------------------------------------------------

    [Fact]
    public void CustomFifoQueue_RandomizedOperations_MatchSystemQueueReference()
    {
        // Arrange
        var rng = new Random(777);
        var queue = new CustomFifoQueue<int>();
        var reference = new Queue<int>();

        Assert.False(queue.TryPeek(out _));
        Assert.False(queue.TryDequeue(out _));
        Assert.Throws<InvalidOperationException>(() => queue.Dequeue());

        // Act & Assert
        for (int step = 0; step < 2000; step++)
        {
            int op = rng.Next(100);
            if (op < 55)
            {
                int val = rng.Next(0, 10_000);
                queue.Enqueue(val);
                reference.Enqueue(val);
            }
            else if (op < 85)
            {
                bool expected = reference.TryDequeue(out int expVal);
                bool actual = queue.TryDequeue(out int actVal);
                Assert.Equal(expected, actual);
                if (expected) Assert.Equal(expVal, actVal);
            }
            else if (op < 97)
            {
                bool expected = reference.TryPeek(out int expVal);
                bool actual = queue.TryPeek(out int actVal);
                Assert.Equal(expected, actual);
                if (expected) Assert.Equal(expVal, actVal);
            }
            else
            {
                Assert.Equal(reference.ToList(), queue.Snapshot());
                queue.Clear();
                reference.Clear();
            }

            Assert.Equal(reference.Count, queue.Count);
        }
    }

    // -------------------------------------------------------------------------
    // AlertPriorityQueueService
    // -------------------------------------------------------------------------

    [Fact]
    public void AlertPriorityQueueService_OrdersBySeverityDescThenOldestFirst()
    {
        // Arrange
        var pq = new AlertPriorityQueueService();
        var t0 = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);

        var infoOld = new AlertCase { CaseId = "INFO1", Severity = AlertSeverity.Info, Timestamp = t0 };
        var warnOld = new AlertCase { CaseId = "WARN1", Severity = AlertSeverity.Warning, Timestamp = t0.AddSeconds(1) };
        var highNew = new AlertCase { CaseId = "HIGH2", Severity = AlertSeverity.High, Timestamp = t0.AddSeconds(50) };
        var highOld = new AlertCase { CaseId = "HIGH1", Severity = AlertSeverity.High, Timestamp = t0.AddSeconds(5) };
        var critNew = new AlertCase { CaseId = "CRIT2", Severity = AlertSeverity.Critical, Timestamp = t0.AddSeconds(20) };
        var critOld = new AlertCase { CaseId = "CRIT1", Severity = AlertSeverity.Critical, Timestamp = t0.AddSeconds(10) };

        int eventsFired = 0;
        pq.AlertEnqueued += (_, _) => eventsFired++;

        // Act
        pq.Enqueue(infoOld);
        pq.Enqueue(highNew);
        pq.Enqueue(critNew);
        pq.Enqueue(warnOld);
        pq.Enqueue(critOld);
        pq.Enqueue(highOld);

        // Assert
        Assert.Equal(6, eventsFired);
        Assert.Equal("CRIT1", pq.Peek()!.CaseId);
        Assert.Equal(
            new[] { "CRIT1", "CRIT2", "HIGH1", "HIGH2", "WARN1", "INFO1" },
            pq.Snapshot().Select(a => a.CaseId).ToArray());

        Assert.Equal("CRIT1", pq.DequeueHighest()!.CaseId);
        Assert.Equal("CRIT2", pq.DequeueHighest()!.CaseId);
        Assert.Equal("HIGH1", pq.DequeueHighest()!.CaseId);
        Assert.Equal("HIGH2", pq.DequeueHighest()!.CaseId);
        Assert.Equal("WARN1", pq.DequeueHighest()!.CaseId);
        Assert.Equal("INFO1", pq.DequeueHighest()!.CaseId);
        Assert.Null(pq.DequeueHighest());
        Assert.Null(pq.Peek());
    }

    [Fact]
    public void AlertPriorityQueueService_RemoveAndRandomizedOrdering_MatchReference()
    {
        // Arrange
        var rng = new Random(4242);
        var pq = new AlertPriorityQueueService();
        var reference = new List<AlertCase>();
        var severities = new[] { AlertSeverity.Info, AlertSeverity.Warning, AlertSeverity.High, AlertSeverity.Critical };
        var baseTime = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

        // Act & Assert
        for (int step = 0; step < 500; step++)
        {
            int op = rng.Next(100);
            if (op < 60)
            {
                var alert = new AlertCase
                {
                    CaseId = $"CASE-{step:D4}",
                    Severity = severities[rng.Next(severities.Length)],
                    Timestamp = baseTime.AddSeconds(step) // unique timestamps -> deterministic tie-break
                };
                pq.Enqueue(alert);
                reference.Add(alert);
            }
            else if (op < 80 && reference.Count > 0)
            {
                reference.Sort();
                AlertCase exp = reference[0];
                reference.RemoveAt(0);
                AlertCase? act = pq.DequeueHighest();
                Assert.NotNull(act);
                Assert.Equal(exp.CaseId, act!.CaseId);
            }
            else if (reference.Count > 0)
            {
                int idx = rng.Next(reference.Count);
                AlertCase target = reference[idx];
                reference.RemoveAt(idx);
                Assert.True(pq.Remove(target.CaseId.ToLowerInvariant()));
            }

            Assert.Equal(reference.Count, pq.Count);
        }

        reference.Sort();
        Assert.Equal(
            reference.Select(a => a.CaseId),
            pq.Snapshot().Select(a => a.CaseId));
    }
}
