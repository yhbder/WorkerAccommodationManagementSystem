# Office app user guide — Workers' Accommodation Management System

CPC Holding. Version 1.0, 8 December 2026.

This guide is for the people who use the **office web app** every day: camp managers, inventory clerks, technicians
working at a desk and administrators. It is organised by role and by task. Each task says when to do it, where to find
it (menu path and route), the steps, what the system does afterwards and the mistakes people make most often, with
the exact message the app shows.

Screen names are given in English with the Arabic name in square brackets the first time a screen appears, as the
app shows them when you switch language. Every screenshot was taken from the real application with the demo estate
(site `MAIN`, buildings `B1` Al Noor Building and `B2` Al Salam Building, employers `ALR`, `DLT`, `GLF`); on your
site the codes and names are your own. Companion documents: [uat-runbook.md](uat-runbook.md) (the acceptance tests
T01–T16 that prove each workflow), [technical-design.md](technical-design.md) (sections 4 screens, 5 roles,
6 approvals) and, for the field app, the mobile guide.

Never write a password into an e-mail, a ticket, a screenshot or this guide. Refer to accounts by employee number.

---

## Contents

1. [Signing in, language, Hijri dates and notifications](#1-signing-in-language-hijri-dates-and-notifications)
   - 1.1 Sign in · 1.2 Forgotten password · 1.3 Language and theme · 1.4 Hijri dates · 1.5 Notifications and e-mail copies · 1.6 What you see depends on your role · 1.7 Sign out
2. [Camp Manager](#2-camp-manager)
   - 2.1 Read the dashboard · 2.2 Buildings and the bed map · 2.3 Check a worker in (single movement) · 2.4 Transfer, check out, move out, reserve · 2.5 Approve or reject a movement · 2.6 Bulk check-in and transfer · 2.7 Contracts and the over-contract policy · 2.8 Maintenance requests and assignment · 2.9 Preventive plans and visits · 2.10 Inventory counts and discrepancy resolution · 2.11 Access-control commands · 2.12 Reports and schedules · 2.13 Notifications you will receive · 2.14 Setup lists · 2.15 Editing the apps' texts (Localization) · 2.16 Inquiries
3. [Inventory Clerk](#3-inventory-clerk)
   - 3.1 Find a worker · 3.2 Identity (ID / Iqama) expiry · 3.3 Worker documents · 3.4 Reports
4. [Technician on the web](#4-technician-on-the-web)
   - 4.1 My requests · 4.2 Change the status of a request · 4.3 Add photos · 4.4 Preventive visits
5. [Administrator](#5-administrator)
   - 5.1 Users · 5.2 Roles and permissions · 5.3 Building scope · 5.4 MFA and passwords · 5.5 Settings · 5.6 Audit log · 5.7 Data import · 5.8 QR labels · 5.9 Email account · 5.10 Email log · 5.11 Notification setup
6. [Quick reference: messages](#6-quick-reference-messages)
7. [Revision history](#7-revision-history)

---

## 1. Signing in, language, Hijri dates and notifications

These apply to every role.

### 1.1 Sign in

**When:** at the start of the day, or when the app sends you back to the sign-in screen (the web app signs everyone
out when it is restarted, and after a long idle period).

**Where:** the address IT gave you; the screen is **Sign in [تسجيل الدخول]** (`/login`).

![Sign-in screen](images/guide/office-signin.png)

1. Type your **Email or employee number [البريد الإلكتروني أو الرقم الوظيفي]** (for example `EMP3001`).
2. Type your **Password [كلمة المرور]**. The eye button shows what you typed.
3. Press **Sign in**.
4. Administrators (and anyone whose account has **Requires MFA at sign-in** on) now see **Enter the 6-digit code we
   e-mailed you**. Open the e-mail "Your CPC Accommodation sign-in code", type the six digits and press **Verify
   [تحقق]**. The code is valid for 10 minutes and 5 attempts; **Back to sign in** starts again and sends a new code.

![Second sign-in step for administrators](images/guide/office-signin-mfa.png)

**Afterwards:** the **Dashboard** opens. The audit log records **Signed in** (and, with MFA, **MFA code requested**)
with your IP address.

**Common mistakes**

| What happened | Message |
|---|---|
| Wrong employee number or password | "Incorrect user or password." |
| Six wrong passwords in a row (the account locks for 15 minutes) | "Too many wrong passwords: the account is locked for a short while. Try again later or ask your administrator to reset the password." |
| Many attempts from one computer within a minute | "Too many attempts from this connection. Wait a minute and try again." |
| Wrong or old MFA code | "The code is incorrect or expired." |
| Account switched off by the administrator | "This account is suspended. Contact your administrator." |
| Account past its **Valid until** date | "This account has expired. Contact your administrator." |
| Session ended (idle, or the web app was restarted) | "Your session has ended. Please sign in again." |

### 1.2 Forgotten password

1. On the sign-in screen press **Forgot password? [هل نسيت كلمة المرور؟]** (`/forgot-password`).
2. Type your e-mail address and press **Send instructions**. The app always answers "If that account exists, we sent
   instructions to its email address." (it does not reveal whether the address exists).
3. Open the e-mail "Reset your CPC Accommodation password" and its link. On **Set new password** type the new password
   twice and press **Set the new password [تعيين كلمة المرور الجديدة]**.
4. "Your password was changed. Sign in with the new one." Any other session you had open is signed out.

The link works once. Opened again it shows "This reset link is invalid or has expired. Request a new one." A password
needs at least 8 characters with letters and digits, otherwise: "The password must be at least 8 characters and
contain letters and digits."

### 1.3 Language and theme

The app bar (top right) holds **English | العربية**, the moon/star button **Show Hijri dates**, the moon/sun button
**Light / dark [فاتح / داكن]**, the notification bell and your avatar.

- **English | العربية** switches the language. The page reloads right-to-left in Arabic (sidebar on the right), you
  stay signed in and return to the same page. The choice is remembered in this browser.
- Codes stay left-to-right in Arabic: employee numbers, bed locations such as `B1 / 302 / D`, request numbers.
- Report files (PDF) keep English titles and column headers in this version; Arabic data such as names is printed
  correctly. Notification texts and maintenance history lines are shown in your language.
- **Names in both languages.** Every name the app shows (sites, buildings, floors, employers, workers, assets, access
  groups, roles, users) is stored twice: an English name and an Arabic name. The forms show the two fields side by side,
  **Name (English)** / **Name (Arabic)** (or **Full name (English)** / **Full name (Arabic)** for people); the English
  name is required and the Arabic one optional. Lists, pickers, the dashboard, the field app and the exports show the
  name of the language you are using and fall back to the other when one is empty, so a worker entered with an English
  name only is still listed under the Arabic UI. Searches find a row by either name. The demo data carries both.
- **Pop-up forms look the same everywhere.** Each dialog has an icon and a one-line hint under its title, fields with
  the label above the box, a red `*` on the fields you must fill (the footer repeats "* required"), and English / Arabic
  name pairs side by side; the Arabic box is typed right-to-left. **Esc** closes a dialog, **Enter** in a text field
  saves it, and **Tab** stays inside the dialog until it closes. A save error appears above the buttons.

![Dashboard in Arabic](images/guide/office-arabic-dashboard.png)

### 1.4 Hijri dates

Press the moon/star button **Show Hijri dates [عرض التواريخ الهجرية]**. Every date gains a second line with the Umm
al-Qura date (for example "19 Rajab 1447 AH"). Press it again to remove the second line. The choice is remembered in
this browser. Dates you type are always Gregorian.

![Contract periods with the Hijri line](images/guide/office-hijri-dates.png)

### 1.5 Notifications and e-mail copies

The bell shows the number of unread notifications. Press it for the latest ones; press an entry to open the record
(a movement, a request, a worker search). **Mark all as read [تعليم الكل كمقروء]** clears the badge; **All
notifications** opens **Notifications [الإشعارات]** (`/notifications`, also in the avatar menu) with the switch
**Unread only [غير المقروءة فقط]**.

![Notification bell](images/guide/office-notification-bell.png)

To receive a copy of every notification by e-mail: avatar → **My profile [ملفي الشخصي]** (`/profile`) → switch on
**E-mail me a copy of my notifications** → toast "Preferences saved". An entry that was also e-mailed shows an
envelope ("E-mail copy sent").

**My notifications [إشعاراتي]** (`/notifications/preferences`, the **Preferences** button on the Notifications page or
the link on your profile) holds your own choices: **Language of notifications** (same as the application, English or
Arabic: in-app texts and e-mails are then written in that language), the e-mail switch, and one line per event you can
receive with an **In-app** and an **E-mail** tick. Events with a lock were made mandatory by the administrator and always
reach you; the others you may switch off per channel. Press **Save** → "Preferences saved".

Who receives what is listed in [2.13](#213-notifications-you-will-receive).

### 1.6 What you see depends on your role

The sidebar only lists the screens your roles allow, and lists and dashboards only contain the buildings in your
**building scope**. Opening a screen you are not allowed to use shows **Access denied [غير مصرح]** — "You do not have
permission to open this screen."; a direct link to a building outside your scope shows "Building outside your scope".
Ask your administrator if you need more ([5.1](#51-users)).

| Role | Sidebar |
|---|---|
| Camp Manager | Dashboard, Inventory, Estate setup, Maintenance, Preventive, Assets, Workers, Movements, Contracts, Access control, Reports |
| Inventory Clerk | Dashboard, Inventory, Estate setup, Maintenance, Preventive, Workers, Reports |
| Technician | Dashboard, Inventory, Maintenance, Preventive, Assets, Reports |
| Administrator | everything, plus the **Administration [الإدارة]** group: Users, Roles & permissions, Audit log, Settings, Data migration |

### 1.7 Sign out

Avatar (top right) → **Sign out [تسجيل الخروج]**. The avatar menu also shows your employee number, your roles,
**My profile** and **Notifications**. Signing out is recorded in the audit log (**Signed out**). Close the browser on
a shared computer.

---

## 2. Camp Manager

The Camp Manager runs the camp: sees every building, moves workers, manages contracts, assigns maintenance, resolves
inventory counts, works the access-control list and exports reports. The role has no Delete permission and no
administration screens.

### 2.1 Read the dashboard

**When:** first thing every day, and before answering "how many beds do we have?".

**Where:** **Dashboard [لوحة المؤشرات]** (`/`).

![Dashboard](images/guide/office-dashboard.png)

1. Leave **All buildings** and **All employers** for the estate view, or pick a building or an employer. A **Site**
   selector appears when there is more than one site. The round arrow reloads the figures.
2. Read the tiles:

| Tile | Meaning (hint line) |
|---|---|
| Total buildings | buildings in your scope (number of rooms) |
| Total beds | every bed (**Operational capacity** = total − under maintenance − out of service) |
| Occupied beds | beds with a worker (occupancy % of the operational capacity) |
| Available beds | free beds that can be given now |
| Beds under maintenance | beds held by an open request that affects the bed |
| Open maintenance requests | not Completed or Cancelled (number overdue) |
| Expected check-outs (30 days) | housed workers whose expected check-out falls in the next 30 days |
| Contracts nearing expiry | contracts ending within the warning window (Settings, 60 days by default) |
| Contracted beds | beds in force under active contracts (estate view only) |
| Contractual gap | contracted − occupied (estate view only) |

3. **Occupancy by building** lists beds, occupied and the occupancy bar per building; **Open** goes to its bed map.

**Afterwards:** nothing is written. The figures are live; the **Bed occupancy** report gives the same numbers per
building and floor ([2.12](#212-reports-and-schedules)).

**Common mistakes:** comparing the occupancy % with total beds (it is computed on operational capacity); expecting
**Contracted beds** and **Contractual gap** with a building selected (they are estate-level and hidden then).

### 2.2 Buildings and the bed map

**When:** to find a free bed, see who sleeps where, or check a room before a check-in.

**Where:** **Inventory [الجرد]** (`/inventory`) → a building card → the bed map (`/inventory/{building}`).

The **Inventory** page lists every building in your scope with its counts by state, and below them the table
**Inventory counts [عمليات الجرد]** ([2.10](#210-inventory-counts-and-discrepancy-resolution)).

![Bed map of a building](images/guide/office-bed-map.png)

1. Read the five tiles: **Available**, **Occupied**, **Reserved**, **Under maintenance**, **Out of service**. Their sum
   is the building's bed total in the header.
2. Filter by **Floor** or type a **Room** number. **Rooms [الغرف]** shows one card per room; **Beds [الأسرّة]** shows a
   flat list.
3. Each bed tile shows the bed code and the worker with the employer, "Reserved" with the name the bed is held for,
   or the state. The coloured top edge matches the legend.
4. **QR labels [ملصقات QR]** opens the printable room labels ([5.8](#58-qr-labels)).

**Afterwards:** nothing is written here. Beds change state only through movements, maintenance requests (Under
maintenance), inventory resolutions, or **Estate setup [إعداد المنشأة]** (`/inventory/estate`, out of service).

### 2.3 Check a worker in (single movement)

**When:** a worker arrives and needs a bed now.

**Where:** **Movements [الحركات]** (`/movements`) → **New movement [حركة جديدة]**. The same dialog opens from
**Workers [العمال]** with the two-arrows icon on the worker's row.

![Movements list](images/guide/office-movements.png)

1. In **Worker** type the name or the employee number and pick the worker. A worker without a bed shows "No bed".
2. **Type** = **Check-in [تسجيل دخول]** ("The worker takes the bed now.").
3. Under **Target bed [السرير المستهدف]** either press one of the **Recommended beds** (the app prefers rooms that
   already house the same employer, then partly filled rooms; **More** shows further suggestions) or choose
   **Building** → **Room** → the bed tile marked **Available**. The heading then reads "Target bed · B1 / 203 / C".
4. Read the grey box with the employer's contract: contracted, occupied, reserved and free contracted beds.
5. Leave **Key handed over** and **Access card handed over** on if they were handed over.
6. Optionally type a **Reason**, then press **Check-in**.

![New movement: check-in](images/guide/office-movement-new.png)

**Afterwards**

- Toast "MV-2026-0051 executed" (the movement number). The bed is **Occupied** on the bed map and on the dashboard.
- An access-control **Grant** for the building's door group is queued, trigger **Check-in** ([2.11](#211-access-control-commands)).
- The worker's **Accommodation history [سجل السكن]** (clock icon on `/workers`) gains the row.
- Audit: the movement **Created**, the bed **Changed** (Available → Occupied) and the worker **Changed** (checked in at).
- If **Approvals › Check-ins** is switched on in Settings, or the employer has no contracted bed left, the movement
  waits instead: toast "MV-… requested; waiting for approval" ([2.5](#25-approve-or-reject-a-movement)).

**Common mistakes**

| What happened | What you see |
|---|---|
| No bed chosen, or (over contract) no exception reason | the **Check-in** button stays disabled |
| The employer's contract is full | a yellow box "The employer has no contracted bed left. The movement is allowed as an exception: give a reason; it will need approval." and the field **Exception reason [سبب الاستثناء]** ([2.7](#27-contracts-and-the-over-contract-policy)) |
| Someone else took the bed a moment earlier | red alert in the dialog ("Bed is occupied"); pick another bed |
| The worker already has a bed | **Check-in** and **Reservation** are not offered; use **Transfer** |
| Building counts in brackets look too high | the "(n Available)" figure after the building name is read when the page opens; reload the page for the current count. The room list and the bed tiles are always current |

### 2.4 Transfer, check out, move out, reserve

Same dialog as 2.3. The **Type** list depends on the worker: without a bed **Reservation / Check-in / Move-out**; with a
bed **Transfer / Check-out / Move-out**.

| Type | When | Extra fields | Afterwards |
|---|---|---|---|
| **Transfer [نقل]** | the worker changes bed or building | **Target bed**, key and card handed over | old bed Available, new bed Occupied in one step; **Revoke** at the old building and **Grant** at the new one when the building changes |
| **Check-out** | the worker leaves the camp for now | **Key returned**, **Access card returned**, **Inspection passed**, **Inspection notes** | bed Available; **Revoke** queued |
| **Move-out** | the worker leaves the company's accommodation for good | as check-out | bed released, worker deactivated; **Revoke** queued |
| **Reservation [حجز]** | the worker has not arrived yet | **Target bed**, **Reserved until [محجوز حتى]** (empty = now + **Reservation expiry (hours)** from Settings, 48 by default) | bed **Reserved** "for" the worker; freed automatically when the time passes (the sweep runs every 10 minutes), the movement becomes **Expired** and you get "Reservation MV-… expired" |

A reservation is released early with **Cancel reservation [إلغاء الحجز]** in its detail (toast "Movement cancelled"),
or automatically when the same worker is checked in to another bed. A worker can hold only one reservation ("Worker
already holds a reservation").

Every executed movement is kept in the worker's **Accommodation history**:

![Accommodation history](images/guide/office-worker-history.png)

### 2.5 Approve or reject a movement

**When:** the bell says "MV-… awaits approval", or **Pending approvals [موافقات معلقة]** on `/movements` shows a
number. Which types need approval is set by the administrator in Settings ([5.5](#55-settings)); an over-contract
exception always needs one.

1. `/movements` → **Pending approvals** filters to **Awaiting approval [بانتظار الموافقة]**.
2. Press **Open** on the row (or the link in the notification, `/movements/{id}`).
3. Read the badges (**Over contract [يتجاوز العقد]**, **Needs approval [يتطلب موافقة]**), the worker, **From**/**To**, the
   **Exception reason** and the history.
4. Type a **Note [ملاحظة القرار]** (optional) and press **Approve [موافقة]** or **Reject [رفض]**. The requester can also
   withdraw it with **Cancel request [إلغاء الطلب]**.

![Movement waiting for approval, seen by its requester](images/guide/office-movement-approval.png)

**Afterwards:** "Movement approved and executed" (beds change, access commands are queued, history shows Requested by /
Approved · by · note / Executed) or "Movement rejected" (nothing changes). The requester is notified of the decision;
other approvers no longer see it as pending.

**Common mistakes**

| What happened | What you see |
|---|---|
| You requested the movement yourself | **Approve** is disabled: "You requested this movement; another user has to approve it." Self-approval is never allowed |
| The bed changed between request and approval | red alert (HTTP 409, the bed is no longer available); nothing is half-applied. Reject it and request again |

### 2.6 Bulk check-in and transfer

**When:** a batch of workers arrives, or a crew moves to another room together.

**Where:** `/movements` → **Bulk check-in / transfer [تسكين / نقل جماعي]**.

1. **Type** = **Check-in** (or **Transfer**). Narrow the list with **Employer** and **Search**.
2. In **Workers without a bed [عمال بلا سرير]** (for a transfer the card is called **Workers** and shows each current
   bed) tick the workers; the badge counts them ("2 selected").
3. Under **Target room [الغرفة المستهدفة]** choose **Building** and **Room** (rooms read "202 · 2/4 Available").
4. Check **Free beds in the room** and the Worker / Bed table: the workers take the free beds in list order.
5. Optionally type a **Reason**; leave the key and card switches as they were handed over.
6. Press **Check-in (n)** or **Transfer (n)**.

![Bulk check-in with the planned beds](images/guide/office-bulk-checkin.png)

**Afterwards:** "2 movement(s) executed" — one movement per worker, each marked as part of a bulk operation, one access
command each. All items are checked first: either all move in one transaction, or (approval or over-contract) all wait
together — "3 movement(s) requested; waiting for approval" with one notification per approver — and each is then
approved or rejected on its own.

**Common mistakes**

| What happened | What you see |
|---|---|
| More workers ticked than free beds | "More workers selected than free beds in this room." and the button disabled |
| One worker's employer is over contract (Warn policy) | a red alert naming the worker; the **Exception reason** field appears; nothing was written until you add a reason and submit again |
| Same under the Block policy | the error names the employer's contracted beds; nothing is written |

### 2.7 Contracts and the over-contract policy

**When:** a contract is signed, extended or changed; before a large arrival; when "Contract … ends in n days" arrives.

**Where:** **Contracts [العقود]** (`/contracts`).

![Contracts](images/guide/office-contracts.png)

The page shows **Active contracts**, **Expiring soon [تنتهي قريباً]**, **Contracted beds in force** and **Contractual gap**
("Contracted − occupied"). Each row: employer, contract number, period with "n days left", contracted beds, allocated
buildings, **Employer use** ("14 / 24", "+1 Reserved", **Gap**) and the status badge. Filters: **Employer**, **Expiring
only [التي تنتهي قريباً فقط]**, **Include inactive [تضمين غير الفعالة]** (expired and inactive contracts leave the default
list).

*Add or change a contract*

1. **New contract [عقد جديد]**, or the pencil on a row (**Edit contract [تعديل العقد]**). **New employer [جهة عمل جديدة]**
   and the small pencil under the employer code manage the employer itself (code, name, contact).
2. Fill **Employer**, **Contract number**, **Start date**, **End date**, then **Contract by [العقد حسب]**:
   - **Beds (a number of beds)** — type **Contracted beds [الأسرّة المتعاقد عليها]**; the beds may be anywhere in the
     estate.
   - **Rooms (a number of rooms)** — type **Contracted rooms [الغرف المتعاقد عليها]** and **Beds per room [الأسرّة لكل
     غرفة]**; the contracted beds are rooms × beds per room ("= 40 contracted beds"), anywhere in the estate.
   - **Specific rooms [غرف محددة]** — pick a **Building**, tick its rooms ("101 · 4 bed(s)"), change building and tick
     more if needed; the chosen rooms are listed as chips ("B1/101 ×") with "3 room(s) · 12 bed(s)". The rooms are the
     employer's alone while the contract is in force and their beds are the contracted beds. A room that is already in
     another contract for part of the period is refused on **Save** ("Room already contracted", naming the contract).
   Then **Allocated buildings** (informational: occupancy is counted across the estate per employer; the buildings of
   the chosen rooms are added by themselves), **Notes**, **Active**.
3. **Save** → toast "Contract saved". The row shows the contracted beds with the basis under them ("10 rooms × 4 beds",
   "3 specific room(s)"), and the **Buildings** column lists the rooms ("B1/101, B1/102, B1/103") for a contract by
   specific rooms.

*What a contract by specific rooms changes elsewhere:* in **New movement**, a worker of another employer cannot be
reserved, checked in or transferred into one of those rooms (red error "Room is contracted to another employer",
naming the contract), and **Recommended beds** never proposes them to other employers; for the employer's own workers
the rooms come first ("Room contracted to …"). A bed inside its own rooms is never over contract; a bed outside them
counts against the employer's other contracts only, so the capacity box reads "… · Contracted rooms 3" and, when no
other bed is left, adds "This bed is outside the rooms contracted to …" and asks for the usual **Exception reason**
(or refuses under the Block policy).

![Edit contract](images/guide/office-contract-editor.png)

*See who is affected by a contract:* the people icon (**Housed workers [العمال المسكَّنون]**) lists every worker of the
employer who holds a bed or a reservation: "14 worker(s) of this employer hold a bed or a reservation and are affected
by contract CT-2026-002."

![Housed workers of a contract](images/guide/office-contract-housed-workers.png)

*The over-contract policy* (set by the administrator in Settings, **When an employer exceeds its contracted beds**):

- **Warn: allow as an exception with a reason and approval** — a reservation or check-in beyond the contract shows the
  yellow box and asks for an **Exception reason**; the movement then waits for approval by someone else and carries
  the **Over contract** badge.
- **Block: refuse the movement** — the red box "The employer has no contracted bed left and the policy blocks
  exceptions. Raise the contracted beds first." and the button stays disabled.

![Over-contract warning under the Warn policy](images/guide/office-movement-over-contract.png)

**Afterwards:** contract changes are audited (**Employer contract** in the audit log). A contract whose **End date**
passes revokes the door access of the employer's housed workers (trigger **Contract expired [انتهاء العقد]**) at the
next daily access-control run. Everyone with Contracts View receives "Contract … ends in n days" once per end date.

**Common mistakes:** shortening **Contracted beds** below the current occupancy (the gap turns negative in red; nothing
moves, but every new check-in for that employer becomes an exception); setting an end date in the past by accident
(the access revokes follow at the next run); listing a room in a contract by specific rooms while another employer's
workers still sleep there (they are not moved; the gap shows it, and the beds stay theirs until they are transferred);
expecting a contract by a *number* of rooms to reserve any room (it does not: it is a bed count, 10 rooms × 4 beds =
40 beds anywhere).

### 2.8 Maintenance requests and assignment

**When:** someone reports a fault by phone or at the office, or a request arrives through a room QR code and must be
assigned.

**Where:** **Maintenance [الصيانة]** (`/maintenance`). The pills switch between **Requests [الطلبات]**, **Preventive
visits**, **Preventive plans** and **Assets [الأصول]**.

![Maintenance requests](images/guide/office-maintenance-list.png)

Filters: **Search**, **Status**, **Building**, **Overdue only [المتأخرة فقط]**; a red **Overdue** mark follows the number
of a request past its due time.

*Create a request*

1. **New maintenance request [طلب صيانة جديد]** (`/maintenance/new`).
2. **Building**, then optionally **Room**, **Bed** and **Asset** (the asset is held under maintenance until the request
   closes).
3. **Category**, **Priority**, **Description**.
4. Switch on **Affects bed availability [يؤثر على توفر السرير]** when the bed cannot be used (available once a bed is
   chosen: "The bed is moved to Under maintenance and operational capacity is updated.").
5. Add **Photos** (JPEG, PNG or WebP, up to 10 MB each) and press **Create**.

![New maintenance request](images/guide/office-maintenance-new.png)

**Afterwards:** toast "Request created"; the request `MR-yyyy-nnnn` opens with status **New** and the due time from the
priority. With the bed flag on, the history shows "Bed D set to under maintenance", the bed becomes **Under
maintenance** and the dashboard's operational capacity drops by one.

*Assign it*

1. On the request page, card **Update status [تحديث الحالة]**: **Status** = **Assigned**, **Technician** = the person,
   optional **Note** and **Photos**.
2. Press **Update status** → toast "Status updated"; the history reads "Assigned to …".

![Assigning a request](images/guide/office-maintenance-assign.png)

**Afterwards:** the technician receives "MR-… assigned to you". When the technician completes or cancels the request
the bed returns to **Available** ("Bed D back to Available"). Requests past their due time notify their technician
("MR-… is overdue"). Requests reported through a room QR code arrive with the history line "Reported through the room
QR code".

**Common mistakes:** forgetting **Affects bed availability** (the bed stays bookable); switching it on for a whole-room
fault without a bed (the switch needs a bed); leaving a request **New** without a technician (nobody is notified).

### 2.9 Preventive plans and visits

**When:** setting up recurring work (filters, tanks, fire equipment), and every week to check overdue visits.

**Where:** **Preventive [الصيانة الوقائية]** in the sidebar opens **Preventive visits [الزيارات الوقائية]**
(`/maintenance/preventive`); the pill **Preventive plans [خطط الصيانة الوقائية]** opens `/maintenance/preventive/plans`.

*Create a plan*

1. **New plan [خطة جديدة]** (`/maintenance/preventive/plans/new`).
2. **Title**, **Category**, optional **Description**, **Building**, optional **Room** and **Asset tag**.
3. **Frequency** (Daily, Weekly, Monthly, Quarterly, Every six months, Yearly) and **Every** ("1 = every period, 2 =
   every second period, and so on.").
4. **Start date** (the first visit falls due on that day), **Technician**, **Checklist** (one check per line).
5. **Create** → toast "Plan saved".

![New preventive plan](images/guide/office-preventive-plan-new.png)

**Afterwards:** the system creates the first visit itself; you never create visits by hand. Completing or skipping a
visit schedules the next one; an hourly safety net keeps exactly one open visit per active plan. Visits fall due at
08:00 UTC, so a plan created later in the day already shows its first visit as **Overdue**, and the technician receives
"Preventive visit overdue: …".

*Follow the visits*

![Preventive visits](images/guide/office-preventive-visits.png)

Filters: **Building**, **Status** (Scheduled, In progress, Completed, Skipped), **From**/**To**, **Open only [المفتوحة
فقط]**, **Overdue only**. **Checklist** shows the ticked items ("0 / 3"). Open a visit to start, complete or skip it as
the technician does ([4.4](#44-preventive-visits)); **Skip visit [تجاوز الزيارة]** asks for a **Reason for skipping**.

*Stop a plan:* open it → **Deactivate plan [إيقاف الخطة]** → "Deactivate this plan? Its history is kept and the
scheduled visit is removed." → "Plan deactivated". **Include inactive** shows it again.

**Common mistakes:** changing the start date of a plan that already has a closed visit and expecting the next visit to
move (the next due date follows the last completed or skipped visit); leaving **Technician** empty (nobody is
notified when the visit is overdue).

### 2.10 Inventory counts and discrepancy resolution

**When:** after the inventory clerk has counted a room on the field app and submitted it; the **Inventory counts**
table on `/inventory` shows it as **Unresolved** with the number of discrepancies in red.

**Where:** `/inventory` → **Inventory counts** (switch **Unresolved only [غير المحلولة فقط]**) → **Open**
(`/inventory/reports/{id}`).

1. Read the facts: counted by, counted at, snapshot taken, beds counted, discrepancies ("2 · 2 open"), the clerk's note.
2. **Counted beds** lists each bed with **Expected**, **Observed**, **Discrepancy**, **Worker found**, **Note** and
   **Photos**. **Discrepancies only** is on by default.
3. For each line choose a **Resolution**:
   - **Leave open** — decide later;
   - **Confirm count: update the bed** — the count is right, the system changes the bed. A worker found in a bed is
     **checked in** to it and a worker missing from a bed is **checked out**, each as a normal movement: a row under
     **Movements** with the reason "Inventory count of …", executed at once, with its access-control **Grant** or
     **Revoke** ([2.11](#211-access-control-commands)). A bed found under maintenance or out of service only changes
     status;
   - **Dismiss: the system is right** — nothing changes;
   - **Raise a maintenance request** — type the **Request description**; a request is created and linked.
   Each line has its own **Note**.
4. Type a **Resolution note** and press **Resolve [معالجة]**.

![Resolving the discrepancies of a room count](images/guide/office-inventory-count.png)

**Afterwards:** "Count resolved" when every line is actioned (status **Resolved**, resolver and time on each line), or
"1 line(s) resolved" when some stay open (the count stays **Unresolved** with "1 open"). Raised requests appear under
**Linked requests** and in `/maintenance`. The **Inventory discrepancies** report lists the lines with their resolution.

**Common mistakes**

| What happened | What you see / what to do |
|---|---|
| Confirming "Bed occupied, expected empty" for an employee number that is not registered, or that already has another bed | a red alert explains (unknown worker, worker registered elsewhere); register or move the worker first |
| Confirming "Bed occupied, expected empty" for a registered worker without a bed | the worker is checked in to the bed: a movement appears under **Movements** and a **Grant** under **Access control**, exactly as after a normal **Check-in** ([2.3](#23-check-a-worker-in-single-movement)) |
| Confirming "Bed occupied, expected empty" when the bed is reserved for someone else or under maintenance, or the employer has no contracted bed left | the usual movement conflict is shown ("Bed is reserved for another worker", "Employer has no contracted bed left"); clear the cause first or dismiss the line |
| Confirming "Bed empty, expected occupied" | the registered worker is checked out of the bed (movement and **Revoke**); check that this is really a departure |

### 2.11 Access-control commands

**When:** daily, in **Manual** mode: the security desk applies grants and revokes on the door system and confirms them
here.

**Where:** **Access control [التحكم في الدخول]** (`/access-control`), pills **Commands [الأوامر]** and **Groups
[المجموعات]** (`/access-control/groups`).

![Access-control commands](images/guide/office-access-commands.png)

Commands are raised automatically: check-in → **Grant**; transfer → **Revoke** old building + **Grant** new building;
check-out and move-out → **Revoke**; contract expiry → **Revoke** (trigger **Contract expired**). The **Trigger** column
links to the movement. The tiles show **Mode**, **Pending**, **Failed** and **Completed today**.

1. Work from the daily list: `/reports` → **Daily access grants and revokes [منح وإلغاء صلاحيات الدخول اليومية]** (PDF).
2. After the change is made on the door system, press the tick (**Mark as done [تعليم كمنفذ]**) on the row. The dialog
   reads "Confirm that the grant for … in … was applied in the access-control platform."; add a **Note** and press
   **Mark as done** → "Command marked as done"; status **Done by hand**.
3. A command that must not be applied: × → **Cancel the command** ("Cancel the command for … in …?") → status
   **Cancelled**.
4. **Run now [تشغيل الآن]** runs the dispatcher at once (normally every minute, the daily expiry sweep once a day):
   "Dispatcher ran: pending commands sent, expiry sweep and reconciliation done".

![Mark as done](images/guide/office-access-mark-done.png)

In **Vendor API** mode commands are sent automatically and end **Confirmed**; a **Failed** row shows "n attempt(s) so far"
and the last error, and the circular arrow (**Retry**) queues it again ("Command queued for sending"). The Mode tile
turns red with "API mode but no base URL" when the administrator has not set the platform address.

### 2.12 Reports and schedules

**Where:** **Reports [التقارير]** (`/reports`), tabs **Run a report [تشغيل تقرير]** and **Schedules [الجدولة]**.

*Run a report*

1. Choose a report on the left: Daily access grants and revokes, Accommodation history, Asset register, Employer
   contracts [عقود جهات العمل], Expected check-outs, Inventory discrepancies [فروقات الجرد], Maintenance requests,
   Movements, Bed occupancy [إشغال الأسرّة], Preventive maintenance, Worker roster [سجل العمال].
2. Fill the parameters (all optional unless marked), choose **Format** (PDF, XLSX or CSV) and press **Download**.

![Reports](images/guide/office-reports.png)

**Afterwards:** the file downloads (for example `occupancy-20261208-1606.pdf`). Reports respect your building scope
and identity-data permission: a user without **View sensitive data** gets masked national IDs in the worker roster.
If the API cannot build it: "The report could not be produced".

*Schedule a report by e-mail*

1. **Schedules** → **New schedule [جدولة جديدة]**.
2. **Title**, **Report** and its parameters, **Format**, **Frequency** (Daily, Weekly with **Day of week**, Monthly with
   **Day of month**), **Time** (server local time), **Recipients** (addresses separated by semicolons or commas),
   **Active**.
3. **Save** → "Schedule saved". The table shows **When**, **Next run** and **Last run**.

![New report schedule](images/guide/office-report-schedule.png)

**Send now [إرسال الآن]** on a row sends it immediately ("Report sent to …"); the bin deletes it after "Delete the
schedule "…"?" ("Schedule deleted").

### 2.13 Notifications you will receive

The administrator decides, per event, who is notified, through which channel and with which wording (see
[5.11](#511-notification-setup)). As shipped:

| Event | Who is notified | In-app / e-mail | Title (example) |
|---|---|---|---|
| Maintenance request raised | the users who can edit maintenance in that building (optional) | in-app | "New request MR-… at B1 / 101" |
| Request assigned | the technician | both | "MR-… assigned to you" |
| Request completed | the person who raised it (optional) | in-app | "MR-… completed" |
| Request overdue (once per request) | its technician; when unassigned, the users who can edit maintenance in that building | both | "MR-… is overdue" |
| Preventive visit approaching (lead time 1 day, checked daily; optional) | the visit's technician, else the building's maintenance editors | in-app | "Preventive visit due: …" |
| Preventive visit overdue (once per visit) | the visit's technician; when unassigned, the users who can edit maintenance in that building | both | "Preventive visit overdue: …" |
| Movement waits for approval | every approver of the building except the requester | both | "MV-… awaits approval" (bulk: "3 check-in movement(s) await approval") |
| Approval decided | the requester | both | "MV-… approved" / "MV-… rejected" |
| Reservation about to expire / expired (optional) | the requester | in-app | "Reservation MV-… expires soon" / "Reservation MV-… expired" |
| Contract ending within the lead time (60 days, checked daily) / expired | users with Contracts View | both | "Contract CT-… ends in n days" / "Contract CT-… has expired" |
| Worker's ID / Iqama expiring (lead time 30 days, checked daily) / expired | the building's worker editors | both | "ID of … expires in n days" / "ID of … expired" |
| Bed end date approaching (lead time 7 days, checked daily) | the users who can edit movements in that building | in-app | "Bed of … ends in n days" |
| Inventory count submitted (optional) | the users who can edit inventory in that building | in-app | "Inventory count for B1 / 101 submitted" |
| User account created | the new user (a welcome, by e-mail too) and user administrators | both | "Your CPC Accommodation account" |
| Password changed by an administrator or through the reset link | the account's owner | both | "Your password was changed" |

Nobody is told about their own action. Each user receives the text in the language chosen under **My notifications**
([1.5](#15-notifications-and-e-mail-copies)); an event marked *optional* can be switched off there. The sweep for
overdue work and reservations runs every minute; the "approaching" checks run once a day.

### 2.14 Setup lists

**When:** a new nationality, worker category, room type, maintenance category, manufacturer or model is needed in a
dropdown, or an existing name needs correcting or an Arabic translation.

**Where:** **Setup [الإعداد]** in the sidebar (`/setup`). Four cards: **Workers setup** (Nationalities, Employers,
Worker categories), **Accommodation setup** (Room types), **Maintenance setup** (Maintenance request categories),
**Asset setup** (Asset manufacturers, Asset models). The tabs at the top of each list switch between the screens of
the same section.

1. Open a list, e.g. **Maintenance request categories**. Each row shows the **Code** (what is stored on the requests
   and used in import files), **Name**, **Arabic name**, **Sort order**, **In use** (how many rows hold the code) and a
   **Built-in** or **Retired** badge.
2. **New item [عنصر جديد]** → type the **Code** (one word of letters and digits, e.g. `PestControl`; nationalities,
   manufacturers and models may contain spaces), the **Name**, the **Arabic name** and a **Sort order** (lists show
   the lowest number first) → **Save** → "Item saved". The new category appears at once in **New request**, the
   preventive plan editor, the mobile app and the public QR form.
3. To rename or translate, open the pencil: the code is locked ("The code cannot change; rename the item instead");
   change the names or the order → **Save**.
4. To take an item out of the dropdowns, untick **Active** in the editor → **Save**. A retired item disappears from
   every list; rows that already use it keep it and still show its name. **Show retired** lists it again so it can be
   reactivated.
5. **Asset models** belong to a manufacturer: pick the **Manufacturer** in the editor; the filter above the list shows
   one make's models. An asset picks the make first, then one of its models; the editor clears a model that does not
   belong to the newly chosen make.
6. **Employers** lists the contracting companies with their **Primary contact** (name, job title, mobile, e-mail and a
   **Primary** badge), their **Address** (Short Address badge and a pin icon that opens Google Maps), contract summary and
   active workers; **New
   employer** and the pencil open the same editor as the Contracts page, and the document icon opens **Contracts**
   filtered on that employer.

*Employer address and contacts (the Employer form)*

The Employer editor (from **Setup › Employers** or **Contracts › New employer / pencil**) has three parts: the code and
the two names (**Name (English)**, required, and **Name (Arabic)**), the **Address** card and the **Contacts** list.

1. **Address card.** The address is laid out like the Saudi National Address: **Building No.** (4 digits), **Street**,
   **District**, **Country** (Saudi Arabia is offered first), **City** and **Region** (pick from the list or type),
   **Postal Code** (5 digits), **Additional No.** (4 digits), the **Short Address** (4 letters + 4 digits, e.g.
   `RRRD2929`; a wrong pattern is refused: "The Short Address is 4 letters followed by 4 digits") and the pin's
   **Latitude** / **Longitude**. Under the fields: **Pick on map** opens a map dialog when IT has configured the Google
   Maps key: type a place or street in the search box and pick a result, or click / drag the pin to the exact
   entrance, then **OK**: the coordinates fill in and the parts Google knows (street, district, city, region, postal
   code) are filled where they were empty; the Short Address and Additional No. are never changed by the map.
   **Use my location** takes the position of the computer or phone you are on (the browser asks once for permission).
   **Open in Google Maps** opens the saved pin in a new tab; **Clear address** empties the card. Without a Maps key
   the **Pick on map** button is greyed with the hint "Google Maps is not configured on this server" and everything
   is typed by hand.
2. **Contacts.** **New contact** opens the **New contact** dialog (**Contact person** when editing one): **Full name** (required) and **Job title**, the
   same two in Arabic (shown instead of the English ones when the screen is in Arabic), **E-mail**, **Phone** (the
   office number, `01x xxx xxxx` or `+966 11 000 0000`), **Mobile** (Saudi numbers as you write them, `05x xxx xxxx`
   or `+966 5x xxx xxxx`, or an international number starting with `+`), the **Primary contact** switch and the contact's
   optional address (same layout as above). **OK** puts the contact in the list (nothing is saved yet), **Cancel**
   drops the changes; in the list the pencil edits a contact, the bin removes it, the star makes it the primary contact.
3. Exactly one contact is **Primary** (badge). Switching the star or the switch to another contact clears the previous
   one; the first contact added is primary by default. The primary contact's name, mobile (or office phone when there is
no mobile) and e-mail are what reports
   and the "Contract … ends in n days" e-mails use as the employer's contact details.
4. **Save** stores the employer, its address and all its contacts together. The **Contracts** page shows the primary
   contact under the employer name, and the **Buildings** detail page shows a building's address the same way (the
   building's own address card is on **Estate setup › Edit building**).

Built-in items (the room types Standard, Supervisor, Family, Isolation; the worker categories Labour … Other; the
maintenance categories Electrical … Other) carry the rules the system applies (supervisor and isolation rooms in bed
recommendations, Electrical and Plumbing starting at High priority from the QR form); they can be renamed, translated
and retired but not deleted. Deleting (bin icon) needs the Delete permission, i.e. an administrator, and is only
offered for an item nobody uses: "Delete {name} ({code})? Nothing uses it; this cannot be undone." Everything is
recorded in the audit log.

Import files (section [5.7](#57-data-import)) accept the code or either name; a value that is not in the list is a
row error "Unknown room type: 'Penthouse'. Add it under Setup › Room types first." — add the item, then check the
file again.

### 2.15 Editing the apps' texts (Localization)

**When:** a label, button, message, validation text or notification wording should read differently, in English or
in Arabic, without waiting for a new release.

**Where:** **Setup [الإعداد]** → **System setup** → **Localization [الترجمة]** (`/setup/localization`).

1. Search by the **key** (what the application asks for, e.g. `DeleteItemConfirm`), by a piece of the **English**
   text or by a piece of the **Arabic** text. **Missing Arabic** lists the texts that still show English in the
   Arabic UI; **Edited** lists what the office has changed.
2. Open the pencil: the key is locked; change the **English** and / or **Arabic** text → **Save** → "Text saved".
   The screen you are on shows the new wording from the next click; other users and other servers follow within a
   minute, the field app within a minute while it is open (or at its next start).
3. A text that contains placeholders such as `{0}` must keep them in both languages (the application fills them in,
   e.g. the item's name); the editor refuses a text that drops one.
4. **Reset to shipped text** puts both languages back to the wording the release came with and clears the
   **Edited** badge. A new release never overwrites an edited text; it only refreshes the texts nobody edited.
5. The same key is used wherever the text has the same meaning, so one edit applies to every screen; a key starting
   with `Mobile:` is the field app's own wording where it differs from the office app's.

Arabic that is left empty falls back to the English text. Changes are recorded in the audit log as **Localization
text**.

---

### 2.16 Inquiries: worker data with bed end date, movement history

**When:** you need a list of workers with the bed each one holds and when that bed assignment is due to end, or the
full movement history of one worker, a few workers or a whole group (an employer, a nationality, everyone whose
ID / Iqama expires in a period), on screen or as a PDF / Excel file.

**Where:** **Inquiries [الاستعلامات]** in the sidebar (`/inquiries`), two tabs: **Worker data with bed end date
[بيانات العمال وتاريخ انتهاء السرير]** and **Worker movement history [سجل حركات العمال]**.

Worker, employer, site, building and floor names appear in the language you are using whenever an Arabic name was
entered in Setup or on the record, otherwise in English; a PDF or Excel file follows the language of the app at the
moment you export it.

*Filters (both forms)*

1. **Employer** and **Nationality** (the Setup lists), **ID / Iqama expiry** with an operator: **> after**,
   **< before**, **= on**, **<= on or before**, **>= on or after**, **!= not on**, **Between** (two dates, both ends
   included). A worker without an expiry date is listed only under **Any date** and **!= not on**.
2. **Search** matches the employee number or the name. On the movement history, **Selected workers** lets you pick one
   or several workers by name or number (chips); leave it empty for every worker the other filters match.
3. **Apply** runs the query on the server; **Clear** removes every filter. The same filters feed the grid, the PDF and
   the Excel file, so what you export is what you see.

*Worker data with bed end date*

One row per active worker: employee number, name, nationality, ID / Iqama (masked without **View sensitive data**) and
its expiry (red **Expired** / amber **ID: n d** badges), employer, category and shift, the current bed as
**site › building › floor › room › bed**, **Bed since** (the executed check-in or transfer into that bed), **Bed end
date** and **Contract end** with the contract number.

The **Bed end date** is the worker's **Expected check-out**: a bed assignment is not a separate record, the bed points
at the worker and the worker row carries its dates, so the planned end of the assignment is that date. **Contract end**
is the end of the employer contract covering the bed: the contract by specific rooms that holds the room, else the
employer's contract in force with the latest end date. Users limited to some buildings see the workers housed in
those buildings only; whole-estate users also see workers without a bed (**No bed**).

*Worker movement history*

Grouped by worker (number, name, employer, nationality, ID expiry, number of movements), oldest first: movement number,
type, status, **From**, **To**, **Start** (when it was executed; when it was requested while it still waits), **End**
(when the worker later left the bed that movement gave; **current** while they still hold it), **Recorded by** and the
reason. A page holds whole workers; the footer reads "Showing n of m workers (k movements in all)".

*Export*

**Export PDF** / **Export Excel** (permission **Inquiries › Export**) download the filtered rows: a title block with
the company, the form name, the filters in words and the generation time, a table with the header repeated on every
page, a totals row, "Page x of y" footers. Under the Arabic UI the file is in Arabic with right-to-left columns; the
Excel sheets are right-to-left too. The texts come from Setup › Localization, so a renamed label shows in the file as
well.

**Permissions:** **Inquiries › View** for the forms, **Inquiries › Export** for the files (Camp Manager and Inventory
Clerk have both; the Technician has neither). **View sensitive data** unmasks the ID / Iqama as elsewhere.

---

## 3. Inventory Clerk

The Inventory Clerk counts beds in the field (field app), keeps the bed inventory right, reads the worker list for the
assigned buildings and exports reports. The role sees workers but not their identity numbers, cannot edit workers and
does not see worker documents. Resolving counts on the web is described in [2.10](#210-inventory-counts-and-discrepancy-resolution)
and is open to the clerk too (Inventory Edit).

### 3.1 Find a worker

**Where:** **Workers** (`/workers`).

1. Type a name or an employee number in **Search**, or pick a **Building**.
2. The table shows employee number, full name, nationality, **National ID / Iqama**, employer, **Bed** (`B1 / 302 / D` or
   "No bed") and expected check-out. Use the arrows at the bottom to page through ("Showing 25 of 50").

![Workers as seen by the Inventory Clerk](images/guide/office-clerk-workers-masked.png)

For the clerk the national ID is masked (`******0749`) and the filter bar says "Masked: you do not hold
Workers.ViewSensitive". There are no row buttons: creating, editing, moving, documents and deactivation need the Camp
Manager (or another role with those permissions).

For editors (Camp Manager): **New worker [عامل جديد]** and the pencil (**Edit worker [تعديل العامل]**) open the worker
form: Employee number, **Full name (English)** and **Full name (Arabic)**, Employer, Nationality, **National ID / Iqama [الهوية / الإقامة]**, **ID / Iqama expiry**,
Phone, Category, Shift, Expected check-out → **Save** → "Worker saved". A national ID already used by another worker is
refused with a red alert. The red person icon (**Deactivate**, Workers Delete, administrators) asks "Deactivate this
worker? Their bed is released."; when **Approvals › Move-outs** is on the answer is "The movement was recorded and is
waiting for approval under Movements." Larger lists are loaded with **Import from Excel [استيراد من إكسل]**
(`/workers/import`, [5.7](#57-data-import)).

### 3.2 Identity (ID / Iqama) expiry

**When:** weekly, or when "ID of … expires in n days" arrives (worker editors of the building receive it).

1. On `/workers` switch on **ID / Iqama expiring [هوية / إقامة على وشك الانتهاء]**.
2. The list shrinks to workers whose ID expires within the warning window (Settings, **ID / Iqama expiry warning
   (days)**, 30 by default) or has expired. The ID cell carries a badge: "ID: 15 d" (days left) or "ID expired".
3. Pass the list to the Camp Manager or HR: the editor updates **ID / Iqama expiry** in **Edit worker** once the new
   document is in, or plans the check-out.

![Workers with an expiring ID or Iqama](images/guide/office-clerk-id-expiring.png)

**Afterwards:** the badge disappears as soon as the expiry date is updated. The notification goes to the users who can edit workers in the worker's building, so the clerk sees the list but does not receive it.

### 3.3 Worker documents

Documents (the ID or Iqama scan, the employment contract) are identity data. They are visible only to roles with
**View sensitive data** (Camp Manager, Administrator); the Inventory Clerk does not see the **Documents** icon.

For those roles: `/workers` → the document icon (**Documents [المستندات]**) on the row.

1. **Upload a document [رفع مستند]**: choose a PDF or an image (at most 10 MB). Toast "Document uploaded.".
2. Each document shows name, date, size and uploader, with **Download** and (for editors) the bin to delete it.

![Worker documents](images/guide/office-worker-documents.png)

**Afterwards:** the file is stored privately and served only through the application (there is no public link).
A file over the limit is refused: "… is larger than 10 MB."

### 3.4 Reports

`/reports` ([2.12](#212-reports-and-schedules)). Useful ones for the clerk: **Bed occupancy** (per building and floor),
**Inventory discrepancies** (counts in a period with their lines; switch **Unresolved discrepancies only**), **Worker
roster** (with **Building**, **Employer code**, **Workers without a bed only**; national IDs masked for the clerk),
**Expected check-outs**. All are limited to the clerk's buildings. The two **Inquiries** forms ([2.16](#216-inquiries-worker-data-with-bed-end-date-movement-history)) are also available to the clerk: worker data with bed end date and the movement history, with the employer / nationality / ID-expiry filters and PDF / Excel export, limited to the clerk's buildings.

---

## 4. Technician on the web

Technicians usually work on the field app; the web app offers the same request and visit actions at a desk.

### 4.1 My requests

**Where:** **Maintenance** (`/maintenance`). For a technician the switch **Assigned to me** is on by default; switch it
off to see every request of your buildings.

![A technician's request list](images/guide/office-tech-my-requests.png)

Sort with **Reported**, **Due**, **Priority**, **Status** below the table; the red **Overdue** mark shows requests past
their due time. Press **Open** to work on one.

### 4.2 Change the status of a request

**When:** you start the job, pause it, finish it, or find it is not needed.

1. Open the request (`/maintenance/{id}`).
2. In **Update status** choose the **Status**. From **Assigned**: **In progress**, **On hold** or **Cancelled**; from
   **In progress**: **Completed**, **On hold** or **Cancelled**.
3. For **Completed** fill **Repair cost** (optional) and a **Note** saying what was done.
4. Press **Update status** → "Status updated".

![Completing a request with cost, note and photo](images/guide/office-tech-status-complete.png)

**Afterwards:** each change is a line in **History** with your name and time. **Completed** or **Cancelled** releases a
bed that was held ("Bed D back to Available") and the asset, and stops the overdue notifications.

**Common mistakes:** completing without a note (the office cannot see what was done); choosing **Cancelled** for a job
that is only waiting for parts (use **On hold**, the bed stays out of use).

### 4.3 Add photos

Photos are added with the status change: in **Update status** use **Photos** (JPEG, PNG or WebP, up to 10 MB each),
check the thumbnails (× removes one) and press **Update status**. They then appear under **Photos** on the request.
The same field exists on **New maintenance request**.

### 4.4 Preventive visits

**Where:** **Preventive** (`/maintenance/preventive`, **Assigned to me** on) → **Open** on the visit
(`/maintenance/preventive/visits/{id}`).

1. **Start visit [بدء الزيارة]** → "Visit started"; status **In progress** with the start time.
2. Tick each checklist item as you do it ("3 of 3 done") and type **Notes**.
3. **Complete visit [إنجاز الزيارة]** → "Visit completed". Or **Skip visit** with a **Reason for skipping** → "Visit
   skipped".
4. Found a defect? **Raise a request [رفع طلب صيانة]**: optional **Room** and **Bed**, **Priority**, **Description**,
   **Affects bed availability** → **Raise a request** → "Request raised"; the visit shows the linked `MR-…`.

![A preventive visit in progress](images/guide/office-tech-preventive-visit.png)

**Afterwards:** completing or skipping creates the next visit (shown as **Next due**). An overdue visit notifies you once.

---

## 5. Administrator

Administrators hold every permission, sign in with a second step (MFA) and own users, roles, settings, the audit log
and data migration. A user can also be a *scoped* administrator (a custom role with Users View/Edit and a limited
building scope): such a user only manages users of those buildings.

### 5.1 Users

**Where:** **Administration** → **Users [المستخدمون]** (`/admin/users`).

![Users](images/guide/office-admin-users.png)

*Create a user*

1. **New user [مستخدم جديد]** (`/admin/users/new`).
2. **Employee number**, **Email**, **Full name (English)**, optional **Full name (Arabic)**, **Phone** and **Valid until**, an initial **Password** (at least
   8 characters; hand it over in person, the user changes it after signing in), **Requires MFA at sign-in**, **E-mail me a
   copy of my notifications**.
3. Tick the **Roles [الأدوار]** and set **Building access** ([5.3](#53-building-scope)).
4. **Create** → "User created".

*Change a user:* open the row (`/admin/users/{id}`). Each card saves on its own: **Details** → **Save** ("User saved"),
**Roles** → **Save** ("Roles updated"), **Building access** → **Save** ("Building access updated"), **Set new password**
→ **Save** ("Password changed").

![A user's page](images/guide/office-admin-user-edit.png)

*Suspend or end access:* **Deactivate user [إلغاء تنشيط المستخدم]** → "Deactivate this user? They can no longer sign in and
their sessions end." → "User deactivated". **Activate user** restores it. A **Valid until** date in the past also blocks
sign-in ("This account has expired. Contact your administrator.").

**Afterwards:** every change is in the user's **Audit history [سجل التدقيق]** at the bottom of the page (filterable by
action) and in the audit log: **Created**, **Changed**, **Roles changed**, **Building access changed**, **Password
reset**, sign-ins and failures.

### 5.2 Roles and permissions

**Where:** **Roles & permissions [الأدوار والصلاحيات]** (`/admin/roles`).

Every screen (feature) has four permissions: **View**, **Edit**, **Delete**, **Print / export**; Workers has a fifth,
**View sensitive data** (national IDs and documents). A user with several roles gets the union of their permissions.

1. **New role [دور جديد]** (`/admin/roles/new`), or open an existing role.
2. **Name**, **Description**.
3. Tick the matrix. **All** under a column ticks the column; the last column ticks a whole row.
4. **Create** / **Save** → "Role saved". The role card shows the number of permissions and users.

![Permission matrix of a new role](images/guide/office-admin-role-matrix.png)

The four system roles keep their name ("System roles keep their name; their permissions can be adjusted.").
**Administrator** is read-only: "This role grants every permission and cannot be edited." **Delete** appears only for
custom roles that no user holds.

**Common mistakes:** giving Edit without View (the screen stays hidden); forgetting **View sensitive data** for a
role that must read national IDs; removing **Reports › Print / export** from field roles (they can then open but not
download reports).

### 5.3 Building scope

Building scope is per user, not per role. On the user's page, card **Building access [الوصول إلى المباني]** ("Which
buildings this user can see and work in."):

1. Switch **Access to all buildings** on (estate-wide, including buildings added later), or off and tick the buildings.
2. **Save** → "Building access updated".

**Afterwards:** lists, dashboards, reports and direct links are limited to those buildings; the API refuses the rest
("Building outside your scope", HTTP 403). A scoped administrator sees the switch disabled and only their own
buildings, and cannot grant more.

### 5.4 MFA and passwords

- **Requires MFA at sign-in** (Details card): keep it on for administrators ("Administrators should keep this on."). The
  code is e-mailed to the user's address at each sign-in.
- **Set new password**: for a user who is locked out or has forgotten the password and cannot use the e-mail link.
  Type the new password, **Save** → "Password changed"; the lock is lifted at once. Hand the password over in person.
- Users can always reset their own password with **Forgot password?** ([1.2](#12-forgotten-password)).
- Lockout: after five wrong passwords the account locks for 15 minutes; the audit history shows the **Sign-in failed**
  entries and **Account locked**.

### 5.5 Settings

**Where:** **Settings [الإعدادات]** (`/admin/settings`). One **Save** at the bottom saves everything → "Settings saved".

![Settings](images/guide/office-admin-settings.png)

| Section | Setting | Default | Effect |
|---|---|---|---|
| **Approvals [الموافقات]** | Reservations, Check-ins, Transfers, Check-outs, Move-outs | all off | a switched-on type waits for approval by another user; over-contract exceptions always need approval. Self-approval is never allowed |
| Contracts and reservations | **Reservation expiry (hours)** | 48 | a reservation without **Reserved until** is freed after this time |
| | **When an employer exceeds its contracted beds** | Warn | Warn = exception with reason and approval; Block = refused ([2.7](#27-contracts-and-the-over-contract-policy)) |
| | **Contract expiry warning (days)** | 60 | drives the **Expiring soon** badge, the dashboard tile and the contract notifications |
| | **ID / Iqama expiry warning (days)** | 30 | drives the **ID / Iqama expiring** filter and the identity notifications |
| **Access control [التحكم في الدخول]** | **Mode [الوضع]**: **Manual [يدوي]** / **Vendor API [واجهة المورّد]** | Manual | Manual: commands wait for the security desk ([2.11](#211-access-control-commands)); Vendor API: sent automatically |
| | **Vendor API base URL** | — | address of the door platform (its key is kept on the server, not here) |
| **Google Maps [خرائط Google]** | **Google Maps API key** | — | the browser key the address card uses for **Pick on map**, the place search and **Use my location**'s reverse lookup on the Building, Employer and Contact person forms. Paste the key from Google Cloud (Maps JavaScript API, Places API and Geocoding API enabled, restricted to this site's address). The field app uses the same key for the building **Location** map, so the key's referrer list must include the field app's origin as well (IT has it). Empty: the key configured on the server applies, if IT set one; otherwise the address is typed by hand. The audit log shows the key as `***` |

**Last updated** on the right shows who saved last and when. Changes are recorded in the audit log (**Settings**).

### 5.6 Audit log

**Where:** **Audit log [سجل التدقيق العام]** (`/admin/audit`).

![Audit log](images/guide/office-admin-audit.png)

1. Filter by **Who**, **What** (Signed in, Sign-in failed, MFA code requested, MFA code rejected, Signed out, Account
   locked, Password reset requested, Password reset, Password reset failed, Created, Changed, Deleted, Roles changed,
   Building access changed, Data imported, Sensitive data viewed), **Record type** (User, Role, Worker, Employer
   contract, Movement, Bed, Maintenance request, Inventory count, Access command, Settings and more) and **From**/**To**.
2. Each row shows **When**, **Who**, **What**, **Details** (field by field, Before → After) and the **IP**.

Password hashes are shown as `***`. A scoped administrator sees only entries about users in their buildings. The
audit log cannot be edited or deleted from the app.

### 5.7 Data import

**When:** at cutover (loading the source system's data) and for large batches of workers.

**Where:** **Data migration [ترحيل البيانات]** (`/admin/migration`); workers alone also under **Workers** → **Import from
Excel** (`/workers/import`, **Import workers [استيراد العمال]**).

![Data migration](images/guide/office-admin-migration.png)

Load the five datasets in this order: **1 Structure**, **2 Employers and contracts**, **3 Workers**, **4 Assets**, **5 Open
maintenance requests**. For each:

1. **Download template [تنزيل القالب]** and fill it (the "How to fill" sheet explains every column; required columns
   have an orange header).
2. **Choose the .xlsx file [اختر ملف .xlsx]** → **Check file [تحقق من الملف]**. This is a dry run: nothing is written.
3. Read the banner, the tiles (Rows, Created, Updated, Linked, Skipped, Error), **Reconciliation by group** (In file /
   Created / Updated / Linked / Skipped / Error / Before / After per building or employer) and **Row results**.
4. Only when the banner reads "The file is valid. Nothing was written; review the counts, then run the import." press
   **Run import [تشغيل الاستيراد]** and confirm "This will create n record(s) and update or link n. Continue?".
5. "Import done: n created, n updated or linked." Keep the Before/After counts for the reconciliation with the source
   system.

**Common mistakes**

| What happened | Message |
|---|---|
| Any row has an error | "n row(s) have errors. Nothing was written; fix the file and check it again." **Run import** stays disabled: "Check the file first; the import runs only for a file that passed without errors." |
| The same national ID twice in the file | "This national ID appears twice in the file." |
| A national ID that belongs to another worker | "National ID already belongs to employee …" |
| Not an Excel workbook | "Only .xlsx workbooks are accepted." |
| File changed after the check | **Run import** is disabled again until the new file is checked |

A row whose employee number already exists is **Linked** (updated), not duplicated. Imports are audited as **Data
imported**.

### 5.8 QR labels

**When:** after a building is set up, or when a label is damaged.

**Where:** `/inventory` → the building → **QR labels** (`/inventory/{building}/qr-labels`). Any user with Inventory View
can print them.

![QR labels of a building](images/guide/office-admin-qr-labels.png)

1. Each card is one room door: the QR code, "B1 · 101", the building and floor, "Scan to report a problem in this room
   [امسح للإبلاغ عن مشكلة في هذه الغرفة]" and the link **Open the public report form** (to test a label).
2. **Print [طباعة]**: the print view hides the app bar, the sidebar and the links.

Scanning a label with any phone opens the public form **Report a problem [الإبلاغ عن مشكلة]** for that room, without an
account. The resident chooses a **Category**, describes **What is wrong? [ما المشكلة؟]** (at least 5 characters), the
**Bed** or **Whole room**, **The bed cannot be used**, optional name, phone and up to 3 photos, and presses **Send
report [إرسال البلاغ]**. The receipt "Thank you, your report was received" shows the request number `MR-…`; the request
appears in `/maintenance` as **New**.

![Public report form opened from a room label](images/guide/office-public-report-form.png)

A damaged or foreign code shows "This code is not recognised"; more than 10 reports a minute from one device: "Too
many reports from this device; please wait a minute and try again."

Rooms, floors and beds (and their QR tokens) are created in **Estate setup** (`/inventory/estate`: **New site**, **New
building**, **New floor** — each with an English and an optional Arabic name — **New room**, **Add beds in bulk**) or with the Structure template ([5.7](#57-data-import)).

### 5.9 Email account

**When:** before go-live, and whenever the mail server, its credentials or the sender address change.

**Where:** **Setup › System setup › Email account** (`/setup/email-account`). Only users with the *EmailSetup* permission
(administrators) see the card and the tab.

1. Switch on **Use this account for outgoing e-mail**. While it is off, the server's own mail settings apply, or mails
   are written to a pickup folder on the server when none are set; the side card **Active mail source** says which.
2. **Outgoing mail server**: **SMTP host** (for example `smtp.office365.com`), **Port** and **Security** (**STARTTLS**,
   usually port 587; **SSL/TLS**, usually 465; **None**). Choosing a security suggests the usual port. **Username** and
   **Password** when the server needs them: the password is stored encrypted and is never shown again. Leave the
   password empty on later saves to keep the stored one; tick **Remove the stored password** to drop it.
3. **Sender identity**: **From address** (required while the account is on), **From name** and an optional **Reply-to
   address**.
4. **Save** → "Email account saved". The audit log records who saved the account; the password is masked.
5. **Send test e-mail**: type an address (yours is suggested) and press **Send**. The box reports "The test e-mail was
   sent." with the time it took, or the server's answer when it failed ("Cannot reach the server …", "SMTP error (…)").
   The attempt is kept in the e-mail log either way.

![Email account](images/guide/office-email-account.png)

**Afterwards:** sign-in codes, password-reset links, notification copies and scheduled reports go through this account.

### 5.10 Email log

**When:** a user says a code or a report never arrived, or after a mail server outage.

**Where:** **Setup › System setup › Email log** (`/setup/email-log`).

The tiles count the messages **Waiting**, **Failed** and **Sent in the last 24 hours** and show the **Last sent** time.
Filter by **Status** or search by recipient, subject or error. Each row shows when it was created, the recipient, the
subject (and attachment), the **Kind** (Notification, Sign-in / password, Scheduled report, Test), the status with the
next attempt or the sent time, the number of attempts and the last error. A waiting message is retried by the system
after 1, 5 and 15 minutes and then hourly, five times in all, after which it is **Failed**. Press the subject or the
eye to read the message (the text of sign-in codes and reset links is not kept), and **Retry** on a failed or waiting
row to queue it again with a fresh set of attempts → "The e-mail is queued again; the dispatcher sends it within a
minute."

### 5.11 Notification setup

**When:** a team wants a different audience or wording for an event, a reminder should come earlier, or users should
be able to mute an event.

**Where:** **Setup › System setup › Notifications** (`/setup/notifications`). Only users with the *NotificationSetup*
permission (administrators) see it.

The page lists every event the system raises, grouped by area (Maintenance, Preventive maintenance, Movements,
Contracts, Workers, Inventory, User accounts), with an **Enabled** switch, the channels in use, who receives it and the
lead time of the "approaching" events. The switch turns an event on or off for everyone at once. Press **Edit** on a row:

1. **Delivery**: **Enabled**, **In-app**, **E-mail**. **Push** and **SMS** are listed for later and cannot be switched
   on. **Optional for users** lets each user mute the event under My notifications; a mandatory event always reaches
   its recipients. Events tied to a date show **Lead time (days)**: how many days before the date the reminder is
   raised (checked once a day).
2. **Recipients**: **People concerned** (the managers of the building, the assigned technician, the person who raised
   it, as the event allows), whole **Roles**, and **Named users** (hold Ctrl or Cmd to pick several). A user is notified
   once even when several rules match, and never about their own action.
3. **Texts**: **Subject** and **Body** in English and in Arabic (right-to-left box). The placeholders listed above the
   fields, such as `{RequestNumber}` or `{Building}`, are replaced with the event's values; a placeholder the event
   does not know is refused on save with the list of the allowed ones. Leave the Arabic text empty to send the English
   one to Arabic readers too. **Preview** renders both languages with sample values.
4. **Save** → "Notification event saved"; **Reset to defaults** puts the shipped channels, recipients, lead time and
   texts back.

![Notification setup](images/guide/office-notification-setup.png)

---

## 6. Quick reference: messages

| Message | Meaning |
|---|---|
| "MV-… executed" | the movement is done; beds and access commands updated |
| "MV-… requested; waiting for approval" | someone else must approve it under **Movements** |
| "n movement(s) executed" / "n movement(s) requested; waiting for approval" | bulk result |
| "Movement approved and executed" / "Movement rejected" / "Movement cancelled" | decision recorded |
| "You requested this movement; another user has to approve it." | self-approval is not allowed |
| "The employer has no contracted bed left. The movement is allowed as an exception: give a reason; it will need approval." | Warn policy, type an exception reason |
| "The employer has no contracted bed left and the policy blocks exceptions. Raise the contracted beds first." | Block policy |
| "More workers selected than free beds in this room." | bulk: untick workers or choose another room |
| "Request created" / "Status updated" / "Request raised" | maintenance saved |
| "Plan saved" / "Visit started" / "Visit completed" / "Visit skipped" / "Plan deactivated" | preventive maintenance |
| "Count resolved" / "n line(s) resolved" | inventory resolution saved (all lines / some lines) |
| "Command marked as done" / "Command queued for sending" | access control |
| "Contract saved" / "Employer saved" / "Worker saved" / "Document uploaded." | records saved |
| "Schedule saved" / "Report sent to …" | report schedules |
| "Settings saved" / "Role saved" / "Roles updated" / "Building access updated" / "Password changed" / "User created" / "User deactivated" | administration |
| "Access denied" — "You do not have permission to open this screen." | the screen needs a permission you do not hold |
| "Building outside your scope" | the building is not in your building access |
| "Something went wrong" | unexpected error: note the time and the screen and tell IT |

---

## 7. Revision history

$1| 9 December 2026 | Email account, e-mail log and notification setup (1.5, 2.13, 5.9–5.11): administrators enter the SMTP account under Setup › System setup (password stored encrypted, test send), every outgoing mail is listed in an e-mail log with retry, and each notification event has its own channels, recipients (roles, named users, people concerned), lead time and English / Arabic texts; users pick the language of their notifications and mute optional events under My notifications. |
| 8 December 2026 | First version, written from `docs/uat-runbook.md` (version 1.0) and checked against the running office app (demo estate, English UI, light theme); 40 screenshots in `docs/images/guide/`. |
| 8 December 2026 | Contracts by rooms (section 2.7): a contract is by beds, by a number of rooms (rooms × beds per room) or by specific rooms, which are the employer's alone while the contract runs; the movement dialog and the recommended beds follow it. |
| 9 December 2026 | Localization (2.15): every text of the office and field apps is editable in English and Arabic under Setup › System setup › Localization, without a redeploy. |
| 9 December 2026 | Inquiries (2.16): two worker inquiry forms, worker data with bed end date and worker movement history, filtered by employer, nationality and ID / Iqama expiry with an operator (>, <, =, <=, >=, !=, Between), exported to PDF and Excel in English or Arabic with a company title block, filter summary, totals and page numbers. |
| 8 December 2026 | Setup section (2.14): nationalities, worker categories, room types, maintenance request categories, asset manufacturers and models are lists the office manages (add, rename, translate, reorder, retire); employers get their own Setup screen. |
| 9 December 2026 | Pop-up forms (1.3): every dialog has the same look: icon and hint in the header, labels above the fields, a red `*` on required fields with a "* required" note in the footer, English / Arabic names side by side with the Arabic box right-to-left, sections with headings on long forms (worker, employer, contract, asset, schedule); Esc closes, Enter saves, Tab stays inside the dialog. |
| 9 December 2026 | Address card and employer contacts (2.14): buildings and employers carry a Google Maps address (search, draggable pin, Open in Google Maps) and a separate Saudi Short Address; an employer has several contacts with exactly one Primary, whose name, mobile and e-mail become the employer's contact details. |
| 9 December 2026 | Names in English and Arabic (1.3): sites, buildings, floors, employers, workers, assets, access groups, roles and users carry an English and an Arabic name; forms show both fields, lists, pickers, reports and the field app show the name of the current language and fall back to the other; the import templates take the Arabic names in optional columns. |
| 8 December 2026 | Where the app and the runbook differ, this guide follows the app: (1) resolving an inventory line "Bed occupied, expected empty" with **Confirm count** used to place the found worker in the bed without a movement record or an access-control **Grant** (observed with a demo worker, logged as defect D-025, fixed the same day): the confirmation now records a check-in, or a check-out for "Bed empty, expected occupied", like any other movement, and [2.10](#210-resolve-an-inventory-count) describes that; (2) the dashboard shows ten tiles; the runbook's "12 indicators" (T13) count the hint lines (rooms, operational capacity, occupancy %, overdue requests) as indicators; (3) the worker documents dialog deletes with a bin icon shown to Workers Edit holders, not a button labelled **Delete** (T16 step 8); (4) the Approvals settings are switches, not ticks (T02, T07); (5) the "(n Available)" count after a building name in the movement dialogs is read when the page opens and is not refreshed between movements (not in the runbook); (6) the Inventory Clerk's sidebar also lists **Estate setup** (the runbook lists sidebars only for the technician, T12 step 2); (7) the Settings page holds **ID / Iqama expiry warning (days)** (30) and **Reports** has a **Schedules** tab with **Send now** — neither is covered by the runbook. |
