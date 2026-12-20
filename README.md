# PakClear — Next-Gen AI-Powered Airport Immigration & e-Gate Verification System

**Course:** Software Engineering / Data Structures & Algorithms (DSA)  
**Institution:** University of Engineering and Technology (UET) — Institute of Data Science  
**Evaluator / Course Instructor:** Sir Sultan  
**Target Completion:** November 2026  

---

## 👥 Project Team Members & Module Allocations

| S.No | Name | Registration No. | Assigned Role & Module |
|---|---|---|---|
| 1 | **Khizra Liaqat** | 2025-APC-72 | **Database Lead & Data Layer Specialist** (SQL Server 2022 `PakClearDB`, DDL, Stored Procedures, Relational Indexing) |
| 2 | **Umer Anjum Khan** | 2025-APC-74 | **AI, Biometrics & DSA Integration Lead** (128-d Face Embeddings, ICAO 9303 OCR, $O(1)$ Hash Table & Heap Priority Queue) |
| 3 | **Alsa Amir** | 2025-APC-98 | **Kiosk Frontend & Camera I/O Lead** (Screen 0 WPF Kiosk, Camera Blink Detection, e-Gate Actuation Animations) |
| 4 | **Anoosha Hussain** | 2025-APC-107 | **Supervision Console & Integration Lead** (Screen 1 Dark Theme SOC Console, Inter-window Sync, SHA-256 Audit Trail) |

---

## 🏛️ System Architecture

PakClear is built on a high-concurrency **Dual-Window WPF Desktop Architecture** (.NET 8.0) designed for synchronized border control simulation on a single workstation or multi-monitor deployment:

```
+-----------------------------------+        +------------------------------------+
|   Screen 0: Passenger Kiosk       |        |   Screen 1: FIA Officer Console    |
|   (Light Emerald Airport Theme)   |        |   (Dark Theme Security Operations) |
|                                   |        |                                    |
|   [1. Scan Passport MRZ]          |        |   [Multi-Gate Grid (Gates 01-04)]  |
|   [2. Travel Details Confirm]     |        |   [Binary Max-Heap Priority Queue] |
|   [3. Live Camera & Blink Liveness|        |   [Side-by-Side Face Comparison]   |
|   [4. Animated e-Gate Clearance]  |        |   [ALLOW / FLAG Manual Override]   |
+-----------------+-----------------+        +-----------------+------------------+
                  |                                            |
                  +--------------------+-----------------------+
                                       |
                       +---------------+---------------+
                       |    GateSyncService Event Bus  |
                       |    (Real-time State Broker)   |
                       +---------------+---------------+
                                       |
             +-------------------------+-------------------------+
             |                                                   |
+------------v------------+                         +------------v------------+
|  AI Biometric & OCR     |                         |  Data Structures (DSA)  |
|  - ICAO Doc 9303 Mod-10 |                         |  - Hash Table: O(1) ECL |
|  - 128-d Face Distance  |                         |  - Max-Heap Priority Q  |
+------------+------------+                         +------------+------------+
             |                                                   |
             +-------------------------+-------------------------+
                                       |
                       +---------------v---------------+
                       |    SQL Server 2022 Database   |
                       |    (PakClearDB / LocalDB)     |
                       |    SHA-256 Chained Audit Logs |
                       +-------------------------------+
```

---

## 🧠 Data Structures & Algorithms (DSA) Implementation

### 1. Hash Table Watchlist & Manifest Screening ($O(1)$ Complexity)
- **Files:** `PakClear.DSA.HashTable.EclHashTableService` and `CustomHashTable<TKey, TValue>`
- **Algorithm:** Hash Table with separate chaining (linked buckets) and dynamic resizing ($\alpha \ge 0.75$).
- **Functionality:** Provides instantaneous $O(1)$ constant-time lookup for passport numbers against the Exit Control List (ECL) and passenger flight manifests, bypassing linear database scans during peak passenger traffic.
- **Evaluation Metric:** Average lookup time is sub-microsecond ($< 0.05$ ms).

### 2. Binary Max-Heap Priority Queue for Officer Threat Alerts
- **Files:** `PakClear.DSA.PriorityQueue.AlertPriorityQueueService` and `CustomMaxHeapPriorityQueue<T>`
- **Algorithm:** Binary Max-Heap with $O(\log N)$ Enqueue and Dequeue operations.
- **Priority Scoring Model:**
  - **Critical (Score: 100):** Exit Control List (ECL) match (NAB, FIA, Interpol) $\to$ Bubbled directly to the top of the FIA officer's inspection queue.
  - **High (Score: 70):** Biometric face mismatch (face distance $d > 0.50$) or liveness failure.
  - **Medium (Score: 40):** Flight manifest discrepancy (wrong gate / unconfirmed flight).
  - **Low (Score: 10):** Minor document OCR warning.

