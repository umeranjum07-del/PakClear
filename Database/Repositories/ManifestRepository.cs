using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using PakClear.Common;
using PakClear.Models;
using PakClear.Services;

namespace PakClear.Database.Repositories
{
    /// <summary>
    /// Repository for FLIGHT_MANIFEST with parameterised SQL, stored-procedure callers,
    /// and thread-safe in-memory fallback when SQL Server LocalDB is offline.
    /// </summary>
    public class ManifestRepository : Repository<FlightManifest>
    {
        private readonly object _fallbackLock = new();
        private readonly List<FlightManifest> _inMemoryStore = new();
        private readonly HashSet<string> _knownPassports = new(StringComparer.OrdinalIgnoreCase)
        {
            "PK1029384", "PK2048593", "PK3948201", "PK4829103",
            "PK5739201", "PK9918234", "PK8827361"
        };
        private int _nextFallbackId = 100;
        private bool _usingFallback;

        public bool IsUsingFallback
        {
            get { lock (_fallbackLock) return _usingFallback; }
        }

        public event EventHandler<ManifestChangedEventArgs>? ManifestChanged;

        public ManifestRepository(bool seedDefaultFallback = true)
        {
            if (seedDefaultFallback)
            {
                SeedInMemoryDefaults();
            }
        }

        private void SeedInMemoryDefaults()
        {
            lock (_fallbackLock)
            {
                if (_inMemoryStore.Count > 0) return;

                foreach (var m in TestDataService.GetDefaultManifests())
                {
                    _inMemoryStore.Add(Clone(m));
                    _knownPassports.Add(m.PassportNumber);
                    if (m.ManifestID >= _nextFallbackId) _nextFallbackId = m.ManifestID + 1;
                }

                // Ensure PK8827361 (Farooq Cheema) from PakClearDB.sql seed is also represented
                if (!_inMemoryStore.Any(x => x.PNR.Equals("PKR332", StringComparison.OrdinalIgnoreCase)))
                {
                    _inMemoryStore.Add(new FlightManifest
                    {
                        ManifestID = 6,
                        FlightNumber = "PK 301",
                        Airline = "Pakistan International Airlines",
                        OriginAirport = "KHI",
                        DestinationAirport = "ISB",
                        DepartureTime = DateTime.UtcNow.AddMinutes(45),
                        SeatNumber = "26A",
                        PNR = "PKR332",
                        PassportNumber = "PK8827361",
                        GateAssigned = "Gate A2",
                        BoardingStatus = "CHECKED_IN"
                    });
                }
            }
        }

