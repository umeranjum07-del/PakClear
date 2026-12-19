using System;

namespace PakClear.Services.Ecl
{
    /// <summary>
    /// Raised after the ECL watchlist changes in the database, so every running screening engine
    /// (Kiosk, Console) reloads its in-memory hash table and sees the change immediately.
    /// </summary>
    public static class EclChangeNotifier
    {
        public static event Action? Changed;

        public static void NotifyChanged() => Changed?.Invoke();
    }
}
