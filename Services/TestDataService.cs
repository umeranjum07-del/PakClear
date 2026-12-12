using System;
using System.Collections.Generic;
using PakClear.Models;
using PakClear.Services.Biometrics;

namespace PakClear.Services
{
    public class TestScenario
    {
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public Passenger Passenger { get; set; } = new();
        public FlightManifest Manifest { get; set; } = new();
        public string MrzLine1 { get; set; } = string.Empty;
        public string MrzLine2 { get; set; } = string.Empty;
        public float[] ReferenceEmbedding { get; set; } = Array.Empty<float>();
        public float[] LiveEmbedding { get; set; } = Array.Empty<float>();
        public string ExpectedOutcome { get; set; } = "AUTO_CLEARED";
        public string BadgeClass { get; set; } = "SUCCESS";
    }

    /// <summary>
    /// Test Data Provider containing realistic scenarios for live evaluation,
    /// grading defenses with Sir Sultan, and unit testing.
    /// </summary>
    public static class TestDataService
    {
        private static readonly FaceBiometricService BioService = new();

        public static List<TestScenario> GetScenarios()
        {
            var list = new List<TestScenario>();

            // 1. SCENARIO A: Valid Passenger - Ayesha Khan (Full Auto Clearance)
            var p1 = new Passenger
            {
                PassengerID = 1,
                PassportNumber = "PK1029384",
                CNIC = "35201-1982734-1",
                FullName = "Ayesha Khan",
                Nationality = "PAK",
                Gender = "F",
                DateOfBirth = new DateTime(1998, 4, 14),
                PassportExpiry = new DateTime(2030, 5, 20),
                IssuingCountry = "PAK"
            };
            var m1 = new FlightManifest
            {
                ManifestID = 1,
                FlightNumber = "PK 301",
                Airline = "Pakistan International Airlines",
                OriginAirport = "KHI",
                DestinationAirport = "ISB",
                DepartureTime = DateTime.UtcNow.AddMinutes(45),
                SeatNumber = "14B",
                PNR = "PKR982",
                PassportNumber = "PK1029384",
                GateAssigned = "Gate A3",
                BoardingStatus = "CHECKED_IN"
            };
            var emb1 = BioService.GenerateEmbedding("AyeshaKhan_PK1029384", noiseFactor: 0.0);
            var liveEmb1 = BioService.GenerateEmbedding("AyeshaKhan_PK1029384", noiseFactor: 0.04); // high similarity ~94%
            list.Add(new TestScenario
            {
                Title = "1. Legitimate Passenger (Ayesha Khan)",
                Description = "Valid passport, verified PK 301 manifest, clean ECL record, 94% face match. Result: AUTO CLEARED & Gate Opens.",
                Passenger = p1,
                Manifest = m1,
                // ICAO TD3 MRZ (2 lines of 44 chars)
                MrzLine1 = "P<PAK<<AYESHA<KHAN<<<<<<<<<<<<<<<<<<<<<<<<<<",
                MrzLine2 = "PK10293840PAK9804142F3005202<<<<<<<<<<<<<<06",
                ReferenceEmbedding = emb1,
                LiveEmbedding = liveEmb1,
                ExpectedOutcome = "AUTO_CLEARED",
                BadgeClass = "SUCCESS"
            });

            // 2. SCENARIO B: ECL Watchlist Suspect - Tariq Mehmood (NAB Reference #4412/2024)
            var p2 = new Passenger
            {
                PassengerID = 6,
                PassportNumber = "PK9918234",
                CNIC = "35202-1122334-7",
                FullName = "Tariq Mehmood",
                Nationality = "PAK",
                Gender = "M",
                DateOfBirth = new DateTime(1975, 10, 12),
                PassportExpiry = new DateTime(2028, 4, 10),
                IssuingCountry = "PAK"
            };
            var m2 = new FlightManifest
            {
                ManifestID = 5,
                FlightNumber = "PK 785",
                Airline = "Pakistan International Airlines",
                OriginAirport = "ISB",
                DestinationAirport = "LHR",
                DepartureTime = DateTime.UtcNow.AddMinutes(60),
                SeatNumber = "19D",
                PNR = "PIA741",
                PassportNumber = "PK9918234",
                GateAssigned = "Gate A3",
                BoardingStatus = "CHECKED_IN"
            };
            var emb2 = BioService.GenerateEmbedding("TariqMehmood_PK9918234", noiseFactor: 0.0);
            var liveEmb2 = BioService.GenerateEmbedding("TariqMehmood_PK9918234", noiseFactor: 0.03);
            list.Add(new TestScenario
            {
                Title = "2. ECL Watchlist Intercept (Tariq Mehmood)",
                Description = "Exit Control List hit (NAB FIR #4412 - Offload & Detain). Immediate Priority 1 alert routed to Officer Console.",
                Passenger = p2,
                Manifest = m2,
                MrzLine1 = "P<PAK<<TARIQ<MEHMOOD<<<<<<<<<<<<<<<<<<<<<<<<",
                MrzLine2 = "PK99182345PAK7510120M2804109<<<<<<<<<<<<<<02",
                ReferenceEmbedding = emb2,
                LiveEmbedding = liveEmb2,
                ExpectedOutcome = "ECL_INTERCEPT_DETAIN",
                BadgeClass = "CRITICAL"
            });

            // 3. SCENARIO C: Biometric Impostor / Face Mismatch (Cosine Similarity < 0.75)
            var p3 = new Passenger
            {
                PassengerID = 2,
                PassportNumber = "PK2048593",
                CNIC = "37405-8374829-3",
                FullName = "Umer Anjum Khan",
                Nationality = "PAK",
                Gender = "M",
                DateOfBirth = new DateTime(2001, 8, 22),
                PassportExpiry = new DateTime(2031, 9, 15),
                IssuingCountry = "PAK"
            };
            var m3 = new FlightManifest
            {
                ManifestID = 2,
                FlightNumber = "PK 785",
                Airline = "Pakistan International Airlines",
                OriginAirport = "ISB",
                DestinationAirport = "LHR",
                DepartureTime = DateTime.UtcNow.AddMinutes(60),
                SeatNumber = "03A",
                PNR = "PIA482",
                PassportNumber = "PK2048593",
                GateAssigned = "Gate A1",
                BoardingStatus = "CHECKED_IN"
            };
            var emb3 = BioService.GenerateEmbedding("UmerAnjumKhan_PK2048593", noiseFactor: 0.0);
            var impostorEmb3 = BioService.GenerateImpostorEmbedding(); // random unrelated face ~50%
            list.Add(new TestScenario
            {
                Title = "3. Biometric Impostor Mismatch (52% Similarity)",
                Description = "Impostor presenting legitimate traveler's passport. Similarity < 0.75 threshold. Sent to Officer Console for Manual Review.",
                Passenger = p3,
                Manifest = m3,
                MrzLine1 = "P<PAK<<UMER<ANJUM<KHAN<<<<<<<<<<<<<<<<<<<<<<",
                MrzLine2 = "PK20485934PAK0108223M3109158<<<<<<<<<<<<<<08",
                ReferenceEmbedding = emb3,
                LiveEmbedding = impostorEmb3,
                ExpectedOutcome = "OFFICER_REVIEW_HOLD",
                BadgeClass = "WARNING"
            });

            // 4. SCENARIO D: Unmanifested / Missing Flight Ticket
            var p4 = new Passenger
            {
                PassengerID = 4,
                PassportNumber = "PK4829103",
                CNIC = "35201-4829104-4",
                FullName = "Alsa Amir",
                Nationality = "PAK",
                Gender = "F",
                DateOfBirth = new DateTime(2002, 6, 30),
                PassportExpiry = new DateTime(2032, 1, 25),
                IssuingCountry = "PAK"
            };
            // No manifest matching this gate
            list.Add(new TestScenario
            {
                Title = "4. Flight Manifest Discrepancy",
                Description = "Passenger not found on active flight manifest for this terminal gate. Flagged for gate agent verification.",
                Passenger = p4,
                Manifest = new FlightManifest { FlightNumber = "NONE", BoardingStatus = "NOT_FOUND" },
                MrzLine1 = "P<PAK<<ALSA<AMIR<<<<<<<<<<<<<<<<<<<<<<<<<<<<",
                MrzLine2 = "PK48291031PAK0206307F3201252<<<<<<<<<<<<<<04",
                ReferenceEmbedding = BioService.GenerateEmbedding("AlsaAmir_PK4829103"),
                LiveEmbedding = BioService.GenerateEmbedding("AlsaAmir_PK4829103"),
                ExpectedOutcome = "OFFICER_REVIEW_HOLD",
                BadgeClass = "WARNING"
            });

            return list;
        }

