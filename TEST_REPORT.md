# PakClear Test Report (Combined: Tasks A, B, and C)

- **Date:** 2026-12-21
- **Environment:** .NET 8 (`net8.0-windows`, `x64`), `(localdb)\MSSQLLocalDB` (`PakClearDB`)
- **Test Project:** `PakClear.Tests` (xUnit)

## 1. Overall Test Results

Command: `dotnet test PakClear.Tests\PakClear.Tests.csproj --no-build --no-restore --verbosity normal`

- **Total:** 109
- **Passed:** 109
- **Failed:** 0
- **Skipped:** 0
- **Duration:** 25.2 s
- **Build:** 0 Errors, 0 Warnings (with `--no-restore`)

### Breakdown by Suite
| Suite | Passed | Failed | Notes |
|---|---:|---:|---|
| Task A — Pure unit tests (`IcaoMrzParserTests`, `FaceBiometricServiceTests`, `DsaTests`, `EclHashTableServiceTests`, `EclValidatorTests`, `EclCsvImporterTests`, `AuditAndAuthTests`) | 89 | 0 | All tests pass, including `AuditService_LeadingLegacyRowsWithEmptyPreviousHash_AreSkipped_AndValidChainAfterVerifies` and `AuditService_TamperingAfterLeadingLegacyRows_IsStillDetectedWithLogId`. |
| Task B — Integration tests (`IntegrationTests`, `PassportAnalyzerIntegrationTests`) | 12 | 0 | All LocalDB, ECL CRUD, screening engine, GateSyncService, stored procedures, and Dlib/Tesseract image tests passed. |
| Task C — UI smoke tests (`UiSmokeTests`) | 8 | 0 | All windows, Kiosk views (`EN`/`UR`), and `TravelDetailsView` data test pass after loading `App.xaml` merged resources into the test `Application` instance. |

## 2. Bugs Found

| Severity | Area | File & Line | Summary |
|---|---|---|---|
| **High** | Audit Chain | `Services\Audit\AuditService.cs:510-539` | `VerifyRecords` did not skip leading legacy seed rows where `PreviousHash` is empty/null, causing `VerifyChainAsync()` to return `(false, LogID)` on the seeded database (**Fixed** in `281babc`). |
| **Medium** | MRZ Validation | `Services\Ocr\IcaoMrzParser.cs:98` | `ParseTd3` omits `OverallCompositeCheckValid` from `IsValid` (compensated in `PassportAnalyzer`, not in `SecurityScreeningEngine`). |
| **Medium** | Event Dispatch | `Services\GateSyncService.cs` | `SendOfficerDecision` invoked subscribers directly, allowing one handler's exception to block other subscribers (**Fixed** in `9b72811`). |
| **Low** | Test Data | `Services\TestDataService.cs` | Hardcoded MRZ check digits for `PK9918234`, `PK2048593`, and `PK4829103` do not match ICAO Mod-10. |
| **Low** | MRZ Normalization | `Services\Ocr\IcaoMrzParser.cs:143` | `CleanMrzLine` trims before replacing spaces with `<`. |
| **Low** | Biometrics API | `Services\Biometrics\FaceBiometricService.cs` | `ValidateEmbeddingPair` truncates mismatched non-zero vector lengths instead of throwing; `ComputeCosineSimilarity` clamps to `[0, 1]` despite doc stating `[-1, 1]`. |
| **Low** | DSA API | `DSA\HashTable\EclHashTableService.cs` | `CustomHashTable` has no `Remove` method and uses default case-sensitive comparer. |

## 3. Fixes Made (Commits)

- `9b72811` — `fix: isolate exceptions in GateSyncService.SendOfficerDecision`
- `281babc` — `fix: skip legacy audit rows in chain verification` (`AuditService.VerifyRecords` now skips leading legacy rows with empty/null `PreviousHash` and verifies all subsequent chained rows).
- `37dc855` — `test: load app resources in UI smoke tests` (`UiSmokeTests` creates an `Application` instance and loads `Theme.xaml` merged resources before creating windows).
- `2fb6b64` — `test: add PakClear.Tests to solution and TEST_REPORT_A`
- `e6fa3fc` — `test: add Task B LocalDB and screening integration tests`

## 4. Static Code Review Summary (Read-Only)

- **`async void` / blocking calls:** Found `async void` event handlers in `ManifestService.cs:67`, `SecurityScreeningEngine.cs:51`, `ClearedView.xaml.cs`, `FlaggedHoldView.xaml.cs`, `KioskShellWindow.xaml.cs:332`, `ScanPassportView.xaml.cs`, `VerifyingView.xaml.cs`, `EclManagementView.xaml.cs`, and `App.xaml.cs:25`; blocking wait in `CameraService.cs:102`.
- **Event subscriptions:** Found subscriptions to `CameraService.FrameReady` (`ConsoleCameraBridge.cs:25`, `KioskShellWindow.xaml.cs:50`, `KioskWindow.xaml.cs:21`), `EclChangeNotifier` (`SecurityScreeningEngine.cs:48`), and `GateSyncService.OfficerDecisionReceived` (`KioskViewModel.cs:198`, `KioskServices.cs:101`).
- **Hard-coded paths/server names:** `Database\DatabaseConnection.cs:18` contains `Server=(localdb)\MSSQLLocalDB`. No hardcoded user credentials or `D:\` / `C:\Users\` paths found in production `.cs` files.
- **Legacy terms:** `Cosine`, `Min-Heap`, `FIFO`, `B-Tree`, and `Module D` still appear mainly in code comments, internal identifiers (`BiometricCosineScore`), and `ManifestManagementWindow.xaml` tab headers.

## 5. Open Issues

No blocking or high-severity open issues. Remaining known medium/low issues are listed in Section 2 above (`IcaoMrzParser.ParseTd3`, `TestDataService` check digits, `IcaoMrzParser.CleanMrzLine`, `FaceBiometricService` API semantics, and `CustomHashTable`).

## 6. Not Tested & Why

- Live webcam capture, blink liveness spoofing (phone photo), dual-monitor layout, camera disconnect/release, and full manual UI flows — no webcam or mouse available in this environment. See [MANUAL_TEST_CHECKLIST.md](file:///d:/PakClear_Merged-Claude/PakClear/MANUAL_TEST_CHECKLIST.md).
