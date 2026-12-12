-- ============================================================================
-- PakClear - Audit Tamper Test Script (SSMS DEMO ONLY)
-- Changes FinalDecision on LogID = 2 directly in SQL so Verify Chain detects it.
-- Run Tamper_Fix.sql afterwards to restore the row.
-- ============================================================================

USE PakClearDB;
GO

UPDATE dbo.GATE_AUDIT_LOGS
SET FinalDecision = 'OFFICER_REJECTED'
WHERE LogID = 2;
GO

SELECT LogID, GateID, PassportNumber, FinalDecision, Sha256VerificationHash
FROM dbo.GATE_AUDIT_LOGS
WHERE LogID = 2;
GO

PRINT 'Tamper test applied to LogID = 2. Click Verify Chain in the app now.';
GO