        /// <summary>
        /// Appends deterministic generated bookings to the in-memory store for Module D standalone mode &amp; benchmarks.
        /// </summary>
        public int SeedGeneratedBookings(int additionalCount = 5000)
        {
            lock (_fallbackLock)
            {
                string[] airlines =
                {
                    "Pakistan International Airlines",
                    "Emirates",
                    "Qatar Airways",
                    "Airblue",
                    "SereneAir"
                };
                string[] flights = { "PK 301", "PK 785", "EK 601", "QR 615", "PA 201", "ER 503" };
                string[] origins = { "KHI", "ISB", "ISB", "ISB", "LHE", "ISB" };
                string[] dests = { "ISB", "LHR", "DXB", "DOH", "DXB", "KHI" };
                string[] gates = { "Gate A1", "Gate A2", "Gate A3", "Gate A4" };
                string[] statuses = { "CHECKED_IN", "CHECKED_IN", "CHECKED_IN", "GATE_HOLD", "BOARDED" };
                char[] seatLetters = { 'A', 'B', 'C', 'D', 'E', 'F' };

                var baseTime = DateTime.UtcNow;
                int added = 0;

                for (int i = 0; i < additionalCount; i++)
                {
                    string pnr = $"PK{1000 + i:D4}";
                    if (pnr.Length > 6) pnr = $"M{i:D5}";

                    string passport = $"PK{3000000 + i:D7}";
                    int fIdx = i % flights.Length;
                    int row = (i % 35) + 1;
                    char seatCol = seatLetters[i % seatLetters.Length];

                    _knownPassports.Add(passport);

                    if (_inMemoryStore.Any(x => x.PNR.Equals(pnr, StringComparison.OrdinalIgnoreCase) &&
                                                x.PassportNumber.Equals(passport, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    _inMemoryStore.Add(new FlightManifest
                    {
                        ManifestID = _nextFallbackId++,
                        FlightNumber = flights[fIdx],
                        Airline = airlines[fIdx % airlines.Length],
                        OriginAirport = origins[fIdx],
                        DestinationAirport = dests[fIdx],
                        DepartureTime = baseTime.AddMinutes(30 + (fIdx * 35) + (i % 6) * 20),
                        SeatNumber = $"{row:D2}{seatCol}",
                        PNR = pnr,
                        PassportNumber = passport,
                        GateAssigned = gates[fIdx % gates.Length],
                        BoardingStatus = statuses[i % statuses.Length]
                    });
                    added++;
                }

                return added;
            }
        }

        public void RegisterKnownPassport(string passportNumber)
        {
            if (string.IsNullOrWhiteSpace(passportNumber)) return;
            lock (_fallbackLock)
            {
                _knownPassports.Add(passportNumber.Trim().ToUpperInvariant());
            }
        }

        public async Task<bool> PassengerExistsAsync(string passportNumber, CancellationToken cancellationToken = default)
        {
            string normalized = (passportNumber ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(normalized)) return false;

            if (await IsDatabaseOnlineAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    using var conn = await DatabaseConnection.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                    using var cmd = CreateParameterizedCommand(
                        "SELECT COUNT(1) FROM dbo.PASSENGERS WHERE PassportNumber = @PassportNumber",
                        conn,
                        CommandType.Text,
                        null,
                        ("@PassportNumber", normalized));
                    int count = Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
                    if (count > 0) return true;
                }
                catch
                {
                    // Fall back to known passport check
                }
            }

            lock (_fallbackLock)
            {
                return _knownPassports.Contains(normalized);
            }
        }

        public override async Task<List<FlightManifest>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            if (await IsDatabaseOnlineAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    var list = new List<FlightManifest>();
                    using var conn = await DatabaseConnection.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                    using var cmd = CreateParameterizedCommand(
                        "SELECT ManifestID, FlightNumber, Airline, OriginAirport, DestinationAirport, DepartureTime, SeatNumber, PNR, PassportNumber, GateAssigned, BoardingStatus FROM dbo.FLIGHT_MANIFEST ORDER BY DepartureTime ASC",
                        conn);
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        list.Add(ReadManifest(reader));
                    }

                    lock (_fallbackLock)
                    {
                        _usingFallback = false;
                        if (list.Count > 0)
                        {
                            _inMemoryStore.Clear();
                            _inMemoryStore.AddRange(list.Select(Clone));
                        }
                    }
                    return list;
                }
                catch
                {
                    // Fall through to in-memory store
                }
            }

            lock (_fallbackLock)
            {
                _usingFallback = true;
                return _inMemoryStore.Select(Clone).ToList();
            }
        }

        public override async Task<FlightManifest?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        {
            if (await IsDatabaseOnlineAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    using var conn = await DatabaseConnection.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                    using var cmd = CreateParameterizedCommand(
                        "SELECT ManifestID, FlightNumber, Airline, OriginAirport, DestinationAirport, DepartureTime, SeatNumber, PNR, PassportNumber, GateAssigned, BoardingStatus FROM dbo.FLIGHT_MANIFEST WHERE ManifestID = @ManifestID",
                        conn,
                        CommandType.Text,
                        null,
                        ("@ManifestID", id));
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        return ReadManifest(reader);
                    return null;
                }
                catch
                {
                    // Fall back
                }
            }

