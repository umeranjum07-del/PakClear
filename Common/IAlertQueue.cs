using System.Collections.Generic;
using PakClear.Models;

namespace PakClear.Common
{
    /// <summary>
    /// Thread-safe priority queue contract for border security alerts.
    /// Implemented by Module B using a custom binary max-heap.
    /// </summary>
    public interface IAlertQueue
    {
        int Count { get; }
        void Enqueue(AlertCase alert);
        AlertCase? DequeueHighest();
        AlertCase? Peek();
        bool Remove(AlertCase alert);
        bool Remove(string caseId);
        IReadOnlyList<AlertCase> Snapshot();
    }
}