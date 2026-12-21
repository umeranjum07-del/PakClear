# PakClear Test Report (Combined: Tasks A, B, and C)

- **Date:** 2026-12-21
- **Environment:** .NET 8 (`net8.0-windows`, `x64`), `(localdb)\MSSQLLocalDB` (`PakClearDB`)
- **Test Project:** `PakClear.Tests` (xUnit)

## 1. Overall Test Results

Command: `dotnet test PakClear.Tests\PakClear.Tests.csproj --no-build --no-restore --verbosity normal`

- **Total:** 108
- **Passed:** 103
- **Failed:** 5
- **Skipped:** 0
- **Duration:** 16.5 s
- **Build:** 0 Errors, 0 Warnings (with `--no-restore`)

### Breakdown by Suite
| Suite | Passed | Failed | Notes |
|---|---:|---:|---|
| Task A — Pure unit tests (`IcaoMrzParserTests`, `FaceBiometricServiceTests`, `DsaTests`, `EclHashTableServiceTests`, `EclValidatorTests`, `EclCsvImporterTests`, `AuditAndAuthTests`) | 87 | 1 | New `AuditService_LeadingLegacyRowsWithEmptyPreviousHash_AreSkipped_AndValidChainAfterVerifies` fails (app bug; no app code changed). |
| Task B — Integration tests (`IntegrationTests`, `PassportAnalyzerIntegrationTests`) | 12 | 0 | All LocalDB, ECL CRUD, screening engine, GateSyncService, stored procedures, and Dlib/Tesseract image tests passed. |
| Task C — UI smoke tests (`UiSmokeTests`) | 4 | 4 | `KioskShellWindow`, Kiosk views (`EN`/`UR`), and `TravelDetailsView` data test passed. 4 windows failed due to missing `App.xaml` resource dictionaries in the xUnit test host (`StringToBrushConverter`, `BoolToVisConverter`, `PrimaryGreenButtonStyle`). |

## 2. Bugs Found

| Severity | Area | File & Line | Summary |
|---|---|---|---|
| **High** | Audit Chain | `Services\Audit\AuditService.cs:510-531` | `VerifyRecords` does not skip leading legacy seed rows where `PreviousHash` is empty/null, causing `VerifyChainAsync()` to return `(false, LogID)` on the seeded database. |
| **Medium** | MRZ Validation | `Services\Ocr\IcaoMrzParser.cs:98` | `ParseTd3` omits `OverallCompositeCheckValid` from `IsValid` (compensated in `PassportAnalyzer`, not in `SecurityScreeningEngine`). |
| **Medium** | Event Dispatch | `Services\GateSyncService.cs` | `SendOfficerDecision` invoked subscribers directly, allowing one handler's exception to block other subscribers (**Fixed** in `9b72811`). |
| **Low** | Test Data | `Services\TestDataService.cs` | Hardcoded MRZ check digits for `PK9918234`, `PK2048593`, and `PK4829103` do not match ICAO Mod-10. |
| **Low** | MRZ Normalization | `Services\Ocr\IcaoMrzParser.cs:143` | `CleanMrzLine` trims before replacing spaces with `<`. |
| **Low** | Biometrics API | `Services\Biometrics\FaceBiometricService.cs` | `ValidateEmbeddingPair` truncates mismatched non-zero vector lengths instead of throwing; `ComputeCosineSimilarity` clamps to `[0, 1]` despite doc stating `[-1, 1]`. |
| **Low** | DSA API | `DSA\HashTable\EclHashTableService.cs` | `CustomHashTable` has no `Remove` method and uses default case-sensitive comparer. |

## 3. Fixes Made (Commits)

- `9b72811` — `fix: isolate exceptions in GateSyncService.SendOfficerDecision`
- `2fb6b64` — `test: add PakClear.Tests to solution and TEST_REPORT_A`
- `e6fa3fc` — `test: add Task B LocalDB and screening integration tests`
- Task C added `AuditService` legacy-row unit test, `UiSmokeTests.cs`, `MANUAL_TEST_CHECKLIST.md`, and `TEST_REPORT.md` (no production code modified).

## 4. Static Code Review Summary (Read-Only)

- **`async void` / blocking calls:** Found `async void` event handlers in `ManifestService.cs:67`, `SecurityScreeningEngine.cs:51`, `ClearedView.xaml.cs`, `FlaggedHoldView.xaml.cs`, `KioskShellWindow.xaml.cs:332`, `ScanPassportView.xaml.cs`, `VerifyingView.xaml.cs`, `EclManagementView.xaml.cs`, and `App.xaml.cs:25`; blocking wait in `CameraService.cs:102`.
- **Event subscriptions:** Found subscriptions to `CameraService.FrameReady` (`ConsoleCameraBridge.cs:25`, `KioskShellWindow.xaml.cs:50`, `KioskWindow.xaml.cs:21`), `EclChangeNotifier` (`SecurityScreeningEngine.cs:48`), and `GateSyncService.OfficerDecisionReceived` (`KioskViewModel.cs:198`, `KioskServices.cs:101`).
- **Hard-coded paths/server names:** `Database\DatabaseConnection.cs:18` contains `Server=(localdb)\MSSQLLocalDB`. No hardcoded user credentials or `D:\` / `C:\Users\` paths found in production `.cs` files.
- **Legacy terms:** `Cosine`, `Min-Heap`, `FIFO`, `B-Tree`, and `Module D` still appear mainly in code comments, internal identifiers (`BiometricCosineScore`), and `ManifestManagementWindow.xaml` tab headers.

## 5. Open Issues

- `AuditService.VerifyRecords` needs to skip leading rows with empty `PreviousHash` so `VerifyChainAsync()` passes on the seeded DB and detects tampering in later rows.
- `UiSmokeTests` should load `App.xaml` merged resource dictionaries into a test `Application` instance so `LauncherWindow`, `ManifestManagementWindow`, `GateDashboardWindow`, and `OfficerConsoleWindow` can resolve `StaticResource` converters and styles.

## 6. Not Tested & Why

- Live webcam capture, blink liveness spoofing (phone photo), dual-monitor layout, camera disconnect/release, and full manual UI flows — no webcam or mouse available in this environment. See [MANUAL_TEST_CHECKLIST.md](file:///d:/PakClear_Merged-Claude/PakClear/MANUAL_TEST_CHECKLIST.md).