            lock (_fallbackLock)
            {
                var found = _inMemoryStore.FirstOrDefault(m => m.ManifestID == id);
                return found == null ? null : Clone(found);
            }
        }

        public override async Task<FlightManifest> InsertAsync(FlightManifest entity, CancellationToken cancellationToken = default)
        {
            NormalizeEntity(entity);

            if (await IsDatabaseOnlineAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    using var conn = await DatabaseConnection.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                    const string sql = @"
INSERT INTO dbo.FLIGHT_MANIFEST (FlightNumber, Airline, OriginAirport, DestinationAirport, DepartureTime, SeatNumber, PNR, PassportNumber, GateAssigned, BoardingStatus)
VALUES (@FlightNumber, @Airline, @OriginAirport, @DestinationAirport, @DepartureTime, @SeatNumber, @PNR, @PassportNumber, @GateAssigned, @BoardingStatus);
SELECT CAST(SCOPE_IDENTITY() AS INT);";

                    using var cmd = CreateParameterizedCommand(
                        sql,
                        conn,
                        CommandType.Text,
                        null,
                        ("@FlightNumber", entity.FlightNumber),
                        ("@Airline", entity.Airline),
                        ("@OriginAirport", entity.OriginAirport),
                        ("@DestinationAirport", entity.DestinationAirport),
                        ("@DepartureTime", entity.DepartureTime),
                        ("@SeatNumber", entity.SeatNumber),
                        ("@PNR", entity.PNR),
                        ("@PassportNumber", entity.PassportNumber),
                        ("@GateAssigned", entity.GateAssigned),
                        ("@BoardingStatus", entity.BoardingStatus));

                    entity.ManifestID = Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
                    lock (_fallbackLock)
                    {
                        _inMemoryStore.Add(Clone(entity));
                        _knownPassports.Add(entity.PassportNumber);
                    }
                    RaiseChanged("CREATED", entity);
                    return entity;
                }
                catch (SqlException ex) when (ex.Number is 2601 or 2627)
                {
                    throw new InvalidOperationException($"Duplicate booking: PNR '{entity.PNR}' with Passport '{entity.PassportNumber}' already exists.", ex);
                }
                catch (InvalidOperationException)
                {
                    throw;
                }
                catch
                {
                    // Fall back if DB disconnected mid-call
                }
            }

            lock (_fallbackLock)
            {
                if (_inMemoryStore.Any(m =>
                    m.PNR.Equals(entity.PNR, StringComparison.OrdinalIgnoreCase) &&
                    m.PassportNumber.Equals(entity.PassportNumber, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException($"Duplicate booking: PNR '{entity.PNR}' with Passport '{entity.PassportNumber}' already exists.");
                }

                if (entity.ManifestID <= 0)
                    entity.ManifestID = _nextFallbackId++;

                _inMemoryStore.Add(Clone(entity));
                _knownPassports.Add(entity.PassportNumber);
            }

            RaiseChanged("CREATED", entity);
            return entity;
        }

        public override async Task<bool> UpdateAsync(FlightManifest entity, CancellationToken cancellationToken = default)
        {
            NormalizeEntity(entity);

            if (await IsDatabaseOnlineAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    using var conn = await DatabaseConnection.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                    const string sql = @"
UPDATE dbo.FLIGHT_MANIFEST
SET FlightNumber = @FlightNumber,
    Airline = @Airline,
    OriginAirport = @OriginAirport,
    DestinationAirport = @DestinationAirport,
    DepartureTime = @DepartureTime,
    SeatNumber = @SeatNumber,
    PNR = @PNR,
    PassportNumber = @PassportNumber,
    GateAssigned = @GateAssigned,
    BoardingStatus = @BoardingStatus
WHERE ManifestID = @ManifestID;";

                    using var cmd = CreateParameterizedCommand(
                        sql,
                        conn,
                        CommandType.Text,
                        null,
                        ("@ManifestID", entity.ManifestID),
                        ("@FlightNumber", entity.FlightNumber),
                        ("@Airline", entity.Airline),
                        ("@OriginAirport", entity.OriginAirport),
                        ("@DestinationAirport", entity.DestinationAirport),
                        ("@DepartureTime", entity.DepartureTime),
                        ("@SeatNumber", entity.SeatNumber),
                        ("@PNR", entity.PNR),
                        ("@PassportNumber", entity.PassportNumber),
                        ("@GateAssigned", entity.GateAssigned),
                        ("@BoardingStatus", entity.BoardingStatus));

                    int rows = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    if (rows > 0)
                    {
                        UpdateInMemoryItem(entity);
                        RaiseChanged("UPDATED", entity);
                        return true;
                    }
                    return false;
                }
                catch (SqlException ex) when (ex.Number is 2601 or 2627)
                {
                    throw new InvalidOperationException($"Duplicate booking: PNR '{entity.PNR}' with Passport '{entity.PassportNumber}' already exists.", ex);
                }
                catch (InvalidOperationException)
                {
                    throw;
                }
                catch
                {
                    // Fall back
                }
            }

            bool updated;
            lock (_fallbackLock)
            {
                if (_inMemoryStore.Any(m =>
                    m.ManifestID != entity.ManifestID &&
                    m.PNR.Equals(entity.PNR, StringComparison.OrdinalIgnoreCase) &&
                    m.PassportNumber.Equals(entity.PassportNumber, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException($"Duplicate booking: PNR '{entity.PNR}' with Passport '{entity.PassportNumber}' already exists.");
                }

                int idx = _inMemoryStore.FindIndex(m => m.ManifestID == entity.ManifestID);
                if (idx >= 0)
                {
                    _inMemoryStore[idx] = Clone(entity);
                    updated = true;
                }
                else
                {
                    updated = false;
                }
            }

            if (updated) RaiseChanged("UPDATED", entity);
            return updated;
        }

        public override async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
        {
            var existing = await GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
            if (existing == null) return false;

            existing.BoardingStatus = "CANCELLED";
            return await UpdateAsync(existing, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Calls dbo.sp_UpdateBoardingStatus (or in-memory fallback) to transition a booking's status by PNR.
        /// </summary>
        public async Task<FlightManifest?> UpdateBoardingStatusViaSpAsync(
            string pnr,
            string boardingStatus,
            CancellationToken cancellationToken = default)
        {
            string normPnr = (pnr ?? string.Empty).Trim().ToUpperInvariant();
            string normStatus = (boardingStatus ?? string.Empty).Trim().ToUpperInvariant();

            if (normStatus is not ("CHECKED_IN" or "GATE_HOLD" or "BOARDED" or "CANCELLED"))
                throw new ArgumentException($"Invalid BoardingStatus '{boardingStatus}'.", nameof(boardingStatus));

            if (await IsDatabaseOnlineAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    using var conn = await DatabaseConnection.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                    using var cmd = CreateParameterizedCommand(
                        "dbo.sp_UpdateBoardingStatus",
                        conn,
                        CommandType.StoredProcedure,
                        null,
                        ("@PNR", normPnr),
                        ("@BoardingStatus", normStatus));
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        var updated = ReadManifest(reader);
                        UpdateInMemoryItem(updated);
                        RaiseChanged(normStatus == "CANCELLED" ? "CANCELLED" : "STATUS_CHANGED", updated);
                        return updated;
                    }
                }
                catch
                {
                    // Fall back
                }
            }

            FlightManifest? item;
            lock (_fallbackLock)
            {
                item = _inMemoryStore.FirstOrDefault(m => m.PNR.Equals(normPnr, StringComparison.OrdinalIgnoreCase));
                if (item != null)
                {
                    item.BoardingStatus = normStatus;
                    item = Clone(item);
                }
            }

            if (item != null)
                RaiseChanged(normStatus == "CANCELLED" ? "CANCELLED" : "STATUS_CHANGED", item);
            return item;
        }

        public Task<FlightManifest?> CancelBookingAsync(string pnr, CancellationToken cancellationToken = default)
        {
            return UpdateBoardingStatusViaSpAsync(pnr, "CANCELLED", cancellationToken);
        }

        /// <summary>
        /// Calls dbo.sp_GetManifestByPnr (or in-memory fallback).
        /// </summary>
        public async Task<FlightManifest?> GetManifestByPnrViaSpAsync(string pnr, CancellationToken cancellationToken = default)
        {
            string normPnr = (pnr ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(normPnr)) return null;

            if (await IsDatabaseOnlineAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    using var conn = await DatabaseConnection.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                    using var cmd = CreateParameterizedCommand(
                        "dbo.sp_GetManifestByPnr",
                        conn,
                        CommandType.StoredProcedure,
                        null,
                        ("@PNR", normPnr));
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        return ReadManifest(reader);
                    return null;
                }
                catch
                {
                    // Fall back
                }
            }

            lock (_fallbackLock)
            {
                var found = _inMemoryStore.FirstOrDefault(m => m.PNR.Equals(normPnr, StringComparison.OrdinalIgnoreCase));
                return found == null ? null : Clone(found);
            }
        }

        /// <summary>
        /// Calls dbo.sp_ValidateFlightManifest (or in-memory fallback).
        /// </summary>
        public async Task<FlightManifest?> ValidateFlightManifestViaSpAsync(
            string passportNumber,
            string? flightNumber = null,
            CancellationToken cancellationToken = default)
        {
            string normPassport = (passportNumber ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(normPassport)) return null;

            if (await IsDatabaseOnlineAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    using var conn = await DatabaseConnection.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                    using var cmd = CreateParameterizedCommand(
                        "dbo.sp_ValidateFlightManifest",
                        conn,
                        CommandType.StoredProcedure,
                        null,
                        ("@PassportNumber", normPassport),
                        ("@FlightNumber", string.IsNullOrWhiteSpace(flightNumber) ? null : flightNumber.Trim()));
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        return ReadManifest(reader);
                    return null;
                }
                catch
                {
                    // Fall back
                }
            }

            lock (_fallbackLock)
            {
                var found = _inMemoryStore
                    .Where(m => m.PassportNumber.Equals(normPassport, StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrWhiteSpace(flightNumber) ||
                                 m.FlightNumber.Equals(flightNumber.Trim(), StringComparison.OrdinalIgnoreCase)))
                    .OrderByDescending(m => m.DepartureTime)
                    .FirstOrDefault();
                return found == null ? null : Clone(found);
            }
        }

        /// <summary>
        /// Calls dbo.sp_GetNextDepartures (or aggregates from in-memory fallback).
        /// </summary>
        public async Task<List<FlightDepartureItem>> GetNextDeparturesViaSpAsync(
            int topN = 5,
            DateTime? fromUtc = null,
            CancellationToken cancellationToken = default)
        {
            DateTime cutoff = fromUtc ?? DateTime.UtcNow;

            if (await IsDatabaseOnlineAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    var items = new List<FlightDepartureItem>();
                    using var conn = await DatabaseConnection.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                    using var cmd = CreateParameterizedCommand(
                        "dbo.sp_GetNextDepartures",
                        conn,
                        CommandType.StoredProcedure,
                        null,
                        ("@TopN", topN),
                        ("@FromUtc", cutoff));
                    using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        int total = reader.GetInt32(reader.GetOrdinal("TotalBookings"));
                        int boarded = reader.GetInt32(reader.GetOrdinal("BoardedCount"));
                        int pending = reader.GetInt32(reader.GetOrdinal("PendingCount"));
                        items.Add(new FlightDepartureItem
                        {
                            FlightNumber = reader.GetString(reader.GetOrdinal("FlightNumber")),
                            Airline = reader.GetString(reader.GetOrdinal("Airline")),
                            OriginAirport = reader.GetString(reader.GetOrdinal("OriginAirport")),
                            DestinationAirport = reader.GetString(reader.GetOrdinal("DestinationAirport")),
                            DepartureTime = reader.GetDateTime(reader.GetOrdinal("DepartureTime")),
                            GateAssigned = reader.GetString(reader.GetOrdinal("GateAssigned")),
                            TotalBookings = total,
                            BoardedCount = boarded,
                            CheckedInCount = pending
                        });
                    }
                    return items;
                }
                catch
                {
                    // Fall back
                }
            }

            lock (_fallbackLock)
            {
                return _inMemoryStore
                    .Where(m => m.DepartureTime >= cutoff && !m.BoardingStatus.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase))
                    .GroupBy(m => m.FlightNumber, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new FlightDepartureItem
                    {
                        FlightNumber = g.First().FlightNumber,
                        Airline = g.First().Airline,
                        OriginAirport = g.First().OriginAirport,
                        DestinationAirport = g.First().DestinationAirport,
                        DepartureTime = g.Min(x => x.DepartureTime),
                        GateAssigned = g.First().GateAssigned,
                        TotalBookings = g.Count(),
                        BoardedCount = g.Count(x => x.BoardingStatus == "BOARDED"),
                        CheckedInCount = g.Count(x => x.BoardingStatus is "CHECKED_IN" or "GATE_HOLD")
                    })
                    .OrderBy(d => d.DepartureTime)
                    .Take(topN)
                    .ToList();
            }
        }

        public async Task<int> ReassignFlightGateAsync(string flightNumber, string newGate, CancellationToken cancellationToken = default)
        {
            string normFlight = (flightNumber ?? string.Empty).Trim();
            string normGate = (newGate ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(normFlight) || string.IsNullOrEmpty(normGate)) return 0;

            int updatedCount = 0;

            if (await IsDatabaseOnlineAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await ExecuteTransactionAsync(async (conn, tx) =>
                    {
                        using var cmd = CreateParameterizedCommand(
                            "UPDATE dbo.FLIGHT_MANIFEST SET GateAssigned = @GateAssigned WHERE FlightNumber = @FlightNumber",
                            conn,
                            CommandType.Text,
                            tx,
                            ("@GateAssigned", normGate),
                            ("@FlightNumber", normFlight));
                        updatedCount = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    updatedCount = 0;
                }
            }

            lock (_fallbackLock)
            {
                foreach (var item in _inMemoryStore.Where(m => m.FlightNumber.Equals(normFlight, StringComparison.OrdinalIgnoreCase)))
                {
                    item.GateAssigned = normGate;
                    if (updatedCount == 0) updatedCount++;
                }
            }

            if (updatedCount > 0)
            {
                ManifestChanged?.Invoke(this, new ManifestChangedEventArgs
                {
                    ChangeType = "GATE_REASSIGNED",
                    FlightNumber = normFlight,
                    GateAssigned = normGate
                });
            }

            return updatedCount;
        }

        private void UpdateInMemoryItem(FlightManifest entity)
        {
            lock (_fallbackLock)
            {
                int idx = _inMemoryStore.FindIndex(m => m.ManifestID == entity.ManifestID ||
                    (m.PNR.Equals(entity.PNR, StringComparison.OrdinalIgnoreCase) &&
                     m.PassportNumber.Equals(entity.PassportNumber, StringComparison.OrdinalIgnoreCase)));
                if (idx >= 0)
                    _inMemoryStore[idx] = Clone(entity);
                else
                    _inMemoryStore.Add(Clone(entity));
            }
        }

        private void RaiseChanged(string changeType, FlightManifest entity)
        {
            ManifestChanged?.Invoke(this, new ManifestChangedEventArgs
            {
                ChangeType = changeType,
                Pnr = entity.PNR,
                FlightNumber = entity.FlightNumber,
                GateAssigned = entity.GateAssigned,
                BoardingStatus = entity.BoardingStatus
            });
        }

        private static void NormalizeEntity(FlightManifest entity)
        {
            entity.PNR = (entity.PNR ?? string.Empty).Trim().ToUpperInvariant();
            entity.PassportNumber = (entity.PassportNumber ?? string.Empty).Trim().ToUpperInvariant();
            entity.FlightNumber = (entity.FlightNumber ?? string.Empty).Trim().ToUpperInvariant();
            entity.SeatNumber = (entity.SeatNumber ?? string.Empty).Trim().ToUpperInvariant();
            entity.OriginAirport = (entity.OriginAirport ?? string.Empty).Trim().ToUpperInvariant();
            entity.DestinationAirport = (entity.DestinationAirport ?? string.Empty).Trim().ToUpperInvariant();
            entity.BoardingStatus = string.IsNullOrWhiteSpace(entity.BoardingStatus)
                ? "CHECKED_IN"
                : entity.BoardingStatus.Trim().ToUpperInvariant();
        }

        private static FlightManifest ReadManifest(SqlDataReader reader) => new()
        {
            ManifestID = reader.GetInt32(reader.GetOrdinal("ManifestID")),
            FlightNumber = reader.GetString(reader.GetOrdinal("FlightNumber")),
            Airline = reader.GetString(reader.GetOrdinal("Airline")),
            OriginAirport = reader.GetString(reader.GetOrdinal("OriginAirport")),
            DestinationAirport = reader.GetString(reader.GetOrdinal("DestinationAirport")),
            DepartureTime = reader.GetDateTime(reader.GetOrdinal("DepartureTime")),
            SeatNumber = reader.GetString(reader.GetOrdinal("SeatNumber")),
            PNR = reader.GetString(reader.GetOrdinal("PNR")),
            PassportNumber = reader.GetString(reader.GetOrdinal("PassportNumber")),
            GateAssigned = reader.GetString(reader.GetOrdinal("GateAssigned")),
            BoardingStatus = reader.GetString(reader.GetOrdinal("BoardingStatus"))
        };

        private static FlightManifest Clone(FlightManifest m) => new()
        {
            ManifestID = m.ManifestID,
            FlightNumber = m.FlightNumber,
            Airline = m.Airline,
            OriginAirport = m.OriginAirport,
            DestinationAirport = m.DestinationAirport,
            DepartureTime = m.DepartureTime,
            SeatNumber = m.SeatNumber,
            PNR = m.PNR,
            PassportNumber = m.PassportNumber,
            GateAssigned = m.GateAssigned,
            BoardingStatus = m.BoardingStatus
        };
    }
}
