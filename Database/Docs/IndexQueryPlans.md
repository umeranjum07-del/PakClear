# SQL Server Index Review & B+-Tree Query Plans (Module D — D-11)

## Indexes on `dbo.FLIGHT_MANIFEST`

| Index Name | Columns | Type | Purpose |
|---|---|---|---|
| `PK__FLIGHT_M...` | `ManifestID` | Clustered B+-Tree | Primary surrogate row store ordered by `ManifestID`. |
| `IX_Manifest_Passport` | `PassportNumber` | Non-Clustered B+-Tree | Accelerates `sp_ValidateFlightManifest` and kiosk passport-to-booking joins from $O(N)$ Clustered Index Scan to $O(\log N)$ Index Seek + Key Lookup. |
| `IX_Manifest_Flight` | `FlightNumber` | Non-Clustered B+-Tree | Accelerates flight-level manifest filtering and gate reassignment (`UPDATE ... WHERE FlightNumber = @FlightNumber`). |
| `UX_Manifest_PnrPassport` | `(PNR, PassportNumber)` | Unique Non-Clustered B+-Tree | Enforces composite uniqueness at the storage engine level (rejecting duplicate passenger bookings on the same PNR) and accelerates `sp_GetManifestByPnr` / `sp_UpdateBoardingStatus` via Index Seek. |

## Expected Execution Plan Characteristics

1. **`sp_ValidateFlightManifest @PassportNumber`**:
   - **Plan operator:** `Index Seek (NonClustered)` on `IX_Manifest_Passport` followed by `Key Lookup (Clustered)` on `PK` and `Top (1)` Sort by `DepartureTime DESC`.
   - **Complexity:** $O(\log N)$ disk/page B+-tree traversal instead of a full table scan.

2. **`sp_GetManifestByPnr @PNR` & `sp_UpdateBoardingStatus @PNR`**:
   - **Plan operator:** `Index Seek (NonClustered)` on leading key `PNR` of `UX_Manifest_PnrPassport` + `Key Lookup` / `Clustered Index Update`.
   - **Duplicate guard:** Attempting to insert a duplicate `(PNR, PassportNumber)` pair raises SQL Server error `2601`, surfaced cleanly by `ManifestRepository.InsertAsync`.

3. **Link to In-Memory DSA (`DSA/BTree/BTreeIndex.cs`)**:
   - SQL Server maintains balanced B+-trees on disk pages; Module D mirrors that architecture in memory using a custom generic B-Tree (`t = 3`) keyed by `PNR` and `PassportNumber` for sub-0.1 ms lookup without DB round-trips.
