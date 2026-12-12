-- ============================================================================
-- PakClear - Audit Tamper Fix Script (SSMS DEMO ONLY)
-- Restores FinalDecision on LogID = 2 back to its original value (AUTO_CLEARED).
-- ============================================================================

USE PakClearDB;
GO

UPDATE dbo.GATE_AUDIT_LOGS
SET FinalDecision = 'AUTO_CLEARED'
WHERE LogID = 2;
GO

SELECT LogID, GateID, PassportNumber, FinalDecision, Sha256VerificationHash
FROM dbo.GATE_AUDIT_LOGS
WHERE LogID = 2;
GO

PRINT 'LogID = 2 restored to AUTO_CLEARED. Click Verify Chain in the app now.';
GO
