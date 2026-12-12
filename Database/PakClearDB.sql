-- ============================================================================
-- PakClear — Next-Gen AI-Powered Airport Immigration & e-Gate System
-- University of Engineering and Technology (UET) - Institute of Data Science
-- Database: PakClearDB (SQL Server 2022)
-- Lead Architect: Khizra Liaqat (2025-APC-72) & Team (Umer, Alsa, Anoosha)
-- Supervisor: Sir Sultan
-- ============================================================================

USE master;
GO

IF NOT EXISTS (SELECT * FROM sys.databases WHERE name = 'PakClearDB')
BEGIN
    CREATE DATABASE PakClearDB;
    PRINT 'Database PakClearDB created successfully.';
END
GO

USE PakClearDB;
GO

-- ----------------------------------------------------------------------------
-- 1. FIA OFFICER USERS TABLE
-- ----------------------------------------------------------------------------
IF OBJECT_ID('dbo.USERS', 'U') IS NOT NULL DROP TABLE dbo.USERS;
GO
CREATE TABLE dbo.USERS (
    UserID INT IDENTITY(1,1) PRIMARY KEY,
    BadgeID NVARCHAR(50) NOT NULL UNIQUE,
    FullName NVARCHAR(150) NOT NULL,
    RankTitle NVARCHAR(100) NOT NULL,
    StationID NVARCHAR(50) NOT NULL DEFAULT 'ISB-TERMINAL-1',
    PasswordHash NVARCHAR(256) NOT NULL, -- SHA-256 hashed
    Salt NVARCHAR(64) NULL,
    FailedAttempts INT NOT NULL DEFAULT 0,
    LockedUntil DATETIME2 NULL,
    Role NVARCHAR(50) NOT NULL CHECK (Role IN ('SUPERVISOR', 'BORDER_OFFICER', 'ADMIN')),
    IsActive BIT NOT NULL DEFAULT 1,
    LastLogin DATETIME2 NULL,
    CreatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
);
GO

-- ----------------------------------------------------------------------------
-- 2. PASSENGERS REGISTER TABLE (Civil Aviation / NADRA Sync)
-- ----------------------------------------------------------------------------
IF OBJECT_ID('dbo.PASSENGERS', 'U') IS NOT NULL DROP TABLE dbo.PASSENGERS;
GO
CREATE TABLE dbo.PASSENGERS (
    PassengerID INT IDENTITY(1,1) PRIMARY KEY,
    PassportNumber NVARCHAR(20) NOT NULL UNIQUE,
    CNIC NVARCHAR(20) NOT NULL,
    FullName NVARCHAR(150) NOT NULL,
    Nationality NVARCHAR(10) NOT NULL DEFAULT 'PAK',
    Gender CHAR(1) NOT NULL CHECK (Gender IN ('M', 'F', 'X')),
    DateOfBirth DATE NOT NULL,
    PassportExpiry DATE NOT NULL,
    IssuingCountry NVARCHAR(10) NOT NULL DEFAULT 'PAK',
    PhotoUrl NVARCHAR(500) NULL,
    BiometricEmbedding128 NVARCHAR(MAX) NULL, -- JSON serialized 128-d float array
    CreatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
);
GO

-- ----------------------------------------------------------------------------
-- 3. FLIGHT MANIFEST TABLE (Airlines PNR & Boarding Pass Data)
-- ----------------------------------------------------------------------------
IF OBJECT_ID('dbo.FLIGHT_MANIFEST', 'U') IS NOT NULL DROP TABLE dbo.FLIGHT_MANIFEST;
GO
CREATE TABLE dbo.FLIGHT_MANIFEST (
    ManifestID INT IDENTITY(1,1) PRIMARY KEY,
    FlightNumber NVARCHAR(20) NOT NULL,
    Airline NVARCHAR(100) NOT NULL,
    OriginAirport NVARCHAR(10) NOT NULL,
    DestinationAirport NVARCHAR(10) NOT NULL,
    DepartureTime DATETIME2 NOT NULL,
    SeatNumber NVARCHAR(10) NOT NULL,
    PNR NVARCHAR(10) NOT NULL,
    PassportNumber NVARCHAR(20) NOT NULL,
    GateAssigned NVARCHAR(20) NOT NULL DEFAULT 'Gate A3',
    BoardingStatus NVARCHAR(30) NOT NULL CHECK (BoardingStatus IN ('CHECKED_IN', 'GATE_HOLD', 'BOARDED', 'CANCELLED')),
    CreatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
);
GO

