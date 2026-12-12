-- Unlocks all officer accounts (use after testing the 3-wrong-password lock).
USE PakClearDB;
GO
UPDATE dbo.USERS SET FailedAttempts = 0, LockedUntil = NULL;
GO
PRINT 'All users unlocked.';
GO
