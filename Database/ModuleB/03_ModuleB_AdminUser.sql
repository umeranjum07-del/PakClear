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