CREATE NONCLUSTERED INDEX IX_Manifest_Passport ON dbo.FLIGHT_MANIFEST(PassportNumber);
CREATE NONCLUSTERED INDEX IX_Manifest_Flight ON dbo.FLIGHT_MANIFEST(FlightNumber);
CREATE UNIQUE NONCLUSTERED INDEX UX_Manifest_PnrPassport ON dbo.FLIGHT_MANIFEST(PNR, PassportNumber);
GO

-- ----------------------------------------------------------------------------
-- 4. EXIT CONTROL LIST (ECL) WATCHLIST TABLE
-- ----------------------------------------------------------------------------
IF OBJECT_ID('dbo.ECL_WATCHLIST', 'U') IS NOT NULL DROP TABLE dbo.ECL_WATCHLIST;
GO
CREATE TABLE dbo.ECL_WATCHLIST (
    WatchlistID INT IDENTITY(1,1) PRIMARY KEY,
    PassportNumber NVARCHAR(20) NOT NULL UNIQUE,
    CNIC NVARCHAR(20) NULL,
    FullName NVARCHAR(150) NOT NULL,
    OffenseCategory NVARCHAR(150) NOT NULL, -- e.g., 'NAB Financial Crime', 'Anti-Terrorism Act', 'Court Restraint'
    IssuingAgency NVARCHAR(100) NOT NULL,   -- e.g., 'NAB', 'FIA-HQ', 'Supreme Court', 'Interpol'
    FirReference NVARCHAR(100) NOT NULL,
    RestrictionLevel NVARCHAR(50) NOT NULL CHECK (RestrictionLevel IN ('OFFLOAD_AND_DETAIN', 'INTERROGATE_ONLY', 'TRAVEL_BAN')),
    ReasonNotes NVARCHAR(MAX) NULL,
    PhotoUrl NVARCHAR(500) NULL,
    FaceEmbedding128 NVARCHAR(MAX) NULL,
    AddedDate DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    IsActive BIT NOT NULL DEFAULT 1
);
GO

-- ----------------------------------------------------------------------------
-- 4b. ECL CHANGE LOG TABLE (Audit trail for watchlist mutations)
-- ----------------------------------------------------------------------------
IF OBJECT_ID('dbo.ECL_CHANGE_LOG', 'U') IS NOT NULL DROP TABLE dbo.ECL_CHANGE_LOG;
GO
CREATE TABLE dbo.ECL_CHANGE_LOG (
    ChangeID INT IDENTITY(1,1) PRIMARY KEY,
    WatchlistID INT NOT NULL,
    ChangedBy NVARCHAR(50) NOT NULL,
    ChangeType NVARCHAR(30) NOT NULL,
    ChangedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    OldValueJson NVARCHAR(MAX) NULL,
    NewValueJson NVARCHAR(MAX) NULL
);
GO

CREATE NONCLUSTERED INDEX IX_ECL_Passport ON dbo.ECL_WATCHLIST(PassportNumber);
GO

-- ----------------------------------------------------------------------------
-- 5. GATE AUDIT LOGS TABLE (Tamper-Evident SHA-256 Chained Logs)
-- ----------------------------------------------------------------------------
IF OBJECT_ID('dbo.GATE_AUDIT_LOGS', 'U') IS NOT NULL DROP TABLE dbo.GATE_AUDIT_LOGS;
GO
CREATE TABLE dbo.GATE_AUDIT_LOGS (
    LogID INT IDENTITY(1,1) PRIMARY KEY,
    LogTimestamp DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    GateID NVARCHAR(50) NOT NULL,
    PassportNumber NVARCHAR(20) NOT NULL,
    PassengerName NVARCHAR(150) NOT NULL,
    FlightNumber NVARCHAR(20) NOT NULL,
    BiometricCosineScore FLOAT NOT NULL,
    EclWatchlistStatus NVARCHAR(50) NOT NULL, -- 'CLEAR' or 'ECL_MATCH_FLAGGED'
    ManifestStatus NVARCHAR(50) NOT NULL,     -- 'CONFIRMED' or 'DISCREPANCY'
    FinalDecision NVARCHAR(50) NOT NULL CHECK (FinalDecision IN (
        'AUTO_CLEARED',
        'OFFICER_OVERRIDE_APPROVED',
        'OFFICER_REJECTED',
        'ECL_INTERCEPT_DETAIN',
        'SYSTEM_SCAN_ERROR'
    )),
    OfficerBadgeID NVARCHAR(50) NULL,
    OfficerNotes NVARCHAR(500) NULL,
    PreviousHash NVARCHAR(64) NULL,
    Sha256VerificationHash NVARCHAR(64) NOT NULL
);
GO

