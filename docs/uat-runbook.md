# User Acceptance Test Runbook — T01 to T16

Workers' Accommodation Management System, CPC Holding. Version 1.0, 8 December 2026.

This runbook is what the CPC office and camp staff follow on the **staging** site to accept the system. Each
section T01–T16 corresponds to a row of [docs/traceability-matrix.md](traceability-matrix.md); every step names the
route, screen, button and field exactly as the application shows them in English, with the Arabic label in square
brackets where the application has one. Companion documents: [technical-design.md](technical-design.md) (sections 4
screen list, 5 roles, 6 approval workflows, 8.3 cutover checklist) and [README.md](../README.md) (setup, ports,
deployment).

Never run this runbook against production. Never write a password into this document, a screenshot or a defect
record; refer to accounts by employee number and role.

---

## 1. Before you start

### 1.1 Purpose

The sixteen acceptance tests prove the functional requirements of the development prompt end to end on the staging
site, with the trial-migration data loaded from the five Excel templates. Eight of them are the topics the prompt
names explicitly: duplicate-ID import (T01), contract limits (T02), expired reservations (T04), QR maintenance (T09),
preventive scheduling (T11), building-level authorization (T12), dashboard reconciliation (T13) and inventory
discrepancies (T14). The remaining eight cover the transfer example, data integrity, approvals, bulk movements,
bed availability under maintenance, access control and administration/security.

Each test is written for one role; where a second user is needed (approvals, scope checks) the step says so.

### 1.2 Staging setup

Two ways to stand up the environment. Use A for the formal acceptance; B is for a quick dry run on one machine.

**A. Staging servers (README › Deployment).**

1. Publish: `pwsh ./deploy/publish.ps1 -Environment Staging` produces `artifacts/publish/staging/api` and
   `artifacts/publish/staging/web`; their `web.config` already sets `ASPNETCORE_ENVIRONMENT=Staging`, which selects the
   shipped `appsettings.Staging.json` (README › Deployment › Two environments).
2. Set the host-specific values as environment variables on the staging sites: `AllowedHosts`, `Api__BaseUrl` (web),
   `Notifications__WebBaseUrl` (the public address of the web app, used in the password-reset link),
   `Attachments__RootPath` and `DataProtection__KeysPath`. The API and the web app refuse to start, naming the
   setting, while one of the required ones is missing.
3. For UAT keep **`Email:Host` empty**: every e-mail (MFA code, password-reset link, notification copies, scheduled
   reports) is then written as a `.eml` file to `Email:PickupDirectory` (default `App_Data/mail` under the API's
   content root). This is the "mail pickup folder" referred to throughout. Keep `Auth:MfaAcceptAnyCode` **off** so
   T16 exercises the real one-time code. Keep `Seed:DemoData` off on staging.
4. Start the API (environment `Staging` from `web.config`; set `ASPNETCORE_ENVIRONMENT=Staging` yourself only under
   Kestrel) with `ConnectionStrings__Default` (a fresh staging database), `Jwt__SigningKey`, `Seed__DemoData=false`
   (the Staging file turns the demo estate on; the trial data replaces it) and `Seed__Users__0__Password` for the
   first administrator EMP0001 (handed over out of band, never recorded here). Check `GET /health` and
   `GET /health/ready` answer `Healthy`. `appsettings.Staging.json` already keeps `Email:Host` empty and
   `Auth:MfaAcceptAnyCode` off.
5. Start the web app (environment `Staging` likewise) with `Api__BaseUrl` and `DataProtection__KeysPath`.
6. Remember the web app is Blazor Server: restarting it signs every user out (they sign in again).

**B. One developer machine (README › Web API › Run and › Tests).**

| Component | Launch profile | Address | Database |
|---|---|---|---|
| API | `https` | `https://localhost:7201` (Swagger at `/swagger`) | `CpcAccommodation` (LocalDB) |
| Web | `https` | `https://localhost:7301` | calls the API at 7201 |
| API, test data | `test-db` | `https://localhost:7221` | `CpcAccommodation_Tests` |
| Web, test data | `test-api` | `https://localhost:7321` | calls the API at 7221 |

1. Prerequisites: .NET 11 SDK, SQL Server LocalDB, `dotnet dev-certs https --trust`.
2. One-time secrets: `pwsh src/Accommodation.Api/setup-dev-secrets.ps1` generates the JWT key and the seeded test
   users' passwords (printed once; hand them to the testers securely, do not store them in this runbook).
3. `dotnet run --project src/Accommodation.Api --launch-profile https`, then
   `dotnet run --project src/Accommodation.Web --launch-profile https`. The API applies migrations, seeds the roles,
   the test users and, when the database is empty, the demo estate (site `MAIN`, buildings `B1` Al Noor Building and
   `B2` Al Salam Building, 3 floors each, 20 rooms, 80 beds `A`–`D`, employers `ALR`, `DLT`, `GLF`, access groups
   `ACC-B1`, `ACC-B2`, `ACC-PLANT`).
4. In Development `Auth:MfaAcceptAnyCode` is **on** (any 6-digit code passes). T16 step 1 needs it off: set it to
   `false` in `appsettings.Development.json` for that test and restart the API.
5. The mail pickup folder is `src/Accommodation.Api/App_Data/mail`.

**Mobile app.** Build with `dotnet build src/Accommodation.Mobile -t:Run -f net11.0-windows10.0.19041.0` (Windows) or
`-f net11.0-android` (emulator; it reaches the host at `10.0.2.2`). The API address is chosen with the server picker
on the sign-in page (and under More › Settings › Server): Development, Staging or Production as listed in
`src/Accommodation.Mobile/Services/Api/ApiEnvironment.cs`; pick Staging for setup A (a Release build defaults to
Production, `-p:ApiEnvironment=Staging` makes Staging the default).

### 1.3 Loading the trial data (the five templates)

Sign in as an administrator and open **Data migration [ترحيل البيانات]** at `/admin/migration` (Administration menu).
The page shows five tabs in load order; load them in this order and nothing else:

| Tab | Dataset [Arabic] | Sheets | Needs permission |
|---|---|---|---|
| 1 | Structure [الهيكل] | Structure | Settings.Edit |
| 2 | Employers and contracts [جهات العمل والعقود] | Employers, Contracts | Contracts.Edit |
| 3 | Workers [العمال] | Workers | Workers.Edit |
| 4 | Assets [الأصول] | Assets | Assets.Edit |
| 5 | Open maintenance requests [طلبات الصيانة المفتوحة] | Requests | Maintenance.Edit |

For each tab: **Download template [تنزيل القالب]** → fill the sheets (the "How to fill" sheet lists every column;
required columns have an orange header) → **Choose the .xlsx file [اختر ملف .xlsx]** → **Check file [تحقق من الملف]**
(dry run: nothing is written) → read the banner, the six tiles (Rows, Created, Updated, Linked, Skipped, Error), the
**Reconciliation by group [المطابقة حسب المجموعة]** table (In file / Created / Updated / Linked / Skipped / Error /
Before / After, grouped by building, or by employer for contracts) and the **Row results [نتائج الصفوف]** table →
only when the banner reads "The file is valid. Nothing was written; review the counts, then run the import." press
**Run import [تشغيل الاستيراد]** and confirm. The Run import button stays disabled until the exact file that was
checked passed with zero errors. Record the Before/After counts per building: they are the first reconciliation
against the source system (technical design 8.3 step 4).

Where this runbook quotes codes (`B1`, `ALR`, `ACC-B1` …) they are the demo estate's; substitute the staging codes
from the loaded templates.

### 1.4 Creating the test users

Staging has no demo users. Create one user per role under **Users [المستخدمون]** at `/admin/users` → **New user
[مستخدم جديد]** (`/admin/users/new`): Employee number, Email, Full name, Phone, Valid until, Password (the user
changes it after first sign-in), **Requires MFA at sign-in [يتطلب المصادقة الثنائية عند الدخول]** (on for
administrators), **E-mail me a copy of my notifications**, the **Roles [الأدوار]** checkboxes and **Building access
[الوصول إلى المباني]** (**Access to all buildings** or selected buildings) → **Create [إنشاء]**. Mirror the seeded
set below so the role column of each T-case applies unchanged. Hand each password over out of band.

### 1.5 Roles and seeded users

Source: `README.md` and technical design section 5. Permissions are `Feature.View/Edit/Delete/Export` plus
`Workers.ViewSensitive`; building scope is per user, not per role.

| Employee no. | Name | Role(s) | Building scope | May do (summary) |
|---|---|---|---|---|
| EMP0001 | System Administrator | Administrator | All buildings | Everything (`*`): users, roles, settings, migration, audit log, approvals, all data; MFA at sign-in |
| EMP0002 | Test Administrator | Administrator | All buildings | Same as EMP0001; second administrator for approvals and the self-approval check; MFA at sign-in |
| EMP3001 | Faisal Omar | Camp Manager | All buildings | View/Edit/Export on Dashboard, Inventory, Beds, Workers (incl. **View sensitive data**), Maintenance, Assets, Movements, Contracts, Access control, Setup (the reference lists); Reports View/Export. No Users, Roles, Settings, no Delete |
| EMP2001 | Noor Khalid | Inventory Clerk | B1, B2 | Inventory View/Edit/Export, Beds View/Edit, Workers View (national ID masked), Maintenance View/Edit, Reports View/Export |
| EMP1001 | Ali Hassan | Technician | B1, B2 | Dashboard/Inventory/Beds/Assets View, Maintenance View/Edit, Reports View/Export |
| EMP1002 | Sami Noor | Technician | B1 only | As EMP1001 but scoped to one building |

The mobile app accepts the same accounts (Inventory Clerk and Technician are the field roles).

### 1.6 Conventions

* Sign in on the web app at `/login` with **Email or employee number [البريد الإلكتروني أو الرقم الوظيفي]** and
  **Password [كلمة المرور]**, then **Sign in [تسجيل الدخول]**. Administrators get the **Enter the 6-digit code we
  e-mailed you** step; the code is in the newest `.eml` in the mail pickup folder (subject "Your CPC Accommodation
  sign-in code"); type it and press **Verify [تحقق]**.
* Sign out from the avatar menu (top right) → **Sign out [تسجيل الخروج]**.
* "Toast" = the green/blue message in the corner. "Red alert" = the error box inside a dialog or page.
* Record every checkpoint as **Pass**, **Fail** or **Blocked** in the pass/fail line of the T-case and in the sign-off
  table (section 4). A Fail needs a row in the defect log (section 5) and a screenshot named `Txx-stepN-short-name.png`.
* Run each T-case from a clean state: the preconditions say what to reset in **Settings [الإعدادات]**
  (`/admin/settings`) afterwards.
* Background jobs on the API: reservation expiry every **10 minutes**, notification sweep every **1 minute**,
  preventive safety net every **1 hour**, access-control dispatcher every **1 minute** (daily part once a day, or on
  demand with **Run now**). When a step says "wait", wait for that period.

---

## 2. Test cases

### T01 — Duplicate-ID import

**Purpose.** Workers are imported from the Excel template; a national ID / Iqama that appears twice in the file, or
already exists in the system, is rejected; a row whose employee number already exists is linked to that worker and
updated, not duplicated; a file with any error writes nothing.

**Role / user.** Administrator EMP0001 (or Camp Manager EMP3001, who also holds Workers.Edit).

**Preconditions.** Structure and employers loaded (section 1.3 tabs 1–2). Note the current worker count on
**Workers [العمال]** (`/workers`, "Showing x of N"). Pick an existing worker and note their employee number and
national ID (Camp Manager or Administrator sees the unmasked value).

**Steps.**

1. Open `/workers/import` (**Workers** → **Import from Excel [استيراد من إكسل]**). The page title is **Import workers
   [استيراد العمال]**. Press **Download template [تنزيل القالب]** and open the file: sheet "Workers" with the
   columns Employee number, Full name, Employer code, Nationality, National ID, Phone, Expected check-out, National ID
   expiry, Category, Shift, Building code, Room number, Bed code.
2. Fill three rows: (a) a new worker with a new employee number and a new national ID; (b) a second new employee
   number with the **same** national ID as (a); (c) the existing employee number from the preconditions with its own
   national ID and a changed Phone. Save as `.xlsx`.
3. **Choose the .xlsx file** → **Check file [تحقق من الملف]**.
   *Expected:* orange banner "1 row(s) have errors. Nothing was written; fix the file and check it again." Tiles:
   Error = 1. In **Row results** with **Problems and notes only** on: row (b) status **Error [خطأ]** with the message
   "This national ID appears twice in the file."; row (c) status **Linked [رُبط]**. **Reconciliation by group** shows
   the building of row (a) with Created = 1 (unit "Housed workers" when a bed was given). **Run import** is disabled
   (hover: "Check the file first; the import runs only for a file that passed without errors.").
4. Remove rows (b) and (c): a row that still carries the existing worker's own national ID turns the duplicate into an in-file one ("This national ID appears twice in the file."). Add row (d): a new employee number whose National ID equals the existing worker's national ID.
   **Choose the .xlsx file** → **Check file**.
   *Expected:* row (d) **Error** with "National ID already belongs to employee &lt;number&gt;."; nothing written.
5. Leave row (d) in and try to run: *Expected:* **Run import** stays disabled; the worker count on `/workers` is
   unchanged.
6. Remove row (d) and put row (c) back so only (a) and (c) remain. **Check file**. *Expected:* blue banner "The file is valid. Nothing was
   written; review the counts, then run the import."; tiles Created = 1, Linked = 1, Error = 0.
7. Press **Run import [تشغيل الاستيراد]**; the confirmation reads "This will create 1 record(s) and update or link 1.
   Continue?" → **Run import**.
   *Expected:* green banner "Import done: 1 created, 1 updated or linked." and the same toast. On `/workers` the count
   is +1; search the existing employee number and open its pencil (**Edit worker**): **Phone** shows the new value (the list has no Phone column); the new worker shows the bed given in the file
   (or **No bed**).
8. Single-worker rule: on `/workers` press **New worker [عامل جديد]**, fill Employee number, Full name, Employer and
   the **National ID / Iqama [الهوية / الإقامة]** of an existing worker → **Save**.
   *Expected:* red alert in the dialog (HTTP 409, the national ID is already in use); no worker created.
9. Audit: open **Audit log [سجل التدقيق العام]** (`/admin/audit`), **Record type** = Worker.
   *Expected:* one **Created** entry for the new worker and one **Changed** entry for the linked worker with
   Before/After showing the phone, actor = the importing user.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 3 duplicate inside file rejected, linked row recognised | | |
| 4 duplicate against database rejected | | |
| 5–6 nothing written while errors exist | | |
| 7 clean run: counts match the dry run | | |
| 8 single-worker duplicate refused | | |
| 9 audit entries | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T02 — Contract limits (warn or block)

**Purpose.** Contracted beds per employer are compared with occupancy; a reservation or check-in beyond the contract
is either allowed as an exception (reason + approval) or refused, according to **Settings**.

**Role / user.** Administrator EMP0001 (settings, contract edit); Camp Manager EMP3001 requests the movement; a second
administrator EMP0002 approves.

**Preconditions.** Employers and contracts loaded. On **Contracts [العقود]** (`/contracts`) pick an employer whose
**Employer use** column is close to its contracted beds (demo: `GLF` has 16). Note its "occupied / contracted" and the
**Gap**. Have at least one of that employer's workers without a bed (`/workers` → **Bed** column "No bed").

**Steps.**

1. As EMP0001 open **Settings [الإعدادات]** (`/admin/settings`). In **Contracts and reservations** set **When an
   employer exceeds its contracted beds [عند تجاوز جهة العمل أسرّتها المتعاقد عليها]** to **Warn: allow as an
   exception with a reason and approval** → **Save**. *Expected:* toast "Settings saved".
2. On `/contracts` press the pencil (**Edit**) on the employer's contract; in **Edit contract [تعديل العقد]** set
   **Contracted beds [الأسرّة المتعاقد عليها]** equal to the employer's current occupied beds → **Save**.
   *Expected:* toast "Contract saved"; the row's **Gap** reads 0 and the KPI **Contractual gap** drops accordingly.
3. Sign in as EMP3001. **Movements [الحركات]** (`/movements`) → **New movement [حركة جديدة]**. In **Worker** type the
   name or employee number of the bed-less worker and pick them. **Type** = **Check-in [تسجيل دخول]**.
   *Expected:* a yellow alert under **Target bed**: "&lt;employer&gt;: Contracted beds n · Occupied n · Reserved n · Free
   contracted beds 0" and the text "The employer has no contracted bed left. The movement is allowed as an exception:
   give a reason; it will need approval." A field **Exception reason [سبب الاستثناء]** appears. The **Check-in** button
   is disabled until a bed is chosen and a reason is typed.
4. Choose a bed under **Target bed [السرير المستهدف]** (one of the **Recommended beds**, or Building → Room → bed),
   type an exception reason, press **Check-in**.
   *Expected:* blue toast "&lt;MV number&gt; requested; waiting for approval". In the list the row shows status
   **Awaiting approval [بانتظار الموافقة]** and the yellow triangle badge **Over contract [يتجاوز العقد]**. The bed on
   the bed map (`/inventory/{id}`) is still **Available**.
5. Open the row. *Expected:* badges **Over contract** and **Needs approval**; the **Exception reason** is shown; the
   **Approve** button is disabled for EMP3001 with the hint "You requested this movement; another user has to approve
   it."
6. Sign in as EMP0002 (or EMP0001), open the same movement, optionally type a **Note**, press **Approve [موافقة]**.
   *Expected:* toast "Movement approved and executed"; timeline shows Requested by / Approved · by / Executed; bed
   **Occupied**; `/contracts` shows the employer's **Gap** negative in red.
7. Block policy: as EMP0001 set the policy to **Block: refuse the movement** → **Save**. As EMP3001 repeat step 3 with
   another bed-less worker of the same employer.
   *Expected:* red alert "The employer has no contracted bed left and the policy blocks exceptions. Raise the
   contracted beds first."; the **Check-in** button is disabled; no **Exception reason** field. (The API answers 409
   "Employer has no contracted bed left" to any direct attempt.)
