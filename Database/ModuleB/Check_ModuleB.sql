-- Quick check that Module B columns exist and data is present.
USE PakClearDB;
GO
SELECT TOP 5 BadgeID, Role, Salt, FailedAttempts, LockedUntil FROM dbo.USERS;
SELECT TOP 5 LogID, PreviousHash, Sha256VerificationHash FROM dbo.GATE_AUDIT_LOGS;
SELECT COUNT(*) AS TotalUsers FROM dbo.USERS;
GO
