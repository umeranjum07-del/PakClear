-- ALL-IN-ONE Module B setup. Run in SSMS (any database). Order: migration, reseed audit chain, admin user.
-- Run AFTER PakClearDB.sql (Khizra's base script).

-- ################ 01_ModuleB_Migration.sql ################
-- ============================================================================
-- PakClear - Module B Database Migration
-- Safe to run multiple times (idempotent).
-- Adds login security columns to dbo.USERS and hash-chaining column to
-- dbo.GATE_AUDIT_LOGS without modifying PakClearDB.sql.
-- ============================================================================

USE PakClearDB;
GO

-- 1. Add Salt to dbo.USERS
IF OBJECT_ID(N'dbo.USERS', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.USERS') AND name = N'Salt')
BEGIN
    ALTER TABLE dbo.USERS ADD Salt NVARCHAR(64) NULL;
    PRINT 'Added column Salt to dbo.USERS.';
END
ELSE
    PRINT 'Column Salt already exists on dbo.USERS (or table missing) - skipped.';
GO

-- 2. Add FailedAttempts to dbo.USERS (default 0)
IF OBJECT_ID(N'dbo.USERS', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.USERS') AND name = N'FailedAttempts')
BEGIN
    ALTER TABLE dbo.USERS ADD FailedAttempts INT NOT NULL CONSTRAINT DF_USERS_FailedAttempts DEFAULT 0;
    PRINT 'Added column FailedAttempts to dbo.USERS.';
END
ELSE
    PRINT 'Column FailedAttempts already exists on dbo.USERS (or table missing) - skipped.';
GO

-- 3. Add LockedUntil to dbo.USERS
IF OBJECT_ID(N'dbo.USERS', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.USERS') AND name = N'LockedUntil')
BEGIN
    ALTER TABLE dbo.USERS ADD LockedUntil DATETIME2 NULL;
    PRINT 'Added column LockedUntil to dbo.USERS.';
END
ELSE
    PRINT 'Column LockedUntil already exists on dbo.USERS (or table missing) - skipped.';
GO

-- 4. Add PreviousHash to dbo.GATE_AUDIT_LOGS
IF OBJECT_ID(N'dbo.GATE_AUDIT_LOGS', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.GATE_AUDIT_LOGS') AND name = N'PreviousHash')
BEGIN
    ALTER TABLE dbo.GATE_AUDIT_LOGS ADD PreviousHash NVARCHAR(64) NULL;
    PRINT 'Added column PreviousHash to dbo.GATE_AUDIT_LOGS.';
END
ELSE
    PRINT 'Column PreviousHash already exists on dbo.GATE_AUDIT_LOGS (or table missing) - skipped.';
GO

PRINT 'Module B migration completed.';
GO

-- ################ 02_ModuleB_ReseedAudit.sql ################
-- ============================================================================
-- PakClear - Module B Audit Chain Reseed Script
-- Recomputes PreviousHash and Sha256VerificationHash for all existing rows
-- in dbo.GATE_AUDIT_LOGS using the exact canonical formula.
-- Prerequisite: run 01_ModuleB_Migration.sql first.
-- ============================================================================

USE PakClearDB;
GO

SET NOCOUNT ON;

DECLARE @LogID INT;
DECLARE @LogTimestamp DATETIME2;
DECLARE @GateID NVARCHAR(50);
DECLARE @PassportNumber NVARCHAR(20);
DECLARE @FlightNumber NVARCHAR(20);
DECLARE @BiometricCosineScore FLOAT;
DECLARE @EclWatchlistStatus NVARCHAR(50);
DECLARE @ManifestStatus NVARCHAR(50);
DECLARE @FinalDecision NVARCHAR(50);
DECLARE @OfficerBadgeID NVARCHAR(50);
DECLARE @OfficerNotes NVARCHAR(500);

DECLARE @PreviousHash VARCHAR(64) = REPLICATE('0', 64);
DECLARE @TimestampIso VARCHAR(30);
DECLARE @ScoreStr VARCHAR(30);
DECLARE @CanonicalPayload VARCHAR(MAX);
DECLARE @NewHash VARCHAR(64);
DECLARE @RowCount INT = 0;

BEGIN TRANSACTION;

DECLARE audit_cursor CURSOR LOCAL FAST_FORWARD FOR
    SELECT LogID, LogTimestamp, GateID, PassportNumber, FlightNumber,
           BiometricCosineScore, EclWatchlistStatus, ManifestStatus,
           FinalDecision, OfficerBadgeID, OfficerNotes
    FROM dbo.GATE_AUDIT_LOGS WITH (TABLOCKX)
    ORDER BY LogID ASC;

OPEN audit_cursor;
FETCH NEXT FROM audit_cursor INTO
    @LogID, @LogTimestamp, @GateID, @PassportNumber, @FlightNumber,
    @BiometricCosineScore, @EclWatchlistStatus, @ManifestStatus,
    @FinalDecision, @OfficerBadgeID, @OfficerNotes;

WHILE @@FETCH_STATUS = 0
BEGIN
    SET @TimestampIso =
        CONVERT(VARCHAR(19), @LogTimestamp, 126) + '.' +
        RIGHT('0000000' + CAST(DATEPART(NANOSECOND, @LogTimestamp) / 100 AS VARCHAR(7)), 7) + 'Z';

    SET @ScoreStr = CAST(CAST(@BiometricCosineScore AS DECIMAL(18, 3)) AS VARCHAR(30));

    SET @CanonicalPayload =
        ISNULL(@PreviousHash, '') + '|' +
        @TimestampIso + '|' +
        ISNULL(CAST(@GateID AS VARCHAR(50)), '') + '|' +
        ISNULL(CAST(@PassportNumber AS VARCHAR(20)), '') + '|' +
        ISNULL(CAST(@FlightNumber AS VARCHAR(20)), '') + '|' +
        @ScoreStr + '|' +
        ISNULL(CAST(@EclWatchlistStatus AS VARCHAR(50)), '') + '|' +
        ISNULL(CAST(@ManifestStatus AS VARCHAR(50)), '') + '|' +
        ISNULL(CAST(@FinalDecision AS VARCHAR(50)), '') + '|' +
        ISNULL(CAST(@OfficerBadgeID AS VARCHAR(50)), '') + '|' +
        ISNULL(CAST(@OfficerNotes AS VARCHAR(500)), '');

    SET @NewHash = LOWER(CONVERT(VARCHAR(64), HASHBYTES('SHA2_256', @CanonicalPayload), 2));

    UPDATE dbo.GATE_AUDIT_LOGS
    SET PreviousHash = @PreviousHash, Sha256VerificationHash = @NewHash
    WHERE LogID = @LogID;

    SET @PreviousHash = @NewHash;
    SET @RowCount = @RowCount + 1;

    FETCH NEXT FROM audit_cursor INTO
        @LogID, @LogTimestamp, @GateID, @PassportNumber, @FlightNumber,
        @BiometricCosineScore, @EclWatchlistStatus, @ManifestStatus,
        @FinalDecision, @OfficerBadgeID, @OfficerNotes;
END

CLOSE audit_cursor;
DEALLOCATE audit_cursor;

COMMIT TRANSACTION;

PRINT 'Reseeded ' + CAST(@RowCount AS VARCHAR(10)) + ' audit log row(s) with valid SHA-256 hash chain.';
GO

-- ################ 03_ModuleB_AdminUser.sql ################
-- ============================================================================
-- PakClear - Module B Admin Seed Script
-- Creates ADMIN user FIA-0001 with password 'admin123' if not already present.
-- Safe to run multiple times. Run 01_ModuleB_Migration.sql first.
-- ============================================================================

USE PakClearDB;
GO

IF OBJECT_ID(N'dbo.USERS', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.USERS WHERE BadgeID = N'FIA-0001')
BEGIN
    INSERT INTO dbo.USERS (BadgeID, FullName, RankTitle, StationID, PasswordHash, Role, IsActive, Salt, FailedAttempts, LockedUntil)
    VALUES (
        N'FIA-0001', N'Tariq Javed', N'Chief Systems Administrator', N'HQ-ISLAMABAD',
        LOWER(CONVERT(VARCHAR(64), HASHBYTES('SHA2_256', 'admin123'), 2)),
        N'ADMIN', 1, NULL, 0, NULL
    );
    PRINT 'Created ADMIN user FIA-0001 (password: admin123).';
END
ELSE
    PRINT 'ADMIN user FIA-0001 already exists (or dbo.USERS missing) - skipped.';
GO