---

## 👁️ AI Biometrics & Document OCR Engine

### 1. ICAO Doc 9303 Machine Readable Zone (MRZ) Parser
- **File:** `PakClear.Services.Ocr.IcaoMrzParser`
- **Specification:** TD3 standard (Pakistani International Passports: 2 lines $\times$ 44 characters).
- **Checksum Algorithm:** Weighted Modulus 10 check digit verification using standard repeating weights $[7, 3, 1, 7, 3, 1 \dots]$ on passport number, birth date, expiration date, and overall composite string.

### 2. 128-Dimensional Facial Biometric Verification
- **File:** `PakClear.Services.Biometrics.FaceBiometricService`
- **Vector Model:** 128-dimensional floating point embedding vector corresponding to Dlib / FaceNet deep neural network representations.
- **Matching Metric (Euclidean distance):**
  $$d(\mathbf{u},\mathbf{v}) = \|\mathbf{u}-\mathbf{v}\| = \sqrt{\sum_{i=1}^{128} (u_i - v_i)^2}$$
- **Operational Threshold:** $d \le 0.50$ is a match (`AppSettings.MatchDistanceThreshold`). Calibrated on our own test photos: same person $0.29$ to $0.37$, closest different person $0.61$, others $0.67$ to $0.94$. Cosine similarity is still computed and reported for reference, but raw cosine of Dlib embeddings did not separate people well (same person $0.963$ vs different $0.889$), so the decision uses distance.
- **Liveness:** real blink detection from the 68 facial landmarks (Eye Aspect Ratio over a sliding window) so a printed photo cannot pass.

---

## 🗄️ SQL Server 2022 Database (`PakClearDB`)

Execute the complete schema and seed script via `sqlcmd`:
```powershell
sqlcmd -S "(localdb)\MSSQLLocalDB" -i "d:\PakClear\Database\PakClearDB.sql"
```

### Tables & Relational Schema:
1. `USERS`: Border control officers and supervisor accounts.
2. `PASSENGERS`: Citizen registry with biometric embeddings and passport details.
3. `FLIGHT_MANIFEST`: Real-time airline flight schedules, seat numbers, and boarding status.
4. `ECL_WATCHLIST`: Ministry of Interior / NAB Exit Control List criminal suspects.
5. `GATE_AUDIT_LOGS`: Immutable audit trail with cryptographic SHA-256 verification hash chains.

---

## 🚀 How to Run the Application

1. **Open PowerShell in `d:\PakClear`:**
   ```powershell
   cd d:\PakClear
   ```

2. **Build the solution:**
   ```powershell
   dotnet build
   ```

3. **Launch the Application:**
   ```powershell
   dotnet run
   ```

4. **In the Launcher Window, select:**
   - **Launch Both Side-by-Side (Recommended):** Spawns both the Kiosk (left) and FIA Officer Console (right) simultaneously for live end-to-end evaluation.
   - **Launch Passenger Kiosk:** Tests standalone passenger touch-screen flow.
   - **Launch FIA Console:** Opens the dark-theme security operations center console.

---

## 🧪 University Evaluation Demonstration Scenarios

Under the bottom bar of the Passenger Kiosk, select from the built-in test scenarios:

1. **Scenario 1 (Valid Passenger — Ayesha Khan):**
   - Passport: `PK1029384` | Flight: `PK 301` | Similarity: $94.2\%$
   - *Result:* **AUTO CLEARED** $\to$ Green Checkmark $\to$ e-Gate turnstiles open!
2. **Scenario 2 (ECL Watchlist Suspect — Tariq Mehmood):**
   - Passport: `PK9918234` | Offense: NAB High-Value Financial Crime FIR-4412/2024
   - *Result:* **CRITICAL ALERT** $\to$ Gate remains locked $\to$ Case pops to top of Officer Console Priority Queue $\to$ Officer reviews side-by-side face comparison and clicks `FLAG & REJECT / DISPATCH ESCORT`.
3. **Scenario 3 (Biometric Impostor — face distance 0.74):**
   - Impostor using legitimate passport $\to$ face distance $0.74 > 0.50$.
   - *Result:* **FLAGGED (HOLD)** $\to$ Sent to Officer Console $\to$ Officer inspects physical document and can click `ALLOW CLEARANCE (OVERRIDE)` or `FLAG & REJECT`.
4. **Scenario 4 (Flight Manifest Discrepancy):**
   - Passenger at wrong gate or unmanifested flight.
   - *Result:* Flagged for airline agent review.