        public static List<EclWatchlistEntry> GetDefaultEclList()
        {
            return new List<EclWatchlistEntry>
            {
                new()
                {
                    WatchlistID = 1,
                    PassportNumber = "PK9918234",
                    CNIC = "35202-1122334-7",
                    FullName = "Tariq Mehmood",
                    OffenseCategory = "High Value Financial Fraud",
                    IssuingAgency = "National Accountability Bureau (NAB)",
                    FirReference = "FIR-NAB-4412/2024",
                    RestrictionLevel = "OFFLOAD_AND_DETAIN",
                    ReasonNotes = "Supreme Court ECL Notice - Offload immediately and notify FIA Airport Incharge.",
                    AddedDate = DateTime.UtcNow.AddDays(-30),
                    IsActive = true
                },
                new()
                {
                    WatchlistID = 2,
                    PassportNumber = "PK8827361",
                    CNIC = "37405-9988776-9",
                    FullName = "Farooq Cheema",
                    OffenseCategory = "Transnational Smuggling & Red Notice",
                    IssuingAgency = "Interpol / FIA Anti-Narcotics",
                    FirReference = "INTERPOL-RD-2023-889",
                    RestrictionLevel = "OFFLOAD_AND_DETAIN",
                    ReasonNotes = "Red Notice fugitive wanted in extradition proceedings.",
                    AddedDate = DateTime.UtcNow.AddDays(-60),
                    IsActive = true
                }
            };
        }

