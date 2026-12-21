# TEST_REPORT_A

Date: 2026-12-21
Scope: Task A — build health and unit tests requiring no database and no camera.

## 1. Build Health (`PakClear\PakClear.csproj`, Debug)

Command: `dotnet build -c Debug --no-restore --no-incremental PakClear.csproj`

- Errors: **0**
- Warnings: **1**
  - SDK / RID (`NETSDK1206`, 1 warning): `DlibDotNet` declares version-specific runtime identifier `centos-x64` on .NET 8.0+.
- No compiler warnings (`CS*`) were emitted.
- Note: Standard `dotnet restore` required running outside the sandbox due to read access denial on `C:\Users\Umer\AppData\Roaming\NuGet\NuGet.Config`.

## 2. Test Project Setup

- Created sibling xUnit project: `D:\PakClear_Merged-Claude\PakClear.Tests\PakClear.Tests.csproj`
  - `TargetFramework`: `net8.0-windows`
  - `UseWPF`: `true`
  - `PlatformTarget`: `x64`
  - References `..\PakClear\PakClear.csproj`
- Added `..\PakClear.Tests\PakClear.Tests.csproj` to `PakClear.sln`.
- Note: Because `PakClear\.git` is inside the `PakClear` folder, the sibling `PakClear.Tests` directory sits outside the git repository root. Only `PakClear.sln` and `TEST_REPORT_A.md` are tracked by `PakClear\.git`.

## 3. Unit Tests Added & Results

Command: `dotnet test --no-build --no-restore ..\PakClear.Tests\PakClear.Tests.csproj`

- **Total: 87 | Passed: 87 | Failed: 0 | Skipped: 0** (Duration: 426 ms)

| Test File | Area | Cases | Status |
|---|---|---:|---|
| `IcaoMrzParserTests.cs` | `Services\Ocr\IcaoMrzParser.ParseTd3` (independent ICAO Mod-10 helper) | 17 | Pass |
| `FaceBiometricServiceTests.cs` | `Services\Biometrics\FaceBiometricService` (synthetic 128-float vectors) | 11 | Pass |
| `DsaTests.cs` | `CustomHashTable`, `BTree`, `CustomMinHeap`, `CustomFifoQueue`, `AlertPriorityQueueService` (with seeded randomized reference comparisons) | 13 | Pass |
| `EclHashTableServiceTests.cs` | `DSA\HashTable\EclHashTableService` (reload clears both tables, case-insensitive lookup, inactive exclusion) | 6 | Pass |
| `EclValidatorTests.cs` | `Services\ECL\EclValidator` | 25 | Pass |
| `EclCsvImporterTests.cs` | `Services\ECL\EclCsvImporter.ParseCsv` & `Assets\sample_ecl.csv` (header + 5 rows) | 5 | Pass |
| `AuditAndAuthTests.cs` | `Services\Audit` hash chain + `Services\Auth` `PasswordHasher` & `AuthService` lockout | 10 | Pass |

## 4. Bugs & Findings Reported (No Production Code Modified)

1. **`IcaoMrzParser.ParseTd3` omits `OverallCompositeCheckValid` from `IsValid` (`Services\Ocr\IcaoMrzParser.cs:98`)**
   - When the composite Mod-10 check digit is corrupted (while passport, DOB, and expiry check digits are valid), `OverallCompositeCheckValid` is `false` but `IsValid` remains `true`.
   - `PassportAnalyzer.cs` compensates via `IsFullyValidMrz` and `ApplyMrzToResult`, whereas `SecurityScreeningEngine.ScreenPassengerAsync` checks only `MrzResult.IsValid`.
   - Not patched yet because fixing line 98 alone would break the hardcoded demo entry `PK9918234` in `TestDataService.cs` (see #2).

2. **Invalid hardcoded MRZ check digits in `Services\TestDataService.cs`**
   - `PK1029384`: all valid (`pp=0/0 dob=2/2 exp=2/2 opt=0/0 comp=6/6`).
   - `PK9918234`: `comp=2` (expected `6`); field digits valid.
   - `PK2048593`: `pp=4/2`, `dob=3/7`, `exp=8/5`, `comp=8/9`.
   - `PK4829103`: `pp=1/0`, `exp=2/5`, `comp=4/0` (`dob=7/7` valid).

3. **`IcaoMrzParser.CleanMrzLine` trims before replacing spaces with `<` (`Services\Ocr\IcaoMrzParser.cs:143`)**
   - Trailing filler characters supplied as spaces are removed by `Trim()`, shortening line 1 below 44 characters.

4. **`FaceBiometricService` vector-length and cosine clamping behavior (`Services\Biometrics\FaceBiometricService.cs`)**
   - `ValidateEmbeddingPair` rejects `null` and empty vectors, but mismatched non-zero lengths (e.g., 64 vs 128) are silently truncated to `Math.Min(a.Length, b.Length)` instead of throwing.
   - `ComputeCosineSimilarity` clamps output to `[0.0, 1.0]` even though its XML doc states `-1.0 to 1.0` (opposite vectors return `0.0`).

5. **`CustomHashTable<TKey, TValue>` lacks a `Remove` method (`DSA\HashTable\EclHashTableService.cs`)**
   - Public API exposes `Insert`, `TryGet`, `ContainsKey`, and `Clear` only (no `Remove`).
   - Uses default equality/hash comparer (case-sensitive for `string`), whereas `EclHashTableService._eclTable` uses `StringComparer.OrdinalIgnoreCase`.

## 5. Fixes Made

- Production code fixes: **None** (per rules, items #1–#2 interact and items #3–#5 are API/design observations).
- Test-only fix in `IcaoMrzParserTests.cs`: fixed `ParseTd3_LowercaseAndSpaces_AreNormalizedAndParsed` so it replaces only the internal `<<` separator with spaces rather than the trailing `<` filler characters; documented the known `OverallCompositeCheckValid` defect in `ParseTd3_BadCompositeCheckDigit_FailsCompositeCheck`.

## 6. Not Tested in Task A

- Database-backed paths (`SqlClient`, LocalDB `PakClearDB`, `EclRepository`, `AuditService` DB path, `AuthService` DB path, `UserManagementService`, `ManifestService`).
- Camera, liveness/blink detection (`BlinkDetector`, `CameraService`), Dlib model inference, and Tesseract OCR (`PassportAnalyzer`, `BoardingPassReader`, `D:\test` images).
- End-to-end `SecurityScreeningEngine.ScreenPassengerAsync` and WPF UI / ViewModels.
- `CustomHashTable.Remove` (method does not exist).
- `EclCsvImporter.ImportAsync` (calls `EclRepository.ImportAsync`).
