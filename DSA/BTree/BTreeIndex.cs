using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace PakClear.DSA.BTree
{
    /// <summary>
    /// Diagnostic step captured while traversing a B-Tree node during a search (for B-Tree Inspector UI).
    /// </summary>
    public class BTreeTraceStep
    {
        public int Depth { get; set; }
        public int NodeId { get; set; }
        public bool IsLeaf { get; set; }
        public string KeysInNode { get; set; } = string.Empty;
        public string Action { get; set; } = string.Empty;
    }

    /// <summary>
    /// Result of a traced B-Tree search including path visited and sub-millisecond timing.
    /// </summary>
    public class BTreeSearchTraceResult<TValue>
    {
        public bool Found { get; set; }
        public TValue? Value { get; set; }
        public List<BTreeTraceStep> Steps { get; set; } = new();
        public double ElapsedMicroseconds { get; set; }
    }

    /// <summary>
    /// Hand-written generic B-Tree of minimum degree t (default t = 3, i.e. 2..5 keys per non-root node).
    /// Guarantees O(log N) search, insert (with split), and delete (with borrow/merge) and equal leaf depth.
    /// No built-in Dictionary or SortedDictionary is used anywhere in the structure.
    /// </summary>
    public class BTree<TKey, TValue> where TKey : IComparable<TKey>
    {
        private sealed class BTreeNode
        {
            public int NodeId { get; }
            public TKey[] Keys { get; }
            public TValue[] Values { get; }
            public BTreeNode?[] Children { get; }
            public int KeyCount { get; set; }
            public bool IsLeaf { get; set; }

            public BTreeNode(int nodeId, int degree, bool isLeaf)
            {
                NodeId = nodeId;
                IsLeaf = isLeaf;
                Keys = new TKey[2 * degree - 1];
                Values = new TValue[2 * degree - 1];
                Children = new BTreeNode?[2 * degree];
                KeyCount = 0;
            }
        }

        private readonly int _t;
        private readonly object _syncLock = new();
        private BTreeNode _root;
        private int _nextNodeId = 1;
        private int _count;

        public int MinimumDegree => _t;

        public int Count
        {
            get { lock (_syncLock) return _count; }
        }

        public int Height
        {
            get
            {
                lock (_syncLock)
                {
                    if (_root.KeyCount == 0 && _root.IsLeaf) return 0;
                    int h = 1;
                    var curr = _root;
                    while (!curr.IsLeaf && curr.Children[0] != null)
                    {
                        h++;
                        curr = curr.Children[0]!;
                    }
                    return h;
                }
            }
        }

        public int NodeCount
        {
            get
            {
                lock (_syncLock)
                {
                    if (_root.KeyCount == 0 && _root.IsLeaf) return 0;
                    return CountNodes(_root);
                }
            }
        }

        public BTree(int minimumDegree = 3)
        {
            if (minimumDegree < 2)
                throw new ArgumentOutOfRangeException(nameof(minimumDegree), "Minimum degree t must be at least 2.");
            _t = minimumDegree;
            _root = new BTreeNode(_nextNodeId++, _t, isLeaf: true);
        }

        public void Clear()
        {
            lock (_syncLock)
            {
                _nextNodeId = 1;
                _root = new BTreeNode(_nextNodeId++, _t, isLeaf: true);
                _count = 0;
            }
        }

        public bool TrySearch(TKey key, out TValue? value)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            lock (_syncLock)
            {
                return SearchNode(_root, key, out value);
            }
        }

        public BTreeSearchTraceResult<TValue> SearchWithTrace(TKey key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            lock (_syncLock)
            {
                var steps = new List<BTreeTraceStep>();
                long start = Stopwatch.GetTimestamp();
                bool found = SearchNodeWithTrace(_root, key, 0, steps, out var value);
                long elapsedTicks = Stopwatch.GetTimestamp() - start;
                double us = elapsedTicks * 1_000_000.0 / Stopwatch.Frequency;

                return new BTreeSearchTraceResult<TValue>
                {
                    Found = found,
                    Value = value,
                    Steps = steps,
                    ElapsedMicroseconds = us
                };
            }
        }

        public void Insert(TKey key, TValue value)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            lock (_syncLock)
            {
                // Update in place if key already exists so Count stays accurate
                if (TryUpdateExisting(_root, key, value))
                    return;

                var r = _root;
                if (r.KeyCount == 2 * _t - 1)
                {
                    var s = new BTreeNode(_nextNodeId++, _t, isLeaf: false);
                    s.Children[0] = r;
                    SplitChild(s, 0, r);
                    _root = s;
                    InsertNonFull(s, key, value);
                }
                else
                {
                    InsertNonFull(r, key, value);
                }

                _count++;
            }
        }

        public bool Delete(TKey key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            lock (_syncLock)
            {
                if (_root.KeyCount == 0)
                    return false;

                bool deleted = DeleteFromNode(_root, key);
                if (_root.KeyCount == 0 && !_root.IsLeaf)
                {
                    _root = _root.Children[0]!;
                }
                if (!deleted)
                    return false;

                _count--;
                return true;
            }
        }

        public List<(TKey Key, TValue Value)> InOrderTraverse()
        {
            lock (_syncLock)
            {
                var result = new List<(TKey, TValue)>(_count);
                TraverseNode(_root, result);
                return result;
            }
        }

        /// <summary>
        /// Verifies all B-Tree structural invariants: sorted keys, [t-1, 2t-1] fill bounds,
        /// child pointer consistency, subtree key ordering, and uniform leaf depth.
        /// </summary>
        public (bool IsValid, string Report) Validate()
        {
            lock (_syncLock)
            {
                if (_root.KeyCount == 0 && _root.IsLeaf)
                {
                    return _count == 0
                        ? (true, "Valid empty B-Tree.")
                        : (false, $"Empty root but Count={_count}.");
                }

                int expectedLeafDepth = -1;
                int actualCount = 0;
                var error = new StringBuilder();

                bool ok = ValidateNode(_root, depth: 0, isRoot: true, hasMinBound: false, default!, hasMaxBound: false, default!, ref expectedLeafDepth, ref actualCount, error);
                if (ok && actualCount != _count)
                {
                    ok = false;
                    error.Append($"Count mismatch: expected {_count}, traversed {actualCount}.");
                }

                return ok
                    ? (true, $"Valid B-Tree (t={_t}, keys={_count}, nodes={CountNodes(_root)}, height={Height}, leafDepth={expectedLeafDepth}).")
                    : (false, error.ToString());
            }
        }

        private bool SearchNode(BTreeNode node, TKey key, out TValue? value)
        {
            int i = 0;
            while (i < node.KeyCount && key.CompareTo(node.Keys[i]) > 0)
            {
                i++;
            }

            if (i < node.KeyCount && key.CompareTo(node.Keys[i]) == 0)
            {
                value = node.Values[i];
                return true;
            }

            if (node.IsLeaf || node.Children[i] == null)
            {
                value = default;
                return false;
            }

            return SearchNode(node.Children[i]!, key, out value);
        }

        private bool SearchNodeWithTrace(BTreeNode node, TKey key, int depth, List<BTreeTraceStep> steps, out TValue? value)
        {
            string keysSummary = FormatNodeKeys(node);
            int i = 0;
            while (i < node.KeyCount && key.CompareTo(node.Keys[i]) > 0)
            {
                i++;
            }

            if (i < node.KeyCount && key.CompareTo(node.Keys[i]) == 0)
            {
                steps.Add(new BTreeTraceStep
                {
                    Depth = depth,
                    NodeId = node.NodeId,
                    IsLeaf = node.IsLeaf,
                    KeysInNode = keysSummary,
                    Action = $"MATCH at key index {i} ('{node.Keys[i]}')"
                });
                value = node.Values[i];
                return true;
            }

            if (node.IsLeaf || node.Children[i] == null)
            {
                steps.Add(new BTreeTraceStep
                {
                    Depth = depth,
                    NodeId = node.NodeId,
                    IsLeaf = true,
                    KeysInNode = keysSummary,
                    Action = $"MISS at leaf node (searched slot {i})"
                });
                value = default;
                return false;
            }

            steps.Add(new BTreeTraceStep
            {
                Depth = depth,
                NodeId = node.NodeId,
                IsLeaf = false,
                KeysInNode = keysSummary,
                Action = $"Descend to child[{i}] (Node #{node.Children[i]!.NodeId})"
            });
            return SearchNodeWithTrace(node.Children[i]!, key, depth + 1, steps, out value);
        }

        private static string FormatNodeKeys(BTreeNode node)
        {
            var sb = new StringBuilder("[");
            for (int i = 0; i < node.KeyCount; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(node.Keys[i]);
            }
            sb.Append(']');
            return sb.ToString();
        }

        private bool TryUpdateExisting(BTreeNode node, TKey key, TValue value)
        {
            int i = 0;
            while (i < node.KeyCount && key.CompareTo(node.Keys[i]) > 0)
            {
                i++;
            }

            if (i < node.KeyCount && key.CompareTo(node.Keys[i]) == 0)
            {
                node.Values[i] = value;
                return true;
            }

            if (node.IsLeaf || node.Children[i] == null)
                return false;

            return TryUpdateExisting(node.Children[i]!, key, value);
        }

        private void SplitChild(BTreeNode parent, int childIndex, BTreeNode fullChild)
        {
            var rightNode = new BTreeNode(_nextNodeId++, _t, fullChild.IsLeaf)
            {
                KeyCount = _t - 1
            };

            for (int j = 0; j < _t - 1; j++)
            {
                rightNode.Keys[j] = fullChild.Keys[j + _t];
                rightNode.Values[j] = fullChild.Values[j + _t];
                fullChild.Keys[j + _t] = default!;
                fullChild.Values[j + _t] = default!;
            }

            if (!fullChild.IsLeaf)
            {
                for (int j = 0; j < _t; j++)
                {
                    rightNode.Children[j] = fullChild.Children[j + _t];
                    fullChild.Children[j + _t] = null;
                }
            }

            TKey medianKey = fullChild.Keys[_t - 1];
            TValue medianVal = fullChild.Values[_t - 1];
            fullChild.Keys[_t - 1] = default!;
            fullChild.Values[_t - 1] = default!;
            fullChild.KeyCount = _t - 1;

            for (int j = parent.KeyCount; j >= childIndex + 1; j--)
            {
                parent.Children[j + 1] = parent.Children[j];
            }
            parent.Children[childIndex + 1] = rightNode;

            for (int j = parent.KeyCount - 1; j >= childIndex; j--)
            {
                parent.Keys[j + 1] = parent.Keys[j];
                parent.Values[j + 1] = parent.Values[j];
            }

            parent.Keys[childIndex] = medianKey;
            parent.Values[childIndex] = medianVal;
            parent.KeyCount++;
        }

        private void InsertNonFull(BTreeNode node, TKey key, TValue value)
        {
            int i = node.KeyCount - 1;

            if (node.IsLeaf)
            {
                while (i >= 0 && key.CompareTo(node.Keys[i]) < 0)
                {
                    node.Keys[i + 1] = node.Keys[i];
                    node.Values[i + 1] = node.Values[i];
                    i--;
                }

                node.Keys[i + 1] = key;
                node.Values[i + 1] = value;
                node.KeyCount++;
            }
            else
            {
                while (i >= 0 && key.CompareTo(node.Keys[i]) < 0)
                {
                    i--;
                }
                i++;

                if (node.Children[i]!.KeyCount == 2 * _t - 1)
                {
                    SplitChild(node, i, node.Children[i]!);
                    if (key.CompareTo(node.Keys[i]) > 0)
                    {
                        i++;
                    }
                }

                InsertNonFull(node.Children[i]!, key, value);
            }
        }

        private bool DeleteFromNode(BTreeNode node, TKey key)
        {
            int idx = FindKeyIndex(node, key);

            if (idx < node.KeyCount && node.Keys[idx].CompareTo(key) == 0)
            {
                if (node.IsLeaf)
                {
                    RemoveFromLeaf(node, idx);
                }
                else
                {
                    RemoveFromNonLeaf(node, idx);
                }
                return true;
            }

            if (node.IsLeaf)
            {
                return false;
            }

            bool isLastChild = idx == node.KeyCount;
            if (node.Children[idx]!.KeyCount < _t)
            {
                FillChild(node, idx);
            }

            if (isLastChild && idx > node.KeyCount)
            {
                return DeleteFromNode(node.Children[idx - 1]!, key);
            }
            return DeleteFromNode(node.Children[idx]!, key);
        }

        private static int FindKeyIndex(BTreeNode node, TKey key)
        {
            int idx = 0;
            while (idx < node.KeyCount && node.Keys[idx].CompareTo(key) < 0)
            {
                idx++;
            }
            return idx;
        }

        private static void RemoveFromLeaf(BTreeNode node, int idx)
        {
            for (int i = idx + 1; i < node.KeyCount; i++)
            {
                node.Keys[i - 1] = node.Keys[i];
                node.Values[i - 1] = node.Values[i];
            }
            node.KeyCount--;
            node.Keys[node.KeyCount] = default!;
            node.Values[node.KeyCount] = default!;
        }

        private void RemoveFromNonLeaf(BTreeNode node, int idx)
        {
            TKey key = node.Keys[idx];

            if (node.Children[idx]!.KeyCount >= _t)
            {
                var (predKey, predVal) = GetPredecessor(node, idx);
                node.Keys[idx] = predKey;
                node.Values[idx] = predVal;
                DeleteFromNode(node.Children[idx]!, predKey);
            }
            else if (node.Children[idx + 1]!.KeyCount >= _t)
            {
                var (succKey, succVal) = GetSuccessor(node, idx);
                node.Keys[idx] = succKey;
                node.Values[idx] = succVal;
                DeleteFromNode(node.Children[idx + 1]!, succKey);
            }
            else
            {
                Merge(node, idx);
                DeleteFromNode(node.Children[idx]!, key);
            }
        }

        private static (TKey Key, TValue Value) GetPredecessor(BTreeNode node, int idx)
        {
            var curr = node.Children[idx]!;
            while (!curr.IsLeaf)
            {
                curr = curr.Children[curr.KeyCount]!;
            }
            return (curr.Keys[curr.KeyCount - 1], curr.Values[curr.KeyCount - 1]);
        }

        private static (TKey Key, TValue Value) GetSuccessor(BTreeNode node, int idx)
        {
            var curr = node.Children[idx + 1]!;
            while (!curr.IsLeaf)
            {
                curr = curr.Children[0]!;
            }
            return (curr.Keys[0], curr.Values[0]);
        }

        private void FillChild(BTreeNode node, int idx)
        {
            if (idx != 0 && node.Children[idx - 1]!.KeyCount >= _t)
            {
                BorrowFromPrev(node, idx);
            }
            else if (idx != node.KeyCount && node.Children[idx + 1]!.KeyCount >= _t)
            {
                BorrowFromNext(node, idx);
            }
            else
            {
                if (idx != node.KeyCount)
                    Merge(node, idx);
                else
                    Merge(node, idx - 1);
            }
        }

        private static void BorrowFromPrev(BTreeNode node, int idx)
        {
            var child = node.Children[idx]!;
            var sibling = node.Children[idx - 1]!;

            for (int i = child.KeyCount - 1; i >= 0; i--)
            {
                child.Keys[i + 1] = child.Keys[i];
                child.Values[i + 1] = child.Values[i];
            }

            if (!child.IsLeaf)
            {
                for (int i = child.KeyCount; i >= 0; i--)
                {
                    child.Children[i + 1] = child.Children[i];
                }
            }

            child.Keys[0] = node.Keys[idx - 1];
            child.Values[0] = node.Values[idx - 1];

            if (!child.IsLeaf)
            {
                child.Children[0] = sibling.Children[sibling.KeyCount];
                sibling.Children[sibling.KeyCount] = null;
            }

            node.Keys[idx - 1] = sibling.Keys[sibling.KeyCount - 1];
            node.Values[idx - 1] = sibling.Values[sibling.KeyCount - 1];
            sibling.Keys[sibling.KeyCount - 1] = default!;
            sibling.Values[sibling.KeyCount - 1] = default!;

            child.KeyCount++;
            sibling.KeyCount--;
        }

        private static void BorrowFromNext(BTreeNode node, int idx)
        {
            var child = node.Children[idx]!;
            var sibling = node.Children[idx + 1]!;

            child.Keys[child.KeyCount] = node.Keys[idx];
            child.Values[child.KeyCount] = node.Values[idx];

            if (!child.IsLeaf)
            {
                child.Children[child.KeyCount + 1] = sibling.Children[0];
            }

            node.Keys[idx] = sibling.Keys[0];
            node.Values[idx] = sibling.Values[0];

            for (int i = 1; i < sibling.KeyCount; i++)
            {
                sibling.Keys[i - 1] = sibling.Keys[i];
                sibling.Values[i - 1] = sibling.Values[i];
            }
            sibling.Keys[sibling.KeyCount - 1] = default!;
            sibling.Values[sibling.KeyCount - 1] = default!;

            if (!sibling.IsLeaf)
            {
                for (int i = 1; i <= sibling.KeyCount; i++)
                {
                    sibling.Children[i - 1] = sibling.Children[i];
                }
                sibling.Children[sibling.KeyCount] = null;
            }

            child.KeyCount++;
            sibling.KeyCount--;
        }

        private void Merge(BTreeNode node, int idx)
        {
            var child = node.Children[idx]!;
            var sibling = node.Children[idx + 1]!;

            child.Keys[_t - 1] = node.Keys[idx];
            child.Values[_t - 1] = node.Values[idx];

            for (int i = 0; i < sibling.KeyCount; i++)
            {
                child.Keys[i + _t] = sibling.Keys[i];
                child.Values[i + _t] = sibling.Values[i];
            }

            if (!child.IsLeaf)
            {
                for (int i = 0; i <= sibling.KeyCount; i++)
                {
                    child.Children[i + _t] = sibling.Children[i];
                }
            }

            for (int i = idx + 1; i < node.KeyCount; i++)
            {
                node.Keys[i - 1] = node.Keys[i];
                node.Values[i - 1] = node.Values[i];
            }
            node.Keys[node.KeyCount - 1] = default!;
            node.Values[node.KeyCount - 1] = default!;

            for (int i = idx + 2; i <= node.KeyCount; i++)
            {
                node.Children[i - 1] = node.Children[i];
            }
            node.Children[node.KeyCount] = null;

            child.KeyCount += sibling.KeyCount + 1;
            node.KeyCount--;
        }

        private static void TraverseNode(BTreeNode node, List<(TKey, TValue)> output)
        {
            int i;
            for (i = 0; i < node.KeyCount; i++)
            {
                if (!node.IsLeaf && node.Children[i] != null)
                {
                    TraverseNode(node.Children[i]!, output);
                }
                output.Add((node.Keys[i], node.Values[i]));
            }

            if (!node.IsLeaf && node.Children[i] != null)
            {
                TraverseNode(node.Children[i]!, output);
            }
        }

        private static int CountNodes(BTreeNode node)
        {
            int total = 1;
            if (!node.IsLeaf)
            {
                for (int i = 0; i <= node.KeyCount; i++)
                {
                    if (node.Children[i] != null)
                        total += CountNodes(node.Children[i]!);
                }
            }
            return total;
        }

        private bool ValidateNode(
            BTreeNode node,
            int depth,
            bool isRoot,
            bool hasMinBound,
            TKey minBound,
            bool hasMaxBound,
            TKey maxBound,
            ref int expectedLeafDepth,
            ref int actualCount,
            StringBuilder error)
        {
            int minKeys = isRoot ? 1 : _t - 1;
            int maxKeys = 2 * _t - 1;

            if (node.KeyCount < minKeys || node.KeyCount > maxKeys)
            {
                error.Append($"Node #{node.NodeId} keyCount={node.KeyCount} outside [{minKeys}, {maxKeys}].");
                return false;
            }

            for (int i = 0; i < node.KeyCount; i++)
            {
                if (hasMinBound && node.Keys[i].CompareTo(minBound) <= 0)
                {
                    error.Append($"Node #{node.NodeId} key '{node.Keys[i]}' violates lower bound '{minBound}'.");
                    return false;
                }
                if (hasMaxBound && node.Keys[i].CompareTo(maxBound) >= 0)
                {
                    error.Append($"Node #{node.NodeId} key '{node.Keys[i]}' violates upper bound '{maxBound}'.");
                    return false;
                }
                if (i > 0 && node.Keys[i - 1].CompareTo(node.Keys[i]) >= 0)
                {
                    error.Append($"Node #{node.NodeId} keys out of order at index {i}.");
                    return false;
                }
            }

            actualCount += node.KeyCount;

            if (node.IsLeaf)
            {
                if (expectedLeafDepth == -1)
                    expectedLeafDepth = depth;
                else if (expectedLeafDepth != depth)
                {
                    error.Append($"Leaf depth mismatch at Node #{node.NodeId}: {depth} != {expectedLeafDepth}.");
                    return false;
                }
                return true;
            }

            for (int i = 0; i <= node.KeyCount; i++)
            {
                var child = node.Children[i];
                if (child == null)
                {
                    error.Append($"Internal Node #{node.NodeId} missing child[{i}].");
                    return false;
                }

                bool childHasMin = i > 0 || hasMinBound;
                TKey childMin = i > 0 ? node.Keys[i - 1] : minBound;
                bool childHasMax = i < node.KeyCount || hasMaxBound;
                TKey childMax = i < node.KeyCount ? node.Keys[i] : maxBound;

                if (!ValidateNode(child, depth + 1, false, childHasMin, childMin, childHasMax, childMax, ref expectedLeafDepth, ref actualCount, error))
                    return false;
            }

            return true;
        }
    }
}
