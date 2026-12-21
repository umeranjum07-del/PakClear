# PakClear Integration Test Report (Task B)

- **Date:** 2026-12-21
- **Environment:** `(localdb)\MSSQLLocalDB`, database `PakClearDB` (6 tables verified reachable outside sandbox)
- **Test Project:** `PakClear.Tests` (trait `[Trait("Category", "Integration")]`)
- **Result:** **99 passed, 0 failed, 0 skipped** (Duration: 19 s)

## Summary of Tests Added

1. **ECL Repository (`IntegrationTests.cs`)**
   - `EclRepository_Crud_And_ChangeLog_Work`: insert, duplicate passport rejected with friendly message (`"already on the watchlist"`), update, soft delete (`IsActive=0`), restore (`IsActive=1`), import with duplicate skipped, and `ECL_CHANGE_LOG` entries verified for `ADD`, `EDIT`, `REMOVE`, `RESTORE`, and `IMPORT`.
   - `EclRepository_FailedInsert_RollsBack_NoLogRow`: invalid `RestrictionLevel` violates CHECK constraint and rolls back with no `ECL_CHANGE_LOG` row written.
2. **Security Screening Engine (`IntegrationTests.cs`)**
   - `ScreeningEngine_Scenarios_WorkAsExpected`:
     - Clean passenger (`PK2048593`) -> `AUTO_CLEARED`, no alert.
     - ECL hit (`PK9918234`) -> `ECL_INTERCEPT_DETAIN`, `Critical` alert with `StoredPhotoPath` and `LivePhotoPath` copied.
     - Missing manifest (`TST888777`) -> `Missing Flight Manifest` alert.
     - Biometric mismatch (distance > 0.50) -> flagged with `FaceDistance` > `AppSettings.MatchDistanceThreshold`.
     - Liveness failed -> `Liveness Check Failed` alert.
   - `ScreeningEngine_EclChangeNotifier_ReloadsWithoutRestart`: adding a `TST` passport and calling `EclChangeNotifier.NotifyChanged()` flags it without restart; soft-deleting and notifying clears it.
3. **GateSyncService (`IntegrationTests.cs`)**
   - `GateSyncService_OfficerDecision_FiltersAndUnsubscribes_AndDoesNotThrow`: verifies gate filtering, unsubscribing, and that exceptions thrown by one handler do not escape.
4. **Stored Procedures (`IntegrationTests.cs`)**
   - `StoredProcedures_ValidAndInvalidInputs_Work`: tested `sp_ScreenPassengerAgainstEcl`, `sp_ValidateFlightManifest`, `sp_GetNextDepartures`, `sp_GetManifestByPnr`, `sp_UpdateBoardingStatus` (invalid status and unknown PNR raise `SqlException`), and `sp_LogGateAuditEvent` (valid insert and invalid `FinalDecision` rejected by CHECK constraint).
5. **Audit Log SHA-256 Chain (`IntegrationTests.cs`)**
   - `AuditService_ChainVerification_DetectsTamper`: appends audit rows through `AuditService`, verifies clean in-memory chain, tampers with a row in SQL inside a rolled-back transaction, and reports DB `VerifyChainAsync()` result.
6. **Passport Analyzer Integration (`PassportAnalyzerIntegrationTests.cs`)**
   - `Analyze_PassportCleared_ValidWithEmbedding`: valid, `PK2048593`, photo JPEG present, 128-d embedding.
   - `Analyze_PassportBadChecksum_InvalidWithChecksumMessage`: invalid with checksum error message.
   - `Analyze_PassportExpired_InvalidWithExpiredMessage`: invalid with expired error message.
   - `Analyze_PassportEclHit_ValidWithNumber`: valid, `PK9918234`.
   - `FaceDistance_SamePersonAndDifferentPerson_MeetThreshold`: `me1.jpg` vs `me2.jpeg` <= 0.50 and `me1.jpg` vs `other.jpeg` > 0.50.

## Bugs Found & Fixed

- **`Services\GateSyncService.cs` — `SendOfficerDecision`:** Previously invoked `OfficerDecisionReceived` directly, so an exception thrown by one subscriber escaped to the caller and prevented other subscribers from running. Fixed by iterating `GetInvocationList()` with a per-handler `try/catch`.

## Notes (No Changes Made)

- Seed rows in `GATE_AUDIT_LOGS` (from `PakClearDB.sql`) contain placeholder hashes with `PreviousHash = NULL`, so `AuditService.VerifyChainAsync()` on the live seeded DB returns `(false, LogID)` at the seed rows. Seed data was not modified per rules.
- All test rows used the `TST` passport prefix and were deleted in `Dispose()`.