        public static List<FlightManifest> GetDefaultManifests()
        {
            return new List<FlightManifest>
            {
                new()
                {
                    ManifestID = 1,
                    FlightNumber = "PK 301",
                    Airline = "Pakistan International Airlines",
                    OriginAirport = "KHI",
                    DestinationAirport = "ISB",
                    DepartureTime = DateTime.UtcNow.AddMinutes(45),
                    SeatNumber = "14B",
                    PNR = "PKR982",
                    PassportNumber = "PK1029384",
                    GateAssigned = "Gate A3",
                    BoardingStatus = "CHECKED_IN"
                },
                new()
                {
                    ManifestID = 2,
                    FlightNumber = "PK 785",
                    Airline = "Pakistan International Airlines",
                    OriginAirport = "ISB",
                    DestinationAirport = "LHR",
                    DepartureTime = DateTime.UtcNow.AddMinutes(60),
                    SeatNumber = "03A",
                    PNR = "PIA482",
                    PassportNumber = "PK2048593",
                    GateAssigned = "Gate A1",
                    BoardingStatus = "CHECKED_IN"
                },
                new()
                {
                    ManifestID = 3,
                    FlightNumber = "EK 601",
                    Airline = "Emirates",
                    OriginAirport = "KHI",
                    DestinationAirport = "DXB",
                    DepartureTime = DateTime.UtcNow.AddMinutes(90),
                    SeatNumber = "22F",
                    PNR = "EMR741",
                    PassportNumber = "PK3948201",
                    GateAssigned = "Gate A2",
                    BoardingStatus = "CHECKED_IN"
                },
                new()
                {
                    ManifestID = 5,
                    FlightNumber = "PK 785",
                    Airline = "Pakistan International Airlines",
                    OriginAirport = "ISB",
                    DestinationAirport = "LHR",
                    DepartureTime = DateTime.UtcNow.AddMinutes(60),
                    SeatNumber = "19D",
                    PNR = "PIA741",
                    PassportNumber = "PK9918234",
                    GateAssigned = "Gate A3",
                    BoardingStatus = "CHECKED_IN"
                }
            };
        }
    }
}
