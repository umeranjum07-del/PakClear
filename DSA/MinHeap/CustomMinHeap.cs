using System;
using System.Collections.Generic;

namespace PakClear.DSA.MinHeap
{
    /// <summary>
    /// Hand-written array-backed Binary Min-Heap (no built-in PriorityQueue or Dictionary).
    /// Guarantees O(log N) Insert/ExtractMin, O(1) Peek, and O(k log N) non-destructive PeekTopK.
    /// Used by Module D Flight Board for earliest-departure scheduling.
    /// </summary>
    public class CustomMinHeap<T> where T : IComparable<T>
    {
        private T[] _items;
        private int _count;
        private readonly object _lock = new();

        public int Count
        {
            get { lock (_lock) return _count; }
        }

        public CustomMinHeap(int initialCapacity = 16)
        {
            if (initialCapacity < 1) initialCapacity = 16;
            _items = new T[initialCapacity];
            _count = 0;
        }

        public void Clear()
        {
            lock (_lock)
            {
                Array.Clear(_items, 0, _count);
                _count = 0;
            }
        }

        public void Insert(T item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            lock (_lock)
            {
                if (_count == _items.Length)
                {
                    var grown = new T[_items.Length * 2];
                    Array.Copy(_items, grown, _count);
                    _items = grown;
                }

                _items[_count] = item;
                SiftUp(_count);
                _count++;
            }
        }

        public T ExtractMin()
        {
            lock (_lock)
            {
                if (_count == 0)
                    throw new InvalidOperationException("Min-Heap is empty.");

                T min = _items[0];
                _count--;
                if (_count > 0)
                {
                    _items[0] = _items[_count];
                    _items[_count] = default!;
                    SiftDown(0);
                }
                else
                {
                    _items[0] = default!;
                }

                return min;
            }
        }

        public bool TryPeek(out T? min)
        {
            lock (_lock)
            {
                if (_count == 0)
                {
                    min = default;
                    return false;
                }
                min = _items[0];
                return true;
            }
        }

        /// <summary>
        /// Non-destructively returns the smallest k items in sorted order in O(k log N) time
        /// (plus array copy of heap state).
        /// </summary>
        public List<T> PeekTopK(int k)
        {
            if (k <= 0) return new List<T>();

            CustomMinHeap<T> scratch;
            lock (_lock)
            {
                if (_count == 0) return new List<T>();
                scratch = new CustomMinHeap<T>(_count);
                Array.Copy(_items, scratch._items, _count);
                scratch._count = _count;
            }

            int take = Math.Min(k, scratch._count);
            var result = new List<T>(take);
            for (int i = 0; i < take; i++)
            {
                result.Add(scratch.ExtractMin());
            }
            return result;
        }

        private void SiftUp(int index)
        {
            while (index > 0)
            {
                int parent = (index - 1) / 2;
                if (_items[index].CompareTo(_items[parent]) < 0)
                {
                    (_items[index], _items[parent]) = (_items[parent], _items[index]);
                    index = parent;
                }
                else
                {
                    break;
                }
            }
        }

        private void SiftDown(int index)
        {
            while (true)
            {
                int left = 2 * index + 1;
                int right = 2 * index + 2;
                int smallest = index;

                if (left < _count && _items[left].CompareTo(_items[smallest]) < 0)
                    smallest = left;

                if (right < _count && _items[right].CompareTo(_items[smallest]) < 0)
                    smallest = right;

                if (smallest == index)
                    break;

                (_items[index], _items[smallest]) = (_items[smallest], _items[index]);
                index = smallest;
            }
        }
    }
}
