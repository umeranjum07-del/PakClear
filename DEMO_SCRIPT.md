# PakClear: Demo Script (about 8 minutes)

Before the demo: database running, camera free, `D:\test` passports ready, Console logged in as Administrator.
Open the launcher and use **Dual screen mode** (Kiosk left, Console right) or open them one after the other.

## 1. Clean passenger (1 min)
- Kiosk -> Start -> **Upload passport image** -> `passport_cleared.jpg` (Umer Anjum Khan, PK2048593).
- Travel details appear (flight PK 785). Confirm.
- Face step: look at the camera, **blink once**. Say: "Continue stays locked until a real blink is seen."
- Result: Cleared, gate opens, Kiosk returns to the start screen by itself after 6 seconds.

## 2. Watchlist hit (2 min)
- Kiosk -> `passport_ecl_hit.jpg` (PK9918234). Complete the face step.
- Kiosk shows "Please wait for an officer" and the gate stays locked. The passenger is not told about the watchlist.
- Console -> Alert Queue: a CRITICAL alert (critical first, then oldest first: priority queue). **Review Case**:
  passport photo and live photo side by side, face distance, ECL details.
- Write a justification (10+ characters) -> Allow clearance. Kiosk switches to Cleared.
- (Optional) repeat and choose Flag and Reject: Kiosk says to go to the immigration counter and resets itself after 45 seconds.

## 3. Passport problems (1 min)
- `passport_bad_checksum.jpg`: ICAO Mod-10 check fails, clear message, retry.
- `passport_expired.jpg`: flagged as expired.

## 4. Watchlist management (2 min)
- Console -> ECL Watchlist -> **Add entry** with passport `PK2048593` -> save.
- Kiosk: scan `passport_cleared.jpg` again -> now a CRITICAL alert (the hash table reloaded instantly).
- Remove the entry (soft delete) -> scan again -> Cleared.
- Import CSV: `Assets\sample_ecl.csv` -> 5 added; import again -> 5 skipped.
- Change log tab: who changed what, with badge IDs. **Export CSV** saves it.

## 5. Benchmark (1 min)
- ECL Watchlist -> **Lookup benchmark** -> Run.
- Point at 1,000,000 records: hash table about 0.5 microseconds, linear scan about 29 milliseconds (about 58,000 times slower).
  "Records grow 1000 times; the linear scan grows with N, the hash table stays flat."

## 6. Audit and roles (1 min)
- Audit Log -> **Verify Integrity** (hash chain intact). Export CSV / PDF.
- Mention roles: Border Officer (queue, case review, audit), Supervisor (+ statistics, ECL), Administrator (+ user management).

## If something goes wrong
- No camera / bad light: use **Upload passport image**; the face step needs the camera, so keep it free and well lit.
- Kiosk stuck on a hold screen: press **F12**.
- Console too big or cut off: press **Win + Up**, or **F11** for fullscreen.