CREATE NONCLUSTERED INDEX IX_Audit_GateTime ON dbo.GATE_AUDIT_LOGS(GateID, LogTimestamp DESC);
GO

-- ----------------------------------------------------------------------------
-- STORED PROCEDURES
-- ----------------------------------------------------------------------------

-- Procedure 1: Fast Lookup for ECL Screening
IF OBJECT_ID('dbo.sp_ScreenPassengerAgainstEcl', 'P') IS NOT NULL DROP PROCEDURE dbo.sp_ScreenPassengerAgainstEcl;
GO
CREATE PROCEDURE dbo.sp_ScreenPassengerAgainstEcl
    @PassportNumber NVARCHAR(20)
AS
BEGIN
    SET NOCOUNT ON;
    SELECT 
        WatchlistID, PassportNumber, CNIC, FullName, 
        OffenseCategory, IssuingAgency, FirReference, 
        RestrictionLevel, ReasonNotes, AddedDate, IsActive
    FROM dbo.ECL_WATCHLIST
    WHERE PassportNumber = @PassportNumber AND IsActive = 1;
END;
GO

-- Procedure 2: Validate Passenger Flight Manifest
IF OBJECT_ID('dbo.sp_ValidateFlightManifest', 'P') IS NOT NULL DROP PROCEDURE dbo.sp_ValidateFlightManifest;
GO
CREATE PROCEDURE dbo.sp_ValidateFlightManifest
    @PassportNumber NVARCHAR(20),
    @FlightNumber NVARCHAR(20) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SELECT TOP 1
        ManifestID, FlightNumber, Airline, OriginAirport, 
        DestinationAirport, DepartureTime, SeatNumber, 
        PNR, PassportNumber, GateAssigned, BoardingStatus
    FROM dbo.FLIGHT_MANIFEST
    WHERE PassportNumber = @PassportNumber
      AND (@FlightNumber IS NULL OR FlightNumber = @FlightNumber)
    ORDER BY DepartureTime DESC;
END;
GO

-- Procedure 3: Record Audit Event
IF OBJECT_ID('dbo.sp_LogGateAuditEvent', 'P') IS NOT NULL DROP PROCEDURE dbo.sp_LogGateAuditEvent;
GO
CREATE PROCEDURE dbo.sp_LogGateAuditEvent
    @GateID NVARCHAR(50),
    @PassportNumber NVARCHAR(20),
    @PassengerName NVARCHAR(150),
    @FlightNumber NVARCHAR(20),
    @BiometricCosineScore FLOAT,
    @EclWatchlistStatus NVARCHAR(50),
    @ManifestStatus NVARCHAR(50),
    @FinalDecision NVARCHAR(50),
    @OfficerBadgeID NVARCHAR(50) = NULL,
    @OfficerNotes NVARCHAR(500) = NULL,
    @Sha256Hash NVARCHAR(64),
    @PreviousHash NVARCHAR(64) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    INSERT INTO dbo.GATE_AUDIT_LOGS (
        GateID, PassportNumber, PassengerName, FlightNumber,
        BiometricCosineScore, EclWatchlistStatus, ManifestStatus,
        FinalDecision, OfficerBadgeID, OfficerNotes, PreviousHash, Sha256VerificationHash
    )
    VALUES (
        @GateID, @PassportNumber, @PassengerName, @FlightNumber,
        @BiometricCosineScore, @EclWatchlistStatus, @ManifestStatus,
        @FinalDecision, @OfficerBadgeID, @OfficerNotes, @PreviousHash, @Sha256Hash
    );
    SELECT SCOPE_IDENTITY() AS NewLogID;
END;
GO

-- Procedure 4: Get Next N Departures Ordered by DepartureTime (Module D)
IF OBJECT_ID('dbo.sp_GetNextDepartures', 'P') IS NOT NULL DROP PROCEDURE dbo.sp_GetNextDepartures;
GO
CREATE PROCEDURE dbo.sp_GetNextDepartures
    @TopN INT = 5,
    @FromUtc DATETIME2 = NULL
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Cutoff DATETIME2 = ISNULL(@FromUtc, SYSUTCDATETIME());
    SELECT TOP (@TopN)
        FlightNumber,
        MAX(Airline) AS Airline,
        MAX(OriginAirport) AS OriginAirport,
        MAX(DestinationAirport) AS DestinationAirport,
        MIN(DepartureTime) AS DepartureTime,
        MAX(GateAssigned) AS GateAssigned,
        COUNT(*) AS TotalBookings,
        SUM(CASE WHEN BoardingStatus = 'BOARDED' THEN 1 ELSE 0 END) AS BoardedCount,
        SUM(CASE WHEN BoardingStatus IN ('CHECKED_IN', 'GATE_HOLD') THEN 1 ELSE 0 END) AS PendingCount
    FROM dbo.FLIGHT_MANIFEST
    WHERE DepartureTime >= @Cutoff
      AND BoardingStatus <> 'CANCELLED'
    GROUP BY FlightNumber
    ORDER BY MIN(DepartureTime) ASC;