8. Bulk path: **Bulk check-in / transfer [تسكين / نقل جماعي]** with a worker of that employer → **Check-in (1)**.
   *Expected:* under Warn the dialog shows the per-worker error and the **Exception reason** field; under Block the
   error names the employer's contracted beds and nothing is written (the **Exception reason** field is still offered, but a reason does not help under Block).
9. Reset: set the policy back to **Warn**, restore the contract's **Contracted beds**, and check the extra worker out
   (`/movements` → **New movement** → **Check-out**).
10. Contract by rooms (added 8 December 2026). As EMP0001 on `/contracts` press **New contract**: a new employer (or an
    employer without a contract), **Contract by [العقد حسب]** = **Rooms (a number of rooms)**, **Contracted rooms** 2,
    **Beds per room** 4 → **Save**. *Expected:* the row reads 8 contracted beds with "2 rooms × 4 beds" under it; the
    employer's **Gap** is 8.
11. Edit that contract: **Contract by** = **Specific rooms**, pick building `B1`, tick a room with free beds, tick a
    second room → **Save**. *Expected:* the row shows the beds of the two rooms, "2 specific room(s)", and the
    **Buildings** column lists them ("B1/101, B1/102"). Open **New contract** for another employer, **Specific rooms**,
    tick one of the same rooms → **Save**. *Expected:* red alert "Room already contracted …" naming the first contract.
12. As EMP3001, **New movement** → **Check-in** of a worker of a *different* employer into a bed of one of those rooms
    (Building → Room → bed). *Expected:* red error "Room is contracted to another employer …"; **Recommended beds** for
    that worker never list the room. Then a check-in of a worker of the contract's employer into the same room.
    *Expected:* the capacity box shows "… · Contracted rooms 2" with no warning; the movement executes (approval off).
    A check-in of a second worker of that employer into a bed in another room. *Expected:* the box adds "This bed is
    outside the rooms contracted to …" and "The employer has no contracted bed left …", and asks for an **Exception
    reason** (Warn) or refuses (Block).
13. Reset: check the workers out and **Terminate** the test contracts.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 3–4 warning, exception reason required, goes to approval | | |
| 5–6 self-approval refused, second user approves, bed occupied | | |
| 7 Block refuses the movement | | |
| 8 bulk follows the same policy | | |
| 10 rooms × beds per room gives the contracted beds | | |
| 11 specific rooms listed; the same room in a second contract is refused | | |
| 12 other employer refused in the room; own worker fine inside, exception outside | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T03 — Contract expiry alert (configurable window, 60 days by default) with affected workers

