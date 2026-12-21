# PakClear Manual Test Checklist

Use this checklist for tests that require a physical webcam, mouse/touch input, or dual monitors.

## 1. Kiosk Passport Scan (Camera & File Upload)
- [ ] **Scan by camera:** Start `KioskShellWindow`, place `passport_cleared.jpg` in front of the webcam, tap Scan.
  - **Expected:** Passport MRZ is captured, `TravelDetailsView` displays name, passport number, flight, seat, and gate.
- [ ] **Scan by upload:** On `ScanPassportView`, click **Upload Passport Image** and select `D:\test\passport_cleared.jpg`.
  - **Expected:** Image is analyzed via OCR and transitions to `TravelDetailsView` with `PK2048593` (Umer Anjum Khan).

## 2. Invalid Passport Cases
- [ ] **Bad checksum:** Upload `D:\test\passport_bad_checksum.jpg`.
  - **Expected:** `ScanErrorView` appears with a checksum error message and allows retry (up to 3 attempts).
- [ ] **Expired passport:** Upload `D:\test\passport_expired.jpg`.
  - **Expected:** `ScanErrorView` appears indicating the passport is expired.

## 3. Blink Liveness Detection
- [ ] **Live person:** On `CaptureFaceView`, look at the camera and blink naturally.
  - **Expected:** Blink is detected, face is captured, and flow proceeds to `VerifyingView`.
- [ ] **Photo / spoof attempt:** Hold a static photo of a face on a phone screen in front of the webcam.
  - **Expected:** Liveness check does **NOT** pass; the kiosk does not clear the passenger.

## 4. Cleared Passenger Flow
- [ ] Upload `D:\test\passport_cleared.jpg` (`PK2048593`), confirm travel details, complete live blink with a matching face.
  - **Expected:** `VerifyingView` runs screening, then `ClearedView` displays clearance confirmation and auto-resets after the timeout.

## 5. ECL-Hit Flow to Officer Console
- [ ] Open both `OfficerConsoleWindow` and `KioskShellWindow`.
- [ ] On the Kiosk, upload `D:\test\passport_ecl_hit.jpg` (`PK9918234`, Tariq Mehmood), confirm details, complete face capture.
  - **Expected:**
    - Kiosk transitions to `FlaggedHoldView`.
    - Officer Console receives a **Critical** alert containing **both** the stored passport photo and the live captured photo.

## 6. Officer Approve & Reject Reaching the Kiosk
- [ ] **Approve:** In `OfficerConsoleWindow`, approve a held case.
  - **Expected:** Kiosk receives the decision and transitions out of `FlaggedHoldView` to cleared state.
- [ ] **Reject:** Repeat with another held case and reject it.
  - **Expected:** Kiosk displays the rejected/hold state and resets cleanly.

## 7. ECL Management Screen
- [ ] **Add:** Add a new test record (`TST...`), verify it appears in the grid and `ECL_CHANGE_LOG`.
- [ ] **Edit:** Modify the record's reason/level, save, verify change persists.
- [ ] **Remove:** Soft-delete the record, verify it is marked inactive.
- [ ] **Import:** Import `Assets\sample_ecl.csv`, verify rows are imported and duplicates are skipped.
- [ ] **Benchmark:** Run the ECL lookup benchmark; verify it completes without freezing or crashing.
- [ ] Clean up any `TST` records created during testing.

## 8. Manifest & Gate Screens
- [ ] Open `ManifestManagementWindow` and verify departures load from LocalDB.
- [ ] Open `GateDashboardWindow` and verify gate queues and statuses display cleanly.
- [ ] Scan a boarding pass image via the browse button and verify OCR populates the form.

## 9. Dual Screen Mode
- [ ] Connect a second monitor, launch the Kiosk and Officer Console on separate displays.
  - **Expected:** Each window fits within its screen's work area (`F11` toggles fullscreen on/off).

## 10. Camera Resource & Disconnected Camera Handling
- [ ] **Camera release:** Close `KioskShellWindow` and `OfficerConsoleWindow`.
  - **Expected:** Webcam LED turns off; another app can immediately open the camera.
- [ ] **No camera plugged in:** Disconnect/disable the webcam and open `KioskShellWindow` and `OfficerConsoleWindow`.
  - **Expected:** No crash; UI remains responsive and file upload still works.