END;
GO

-- Procedure 5: Update Boarding Status by PNR with Validation (Module D)
IF OBJECT_ID('dbo.sp_UpdateBoardingStatus', 'P') IS NOT NULL DROP PROCEDURE dbo.sp_UpdateBoardingStatus;
GO
CREATE PROCEDURE dbo.sp_UpdateBoardingStatus
    @PNR NVARCHAR(10),
    @BoardingStatus NVARCHAR(30)
AS
BEGIN
    SET NOCOUNT ON;
    IF @BoardingStatus NOT IN ('CHECKED_IN', 'GATE_HOLD', 'BOARDED', 'CANCELLED')
    BEGIN
        RAISERROR('Invalid BoardingStatus. Allowed: CHECKED_IN, GATE_HOLD, BOARDED, CANCELLED.', 16, 1);
        RETURN;
    END

    IF NOT EXISTS (SELECT 1 FROM dbo.FLIGHT_MANIFEST WHERE PNR = @PNR)
    BEGIN
        RAISERROR('PNR not found in FLIGHT_MANIFEST.', 16, 1);
        RETURN;
    END

    UPDATE dbo.FLIGHT_MANIFEST
    SET BoardingStatus = @BoardingStatus
    WHERE PNR = @PNR;

    SELECT
        ManifestID, FlightNumber, Airline, OriginAirport,
        DestinationAirport, DepartureTime, SeatNumber,
        PNR, PassportNumber, GateAssigned, BoardingStatus
    FROM dbo.FLIGHT_MANIFEST
    WHERE PNR = @PNR;
END;
GO

-- Procedure 6: Get Manifest Record by PNR (Module D)
IF OBJECT_ID('dbo.sp_GetManifestByPnr', 'P') IS NOT NULL DROP PROCEDURE dbo.sp_GetManifestByPnr;
GO
CREATE PROCEDURE dbo.sp_GetManifestByPnr
    @PNR NVARCHAR(10)
AS
BEGIN
    SET NOCOUNT ON;
    SELECT
        ManifestID, FlightNumber, Airline, OriginAirport,
        DestinationAirport, DepartureTime, SeatNumber,
        PNR, PassportNumber, GateAssigned, BoardingStatus
    FROM dbo.FLIGHT_MANIFEST
    WHERE PNR = @PNR;
END;
GO

-- ----------------------------------------------------------------------------
-- SEED DATA FOR TESTING & EVALUATION (Sir Sultan / Presentation Demo)
-- ----------------------------------------------------------------------------

-- Seed FIA Officers
INSERT INTO dbo.USERS (BadgeID, FullName, RankTitle, StationID, PasswordHash, Role)
VALUES 
('FIA-7841', 'Ahmed Raza', 'Assistant Director FIA', 'ISB-TERMINAL-1', '5e884898da28047151d0e56f8dc6292773603d0d6aabbdd62a11ef721d1542d8', 'SUPERVISOR'), -- password: 'password'
('FIA-8820', 'Fatima Malik', 'Inspector Border Control', 'ISB-TERMINAL-1', '5e884898da28047151d0e56f8dc6292773603d0d6aabbdd62a11ef721d1542d8', 'BORDER_OFFICER'),
('FIA-9012', 'Kamran Abbasi', 'Sub-Inspector Immigration', 'LHE-TERMINAL-2', '5e884898da28047151d0e56f8dc6292773603d0d6aabbdd62a11ef721d1542d8', 'BORDER_OFFICER');

-- Seed Passengers (Legitimate Travelers + Test Profiles)
INSERT INTO dbo.PASSENGERS (PassportNumber, CNIC, FullName, Nationality, Gender, DateOfBirth, PassportExpiry, IssuingCountry)
VALUES
('PK1029384', '35201-1982734-1', 'Ayesha Khan', 'PAK', 'F', '1998-04-14', '2030-05-20', 'PAK'),
('PK2048593', '37405-8374829-3', 'Umer Anjum Khan', 'PAK', 'M', '2001-08-22', '2031-09-15', 'PAK'),
('PK3948201', '35202-9182746-2', 'Khizra Liaqat', 'PAK', 'F', '2002-02-18', '2031-11-10', 'PAK'),
('PK4829103', '35201-4829104-4', 'Alsa Amir', 'PAK', 'F', '2002-06-30', '2032-01-25', 'PAK'),
('PK5739201', '35202-6729103-6', 'Anoosha Hussain', 'PAK', 'F', '2001-12-05', '2031-08-14', 'PAK'),
('PK9918234', '35202-1122334-7', 'Tariq Mehmood', 'PAK', 'M', '1975-10-12', '2028-04-10', 'PAK'),
('PK8827361', '37405-9988776-9', 'Farooq Cheema', 'PAK', 'M', '1983-03-25', '2027-12-19', 'PAK');