**Purpose.** Contracts ending within the warning window (60 days in the proposal's scenario) are flagged, counted on
the dashboard, notified to contract viewers, and the housed workers affected are listed.

**Role / user.** Camp Manager EMP3001 (Contracts.View); Administrator EMP0001 for the setting.

**Preconditions.** A contract ending within 60 days (demo: `DLT` ends in 45 days). If none, as EMP0001 edit one
contract's **End date [تاريخ الانتهاء]** to today + 30 days (`/contracts` → pencil → **Save**).

**Steps.**

1. As EMP0001 check `/admin/settings` → **Contract expiry warning (days) [التنبيه قبل انتهاء العقد (أيام)]** = 60
   (hint "Contracts ending within this window are flagged as expiring."). Save if changed.
2. As EMP3001 open `/contracts`. *Expected:* KPI **Expiring soon [تنتهي قريباً]** ≥ 1; the contract row shows the
   badge **Expiring soon** and the line "n days left" in orange under its period.
3. Switch on **Expiring only [التي تنتهي قريباً فقط]**. *Expected:* only contracts ending within the configured window (60 days by default) remain.
4. Press the people icon (**Housed workers [العمال المسكَّنون]**) on the row.
   *Expected:* dialog "Housed workers · &lt;employer&gt;" with the sentence "n worker(s) of this employer hold a bed or
   a reservation and are affected by contract &lt;number&gt;." and a table Employee number / Full name / Bed /
   Checked in / Expected check-out. Compare n with the employer's occupied + reserved beds on the list row.
5. Open the **Dashboard [لوحة المؤشرات]** (`/`) with **All buildings** selected.
   *Expected:* the tile **Contracts nearing expiry [عقود تقارب الانتهاء]** equals the number of expiring contracts
   counted in step 3.
6. Notifications: wait one minute (notification sweep), open the bell or `/notifications`.
   *Expected:* an entry "Contract &lt;number&gt; ends in n days" for every user with Contracts.View (EMP3001,
   administrators), once per contract end date. If **E-mail me a copy of my notifications** is on in **My profile**
   (`/profile`), a `.eml` with the same title is in the pickup folder and the entry shows the envelope icon
   ("E-mail copy sent").
7. Report: `/reports` → **Employer contracts [عقود جهات العمل]** → parameter **Expiring within (days)** = 60 →
   **Format** XLSX → **Download**. *Expected:* the same contracts, with period, state and contracted vs occupied.

*Note for the tester:* the setting in step 1 drives everything that says "expiring": the contract state badge, the
notification sweep, the **Expiring only** switch and the dashboard tile, whose hint reads "Within N days" with the
configured N. Change the setting to 10, reload the dashboard and the Contracts page, and confirm the count and the
filtered list shrink accordingly before setting it back.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 2–3 expiring contracts flagged and filterable | | |
| 4 affected workers listed | | |
| 5 dashboard count matches | | |
| 6 notification (and e-mail copy) | | |
| 7 report | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T04 — Temporary reservation with automatic expiry

**Purpose.** A reservation holds a bed for a worker who has not arrived; when **Reserved until** passes, the bed is
freed automatically, the movement becomes Expired and the requester is notified.

**Role / user.** Camp Manager EMP3001.

**Preconditions.** In `/admin/settings` → **Approvals**, **Reservations** is unticked (otherwise an approval step is
added, see T07). A worker without a bed exists. Note the API's reservation sweep runs every 10 minutes.

**Steps.**

1. `/movements` → **New movement**. Pick the bed-less worker. **Type** = **Reservation [حجز]** (hint "Holds a bed for
   a worker who has not arrived yet; it expires automatically."). In **Reserved until [محجوز حتى]** enter a time about
   5 minutes from now (leaving it empty uses **Reservation expiry (hours)** from Settings, default 48). Choose a bed
   under **Target bed**. Press **Reservation**.
   *Expected:* toast "&lt;MV&gt; executed"; the row shows type Reservation, status **Executed**, **To** = the bed's
   location (e.g. `B1 / 105 / A`).
2. Open `/inventory` → the building → the room card. *Expected:* the bed tile is **Reserved [محجوز]** (the tile shows the state only; the
   worker is named on the movement); the **Reserved** tile count at the top went up by one.
3. Open the movement row. *Expected:* **Reserved until** shows the chosen time; the footer offers **Cancel
   reservation [إلغاء الحجز]** (do not press it yet).
4. Check the same worker in elsewhere: **New movement** → pick the worker (a reserved bed is not "their bed", so the
   dialog still offers **Reservation / Check-in / Move-out**) → **Check-in** → choose a **different** bed → **Check-in**.
   *Expected:* the check-in executes and the reservation is released: the bed from step 1 is **Available** again and
   the reservation movement shows **Cancelled**. A second **Reservation** for a worker who already holds one is
   refused with the alert "Worker already holds a reservation". Then check the worker out again (**New movement** →
   **Check-out**) and repeat step 1 with a fresh 5-minute reservation for the expiry test.
5. Wait until the **Reserved until** time has passed plus up to 10 minutes. Refresh `/movements`.
   *Expected:* the reservation's status is **Expired [منتهٍ]**; opening it shows the decision line "Expired" with the
   note "Reservation expired". On the bed map the bed is **Available** with no worker name.
6. `/notifications` as EMP3001. *Expected:* "Reservation &lt;MV&gt; expired" with the body "The bed held for &lt;worker&gt;
   at &lt;location&gt; was released; the worker did not check in by &lt;time&gt; UTC." (A "Reservation &lt;MV&gt; expires
   soon" entry may have arrived before it.)
7. Manual release: create one more reservation, open it, press **Cancel reservation**.
   *Expected:* toast "Movement cancelled"; status **Cancelled**; bed **Available**.
8. Settings: as EMP0001 set **Reservation expiry (hours)** to 1 → **Save**; create a reservation with **Reserved until**
   empty; *Expected:* **Reserved until** = now + 1 h in the detail. Restore the value afterwards.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 1–3 reservation executes and shows on the bed map | | |
| 4 check-in elsewhere releases the hold | | |
| 5–6 automatic expiry frees the bed and notifies | | |
| 7 manual cancellation | | |
| 8 default expiry from Settings | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T05 — The proposal's transfer example (01 / 105 / A → 03 / 210 / C)

**Purpose.** Transfer a worker from Building 01 / Room 105 / Bed A to Building 03 / Room 210 / Bed C. The original bed
becomes Available, the destination Occupied, both locations remain in the worker's history, and access permissions are
updated (revoke at 01, grant at 03).

**Role / user.** Administrator EMP0001 for the estate setup; Camp Manager EMP3001 requests; EMP0002 approves if
transfers need approval.

**Preconditions.** Buildings coded `01` and `03` with the two rooms and beds. Create them under **Estate setup [إعداد
المنشأة]** (`/inventory/estate`): **New building [مبنى جديد]** (Site, Code `01`, Name) → select it → **New floor [طابق
جديد]** (Floor number 1) → **New room [غرفة جديدة]** (Room number `105`, Type, Capacity) → the **+** in the room row
(**New bed [سرير جديد]**, Bed code `A`) → **Save**; repeat for `03` / `210` / `C`. Alternatively load them with the
Structure template (section 1.3). Make sure the two buildings are inside the scope of the users involved
(`/admin/users/{id}` → **Building access**). **Access control** mode is **Manual** in `/admin/settings`.

**Steps.**

1. As EMP3001: `/movements` → **New movement** → pick a bed-less worker → **Check-in** → **Target bed**: Building
   `01`, Room `105`, bed `A` → tick **Key handed over** and **Access card handed over** → **Check-in**.
   *Expected:* toast "&lt;MV1&gt; executed"; `/inventory/{01}` shows `105 / A` **Occupied** by the worker.
2. **New movement** → pick the same worker (the header now reads "Current bed: 01 / 105 / A"). **Type** = **Transfer
   [نقل]** (hint "The current bed is released and the new one occupied in one step."). **Target bed**: Building `03`,
   Room `210`, bed `C`. **Reason** = "Proposal transfer example". Press **Transfer**.
   *Expected:* if **Approvals › Transfers** is off: toast "&lt;MV2&gt; executed". If on: toast "&lt;MV2&gt; requested;
   waiting for approval" → sign in as EMP0002, open MV2, press **Approve** (EMP3001's own **Approve** is disabled with
   the hint "You requested this movement; another user has to approve it.") → toast "Movement approved and executed".
3. Bed maps: `/inventory/{01}` → room `105`: bed `A` is **Available [متاح]**, no name. `/inventory/{03}` → room `210`:
   bed `C` is **Occupied [مشغول]** with the worker's name and employer.
4. History: `/workers` → search the worker → clock icon (**Accommodation history [سجل السكن]**).
   *Expected:* two rows, newest first: **Transfer** with **From** `01 / 105 / A` and **To** `03 / 210 / C`, and
   **Check-in** with **To** `01 / 105 / A`; both **Executed**; the header reads "Current bed: 03 / 210 / C".
   The same trail is in `/movements` (open MV2 → **From/To**, Timeline) and in `GET api/workers/{id}/movements`.
5. Access control: `/access-control` (**Commands [الأوامر]** tab).
   *Expected:* for MV1 one **Grant [منح]** for group `ACC-01` (trigger **Check-in**); for MV2 one **Revoke [إلغاء]**
   for `ACC-01` and one **Grant** for `ACC-03`, both with trigger **Transfer [نقل]** and MV2's number in the Trigger
   column. Status **Pending [معلق]** in Manual mode (Confirmed in Vendor API mode). `/access-control/groups` lists
   `ACC-01` and `ACC-03`, created automatically on first use.
6. Report: `/reports` → **Movements [الحركات]** → **Type** Transfer → PDF → **Download**. *Expected:* MV2 with its
   request, approval and execution trail.

The movement number shown under the command's Trigger links to `/movements/{id}`, which opens the Movements page with
that movement's detail dialog (request, decision and execution trail) already open; the links in movement
notifications open the same page.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 1 check-in to 01 / 105 / A | | |
| 2 transfer (with approval if configured) | | |
| 3 origin Available, destination Occupied | | |
| 4 both locations in the worker's history | | |
| 5 revoke at 01 and grant at 03 queued | | |
| 6 movements report | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T06 — Data integrity: no double booking, one bed per worker, one transaction

**Purpose.** Concurrent requests cannot give the same bed to two workers or one worker two beds; a transfer either
completes fully or not at all. The automated proof is
`MovementTests.A_bed_is_never_double_booked_and_a_worker_never_holds_two_beds` (serializable transaction, filtered
unique index on `Beds.WorkerId`); this manual case confirms the behaviour the office sees.

**Role / user.** Camp Manager EMP3001 and Administrator EMP0002, each in their own browser window at the same time.

**Preconditions.** One free bed X in a room; two bed-less workers W1 and W2; one housed worker W3.

**Steps.**

1. Both testers open `/movements` → **New movement**; EMP3001 picks W1, EMP0002 picks W2; both choose **Check-in** and
   the same **Target bed** X; on a count of three both press **Check-in**.
   *Expected:* exactly one toast "&lt;MV&gt; executed"; the other dialog shows a red alert (HTTP 409 conflict) and stays
   open; nothing else changes. `/inventory/{id}` shows bed X **Occupied** by one worker only.
2. Repeat with both testers picking the **same** worker W3 and two different free beds, type **Transfer**.
   *Expected:* one transfer executes; the other fails with a 409 alert ("Worker's bed changed since the request" or
   equivalent). `/workers` shows W3 in exactly one bed; the former bed is **Available**.
3. Two beds for one worker through the UI: **New movement** → pick a housed worker. *Expected:* the **Type** list
   offers only **Transfer / Check-out / Move-out**; **Check-in** and **Reservation** are not offered. (The API answers
   409 "Worker already has a bed" to a forced check-in.)
4. Bulk: **Bulk check-in / transfer** → select workers and a room where **Free beds in the room** is smaller than the
   selection. *Expected:* the warning "More workers selected than free beds in this room." and the **Check-in (n)**
   button disabled; nothing written.
5. Atomic transfer: with **Approvals › Transfers** on, request a transfer, then (as another user) check a different
   worker into the destination bed before approving. Approve.
   *Expected:* approval fails with a 409 alert (the bed changed since the request); the requester's worker still
   occupies the original bed; nothing half-applied on either bed map.
6. Audit: `/admin/audit` → **Record type** = Bed → the successful movements appear as **Changed** entries with
   Before/After for the bed's status and worker; the failed attempts left no Bed change.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 1 one bed, two simultaneous check-ins: one wins | | |
| 2 one worker, two simultaneous transfers: one wins | | |
| 3 UI never offers a second bed | | |
| 4 bulk refuses over-allocation | | |
| 5 stale approval refused, nothing half-applied | | |
| 6 audit shows only the executed changes | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T07 — Configurable approvals, no self-approval, reasons, complete history

**Purpose.** Approval is switched on per movement type; the requester cannot approve their own request; exceptions
need a reason; the request → decision → execution trail is complete and notified.

**Role / user.** Administrator EMP0001 (settings, approver); Camp Manager EMP3001 (requester); EMP0002 (second
approver for the self-approval check).

**Preconditions.** Housed worker W; `/admin/settings` → **Approvals [الموافقات]**: tick **Transfers [عمليات النقل]** and
**Move-outs [المغادرات النهائية]** → **Save** (toast "Settings saved"). Read the side note: "Self-approval is never
allowed: a movement is approved by someone other than the user who requested it."

**Steps.**

1. As EMP3001: **New movement** → W → **Transfer** → a free bed → **Reason** "Room change requested by supervisor" →
   **Transfer**. *Expected:* blue toast "&lt;MV&gt; requested; waiting for approval"; status **Awaiting approval**;
   the bed map is unchanged (both beds keep their state).
2. `/movements` → the **Pending approvals [موافقات معلقة]** button shows the pending count; pressing it filters to
   **Awaiting approval**.
3. Open MV as EMP3001. *Expected:* badge **Needs approval [يتطلب موافقة]**; footer buttons **Cancel request**,
   **Reject**, **Approve**; **Approve** is disabled and the hint reads "You requested this movement; another user has
   to approve it."
4. As EMP0001 open `/notifications`. *Expected:* "&lt;MV&gt; awaits approval" (link to the movement). EMP3001 did
   **not** receive it.
5. As EMP0001 open MV, type a **Note [ملاحظة القرار]**, press **Reject [رفض]**. *Expected:* toast "Movement
   rejected"; status **Rejected [مرفوض]**; timeline shows Rejected · EMP0001 · time and the note. Bed map unchanged.
   EMP3001's `/notifications` shows "&lt;MV&gt; rejected".
6. Repeat step 1 (new MV2). As EMP0002 open MV2 → **Note** → **Approve [موافقة]**.
   *Expected:* toast "Movement approved and executed"; status **Executed**; timeline: Requested by EMP3001 /
   Approved · EMP0002 · note / Executed · EMP0002; beds moved. EMP3001 receives "&lt;MV2&gt; approved".
7. Cancel by requester: EMP3001 requests MV3 and presses **Cancel request [إلغاء الطلب]** in its detail.
   *Expected:* toast "Movement cancelled"; status **Cancelled**.
8. From the Workers page, as an administrator (the icon needs Workers.Delete, which the Camp Manager does not hold): `/workers` → red person icon (**Deactivate**) on a housed worker → confirm.
   *Expected (Move-outs ticked):* blue toast "The movement was recorded and is waiting for approval under
   Movements."; the worker stays active and housed until an approver approves the **Move-out** in `/movements`.
9. Exception reason: see T02 steps 3–4 — an over-contract exception always requires **Exception reason** and always
   goes to approval even when the type's switch is off.
10. Audit: `/admin/audit` → **Who** = EMP3001 shows the movement rows (Created); `/admin/users/{EMP0002}` →
    **Audit history** shows the approval's Bed changes.
11. Reset: untick **Transfers** and **Move-outs** in Settings.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 1–2 ticked type waits for approval, pending count | | |
| 3 requester cannot approve | | |
| 4 approvers notified, requester not | | |
| 5 reject with note, decision notified | | |
| 6 approve by another user, full trail | | |
| 7 requester cancels | | |
| 8 worker deactivation follows the Move-out switch | | |
| 10 audit | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T08 — Bulk check-ins and transfers

**Purpose.** Several workers are checked in (or transferred) into one room's free beds in one operation; everything is
validated first and either all move in one transaction or all wait for approval together.

**Role / user.** Camp Manager EMP3001.

**Preconditions.** At least three bed-less workers of one employer with free contracted beds; a room with ≥ 3
**Available** beds. **Approvals › Check-ins** off for steps 1–4.

**Steps.**

1. `/movements` → **Bulk check-in / transfer [تسكين / نقل جماعي]**. **Type** = **Check-in**; filter **Employer** and
   **Search** if needed. The left card is titled **Workers without a bed [عمال بلا سرير]**; tick three workers (the
   badge reads "3 selected").
2. **Target room [الغرفة المستهدفة]**: choose **Building** (the list shows "n Available" per building) and **Room**
   (rooms are listed per floor as "number · free/capacity Available"; full rooms are greyed out).
   *Expected:* **Free beds in the room: n** and a table Worker / Bed showing the planned assignment in list order
   (e.g. `B1 / 108 / A`, `B1 / 108 / B`, `B1 / 108 / C`). The hint reads "The selected workers take the room's free
   beds in list order. All items are checked first; then everything moves in one transaction or waits for approval
   together."
3. Tick a fourth worker when the room has three free beds. *Expected:* "More workers selected than free beds in this
   room." and the button **Check-in (4)** disabled. Untick one.
4. **Reason** "Arrival batch 12/2026", leave **Key handed over** and **Access card handed over** on, press
   **Check-in (3)**. *Expected:* toast "3 movement(s) executed"; three new rows in `/movements`, each opening with the
   badge **Bulk check-in / transfer**; the room card shows the three beds **Occupied**; `/access-control` shows three
   **Grant** commands.
5. Validation is all-or-nothing: repeat with three workers where one belongs to an employer that has no free
   contracted bed (see T02). *Expected:* red alert listing the failing worker by name with the message; the
   **Exception reason** field appears; nothing was written (no new rows, beds unchanged). Add a reason and submit:
   *Expected* "3 movement(s) requested; waiting for approval" — all three wait together (one notification to each
   approver, "3 CheckIn movements await approval"), and each can be approved or rejected on its own in `/movements`.
6. **Type** = **Transfer**: the left card is titled **Workers**, listing housed workers with their current bed; pick
   two, choose another room, **Transfer (2)**. *Expected:* "2 movement(s) executed"; old beds **Available**, new
   **Occupied**; **Revoke/Grant** commands when the building changed.
7. Report: `/reports` → **Movements** → **From/To** today → XLSX. *Expected:* the bulk rows present with the shared
   reason.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 1–2 selection and planned assignment | | |
| 3 over-selection blocked | | |
| 4 bulk check-in executes in one go | | |
| 5 one bad item: nothing written; with reason all wait together | | |
| 6 bulk transfer | | |
| 7 report | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T09 — QR maintenance: room QR code opens a public report form

**Purpose.** Each room has a QR label; scanning it opens a browser form that needs no account; the submitted report
becomes a maintenance request the office sees.

**Role / user.** Inventory Clerk EMP2001 or any Inventory.View user prints the labels; anyone with a phone (no account)
reports; Camp Manager EMP3001 or Technician EMP1001 sees the request.

**Preconditions.** Structure loaded (QR tokens are generated with the rooms).

**Steps.**

1. `/inventory` → open a building → **QR labels [ملصقات QR]** (`/inventory/{id}/qr-labels`). *Expected:* one card per
   room with the QR, "&lt;building code&gt; · &lt;room number&gt;", the floor, the line "Scan to report a problem in this
   room [امسح للإبلاغ عن مشكلة في هذه الغرفة]" and the link **Open the public report form**. Press **Print [طباعة]**:
   the print preview hides the header and the links.
2. Scan one label with a phone camera (or open the link). *Expected:* `/report/{token}` opens in the plain public
   layout without a sign-in: title **Report a problem [الإبلاغ عن مشكلة]**, the building name (code) · **Room**
   number · floor.
3. Fill: **Category** (Electrical … Other), **What is wrong? [ما المشكلة؟]** (at least 5 characters), **Bed** (leave
   **Whole room** or choose a bed), **Your name**, **Your phone** (both optional), up to 3 **Photos** → **Send report
   [إرسال البلاغ]**.
   *Expected:* screen "Thank you, your report was received [شكراً، تم استلام بلاغك]", "The maintenance team will handle
   it. Keep this reference number." and a large request number `MR-yyyy-nnnn`, the location and time, photo count;
   button **Report another problem**.
4. Office: sign in as EMP3001, `/maintenance`. *Expected:* the new MR at the top, **Building** = that room, status
   **New**, the description typed; opening it (`/maintenance/{id}`) shows **Reported by** = the name typed (or the
   anonymous default), the photos and the timeline entry "Reported through the room QR code". Technician EMP1001 sees it once assigned (a technician's `/maintenance` list has **Assigned to me** on by default; switch it off to see the whole building).
5. Validation: submit the form with an empty description. *Expected:* field error, nothing sent. Submit more than 10
   reports within a minute from the same device. *Expected:* "Too many reports from this device; please wait a minute
   and try again."
6. Bad code: open `/report/not-a-real-token`. *Expected:* "This code is not recognised [هذا الرمز غير معروف]" with the
   hint "Scan the QR code on the room door again, or ask the camp office."
7. Mobile: as EMP1001 open **Scan [مسح]** (`/scan`) → **Scan room code** → scan the same label. *Expected:* card
   "Scanned room" with room, building, floor and the buttons **Report an issue** (opens `/maintenance/new` pre-filled
   with the room) and, for Inventory.Edit users, **Count beds in this room**. Offline, the scan resolves from the
   cached building ("Room not found. Open the building once while online, or connect to the network." when not cached).
   On the Windows build (no camera) the page shows the field **Room code or link printed under the QR code** instead:
   type the code printed under the label (e.g. `B1-202-C5857368`) or paste the label's link and press **Find room**;
   on a phone the same field is behind **Type the code instead** for a damaged label. The camera scan itself needs an
   Android or iOS device (D-020).

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 1 labels render and print | | |
| 2–3 anonymous form submits, receipt with MR number | | |
| 4 request visible to the office | | |
| 5 validation and rate limit | | |
| 6 unknown token handled | | |
| 7 mobile scan | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T10 — Fault affecting a bed: Under maintenance and operational capacity

**Purpose.** A corrective request flagged "affects bed availability" moves the bed to Under Maintenance and reduces
operational capacity at once; completing or cancelling the request releases the bed.

**Role / user.** Camp Manager EMP3001 (create, assign, complete) and Technician EMP1001 (status change, also on
mobile).

**Preconditions.** A room with an **Available** bed. Note on the Dashboard (`/`, filtered to that building) **Total
beds**, **Operational capacity** (in the Total beds tile's hint), **Beds under maintenance** and **Available beds**.

**Steps.**

1. `/maintenance` → **New maintenance request [طلب صيانة جديد]** (`/maintenance/new`). Choose **Building**, **Room**,
   **Bed**; **Category** Furniture; **Priority** High; **Description** "Bed frame broken"; switch on **Affects bed
   availability [يؤثر على توفر السرير]** (enabled only once a bed is chosen; hint "The bed is moved to Under
   maintenance and operational capacity is updated."); optionally add **Photos**; **Create**.
   *Expected:* toast "Request created"; the detail page opens with status **New**, **Affects bed availability: Yes**.
2. `/inventory/{id}` → the room. *Expected:* the bed tile is **Under maintenance [تحت الصيانة]**; the **Under
   maintenance** tile count +1, **Available** −1.
3. Dashboard `/` filtered to the building. *Expected:* **Beds under maintenance** +1, **Operational capacity** −1,
   **Total beds** unchanged, **Available beds** −1, **Open maintenance requests** +1; the occupancy rate denominator is
   the operational capacity.
4. On `/maintenance/{id}` as EMP3001 in **Update status [تحديث الحالة]**: **Status** Assigned, **Technician** EMP1001,
   **Update status**. *Expected:* toast "Status updated"; timeline "Assigned to …"; EMP1001's `/notifications` gets
   "&lt;MR&gt; assigned to you".
5. As EMP1001 (web or mobile `/maintenance/{id}` → pencil → **Update status**): **In progress** → save; then
   **Completed** with **Repair cost** and a **Note** and a photo → save.
   *Expected:* status **Completed**; the bed is **Available** again on the bed map; dashboard figures from the
   preconditions are restored. On mobile when offline the toast reads "Status change saved offline" and the change is
   sent from **Pending sync** later (open the request while still online: the request list and detail need a
   connection, and the detail keeps showing the old status until the queued change has been sent).
6. Cancellation path: create a second request as in step 1, then **Update status** → **Cancelled**. *Expected:* the bed
   is released immediately.
7. Public form path: on `/report/{token}` choose a **Bed** and switch on **The bed cannot be used**. *Expected:* the
   resulting MR shows **Affects bed availability: Yes** and the bed is **Under maintenance**.
8. Report: `/reports` → **Bed occupancy [إشغال الأسرّة]** → PDF. *Expected:* the building row shows the under-maintenance
   count and operational capacity matching the dashboard.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 1–3 bed Under maintenance, capacity reduced | | |
| 4 assignment and notification | | |
| 5 completion releases the bed, figures restored | | |
| 6 cancellation releases the bed | | |
| 7 public form flag | | |
| 8 occupancy report | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T11 — Preventive maintenance scheduled automatically

**Purpose.** A preventive plan creates its visits on schedule: the first on the start date, the next when a visit is
completed or skipped (and an hourly safety net keeps exactly one open visit per active plan).

**Role / user.** Camp Manager EMP3001 (plans); Technician EMP1001 (visits, also on mobile).

**Preconditions.** Structure and, optionally, assets loaded.

**Steps.**

1. `/maintenance/preventive/plans` (**Maintenance** → pill **Preventive plans [خطط الصيانة الوقائية]**) → **New plan
   [خطة جديدة]** (`/maintenance/preventive/plans/new`). Fill **Title** "AC filter cleaning", **Category** Air
   conditioning, **Building**, **Room** (optional), **Asset tag** (optional), **Frequency [التكرار]** Monthly,
   **Every [كل]** 1 (hint "1 = every period, 2 = every second period, and so on."), **Start date** = today,
   **Technician** EMP1001, **Checklist [قائمة الفحص]** three lines (one check per line) → **Create**.
   *Expected:* toast "Plan saved"; the plan row shows **Frequency** Monthly, **Next due** = today, **Technician**, and
   under **Visits** "1 open · 0 completed".
2. `/maintenance/preventive` (**Preventive visits [الزيارات الوقائية]**). *Expected:* one row for the plan with
   **Status** **Scheduled [مجدولة]**, **Due** today 11:00 (visits fall due at 08:00 UTC; created later in the day the row already carries the red **Overdue** mark), **Checklist** 0 / 3. The row was created by the system, not by a
   user.
3. As EMP1001 open the visit (`/maintenance/preventive/visits/{id}`; with **Assigned to me** on, the list shows it).
   Press **Start visit [بدء الزيارة]** → toast "Visit started", status **In progress**, **Started** time. Tick the
   three checklist items (progress "3 of 3 done"), type **Notes**, press **Complete visit [إنجاز الزيارة]**.
   *Expected:* toast "Visit completed"; status **Completed**; **Completed** time and name; **Next due** shown one month
   ahead.
4. Back on `/maintenance/preventive` (switch **Open only** on). *Expected:* a new **Scheduled** visit for the same plan
   due one month after the first; the plan row reads "1 open · 1 completed"; the visits count link (**1 open · 1 completed**) lists
   both.
5. Skip path: open the new visit → **Skip visit [تجاوز الزيارة]** → **Reason for skipping** → **Skip visit**.
   *Expected:* toast "Visit skipped"; status **Skipped**; another **Scheduled** visit appears for the following period.
6. Raise a corrective request from a visit: open the open visit → **Raise a request [رفع طلب صيانة]** → **Bed**
   (optional), **Priority**, **Description**, **Affects bed availability** → **Raise a request**.
   *Expected:* toast "Request raised"; the visit shows **Linked request** `MR-…`; the request in `/maintenance` exists
   once (pressing again shows no second request because the card disappears once linked).
7. Overdue: as EMP3001 create a second plan (**New plan**, **Start date** a week ago, **Technician** EMP1001) → **Create**
   (toast "Plan saved"). Editing the start date of a plan that already has a completed or skipped visit does not move its next visit: the next due date follows the last closed visit. *Expected:* the new plan's first visit shows **Overdue**
   in red; within a minute EMP1001's `/notifications` gets "Preventive visit overdue: AC filter cleaning".
8. Deactivate: on the plan page press **Deactivate plan [إيقاف الخطة]** → confirm ("Deactivate this plan? Its history
   is kept and the scheduled visit is removed."). *Expected:* toast "Plan deactivated"; the open visit is gone; history
   kept under **Include inactive**.
9. Mobile: as EMP1001 **Maintenance** → **Preventive** list → a visit (`/maintenance/preventive/{id}`) shows the
   checklist and **Start / Complete** (**Skip** replaces **Start** once the visit is in progress); offline, the action
   is queued ("Saved offline. It will be sent when you are back online.") and listed in **Pending sync** as
   "Complete preventive visit".
10. Report: `/reports` → **Preventive maintenance [الصيانة الوقائية]** → XLSX. *Expected:* the plan with next due and
    the visits with status, overdue flag, checklist progress and the raised request.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 1–2 first visit created automatically on the start date | | |
| 3–4 completing schedules the next visit | | |
| 5 skipping schedules the next visit | | |
| 6 linked corrective request, once | | |
| 7 overdue flag and notification | | |
| 8 deactivation removes the open visit | | |
| 9 mobile, incl. offline queue | | |
| 10 report | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T12 — Building-level authorization

**Purpose.** Users see and change only the buildings assigned to them; a missing permission or an out-of-scope
building is refused by the API, not just hidden by the UI.

**Role / user.** Administrator EMP0001 assigns scope; Technician EMP1002 (B1 only), Inventory Clerk EMP2001 (B1, B2),
Camp Manager EMP3001 (all buildings) are the subjects. Replace B1/B2 with two staging buildings.

**Preconditions.** Note the GUID of a B2 page (`/inventory/{id}` opened as EMP3001).

**Steps.**

1. As EMP0001 open `/admin/users` → EMP1002 → card **Building access [الوصول إلى المباني]** (hint "Which buildings
   this user can see and work in."): **Access to all buildings** off, only B1 ticked → **Save**.
   *Expected:* toast "Building access updated"; the list column **Building access** shows the badge `B1`; the user's
   **Audit history** at the bottom shows **Building access changed**.
2. Sign in as EMP1002. *Expected:* the sidebar shows Dashboard, Inventory, Maintenance, Preventive, Assets, Reports
   only (no Workers, Movements, Contracts, Access control, Administration). `/inventory` lists **B1** only; the
   Dashboard **Building** selector offers only B1 and the per-building table has one row; `/maintenance` **Building**
   filter offers only B1 and lists B1 requests only.
3. Paste the B2 URL `/inventory/{B2 id}` as EMP1002. *Expected:* the page shows the API error **"Building outside your
   scope"** (HTTP 403) instead of the bed map. The same for `/inventory/{B2 id}/qr-labels` and a B2 request
   `/maintenance/{id}` (not found / forbidden; it is invisible in the list).
4. Try `/admin/users` and `/movements` as EMP1002. *Expected:* **Access denied [غير مصرح]** — "You do not have
   permission to open this screen." (the API refuses with 403 behind it).
5. Change: as EMP1002 open a B1 request and **Update status**. *Expected:* allowed (Maintenance.Edit). Try a worker
   change: `/workers` is not reachable (no Workers.View).
6. Reports obey scope: as EMP1002 `/reports` → **Bed occupancy** → **Building** list offers only B1; a PDF with no
   building filter contains B1 rows only.
7. As EMP2001 (B1, B2) `/inventory` shows both buildings; as EMP3001 all buildings. Mobile as EMP1002: **Inventory**
   lists B1 only; **More** shows "My buildings: B1".
8. Scoped administration: as EMP0001 create a role "B1 user admin" (`/admin/roles/new`) with **Users** View + Edit
   only; create a user with that role and building access B1 only. Sign in as that user → `/admin/users/new` →
   **Building access**: *Expected:* the **Access to all buildings** switch is disabled and only B1 is listed; the
   **Roles** card appears only when the user also holds Roles View (there the **Administrator** checkbox is disabled; not exercised in the dry run); an attempt to grant B2 is refused by the
   API.
9. Restore EMP1002's scope if it was changed and remove the temporary role/user.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 1 scope assigned, audited | | |
| 2 lists filtered to scope | | |
| 3 direct URL to another building refused (403 "Building outside your scope") | | |
| 4 missing permission refused | | |
| 6 reports filtered | | |
| 7 other roles see their scope; mobile | | |
| 8 scoped administrator cannot grant beyond own scope | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T13 — Dashboard reconciliation (12 indicators, capacity formulas, filters)

**Purpose.** The dashboard's figures reconcile with the bed inventory and the contracts: operational capacity = total
beds − under maintenance − out of service; contractual gap = contracted − occupied per employer; filters by site,
building and employer work; the occupancy report agrees with the dashboard. After the trial migration this is repeated
for every building against the source system (technical design 8.3 step 4).

**Role / user.** Camp Manager EMP3001 (all buildings).

**Preconditions.** Trial data loaded. Nobody else is moving workers during the check.

**Steps.**

1. `/inventory/{id}` for one building. Note the five tiles at the top: **Available**, **Occupied**, **Reserved**,
   **Under maintenance**, **Out of service**; their sum is the building's bed total (header "n Rooms · n Beds").
2. Dashboard `/`, **Building** selector = that building. *Expected:* **Total beds** = the sum from step 1; **Occupied
   beds**, **Available beds**, **Beds under maintenance** equal the tiles; the Total beds tile's hint **Operational
   capacity** = total − under maintenance − out of service; the Occupied tile's hint (occupancy %) = occupied ÷
   operational capacity; **Total buildings** = 1 with the room count in its hint. With a building selected the
   **Contracted beds** and **Contractual gap** tiles are not shown (they are estate-level).
3. Clear the filter (**All buildings**). *Expected:* **Total buildings**, **Total rooms** (hint), **Total beds** equal
   the sums of `/inventory` cards; **Contracted beds** = **Contracted beds in force** on `/contracts`; **Contractual
   gap** = contracted − occupied (the `/contracts` KPI **Contractual gap**, hint "Contracted − occupied"); **Contracts
   nearing expiry** = `/contracts` **Expiring soon**; **Expected check-outs (30 days)** = `/reports` → **Expected
   check-outs** with **Window (days)** 30; **Open maintenance requests** and **Overdue requests** (hint) = `/maintenance`
   with **Status** not Completed/Cancelled and **Overdue only**.
4. **Site** selector (shown when more than one site exists; the demo estate has one site, so it is hidden): pick a site. *Expected:* the **Building** list narrows to
   that site's buildings and all tiles re-total.
5. **Employer** selector: pick one employer. *Expected:* **Occupied beds** = that employer's housed workers (compare
   with `/contracts` → people icon **Housed workers**, or `/reports` → **Worker roster** with **Employer code**);
   **Contracted beds** and **Contractual gap** use that employer's contract alone (its row on `/contracts`).
6. The **Occupancy by building** table: each row's **Beds**, **Occupied** and **Occupancy** bar; **Open** goes to the
   bed map.
7. `/reports` → **Bed occupancy [إشغال الأسرّة]** → **Format** XLSX → **Download**. *Expected:* per-building rows equal
   the dashboard table; the per-floor rows sum to the building; operational capacity and occupancy rate columns
   match. Repeat as PDF and check the Arabic rendering when the UI is Arabic (section 3).
8. After the trial migration: repeat 1–3 and 7 for every building and write the differences from the source system
   into the reconciliation sheet of the cutover checklist.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 2 building figures equal the bed map; capacity formula | | |
| 3 estate figures: contracted, gap, expiring, check-outs, requests | | |
| 4 site filter | | |
| 5 employer filter | | |
| 7 occupancy report equals the dashboard | | |
| 8 reconciliation per building after migration | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T14 — Mobile inventory count and discrepancy resolution

**Purpose.** The clerk counts a room bed by bed on the mobile app (also offline), submits the count through the sync
queue, the office resolves each discrepancy, and the inventory-discrepancies report lists them.

**Role / user.** Inventory Clerk EMP2001 on the mobile app; Camp Manager EMP3001 (or EMP2001, who also holds
Inventory.Edit) on the web.

**Preconditions.** The building was opened once on the device while online (it is cached in SQLite). Choose a room
with occupied and free beds.

**Steps.**

1. Mobile: **Inventory [الجرد]** (`/inventory`) → building (`/inventory/buildings/{id}`) → floor
   (`/inventory/floors/{id}`) → room (`/inventory/rooms/{id}`). *Expected:* the bed map with every bed colour-coded by
   expected state and the legend of the five states plus **Counted**; the header "0 of n beds counted" and
   **Capacity**.
2. Tap a bed that is expected **Occupied** but is in fact empty. In the bottom sheet "Bed X": **Expected** chip,
   **Observed** buttons (five states) → tap **Available**; **Discrepancy** → **Bed empty, expected occupied**; **Note**
   → **Save**. *Expected:* the tile is marked counted with the discrepancy marker; the header count +1.
3. Tap a bed expected **Available** that has someone in it: **Observed** = Occupied, **Discrepancy** = **Bed occupied,
   expected empty**, **Employee number found in bed** = that worker's number → **Save**. Then press **All as expected
   [الكل مطابق]** for the rest. *Expected:* "n of n beds counted".
4. Switch the device to flight mode. *Expected:* the banner **Offline** appears with "Changes will sync when back
   online". Add a room **Note** and press **Submit room [إرسال الغرفة]**. *Expected:* toast "Room count submitted";
   back on the floor list the room reads "Counted: 0 / 4" again (the observations leave the device once the count is
   queued; the queued count is under **Pending sync**) and the banner reads "Pending: 1" ("Syncing: 1" while an
   attempt runs). If only the API is unreachable while the network is up, the strip reads "Server not reachable ·
   Showing saved data from n min ago" with the same "Pending: 1" count (D-021).
5. **More** (`/more`) → **Pending sync** (`/more/sync`). *Expected:* one entry "Inventory report · &lt;summary&gt;" with
   **Created** and **Attempts** (e.g. "Inventory report · B1 / 202: 4 beds · Created just now · Attempts: 1 ·
   Offline"). Restore the network and press the refresh icon (**Sync now**). *Expected:* the list becomes "Everything
   is synced"; a retry of the same operation never creates a second count (Idempotency-Key: a replay answers 201 with
   the header `Idempotent-Replayed: true` and the same report id; `GET api/inventory/reports` holds one count).
6. Stale baseline: on a device whose cached snapshot is older than 24 hours and offline, **Submit room** shows "The
   data you are counting against is older than 24 hours. Connect to the network to refresh it before submitting."
   (Simulate by setting the device clock forward, or note as not testable today.)
7. Web: `/inventory` → table **Inventory counts [عمليات الجرد]** (switch **Unresolved only**). *Expected:* the new
   count with **Counted at**, **Building**, **Room**, **Counted by** EMP2001, **Beds counted**, **Discrepancies** = 2
   in red, status **Unresolved**.
8. Open it (`/inventory/reports/{id}`). *Expected:* header facts (Counted by, Counted at, Snapshot taken, Beds
   counted, Discrepancies "2 · 2 open"), the **Counted beds** table with **Expected**, **Observed**, **Discrepancy**,
   **Worker found**, **Note**, **Photos**; **Discrepancies only** switch on by default; the **Resolution** column offers
   per open line **Leave open / Confirm count: update the bed / Dismiss: the system is right / Raise a maintenance
   request** with a **Note** (or **Request description**) field.
9. Resolve line 1 (empty bed) with **Confirm count: update the bed**, line 2 (someone in the bed) with **Raise a
   maintenance request** and a description, type a **Resolution note**, press **Resolve [معالجة]**.
   *Expected:* toast "Count resolved"; both lines show their action chip, resolver and time; **Linked requests** lists
   the new MR; the status chip turns **Resolved**. On the bed map the first bed is now **Available**: the worker was
   checked out by an executed movement whose reason starts with "Inventory count of" (visible under **Movements** and in
   the worker's profile), with a **Revoke** command under **Access control** (D-025). The MR exists in `/maintenance`.
   Confirming an occupied observation requires the found worker to be registered and without another bed; otherwise a
   red alert explains (unknown worker, worker registered elsewhere). When it is accepted the worker is checked in the
   same way (movement, **Grant**); a bed reserved for someone else or under maintenance is refused as a movement
   conflict.
10. Leave a line on **Leave open** and resolve only the other. *Expected:* toast "1 line(s) resolved"; the count stays
    **Unresolved** with "1 open" until the last line is actioned.
11. Report: `/reports` → **Inventory discrepancies [فروقات الجرد]** → **From/To** today, **Unresolved discrepancies
    only** off → PDF and XLSX. *Expected:* the count with its two lines, actions and linked request.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 1–3 room counted bed by bed with discrepancy kinds | | |
| 4–5 offline submit, pending sync, flush without duplicates | | |
| 6 stale snapshot refused | | |
| 7–8 office sees the count and lines | | |
| 9 resolution updates the bed and raises a linked request | | |
| 10 partial resolution keeps the report open | | |
| 11 report | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T15 — Access control: grant / revoke, command log, retries, reconciliation, daily report

**Purpose.** Check-in grants, transfer revokes and grants, check-out and contract expiry revoke; every command is
logged with retries; a daily reconciliation runs; when the vendor API is unavailable the security desk works a daily
grant/revoke report and confirms each command by hand.

**Role / user.** Administrator EMP0001 (settings, run); Camp Manager EMP3001 (movements, commands —
AccessControl.Edit).

**Preconditions.** `/admin/settings` → **Access control [التحكم في الدخول]** → **Mode [الوضع]** = **Manual [يدوي]**
(hint "Commands wait as pending; the security desk works the daily grant/revoke report and confirms each one here.").
The vendor client is a skeleton pending the platform decision, so **Vendor API** mode is exercised against the stub
only.

**Steps.**

1. `/access-control`. *Expected:* pills **Commands [الأوامر]** / **Groups [المجموعات]**; KPIs **Mode** = Manual,
   **Pending**, **Failed**, **Completed today** (hint "Last reconciliation …"). Filters Search / Status / Type /
   Building / From.
2. Groups: `/access-control/groups`. *Expected:* one group per building (`ACC-B1 … "doors"`) plus restricted ones
   (`ACC-PLANT`, badge **Restricted**), columns Code, Name, Building (**Estate-wide** for none), **Platform id**,
   Status, **Open commands**. **New group**: Code, Name, Building, Platform id, **Restricted**, **Active** → **Save** →
   toast "Group saved".
3. Check-in: as EMP3001 check a worker into building B1 (T05 step 1). *Expected:* a **Grant** for `ACC-B1`, Trigger
   **Check-in** with the MV number, Status **Pending**.
4. Transfer to B2 and later Check-out (T05 step 2 and a **Check-out**). *Expected:* **Revoke** `ACC-B1` + **Grant**
   `ACC-B2` (trigger **Transfer**), then **Revoke** `ACC-B2` (trigger **Check-out**). A **Move-out** also revokes.
5. Manual completion: on a Pending row press the tick (**Mark as done [تعليم كمنفذ]**). The dialog reads "Confirm that
   the grant for &lt;worker&gt; in &lt;group&gt; was applied in the access-control platform."; add a **Note** → **Mark as
   done**. *Expected:* toast "Command marked as done"; status **Done by hand [نُفذ يدوياً]** with your name and time;
   **Completed today** +1.
6. Cancel: the × on another Pending row → confirm "Cancel the command for … in …?" *Expected:* status **Cancelled**.
7. Daily report (the manual-mode work list): `/reports` → **Daily access grants and revokes** (listed under its API
   title) → **Format** PDF → **Download**. *Expected:* the pending grants and revokes of the day with worker, group and
   trigger; the desk works from this list and confirms each line with step 5.
8. Contract expiry revoke: as EMP0001 edit a contract (`/contracts` → pencil) whose employer has housed workers and set
   **End date** to yesterday → **Save**. On `/access-control` press **Run now [تشغيل الآن]** (runs the dispatcher
   including the daily expiry sweep and reconciliation). *Expected:* toast "Dispatcher ran: pending commands sent,
   expiry sweep and reconciliation done"; one **Revoke** per housed worker of that employer with Trigger **Contract
   expired [انتهاء العقد]**; on `/contracts` switch on **Include inactive**: the contract row shows **Expired** (expired contracts leave the default list). Restore the end date afterwards.
9. Reconciliation: it needs a platform, so the hint "Last reconciliation &lt;time&gt;" under **Completed today** appears only after a **Run now** in **Vendor API** mode (step 10), never in Manual mode; rows with Trigger
   **Reconciliation [مطابقة]** appear only where the platform's view differed from the beds (none expected in Manual
   mode with a consistent estate).
10. Vendor API mode (stub): `/admin/settings` → **Mode** = **Vendor API [واجهة المورّد]** with **Vendor API base URL**
    empty → **Save**. *Expected on `/access-control`:* the Mode KPI turns red with the hint "API mode but no base
    URL" (not when `AccessControl:UseStub` is on, as in the dry run: the stub counts as a configured platform). Enter a URL and save; create a check-in; wait one minute. *Expected:* the command is sent by the dispatcher
    and ends **Confirmed** (stub) or **Pending/Failed** with "n attempt(s) so far" and the last error; the circular
    arrow (**Retry**) re-queues it (toast "Command queued for sending"); retries back off 1 min, 5 min, 15 min, 1 h,
    4 h. Switch back to **Manual**.
11. Audit: `/admin/audit` → **Who** = EMP3001 shows the manual completions as changes to the command rows.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 1–2 command log and groups | | |
| 3–4 grant on check-in, revoke/grant on transfer, revoke on check-out | | |
| 5–6 manual completion and cancellation | | |
| 7 daily grant/revoke report | | |
| 8 contract expiry revokes | | |
| 9 reconciliation ran | | |
| 10 API mode retries and status (stub) | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T16 — Administration and security

**Purpose.** Administrator MFA with a real e-mailed code; password reset by link; lockout and throttling; custom roles
and multiple roles; suspension and expiry; identity data and documents restricted by role; audit of logins, data
changes and movements.

**Role / user.** Administrators EMP0001 and EMP0002; Camp Manager EMP3001 (sensitive viewer); Inventory Clerk EMP2001
(non-sensitive viewer); a temporary user created in step 7.

**Preconditions.** `Auth:MfaAcceptAnyCode` **off** on the API (section 1.2). Access to the mail pickup folder.

**Steps.**

1. **MFA.** `/login` as EMP0001 → **Sign in**. *Expected:* the screen "Enter the 6-digit code we e-mailed you". In the
   pickup folder a new `.eml` "Your CPC Accommodation sign-in code" holds a 6-digit code. Type a wrong code →
   **Verify** → "The code is incorrect or expired." Type the right one → the Dashboard opens. The code is valid
   10 minutes and 5 attempts; **Back to sign in** restarts with a new code. `/admin/users/{EMP0001}` → **Audit
   history** shows **MFA code requested**, **MFA code rejected**, **Signed in**.
2. **Password reset.** Sign out. `/login` → **Forgot password?** (`/forgot-password`) → **Email** of EMP0002 → **Send
   instructions**. *Expected:* "If that account exists, we sent instructions to its email address." (also for an
   unknown address). The pickup folder has "Reset your CPC Accommodation password" with a link to
   `{Notifications:WebBaseUrl}/reset-password?token=…`. Open it: **Set new password** screen with **New password**,
   **Confirm password** → **Set the new password**. *Expected:* "Your password was changed. Sign in with the new one.";
   any session EMP0002 had open is signed out; opening the same link again shows "This reset link is invalid or has
   expired. Request a new one." Sign in with the new password (then set it back through `/admin/users/{EMP0002}` →
   **Set new password** if required).
3. **Lockout.** `/login` as EMP3001 with a wrong password five times. *Expected:* the fifth wrong password still answers "Incorrect user or password."; the sixth attempt (and any within 15 minutes) answers "Too many
   wrong passwords: the account is locked for a short while. Try again later or ask your administrator to reset the
   password." (15 minutes). As EMP0001 open `/admin/users/{EMP3001}` → card **Set new password [تعيين كلمة مرور
   جديدة]** → type a new password → **Save** → toast "Password changed" → EMP3001 signs in at once. The user's **Audit
   history** lists five **Sign-in failed** entries with the reason.
4. **Throttling.** From one machine submit the sign-in form more than 20 times within a minute (a script against
   `api/auth/login` is acceptable). *Expected:* "Too many attempts from this connection. Wait a minute and try again."
5. **Custom role.** `/admin/roles` (**Roles & permissions [الأدوار والصلاحيات]**) → **New role** → **Name** "Contracts
   officer", **Description**; in the matrix tick **Contracts** View/Edit/Print / export and **Reports** View/Print /
   export (the **All** link ticks a column, the last column a whole row); leave **View sensitive data** off → **Create**.
   *Expected:* toast "Role saved"; the role card shows "n Permissions" and "0 Users". System roles keep their name
   ("System roles keep their name; their permissions can be adjusted."); **Administrator** opens read-only with "This
   role grants every permission and cannot be edited." **Delete** appears only for non-system roles with no users.
6. **Multiple roles.** `/admin/users/{EMP2001}` → **Roles** card: tick **Contracts officer** in addition to
   **Inventory Clerk** → **Save** → toast "Roles updated"; **Audit history**: **Roles changed**. Sign in as EMP2001.
   *Expected:* the sidebar now also shows **Contracts** and `/contracts` opens with **New contract** available; the
   avatar menu lists both roles. Remove the extra role afterwards.
7. **Suspension and expiry.** Create a temporary user T1 (section 1.4) with role Technician. As EMP0001 open its page →
   **Deactivate user [إلغاء تنشيط المستخدم]** → confirm "Deactivate this user? They can no longer sign in and their
   sessions end." *Expected:* toast "User deactivated"; T1's open browser session is signed out on its next action;
   `/login` as T1 → "This account is suspended. Contact your administrator." **Activate user** restores it. Then set
   **Valid until** to yesterday → **Save** → `/login` as T1 → "This account has expired. Contact your administrator.";
   on the mobile app an expired account is signed out when its token refreshes.
8. **Identity data by role.** Sign in as EMP2001 (no **View sensitive data**): `/workers`. *Expected:* the **National
   ID / Iqama** column is masked and the filter bar shows "Masked: you do not hold Workers.ViewSensitive"; the
   **Documents** button is absent (and the pencil: the Inventory Clerk holds no Workers.Edit, so the masked value in **Edit worker** is only seen by an editor without View sensitive data); the **Worker roster**
   report (`/reports`) is masked too. As EMP3001: full national IDs, the **Documents [المستندات]** icon opens the
   dialog with **Upload a document** (PDF or image, 10 MB), **Download** and **Delete**; a document uploaded here is
   served through the API only (its URL is not under `/files`).
9. **Audit of logins, data changes and movements.** `/admin/audit` (**Audit log [سجل التدقيق العام]**). Filters
   **Who**, **What** (Signed in, Sign-in failed, MFA code requested, MFA code rejected, Signed out, Created, Changed,
   Deleted, Roles changed, Building access changed), **Record type**, **From/To**; columns When / Who / What / Details
   / IP. *Expected:* the sign-ins and failures from steps 1–4 with IP; the role and user changes from 5–7 with
   **Before/After** values and password hashes shown as `***`; the movements of T05/T07 as **Changed** entries on
   **Bed** and **Created** entries on Movement rows; a scoped administrator sees only entries about users in their
   buildings.
10. **Sign-out.** Avatar → **Sign out**. *Expected:* `/login` again; the back button does not reopen a page; the
    user's **Audit history** shows **Signed out**.

| Checkpoint | Pass / Fail | Notes |
|---|---|---|
| 1 MFA with the e-mailed code | | |
| 2 password reset by link, one-time, sessions closed | | |
| 3 lockout after 5 wrong passwords, unlock by reset | | |
| 4 per-address throttling | | |
| 5 custom role and permission matrix | | |
| 6 multiple roles, union of permissions | | |
| 7 suspension and expiry block sign-in | | |
| 8 national ID and documents restricted by role | | |
| 9 audit log complete | | |
| 10 sign-out audited | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T17 — Setup lists (reference data managed by the office)

**Purpose.** The dropdowns for nationality, worker category, room type, maintenance category, manufacturer and model
are lists the office maintains under **Setup [الإعداد]**; a new item is usable at once everywhere (office, public QR
form, mobile, import); built-in items and items in use cannot be deleted; the import rejects unknown values with the
screen to fix them under.

**Role / user.** Camp Manager EMP3001 (Setup View/Edit); Administrator EMP0001 for the delete steps.

**Steps.**

1. As EMP3001 open **Setup** → the four cards (Workers, Accommodation, Maintenance, Asset setup) → **Maintenance request
   categories**. *Expected:* the seven built-in categories with a **Built-in** badge and an **In use** count; the code
   column reads `Electrical`, `Plumbing`, `HVAC` … and the name of `HVAC` is "Air conditioning".
2. **New item** → Code `PestControl`, Name "Pest control", Arabic name "مكافحة الحشرات", Sort order 75 → **Save**.
   *Expected:* "Item saved"; the row sits between Civil works and Cleaning. Typing a code with a space ("Pest control")
   is refused: "Code must be one word of letters, digits, '-' or '_' starting with a letter".
3. **Maintenance** → **New request**: the Category dropdown lists "Pest control". Open a room's public form (T09) in
   another tab: the category select lists it too. On the mobile app, **New request** lists it after the next refresh.
4. Create a request with the new category (office or QR form). Back in Setup the row's **In use** reads 1. As EMP0001 the
   bin icon is disabled / refused: "1 row(s) use PestControl; retire it instead". Untick **Active** → **Save** → the
   category leaves the New request dropdown; the request created in step 4 still shows "Pest control".
5. **Room types** → open **Isolation** → the code field is locked; rename the Arabic name → **Save** → in the Arabic UI
   the bed map and the room editor show the new name. The bin icon on a built-in type is refused: "Built-in item cannot
   be deleted".
6. **Nationalities** → **New item** Code and Name "Comorian" → **Save**. **Workers** → **New worker**: the Nationality
   dropdown lists it. **Import workers** with a file whose Nationality column says "Martian": the row error reads
   "Unknown nationality: 'Martian'. Add it under Setup › Nationalities first." A row saying "هندي" (the Arabic name of
   Indian) passes and stores `Indian`.
7. **Asset manufacturers** → **New item** "Daikin"; **Asset models** → **New item** Code `FTX-25`, Manufacturer Daikin →
   **Save**. **Assets** → **New asset**: pick Manufacturer Daikin → the Model dropdown shows only FTX-25; switch the
   manufacturer to Gree → the model is cleared. Deleting Daikin while FTX-25 exists is refused: "Delete or move the
   models of Daikin first."
8. **Employers** (Workers setup) lists the employers with contact person, contracted beds and active workers; the
   document icon opens **Contracts** filtered on that employer; **New employer** opens the same editor as on the
   Contracts page.
9. Sign in as EMP1001 (Technician): no **Setup** entry in the sidebar; `/setup` by URL shows "You do not have
   permission"; his New request dropdown still lists the active categories.
10. **Audit log** (EMP0001): Created / Changed entries with record type **Setup list item** for steps 2, 4 and 5.

**Result table.**

| Step | Expected | Actual | Pass / Fail |
|---|---|---|---|
| 1 built-in lists seeded with counts | | | |
| 2 new category, code rules | | | |
| 3 visible in office, QR form, mobile | | | |
| 4 in use → retire, not delete; rows keep it | | | |
| 5 built-in: rename / translate, no delete | | | |
| 6 nationality used by editor and import | | | |
| 7 models belong to a manufacturer | | | |
| 8 employers screen | | | |
| 9 permission | | | |
| 10 audit | | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

### T18 — Editable texts (Setup › Localization)

**Purpose.** Every label, button, message, validation text and notification wording of the office and field apps is
stored in SQL Server with an English and an Arabic value under one key; authorised users edit them under Setup
without a redeploy; the UI follows the chosen language (RTL for Arabic) and an empty Arabic value falls back to
English.

**Role / user.** Camp Manager EMP3001 (Setup View/Edit); Technician EMP1001 for the permission check; a second
browser as EMP2001 for the propagation check.

**Steps.**

1. As EMP3001 open **Setup** → **System setup** → **Localization**. *Expected:* a paged table (Key, English, Arabic),
   the search box and the **Missing Arabic** / **Edited** switches; the footer counts more than a thousand texts.
2. Search `ItemSaved` → the row reads "Item saved" / "تم حفظ العنصر". Open the pencil: the key is locked, both texts
   are editable. Change the English to "Saved" and the Arabic to "تم الحفظ" → **Save** → "Text saved"; the row shows
   the **Edited** badge.
3. **Setup** → **Room types** → open a type → **Save** without changes. *Expected:* the toast reads "Saved". Switch to
   Arabic (**العربية**) and repeat: the toast reads "تم الحفظ" and the layout is right-to-left.
4. In the second browser (EMP2001, English) save any room type at most a minute later: the toast reads "Saved" too
   (the texts are shared by every user and server).
5. Search `DeleteItemConfirm` → the English holds `{0}` and `{1}`. Edit and remove `{1}` → **Save** is refused: "Keep
   the placeholder {1}; the application fills it in." Cancel.
6. Field app (Windows build or device): sign in, open any screen that shows the edited text (for example the toast
   after a count); within two minutes it reads the office's wording. *Not exercised on a device in the dry run.*
7. Search `ItemSaved` again → open → **Reset to shipped text** → confirm. *Expected:* "Item saved" / "تم حفظ العنصر"
   are back and the **Edited** badge is gone.
8. Edit any text and clear its Arabic → **Save**; in the Arabic UI that label shows the English text (fallback).
   Reset it afterwards.
9. Sign in as EMP1001: no **Setup** entry; `/setup/localization` by URL shows "Access denied"; his screens still show
   the edited wording (reading the texts needs no permission).
10. **Audit log** (EMP0001): Changed entries with record type **Localization text** for steps 2, 7 and 8.

**Result table.**

| Step | Expected | Actual | Pass / Fail |
|---|---|---|---|
| 1 list, search, filters | | | |
| 2 edit both languages | | | |
| 3 office app shows it at once, RTL in Arabic | | | |
| 4 other users / servers within a minute | | | |
| 5 placeholders kept | | | |
| 6 field app picks it up | | | |
| 7 reset to shipped text | | | |
| 8 Arabic falls back to English | | | |
| 9 permission | | | |
| 10 audit | | | |

Pass / Fail: ________  Tester: ____________________  Date: ____________

---

## 3. Bilingual (Arabic / RTL) and Hijri checklist

Run once, after the T-cases, with two testers: one reading Arabic. Switch the web app with the **English | العربية**
buttons in the app bar (the page reloads with `dir="rtl"` and the RTL Bootstrap build); switch Hijri with the moon
icon **Show Hijri dates [عرض التواريخ الهجرية]** next to it (a second line with the Umm al-Qura date appears under
every date). On the mobile app: **More [المزيد]** → **Language [اللغة]**, **Appearance [المظهر]** (System / Light /
Dark) and the switch **Show Hijri dates** (hint shows today's Hijri date).

| # | Screen (route) | Check in Arabic | Pass / Fail | Notes |
|---|---|---|---|---|
| B1 | `/login`, `/forgot-password`, `/reset-password` | Labels, validation messages and error texts in Arabic; fields right-aligned; the identifier and password inputs stay left-to-right | | |
| B2 | Shell (app bar, sidebar) | Sidebar on the right, chevrons mirrored, avatar menu items, notification bell dropdown | | |
| B3 | `/` Dashboard | 12 indicator titles, numbers in the culture's digits, per-building table, selectors (All sites / All buildings / All employers) | | |
| B4 | `/inventory`, `/inventory/{id}` | Five state names and legend colours; bed codes and `B1 / 105 / A` locations stay LTR; floor filter | | |
| B5 | `/inventory/{id}/qr-labels` and `/report/{token}` | Label text and the public form fully Arabic; the form on a phone in RTL | | |
| B6 | `/maintenance`, `/maintenance/{id}`, `/maintenance/new` | Status, priority, category names; timeline; Hijri line under Reported/Due | | |
| B7 | `/maintenance/preventive`, plans, visit detail | Frequencies, checklist, Start/Complete/Skip | | |
| B8 | `/workers` and dialogs (editor, history, documents) | Column headers; masked ID note; categories and shifts; dates with Hijri | | |
| B9 | `/movements` and its three dialogs | Types, statuses, handover/inspection labels, over-contract warning text, self-approval hint | | |
| B10 | `/contracts` | KPIs, "n days left", Housed workers dialog, dates with Hijri | | |
| B11 | `/access-control`, `/access-control/groups` | Command types, triggers, statuses, "Mark as done" text | | |
| B12 | `/reports` | Report names and parameter labels; download a PDF while in Arabic: report titles and column headers stay English in this version; Arabic data (worker names, notes) is shaped and ordered correctly (not reversed or disconnected letters); XLSX/CSV carry Arabic unchanged | | |
| B18 | `/setup/localization` | Screen titles, filters, editor labels; an Arabic text edited there shows in the Arabic UI at once (T18) | | |
| B17 | `/setup` and its lists | Section and list titles, hints, code / name / Arabic name headers, editor labels; Arabic names of built-in items shown in every dropdown and badge (categories, room types, worker categories) | | |
| B13 | `/admin/users`, `/admin/roles`, `/admin/audit`, `/admin/settings`, `/admin/migration` | Permission matrix action names; audit action names; settings hints; migration dataset names and row messages | | |
| B14 | `/notifications`, `/profile` | Titles and bodies readable (they are generated by the API in English); "Mark all as read" | | |
| B15 | Mobile: Home, Inventory, Room count, Maintenance, Scan, More | Bottom tabs mirrored; bottom sheets; offline banner text; Hijri under dates in request detail | | |
| B16 | Dark theme (web moon/sun icon; mobile Appearance) | Legibility of state colours and badges in dark mode, both languages | | |

Also confirm: switching language keeps you signed in and returns to the same page; the culture choice survives a new
browser tab; Hijri off removes the secondary line everywhere.

---

## 4. Sign-off

### 4.1 Results per test case

| Test | Title | Result (Pass / Fail / Blocked) | Defects | Tester | Date |
|---|---|---|---|---|---|
| T01 | Duplicate-ID import | | | | |
| T02 | Contract limits (warn / block) | | | | |
| T03 | Contract expiry alert and affected workers | | | | |
| T04 | Reservation with automatic expiry | | | | |
| T05 | Transfer example 01/105/A → 03/210/C | | | | |
| T06 | Data integrity under concurrency | | | | |
| T07 | Configurable approvals, no self-approval | | | | |
| T08 | Bulk check-ins and transfers | | | | |
| T09 | QR maintenance, public form | | | | |
| T10 | Bed under maintenance, operational capacity | | | | |
| T11 | Preventive scheduling | | | | |
| T12 | Building-level authorization | | | | |
| T13 | Dashboard reconciliation | | | | |
| T14 | Mobile inventory and discrepancies | | | | |
| T15 | Access control | | | | |
| T16 | Administration and security | | | | |
| T17 | Setup lists | | | | |
| T18 | Editable texts (Localization) | | | | |
| B | Bilingual / RTL / Hijri checklist | | | | |

### 4.2 Trial migration reconciliation

| Building | Beds (source) | Beds (system) | Occupied (source) | Occupied (system) | Open requests (source) | Open requests (system) | Difference explained? |
|---|---|---|---|---|---|---|---|
| | | | | | | | |

Attach the per-building **Reconciliation by group** tables from `/admin/migration` and the `occupancy`, `workers`,
`contracts` and `maintenance` report exports used for the comparison.

### 4.3 Acceptance

Environment: ☐ staging servers  ☐ developer machine (profiles ______ ) Build / commit: ______________________

Open defects at sign-off (IDs, severities): ____________________________________________________________

Acceptance decision: ☐ Accepted  ☐ Accepted with the listed defects to be fixed before go-live  ☐ Not accepted

| Role | Name | Signature | Date |
|---|---|---|---|
| CPC Accommodation / camp management | | | |
| CPC IT | | | |
| Office users' representative | | | |
| Camp field staff representative | | | |
| Project manager (implementation) | | | |

---

## 5. Defect log

Severity: **S1** blocks the test or loses data; **S2** wrong result, workaround exists; **S3** cosmetic, text or
translation. Status: New → Confirmed → Fixed → Retested (Pass/Fail) → Closed.

| ID | T-case / step | Severity | Description (what was done, what happened, what was expected) | Screenshot ref. | Reported by / date | Status |
|---|---|---|---|---|---|---|
| D-001 | T04 step 1 | S2 | New movement → Reservation: the **Reserved until** typed into the field was discarded and every reservation fell back to the configured expiry (48 h). Cause: the `datetime-local` input was bound with `@bind:format="yyyy-MM-ddTHH:mm"`, but Blazor's JavaScript sends the value with seconds (`…T14:55:00`), which that format rejects. | — | Dry run, 8 Dec 2026 | Fixed (`src/Accommodation.Web/Components/Pages/Movements/MovementDialog.razor`: format removed); retested, the detail shows the typed time |
| D-002 | T12 step 4 | S2 | Opening `/admin/users`, `/movements` or `/workers` by URL without the permission redirected to `/access-denied?ReturnUrl=…`, a route without a page: "Page not found" instead of **Access denied**. | — | Dry run, 8 Dec 2026 | Fixed (`src/Accommodation.Web/Components/Pages/AccessDeniedPage.razor` added) |
| D-003 | T16 step 2 | S3 | The reset page showed "This reset link is invalid or has expired" when the API had refused the new password for policy reasons (no digit). | — | Dry run, 8 Dec 2026 | Fixed (`src/Accommodation.Web/Services/Auth/AccountService.cs`, resource `Reset.PasswordPolicy`); retested |
| D-004 | T03 step 6, T04 step 6 | S3 | The unread badge on `/notifications` read "After" / "بعد" (resource `New` held the audit label). | — | Dry run, 8 Dec 2026 | Fixed (`SharedResource.resx`, `SharedResource.ar.resx`) |
| D-005 | T03 step 6 (identity-expiry notifications) | S3 | The notification link `/workers?search=<employee no.>` opened the unfiltered workers list. | — | Dry run, 8 Dec 2026 | Fixed (`Components/Pages/Workers/Workers.razor` reads the `search` query parameter) |
| D-006 | T15 step 7, T14 step 11, T11 step 10 | S3 | Report parameters showed their raw names `date`, `openOnly`, `includeDisposed`, `reportId` instead of labels. | — | Dry run, 8 Dec 2026 | Fixed (`Param.*` resources, both languages) |
| D-007 | T16 step 5 | S3 | The permission matrix row for access control read "Feature.AccessControl". | — | Dry run, 8 Dec 2026 | Fixed (resource `Feature.AccessControl`, both languages) |
| D-008 | T15 step 6 | S3 | The cancel-command confirmation had two buttons both labelled "Cancel". | — | Dry run, 8 Dec 2026 | Fixed (`Components/Pages/AccessControl/AccessCommands.razor`, resource `CancelCommand` = "Cancel the command") |
| D-009 | B1 (`/reset-password`) | S3 | The two password inputs of the reset page were right-to-left in Arabic (the login inputs stay LTR). | — | Dry run, 8 Dec 2026 | Fixed (`Components/Pages/Account/ResetPassword.razor`: `ltr` class) |
| D-010 | T04 step 1 | S3 | The **Room** list of the bed picker counts Reserved beds as available ("104 · 2/4 Available" while one of the two is Reserved); a bed reserved for another worker cannot be chosen, so the count is only misleading. | — | Dry run, 8 Dec 2026 | Fixed 8 Dec 2026 – `BedSelector.razor` counts Available beds only and shows the reserved ones separately ("2/4 Available · 1 Reserved") |
| D-011 | T15 steps 5–6 | S3 | KPI **Completed today** counts a cancelled command as completed (1 → 2 after step 6). | — | Dry run, 8 Dec 2026 | Fixed 8 Dec 2026 – the summary leaves Cancelled commands out of **Completed today** (`AccessControlEndpoints.cs`; test `A_cancelled_command_is_not_counted_as_completed_today`) |
| D-012 | T08 step 5 | S3 | The batch approval notification reads "1 CheckIn movements await approval" for a single item. | — | Dry run, 8 Dec 2026 | Fixed 8 Dec 2026 – `NotificationService.BulkTitle/BulkBody` agree in number and name the type as the UI does ("1 check-in movement awaits approval"); covered in `NotificationTests` |
| D-013 | T14 step 11 | S3 | The Inventory discrepancies report lists the lines but neither the resolution action, the resolver nor the linked request. | — | Dry run, 8 Dec 2026 | Fixed 8 Dec 2026 – the **Discrepancy lines** section gained Resolution, Resolved by, Resolved at, Request and Resolution note columns (`InventoryDiscrepanciesReportBuilder.cs`; checked in `InventoryResolutionTests`) |
| D-014 | T16 step 9 | S3 | The audit log shows the lock event as the raw name "AccountLocked"; the **What** filter has no "Account locked" and **Record type** offers no Movement, Access command, Contract or Notification entry although such rows exist. | — | Dry run, 8 Dec 2026 | Fixed 8 Dec 2026 – `AuditChanges.Actions/EntityTypes` list every recorded action and entity type, with English and Arabic labels (`Audit.*`, `Entity.*` resources) |
| D-015 | T11 step 10 | S3 | The Preventive maintenance report prints the category as "HVAC" where the UI says "Air conditioning". | — | Dry run, 8 Dec 2026 | Fixed 8 Dec 2026 – `ReportFormatting.Label` prints `MaintenanceCategory.HVAC` as "Air conditioning" in every report (`ReportTests`) |
| D-016 | T02 step 8 | S3 | Under the **Block** policy the bulk dialog still offers the **Exception reason** field although the API refuses regardless. | — | Dry run, 8 Dec 2026 | Fixed 8 Dec 2026 – `BulkMovementDialog.razor` offers the Exception reason field only when the API asks for a reason (Warn policy), not on a Block refusal |
| D-017 | B6, B14 | S3 | Server-generated texts (maintenance timeline such as "Status changed to InProgress", "Bed C set to Under maintenance"; notification titles and bodies) are English in the Arabic UI. | — | Dry run, 8 Dec 2026 | Fixed 8 Dec 2026 – server texts now carry a message code and arguments (`Notification.Code/Args`, `MaintenanceEvent.Code/Args`, migration `AddServerTextCodes`); the office app renders them from `N.*` / `E.*` resources in the user's language (`Helpers/ServerText.cs`) and the stored English text stays the fallback for e-mails and rows created before the fix |
| D-018 | T14 step 7 | S3 | The **Inventory counts** table on `/inventory` renders nine empty placeholder rows under the single count. | — | Dry run, 8 Dec 2026 | Fixed 8 Dec 2026 – `app.css` hides the empty rows QuickGrid pads a short page with |
| D-019 | T04 step 2 | S3 | A Reserved bed tile does not name the worker the bed is held for (`BedDto` carries no reserved-for name); the runbook wording was adjusted meanwhile. | — | Dry run, 8 Dec 2026 | Fixed 8 Dec 2026 – `BedDto.ReservedForName/ReservedForEmployeeNumber` come from the bed's reservation; the bed map tile and the bed picker read "Reserved for {name}" (`MovementTests`) |
| D-020 | T09 step 7 (mobile, Windows) | S2 | **Scan → Scan room code** on the Windows build opens the native camera page, but it shows a camera-off icon and no preview although the machine has an integrated webcam and Windows camera access is allowed, so no label can be scanned; the page renders white instead of black, which makes the **Torch** label and the **Cancel** button invisible (white on white; Cancel still works when its area is tapped). No manual code entry exists as a fallback. Workaround: scan on Android/iOS, or navigate to the room through Inventory / pick the room in **New maintenance request**. | — | Field app session, 8 Dec 2026 | Fixed 8 Dec 2026 – `Scan.razor` shows the field **Room code or link printed under the QR code** with **Find room** where the platform has no camera (Windows, `ScanService.CameraSupported`) and behind **Type the code instead** elsewhere; a typed code and a scanned payload resolve through the same path (API first, cached snapshot when it does not answer); the camera page is black with a bordered **Cancel** button. A Windows camera preview is still not provided (ZXing.Net.MAUI has no Windows camera) |
| D-021 | T14 step 4, T10 step 5 (mobile) | S3 | The strip under the app bar shows "Showing saved data from n min ago" in preference to "Pending: n" / "Syncing: n" whenever the inventory cache flag is set, so the queued count was not visible in the strip while the API was down; the "saved data" strip also stayed after the API was reachable again until the next inventory load, and the Offline / Pending branches are chosen from `Connectivity.NetworkAccess`, so a reachable network with an unreachable API never reads "Offline". | — | Field app session, 8 Dec 2026 | Fixed 8 Dec 2026 – `OfflineBanner.razor` ranks Offline (no network, or `ApiReachability.Unreachable`, which the outermost HTTP handler sets when the API refuses or times out and clears on any answer: "Server not reachable") above Pending/Syncing above the saved-data strip, and the pending count is part of the offline strip; the queue flushes as soon as the API answers again and every 45 s while something is pending |
| D-022 | T10 step 5 (mobile) | S3 | With the network up but the API unreachable, **Maintenance → Requests → Assigned to me** shows the empty state "No requests assigned to you" instead of the offline hint or cached rows (the preventive list falls back to its cache with "Showing saved data from n min ago"). A technician could read it as "no work". | — | Field app session, 8 Dec 2026 | Fixed 8 Dec 2026 – `MaintenanceStore` caches request lists and details in `CachedJson` like the preventive store; the list shows cached rows with "Showing saved data from n min ago" and, with nothing cached, "Could not load data" with **Retry** (never "No requests assigned to you" for a failed call); the offline hint also covers an unreachable API |
| D-023 | T10 step 5, T11 step 9 (mobile) | S3 | After a status change is queued offline the request detail keeps showing the previous status (In progress) with no pending marker until the queue is flushed and the page is reopened; the preventive visit detail updates optimistically, but the cached preventive list row still showed the visit as Scheduled while its completion was queued. | — | Field app session, 8 Dec 2026 | Fixed 8 Dec 2026 – the request detail applies a queued change at once (status, technician, cost) and shows a **Pending sync** chip until the queue has sent it, then reloads from the API; `MaintenanceStore.RememberAsync` / `PreventiveStore.RememberAsync` update the cached list rows; the maintenance list reloads itself when a flush finishes (the server answered the list before it had applied the queued status) |
| D-024 | B15 (mobile) | S3 | In the Arabic UI an English request description that ends in a period renders the period at the start of the line ("…when the kettle is .used") because the text inherits `dir="rtl"`; role names in the More header ("Inventory Clerk", "Technician") and server timeline texts stay English (same class as D-017). | — | Field app session, 8 Dec 2026 | Fixed 8 Dec 2026 – free-text elements carry `dir="auto"` and a code-plus-text line takes the direction of its text (`Helpers/Bidi.cs`); role names map to `Role.*` resources and timeline entries render from their code and arguments (`Helpers/ServerText.cs`, the field-app counterpart of D-017) |
| D-025 | T14 step 9 (office) | S3 | Resolving an inventory line "Bed occupied, expected empty" with **Confirm count: update the bed** registers the found worker in the bed directly: no movement record is written and no access-control **Grant** is queued, so the worker has no check-in under **Movements** and no command under **Access control**. Found while writing the office user guide. | — | User guide, 8 Dec 2026 | Fixed 8 Dec 2026 – `MovementService.RecordFromInventoryAsync`: the confirmation now goes through the movement service inside the resolution's transaction. "Bed occupied, expected empty" checks the found worker in (an executed `MV-` movement with the count as its reason, no approval step, access-control **Grant**); "Bed empty, expected occupied" checks the registered worker out the same way (movement, **Revoke**); a wrong worker in a bed is a check-out of the registered worker followed by a check-in of the one found. A bed reserved for someone else or under maintenance, or an employer with no contracted bed left under the Block policy, is refused with the usual movement conflict instead of being overwritten. `InventoryResolutionTests` asserts the movement and the command for both line kinds |

Known items to log at the start of UAT (found while writing this runbook from the code):

| ID | T-case / step | Severity | Description | Status |
|---|---|---|---|---|
| D-000a | T05 step 5, T04 step 6, T07 step 4 | S3 | Links to `/movements/{id}` (from the access-command list and from movement notifications) opened "Page not found" | Fixed before UAT (8 Dec 2026): the route opens the Movements page with the movement's detail dialog |
| D-000b | T03 note | S3 | The dashboard tile "Contracts nearing expiry" and the Contracts page switch "Expiring only" used a fixed 60-day window regardless of the **Contract expiry warning (days)** setting | Fixed before UAT (8 Dec 2026): both follow the setting; the tile shows "Within N days" |
| D-000c | T15 step 7 | S3 | The reports "Daily access grants and revokes" and "Asset register" had no Arabic name in the Reports list | Fixed before UAT (8 Dec 2026): names and hints added in both languages |

---

## 6. Dry run, 8 December 2026

Executed end to end on one developer machine from the built binaries of commit `7fbc148` plus the fixes listed under
D-001 to D-009 (API on `https://localhost:7281`, web on `https://localhost:7381`, scratch database `CpcAccommodation_Uat`,
`Seed:DemoData` on, `Auth:MfaAcceptAnyCode` off so every MFA code and reset link was read from the `.eml` pickup folder,
`AccessControl:UseStub` on). The first administrator EMP0001 was seeded with a generated password; EMP0002, EMP3001,
EMP2001, EMP1001 and EMP1002 were created through **Users → New user** (section 1.4), the test users of T12 step 8 and
T16 step 7 likewise. Buildings `01` and `03` were created in **Estate setup** as T05 asks. Passwords were generated
for the run and are not recorded. Setting changes between steps of one T-case were made through the Settings page
except where noted. The API test suite was run after the dry run on `CpcAccommodation_Tests_Uat`, with the same day's row-locking and import-numbering changes (technical design 11.1) present in the tree: 150 passed, 0 failed, 2 min 42 s.

### 6.1 Results per T-case

| Test | Result | Notes |
|---|---|---|
| T01 | Pass | Steps 3–9 as expected once step 4 was corrected (a file that still contains row (c) reports the in-file duplicate first). `/workers` 49 → 50; audit shows the Created and the Changed (Phone) entries. |
| T02 | Pass | Warn: yellow alert, exception reason required, MV-2026-0052 waited for approval; self-approval refused; approved by EMP0002 after the bed was free again (see T06); Block refuses with the red alert, also in the bulk dialog; Warn in the bulk dialog asked for the reason and queued the batch. Policy flips between steps 7 and 8 were made through `PUT api/settings` instead of the Settings page. |
| T03 | Pass | KPI and badge for DLT (45 days left), filter, Housed workers dialog (14 = 14/24), dashboard tile 1, notification and its `.eml` copy, XLSX report with the window of 60 days. The "Change the setting to 10" note was not exercised. |
| T04 | Pass after D-001 | Reservation, bed map (tile shows the state only, D-019), check-in elsewhere released the hold, second reservation refused, expiry by the sweep (Expired, "Reservation expired", notification + e-mail), manual cancellation, default expiry of 1 h. **Reserved until** was discarded until D-001 was fixed. |
| T05 | Pass | Check-in 01/105/A, transfer to 03/210/C executed (approvals off), both bed maps, history dialog and `GET api/workers/{id}/movements`, Grant ACC-01 / Revoke ACC-01 + Grant ACC-03 with triggers, groups auto-created, Movements PDF. |
| T06 | Pass | Steps 1–2 exercised with two simultaneous API requests from EMP0001 and EMP3001 to the same bed (one Executed, one 409 "Bed is occupied") rather than two browser windows; step 3 (type list), step 4 (bulk over-selection), step 5 (stale approval: 409 "Bed is not available … UnderMaintenance" and 409 "Bed is occupied", nothing half-applied), step 6 (Bed audit rows only for executed changes). |
| T07 | Pass | Transfer waited, pending count, requester's Approve disabled with the hint, both administrators notified and the requester not, reject with note, approve by the second user with the full trail (MV-2026-0052), requester cancel, deactivation of a housed worker recorded as a Move-out awaiting approval (as administrator, see correction), audit. |
| T08 | Pass | Planned assignment in list order, over-selection blocked, 3 check-ins executed with the badge and three Grants, all-or-nothing batch with one over-contract worker (3 waited together, "3 CheckIn movements await approval"), bulk transfer of 2 with Revoke/Grant, Movements XLSX. |
| T09 | Pass; step 7 by typed code on Windows (the camera scan needs a device, D-020) | Labels page (print CSS hides bar, sidebar and links), public form, receipt MR-2026-0011 with photo, office view, validation, rate limit (the 11th report within a minute answers 429), unknown token. Step 7 on the Windows field app (second session, commit `f038cdb`, API `https://localhost:7291`, database `CpcAccommodation_UatMobile`): **Scan → Scan room code** opens the camera page, but it shows no preview (camera-off icon) although the machine has a webcam, so nothing could be scanned and the "Scanned room" card was not reached — D-020. Android/iOS devices were not available. |
| T10 | Pass | Bed Under maintenance; tiles and dashboard moved by one (capacity 34 → 33); assignment with notification; completion by the technician with cost, note and photo restored everything; cancellation and the public-form flag release the bed; occupancy PDF matches the dashboard. Mobile part of step 5 (second session, Windows field app as EMP1001): **In progress** saved online ("Status updated", timeline entry); with the request detail open the API was stopped, **Completed** with **Repair cost** 150 and a **Note** gave "Status change saved offline", More → **Pending sync** listed "Status change · MR-2026-0011: Completed", **Sync now** after the API restart flushed it once: the request is Completed with the cost, bed 103/C is Available again and `/maintenance` holds one MR-2026-0011. Photos not exercised (no device camera on Windows). D-021, D-022, D-023 logged. |
| T11 | Pass | First visit created on the start date (already Overdue because visits fall due at 08:00 UTC), start/complete with checklist, next visit one month later, skip, raised request linked once, overdue flag + notification (on a fresh plan, see correction), deactivation, XLSX report. Step 9 (second session, Windows field app as EMP1001): **Maintenance → Preventive** lists the visit, the detail shows the checklist and **Start / Complete**; **Start** online gave "Visit started" and the **Started** time; with the API stopped, three ticks (3/3), **Notes** and **Complete** gave "Saved offline. It will be sent when you are back online." and the row "Complete preventive visit · AC filter cleaning (UAT mobile) · B1" under **Pending sync**; **Sync now** after the restart flushed it once: the visit is Completed and the next visit is Scheduled one month later (8 Jan 2027). The cached preventive list still showed the visit as Scheduled while it was queued (D-023). |
| T12 | Pass after D-002 | Scope assigned and audited, sidebar and lists limited to B1, 403 "Building outside your scope" on the B2 URLs, B2 request "not found", B1 request updatable, reports limited to B1, EMP2001 sees B1+B2, scoped administrator: all-buildings switch disabled, B2 grant refused by the API (403). Missing-permission URLs showed "Page not found" until D-002 was fixed. Mobile part of step 7 (second session, Windows field app as EMP1002): **Inventory** lists B1 only; **More** shows "My buildings: B1". |
| T13 | Pass | Building figures equal the bed map (40 = 4+26+3+4+3 at the time; capacity 33; 78.8 %), estate figures (82 beds, 22 rooms, contracted 77, gap 27 = contracts KPI, expiring 1, check-outs 4 = report, open/overdue 19/4 = list), employer filter (GLF 13 = 13/13), occupancy XLSX/PDF per building and floor. Step 4 (site selector) not exercised: one site. Step 8 is for the trial migration. |
| T14 | Pass (step 6 not testable today) | Steps 1–5 on the Windows field app (second session, EMP2001, B1 / 202): bed map colour-coded with the legend of five states plus **Counted**, "0 of 4 beds counted", **Capacity: 4**; bed C (expected Occupied) observed **Available** with **Bed empty, expected occupied** and a note, bed A (expected Available) observed **Occupied** with **Bed occupied, expected empty** and **Employee number found in bed** W10012, **All as expected** → "4 of 4 beds counted"; the API was stopped instead of flight mode (see correction): **Submit room** gave "Room count submitted", the queue showed "Syncing: 1", **Pending sync** listed "Inventory report · B1 / 202: 4 beds · Created just now · Attempts: 1 · Offline"; after the API restart **Sync now** emptied the list ("Everything is synced") and `GET api/inventory/reports` holds one count (4 beds, 2 discrepancies, the note, W10012 on line A); a replay of the same `POST` with the app's stored `Idempotency-Key` answered 201 with `Idempotent-Replayed: true` and the same id, a second **Sync now** sent nothing. Step 6 (snapshot older than 24 h) not testable without moving the device clock. In the first session the count of B2/302 was submitted with `POST api/inventory/reports` instead. Steps 7–11 on the web pass: list row, detail, partial resolution ("1 line(s) resolved", "2 · 1 open"), full resolution with a raised request (bed 302/C released), report (D-013 for the missing resolution columns). |
| T15 | Pass | Command log and groups (new group saved), grant/revoke/grant on check-in/transfer/check-out, Mark as done and Cancel (D-008, D-011), daily PDF, 13 "Contract expired" revokes after Run now (row visible under Include inactive), reconciliation ran in Vendor API mode (stub) with the "Last reconciliation" hint, stub confirmed every command. Retries/back-off not exercised: the stub never fails. |
| T16 | Pass after D-003 | MFA with the mailed code (wrong code rejected), reset by link (single-use), lockout after five wrong passwords and unlock by **Set new password**, throttling (21st attempt 429), custom role and matrix, two roles on EMP2001, suspension and expiry (423/403 from the API, mapped to the two messages), masked IDs for EMP2001 and the masked roster, audit log with IP, Before/After and `***`, sign-out audited. Step 7's "signed out on its next action" and the mobile token refresh not exercised. |
| B1–B14, B16 | Pass | Arabic labels match the brackets of this runbook on every screen listed; RTL build, mirrored sidebar, Arabic digits, Hijri line on and off, dark theme, language switch keeps the session and the page. Report titles stay English (B12 corrected); server texts in notifications and timelines are English (D-017). |
| B15 (mobile) | Pass | Second session, Windows field app in a phone-sized window: **More → Language → العربية** reloads in RTL on Home (not on the page the switch was made from); bottom tabs mirrored (الرئيسية at the right, المزيد at the left), back arrows mirrored; Home KPIs, Inventory, floor and room lists, the room count page ("تم جرد 0 من 4 سريرًا", "السعة: 4", legend متاح / مشغول / محجوز / تحت الصيانة / خارج الخدمة / تم الجرد, **الكل مطابق** / **إرسال الغرفة**) and the bed bottom sheet (المتوقع / الفعلي / الفرق / ملاحظة / حفظ) are Arabic with bed codes and employee numbers LTR; Maintenance list and detail chips (مسند، عالية، يؤثر على توفر السرير) Arabic; Hijri line under تاريخ البلاغ and الاستحقاق once **عرض التاريخ الهجري** is on; Scan and More Arabic. Stay English: building names and request descriptions (data), role names ("Inventory Clerk") and server timeline texts (D-017); an English description that ends in a period shows the period at its start (D-024). The flight-mode strip "غير متصل" was not seen (the API was stopped, not the network); the strip shown was "عرض البيانات المحفوظة". Switched back to English afterwards. |

### 6.2 Corrections made to this runbook

* T01 step 4: remove row (c) as well before adding row (d), otherwise the duplicate is reported as an in-file one; step 6 puts (c) back; step 7 reads the new Phone in **Edit worker** (the list has no Phone column).
* T02 step 3: the over-contract alert sits under **Target bed**, not under the type; step 8: the Exception reason field is still shown under Block.
* T04 step 2: the Reserved tile shows the state only (the worker is on the movement).
* T07 step 8: the Deactivate icon needs Workers.Delete, so the step is done as an administrator.
* T09 step 4: the timeline entry reads "Reported through the room QR code"; a technician's list has **Assigned to me** on by default.
* T11 step 2: visits fall due at 08:00 UTC, so a plan created later in the day already shows Overdue; step 4: the visits link is the count link; step 7: the overdue check uses a fresh plan because the next due of a plan with history follows the last closed visit.
* T12 step 8: the Roles card is only shown to a user with Roles View.
* T13 step 4: the site selector is hidden with one site.
* T15 step 8: the expired contract is listed under **Include inactive**; step 9: reconciliation (and its hint) only exists in Vendor API mode; step 10: the "no base URL" hint cannot appear with the stub on.
* T16 step 3: the lockout message appears from the sixth attempt; step 8: the Inventory Clerk has no pencil, the masked Edit worker value needs an editor without View sensitive data.
* Section 3, B12: report titles and headers are English, Arabic data is shaped; B14: notification texts are English.
* Section 5: D-001 to D-019 logged; D-001 to D-009 fixed in the web app during the dry run.
* Second session (field app, same day): T09 step 7 types the room code on the Windows build (no camera; the camera scan is an Android/iOS step, D-020); T10 step 5: open the request while online before going offline, the detail shows the old status until the queued change is sent; T11 step 9: **Skip** replaces **Start** once the visit is in progress; T14 step 4: after **Submit room** the floor list reads "Counted: 0 / 4" again and the queued count lives under **Pending sync**, the strip reads "Pending: 1" / "Syncing: 1" (or "Showing saved data from n min ago" when only the API is down); T14 step 5: the entry text and the replay check (`Idempotent-Replayed: true`) spelled out.
* Section 5: D-020 to D-024 logged from the field app session and fixed in `src/Accommodation.Mobile` the same day, each checked by hand on the Windows build (typed room code, "Server not reachable" strip with the pending count, cached request list with **Retry**, a request completed offline that synced on its own once the API answered, Arabic role name and timeline); D-025 logged while writing the office user guide and fixed the same day in the API, with the movement and the access command asserted by `InventoryResolutionTests`.

### 6.3 Not exercised in the dry run

* Mobile steps were run in a second session the same day on the Windows build of the field app (commit `f038cdb`, API `https://localhost:7291`, web `https://localhost:7391`, scratch database `CpcAccommodation_UatMobile`, `Auth:MfaAcceptAnyCode` on, dispatchers off; the four field/office users were the seeded EMP3001, EMP2001, EMP1001 and EMP1002 with passwords set for the session through `PUT api/admin/users/{id}/password`): T10 step 5, T11 step 9, T12 step 7, T14 steps 1–5 and B15 pass (see 6.1). Still not exercised: T09 step 7's camera scan (needs a device with a camera; the typed-code fallback was exercised on Windows, D-020), T14 step 6 (snapshot older than 24 h; the device clock was not moved), the true flight-mode strip "Offline · Changes will sync when back online" (the API process was stopped instead of cutting the network, so the app saw a refused connection, not "no internet"), photos from the device camera, and Android/iOS builds.
* A real SMTP relay (every mail went to the pickup folder) and the access-control vendor platform (the stub answered instead; retries and back-off therefore untested).
* T06 steps 1–2 with two browser windows (replaced by two simultaneous API requests), T13 step 4 (one site), T13 step 8 and section 4.2 (trial migration), T16 step 7's live-session sign-out, and the "set the window to 10" note of T03.
* T02 steps 10–13 (contracts by a number of rooms and by specific rooms): added after the dry run on 8 December 2026 together with the feature; covered by `ContractRoomTests` in the API suite, not yet walked through the office app.
* T18 (editable texts) and B18: added on 9 December 2026 with Setup › Localization; the API rules are covered by `LocalizationTests`, the office screen was checked by hand on the test instance, the field app's pick-up of an edited text (step 6) was not run on a device.
* T17 (Setup lists) and B17: added on 8 December 2026 with the Setup section; the API rules are covered by `SetupTests`, the screens were checked by hand on the test instance, the mobile dropdown (step 3) was not run on a device.
