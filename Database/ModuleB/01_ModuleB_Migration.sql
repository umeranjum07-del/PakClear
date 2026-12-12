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
