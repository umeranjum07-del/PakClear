using System;
using System.Collections.Generic;
using PakClear.Common;
using PakClear.Models;

namespace PakClear.DSA.PriorityQueue
{
    /// <summary>
    /// Binary Max-Heap Priority Queue implementation.
    /// Guarantees O(log N) insertion and extraction of highest priority items.
    /// Thread-safe via lock so multiple gates can enqueue concurrently.
    /// </summary>
    public class CustomMaxHeapPriorityQueue<T> where T : IComparable<T>
    {
        private readonly List<T> _heap = new();
        private readonly object _lock = new();

        public CustomMaxHeapPriorityQueue()
        {
        }

        private CustomMaxHeapPriorityQueue(IEnumerable<T> existingHeapItems)
        {
            _heap.AddRange(existingHeapItems);
        }

        public int Count
        {
            get
            {
                lock (_lock) return _heap.Count;
            }
        }

        public void Enqueue(T item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));

            lock (_lock)
            {
                _heap.Add(item);
                SiftUp(_heap.Count - 1);
            }
        }

        public T Dequeue()
        {
            if (!TryDequeue(out T? result) || result == null)
                throw new InvalidOperationException("Priority Queue is empty.");

            return result;
        }

        public bool TryDequeue(out T? result)
        {
            lock (_lock)
            {
                if (_heap.Count == 0)
                {
                    result = default;
                    return false;
                }

                result = _heap[0];
                int lastIndex = _heap.Count - 1;
                _heap[0] = _heap[lastIndex];
                _heap.RemoveAt(lastIndex);

                if (_heap.Count > 0)
                {
                    SiftDown(0);
                }

                return true;
            }
        }

        public bool TryPeek(out T? result)
        {
            lock (_lock)
            {
                if (_heap.Count == 0)
                {
                    result = default;
                    return false;
                }

                result = _heap[0];
                return true;
            }
        }

        /// <summary>
        /// Returns all items sorted highest-priority-first without destroying the heap
        /// (copies the internal array into a temporary heap and drains it).
        /// </summary>
        public List<T> ToSortedList()
        {
            lock (_lock)
            {
                var clone = new CustomMaxHeapPriorityQueue<T>(_heap);
                var sorted = new List<T>(_heap.Count);

                while (clone.TryDequeue(out T? next))
                {
                    sorted.Add(next!);
                }

                return sorted;
            }
        }

        public bool Remove(T item)
        {
            if (item == null) return false;

            lock (_lock)
            {
                int index = _heap.IndexOf(item);
                return RemoveAtLocked(index);
            }
        }

        public bool RemoveWhere(Predicate<T> match)
        {
            if (match == null) throw new ArgumentNullException(nameof(match));

            lock (_lock)
            {
                int index = _heap.FindIndex(match);
                return RemoveAtLocked(index);
            }
        }

        private bool RemoveAtLocked(int index)
        {
            if (index < 0 || index >= _heap.Count) return false;

            int lastIndex = _heap.Count - 1;
            if (index == lastIndex)
            {
                _heap.RemoveAt(lastIndex);
                return true;
            }

            // Move the last element into the removed slot, then restore the heap invariant
            _heap[index] = _heap[lastIndex];
            _heap.RemoveAt(lastIndex);

            int parentIndex = (index - 1) / 2;
            if (index > 0 && _heap[index].CompareTo(_heap[parentIndex]) < 0)
            {
                SiftUp(index);
            }
            else
            {
                SiftDown(index);
            }

            return true;
        }

        private void SiftUp(int index)
        {
            while (index > 0)
            {
                int parentIndex = (index - 1) / 2;
                if (_heap[index].CompareTo(_heap[parentIndex]) < 0)
                {
                    Swap(index, parentIndex);
                    index = parentIndex;
                }
                else
                {
                    break;
                }
            }
        }

        private void SiftDown(int index)
        {
            int lastIndex = _heap.Count - 1;
            while (true)
            {
                int leftChild = 2 * index + 1;
                int rightChild = 2 * index + 2;
                int highest = index;

                if (leftChild <= lastIndex && _heap[leftChild].CompareTo(_heap[highest]) < 0)
                {
                    highest = leftChild;
                }

                if (rightChild <= lastIndex && _heap[rightChild].CompareTo(_heap[highest]) < 0)
                {
                    highest = rightChild;
                }

                if (highest != index)
                {
                    Swap(index, highest);
                    index = highest;
                }
                else
                {
                    break;
                }
            }
        }

        private void Swap(int i, int j)
        {
            (_heap[i], _heap[j]) = (_heap[j], _heap[i]);
        }
    }

    /// <summary>
    /// Officer Console Alert Management Service powered by Max-Heap Priority Queue.
    /// Orders by severity descending (Critical 100, High 70, Warning/Medium 40, Info/Low 10),
    /// then older timestamp first.
    /// </summary>
    public class AlertPriorityQueueService : IAlertQueue
    {
        private readonly CustomMaxHeapPriorityQueue<AlertCase> _heap = new();

        public event EventHandler<AlertCase>? AlertEnqueued;

        public int Count => _heap.Count;

        // Legacy property kept for compatibility with existing callers
        public int AlertCount => _heap.Count;

        public void Enqueue(AlertCase alert)
        {
            if (alert == null) throw new ArgumentNullException(nameof(alert));
            _heap.Enqueue(alert);
            AlertEnqueued?.Invoke(this, alert);
        }

        public AlertCase? DequeueHighest()
        {
            return _heap.TryDequeue(out AlertCase? top) ? top : null;
        }

        public AlertCase? Peek()
        {
            return _heap.TryPeek(out AlertCase? top) ? top : null;
        }

        public bool Remove(AlertCase alert)
        {
            return _heap.Remove(alert);
        }

        public bool Remove(string caseId)
        {
            if (string.IsNullOrWhiteSpace(caseId)) return false;
            return _heap.RemoveWhere(a => string.Equals(a.CaseId, caseId, StringComparison.OrdinalIgnoreCase));
        }

        public IReadOnlyList<AlertCase> Snapshot()
        {
            return _heap.ToSortedList().AsReadOnly();
        }

        // Legacy wrapper methods kept so any existing code continues to work
        public void EnqueueAlert(AlertCase alertCase) => Enqueue(alertCase);
        public AlertCase? DequeueHighestPriorityAlert() => DequeueHighest();
        public bool TryPeekHighestPriority(out AlertCase? alertCase) => _heap.TryPeek(out alertCase);
        public List<AlertCase> GetAllAlertsSorted() => _heap.ToSortedList();
        public bool DismissAlert(AlertCase alert) => Remove(alert);
    }
}