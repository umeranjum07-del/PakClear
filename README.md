# PakClear: Airport e-Gate Immigration System

PakClear is a desktop prototype of an automated airport immigration gate. A passenger scans a passport at a
Kiosk, the system reads and validates the passport (OCR + ICAO 9303 checksum), compares the live face with the
passport photo, checks the Exit Control List (ECL) and the flight manifest, and either opens the gate or sends the
case to an FIA officer for a decision.

## Applications (all in one program)

| Window | Who uses it | What it does |
|---|---|---|
| **Passenger Kiosk** | Passenger | Scan passport (camera or image upload), review travel details, face check with blink liveness, gate result |
| **FIA Officer Console** | Border officer, Supervisor, Administrator | Live gate monitoring, alert queue, case review (Allow / Reject), audit log, statistics, ECL watchlist, user management |
| **Manifest and Gate Operations** | Airline / airport staff | Flight manifest and PNR lookup, boarding status, live gate dashboard |

Start the program and use the launcher to open each window. "Dual screen mode" opens the Kiosk and the Console side by side.

## Requirements

- Windows 10/11 (x64), .NET 8 SDK
- SQL Server LocalDB (`(localdb)\MSSQLLocalDB`)
- A webcam (a passport image can also be uploaded at the Kiosk)
- Visual C++ Redistributable (x64) for the face library

## First-time setup

1. **Model files** (not stored in git, 100 MB+). Download and extract these two files into `Assets\Models\`:
   - `shape_predictor_68_face_landmarks.dat`
   - `dlib_face_recognition_resnet_model_v1.dat`
   OCR data already lives in `Assets\TessData\` and `tessdata\`.
2. **Database** (run from the project folder, in this order):
   ```
   sqllocaldb start MSSQLLocalDB
   sqlcmd -S "(localdb)\MSSQLLocalDB" -i Database/PakClearDB.sql
   sqlcmd -S "(localdb)\MSSQLLocalDB" -i Database/ModuleB/ModuleB_Setup_AllInOne.sql
   ```
   The connection string is in `appsettings.json`.
3. **Run**
   ```
   dotnet build
   dotnet run
   ```
4. **Officer login:** the accounts are created by `Database/ModuleB/03_ModuleB_AdminUser.sql`
   (roles: Administrator, Supervisor, Border Officer).

## How a passenger is screened

1. Passport image -> MRZ text (Tesseract) -> ICAO 9303 Mod-10 checksum, expiry check.
2. Passport photo and live camera photo -> 128-number face embedding (Dlib) -> Euclidean distance.
   A match needs distance <= `AppSettings.MatchDistanceThreshold` (0.50).
3. Blink liveness (eye aspect ratio from facial landmarks) must pass before the live photo is taken.
4. ECL lookup by passport number (hash table, O(1)) and flight manifest check.
5. Clean: gate opens. Problem: the Kiosk holds the passenger and an alert goes to the Console where an officer
   allows or rejects with a written justification. Every decision is written to a tamper-evident (SHA-256 chained) audit log.

## Data structures used

| Where | Structure |
|---|---|
| ECL lookup | Hash table with separate chaining, load factor 0.75, automatic resize |
| Officer alert queue | Max-heap priority queue (severity first, then oldest first) |
| Flight manifest / PNR index | B-Tree |
| Next departures, gate queues | Min-heap, FIFO queue |
| Blink detection | Circular buffer (sliding window) |
| Audit log | Hash chain |

The ECL screen (Console, Supervisor/Administrator) has a **Lookup benchmark** tab that compares the hash table with a linear scan
at 1,000 to 1,000,000 records.

## Tests

Automated tests are in `PakClear.Tests`:
```
dotnet test PakClear.Tests/PakClear.Tests.csproj
```

## Keyboard shortcuts

| Key | Action |
|---|---|
| F11 | Fullscreen on/off (Kiosk and Console) |
| F12 / Home / Ctrl+R | Staff reset of the Kiosk hold or error screen |
| Esc | Leave the full-screen gate view in the Console |

## Troubleshooting

- **Camera light stays on / camera busy:** close the other window that uses the camera; each window releases it when closed.
- **Face check says "model not found":** the two `.dat` files are missing from `Assets\Models`.
- **Database dot in the launcher is red:** run `sqllocaldb start MSSQLLocalDB` and the SQL scripts above.
- **Build shows warning NETSDK1206:** harmless (Dlib ships Linux files too).
