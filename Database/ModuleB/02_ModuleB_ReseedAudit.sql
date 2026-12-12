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
