using System;
using System.Collections.Generic;

namespace PakClear.DSA.Queue
{
    /// <summary>
    /// Hand-written linked-list FIFO Queue (no built-in Queue or Dictionary).
    /// Guarantees O(1) Enqueue and Dequeue for per-gate passenger lines in Module D.
    /// </summary>
    public class CustomFifoQueue<T>
    {
        private sealed class QueueNode
        {
            public T Value { get; }
            public QueueNode? Next { get; set; }

            public QueueNode(T value)
            {
                Value = value;
            }
        }

        private QueueNode? _head;
        private QueueNode? _tail;
        private int _count;
        private readonly object _lock = new();

        public int Count
        {
            get { lock (_lock) return _count; }
        }

        public void Enqueue(T item)
        {
            var node = new QueueNode(item);
            lock (_lock)
            {
                if (_tail == null)
                {
                    _head = node;
                    _tail = node;
                }
                else
                {
                    _tail.Next = node;
                    _tail = node;
                }
                _count++;
            }
        }

        public T Dequeue()
        {
            if (!TryDequeue(out var item))
                throw new InvalidOperationException("Queue is empty.");
            return item!;
        }

        public bool TryDequeue(out T? item)
        {
            lock (_lock)
            {
                if (_head == null)
                {
                    item = default;
                    return false;
                }

                item = _head.Value;
                _head = _head.Next;
                if (_head == null)
                {
                    _tail = null;
                }
                _count--;
                return true;
            }
        }

        public bool TryPeek(out T? item)
        {
            lock (_lock)
            {
                if (_head == null)
                {
                    item = default;
                    return false;
                }
                item = _head.Value;
                return true;
            }
        }

        public List<T> Snapshot()
        {
            lock (_lock)
            {
                var list = new List<T>(_count);
                var current = _head;
                while (current != null)
                {
                    list.Add(current.Value);
                    current = current.Next;
                }
                return list;
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                _head = null;
                _tail = null;
                _count = 0;
            }
        }
    }
}