-- Seed Flight Manifest
INSERT INTO dbo.FLIGHT_MANIFEST (FlightNumber, Airline, OriginAirport, DestinationAirport, DepartureTime, SeatNumber, PNR, PassportNumber, GateAssigned, BoardingStatus)
VALUES
('PK 301', 'Pakistan International Airlines', 'KHI', 'ISB', DATEADD(MINUTE, 45, SYSUTCDATETIME()), '14B', 'PKR982', 'PK1029384', 'Gate A3', 'CHECKED_IN'),
('PK 785', 'Pakistan International Airlines', 'ISB', 'LHR', DATEADD(MINUTE, 60, SYSUTCDATETIME()), '03A', 'PIA482', 'PK2048593', 'Gate A1', 'CHECKED_IN'),
('EK 601', 'Emirates', 'KHI', 'DXB', DATEADD(MINUTE, 90, SYSUTCDATETIME()), '22F', 'EMR741', 'PK3948201', 'Gate A2', 'CHECKED_IN'),

('PK 785', 'Pakistan International Airlines', 'ISB', 'LHR', DATEADD(MINUTE, 60, SYSUTCDATETIME()), '19D', 'PIA741', 'PK9918234', 'Gate A3', 'CHECKED_IN'), -- ECL Suspect booked on PK 785!
('PK 301', 'Pakistan International Airlines', 'KHI', 'ISB', DATEADD(MINUTE, 45, SYSUTCDATETIME()), '26A', 'PKR332', 'PK8827361', 'Gate A2', 'CHECKED_IN'); -- ECL Suspect booked on PK 301!

-- Seed Exit Control List (ECL) Watchlist (Strictly for testing high-priority security alerts)
INSERT INTO dbo.ECL_WATCHLIST (PassportNumber, CNIC, FullName, OffenseCategory, IssuingAgency, FirReference, RestrictionLevel, ReasonNotes)
VALUES
('PK9918234', '35202-1122334-7', 'Tariq Mehmood', 'High Value Financial Fraud', 'National Accountability Bureau (NAB)', 'FIR-NAB-4412/2024', 'OFFLOAD_AND_DETAIN', 'Supreme Court ECL Notice - Offload immediately and notify FIA Airport Incharge.'),
('PK8827361', '37405-9988776-9', 'Farooq Cheema', 'Transnational Smuggling & Red Notice', 'Interpol / FIA Anti-Narcotics', 'INTERPOL-RD-2023-889', 'OFFLOAD_AND_DETAIN', 'Red Notice fugitive wanted in extradition proceedings.');

-- Seed Initial Audit Log history
INSERT INTO dbo.GATE_AUDIT_LOGS (GateID, PassportNumber, PassengerName, FlightNumber, BiometricCosineScore, EclWatchlistStatus, ManifestStatus, FinalDecision, OfficerBadgeID, OfficerNotes, Sha256VerificationHash)
VALUES
('Gate A1', 'PK2048593', 'Umer Anjum Khan', 'PK 785', 0.94, 'CLEAR', 'CONFIRMED', 'AUTO_CLEARED', NULL, 'Automated biometric match verified', 'a1b2c3d4e5f67890123456789abcdef0123456789abcdef0123456789abcdef0'),
('Gate A2', 'PK3948201', 'Khizra Liaqat', 'EK 601', 0.91, 'CLEAR', 'CONFIRMED', 'AUTO_CLEARED', NULL, 'Automated biometric match verified', 'b2c3d4e5f67890123456789abcdef0123456789abcdef0123456789abcdef01a'),
('Gate A3', 'PK9918234', 'Tariq Mehmood', 'PK 785', 0.88, 'ECL_MATCH_FLAGGED', 'CONFIRMED', 'ECL_INTERCEPT_DETAIN', 'FIA-7841', 'ECL intercept confirmed by Officer Ahmed Raza. Escort dispatched.', 'c3d4e5f67890123456789abcdef0123456789abcdef0123456789abcdef01ab2');

PRINT 'PakClearDB schema and seed data inserted successfully.';
GO
