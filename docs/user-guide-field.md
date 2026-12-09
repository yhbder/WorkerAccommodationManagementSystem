# Field app user guide — Workers' Accommodation Management System

CPC Holding. Version 1.0, 8 December 2026.

This guide is for the people who use the **field app** on a phone, a tablet or a Windows laptop: technicians,
inventory clerks and camp managers walking the buildings. It explains what each screen is for, how to do the daily
tasks (count a room, scan a room label, report a fault, work a request or a preventive visit) and what happens when the
connection drops. Office tasks (movements, contracts, approvals, resolving counts, administration) are in the
[office app guide](user-guide-office.md).

Screen names are given in English with the Arabic name in square brackets the first time they appear, as the app
shows them when you switch language. The screenshots were taken from the real Windows build of the app in a
phone-sized window, signed in as an administrator, with the demo estate (site `MAIN`, buildings `B1` Al Noor Building
and `B2` Al Salam Building); on your site the codes and names are your own, and a technician or clerk sees only the
buildings and buttons their role allows. Companion documents: [uat-runbook.md](uat-runbook.md) (T09–T14 and B15 cover
the field app) and [technical-design.md](technical-design.md).

Never write a password into an e-mail, a ticket, a screenshot or this guide. Refer to accounts by employee number.

---

## Contents

1. [What the app is for](#1-what-the-app-is-for)
2. [Installing, launching and choosing the server](#2-installing-launching-and-choosing-the-server)
3. [Signing in and out](#3-signing-in-and-out)
4. [Home](#4-home)
5. [Inventory: buildings, floors, rooms and the room count](#5-inventory-buildings-floors-rooms-and-the-room-count)
6. [Scan a room label](#6-scan-a-room-label)
7. [Maintenance requests](#7-maintenance-requests)
8. [Preventive visits](#8-preventive-visits)
9. [Working offline](#9-working-offline)
10. [More: settings, reports and sync](#10-more-settings-reports-and-sync)
11. [Arabic and right-to-left](#11-arabic-and-right-to-left)
12. [Troubleshooting](#12-troubleshooting)
13. [Revision history](#13-revision-history)

---

## 1. What the app is for

The field app is the pocket companion of the office web app. It talks to the same server and shows the same data,
limited to your role and your buildings.

| Role | What you do on the field app |
|---|---|
| Technician | work the maintenance requests assigned to you (start, put on hold, complete with cost, note and photos), carry out preventive visits with their checklist, report new faults |
| Inventory Clerk | walk a building and count each room bed by bed, record discrepancies, submit the count for the office to resolve |
| Camp Manager | read the dashboard figures, check buildings and rooms, report and assign requests, download reports |
| Administrator | everything above |

The bottom tab bar holds the five sections: **Home [الرئيسية]**, **Inventory [الجرد]**, **Scan [مسح]** (the round button
in the middle), **Maintenance [الصيانة]** and **More [المزيد]**. A tab you are not allowed to use opens **Access denied**
("You do not have permission to open this screen."). Back arrows in the app bar return to the previous list.

Most actions also work without a connection: they are saved on the device and sent later ([9](#9-working-offline)).

## 2. Installing, launching and choosing the server

**Installing.** IT installs the app on company phones and laptops (Android, iOS or Windows). Open it from the app list
like any other app; the Windows build opens in its own window.

**Choosing the server.** The app can talk to three servers: **Development**, **Staging** (the acceptance-test server)
and **Production** (the live system). Normal users stay on the server IT set up. Testers switch it:

1. On the sign-in screen press **Server: …** at the bottom, or, when signed in, **More → Server: …**.
2. The sheet **Server [الخادم]** ("For testers. The app signs in against the selected server.") lists the three servers
   with their addresses; the current one is ticked.
3. Press another server. The app asks "Switching to Staging signs you out and deletes the data saved on this device.
   Continue?" and, when changes are still waiting to be sent, "n pending change(s) not yet sent will be discarded."
4. **Switch server** → toast "Server changed to Staging." and the sign-in screen opens. **Cancel** keeps everything.

![Server picker](images/guide/field-02-server-picker.png)

**Common mistakes:** switching server with unsent changes (they are deleted: sync first, [10.4](#104-sync-now)); signing
in on Development or Staging with production credentials (ask IT which server to use).

**Updates.** When a newer version exists a strip "Version n is available." appears (**Dismiss** hides it). When your
version is too old the app stops on **Update required** ("This version of the app is no longer supported. Install the
latest version to continue.") with the installed and required versions, **Update now** (or "Ask IT support for the new
version of the app.") and **Check again**.

## 3. Signing in and out

### 3.1 Sign in

**When:** the first time you open the app, after signing out, or after switching server.

![Sign-in screen](images/guide/field-01-signin.png)

1. Optionally switch **English | العربية** at the top right.
2. Type your **Email or employee number [البريد الإلكتروني أو الرقم الوظيفي]** (for example `EMP1001`).
3. Type your **Password [كلمة المرور]**. The eye button shows what you typed.
4. Press **Sign in [تسجيل الدخول]**.
5. Administrators (and anyone whose account requires it) now see a second step: "Enter the 6-digit code sent to your
   e-mail". Type the six-digit code from the e-mail you received for this sign-in and press **Verify [تحقق]**.
   **Verify** stays disabled until six digits are typed. **Back to sign in** starts again.

![Second sign-in step for administrators](images/guide/field-03-signin-code.png)

**Afterwards:** **Home** opens (or the screen you were on when the app last asked you to sign in). You stay signed in
until you sign out; the app keeps your session securely on the device.

**Common mistakes**

| What happened | Message |
|---|---|
| Wrong employee number or password | "Incorrect user or password." |
| Wrong or old code at the second step | "The code is incorrect or expired." |
| Account switched off by the administrator | "This account is suspended. Contact your administrator." |
| Account past its validity date | "This account has expired. Contact your administrator." |
| No network, or the server does not answer | "No connection to the server. Check your network." |
| The server failed | "The server could not complete the sign-in. Try again." |
| A field left empty | the field is marked as required |

### 3.2 Forgotten password

1. On the sign-in screen press **Forgot password? [هل نسيت كلمة المرور؟]**.
2. Type your **Email** and press **Send instructions**. The app always answers "If that account exists, we sent
   instructions to its email address."
3. Open the e-mail and set the new password through its link (the page opens in the browser, as in the office guide
   1.2). **Back to sign in** returns to the sign-in screen.

### 3.3 Sign out

**More** → **Sign out [تسجيل الخروج]** at the bottom of the page. The sheet reads "Pending offline changes stay on this
device until you sign in again. Sign out now?" → **Sign out** (or **Cancel**). Sign out on a shared device at the end of
your shift.

![Sign-out confirmation](images/guide/field-06-sign-out.png)

## 4. Home

**When:** when you open the app, to see the figures for your buildings and jump into a building.

**Where:** **Home** tab.

![Home](images/guide/field-04-home.png)

- The header greets you ("Welcome, …") with today's date (and the Hijri date under it when **Show Hijri dates** is on,
  [10.1](#101-language-appearance-hijri-dates)). The round arrow at the top right reloads the figures.
- When changes are waiting to be sent, a card **Pending: n** ("Reports and requests waiting to be sent") appears; it
  opens **Pending sync** ([10.4](#104-sync-now)).
- **Overview [نظرة عامة]** (users with Dashboard View) shows six tiles: **Occupancy rate**, **Available beds** (with
  **Total beds**), **Beds under maintenance**, **Open maintenance requests** (with **Overdue**), **Operational
  capacity** and **Expected check-outs**. They are the same live figures as the office dashboard. Offline the last
  figures stay on screen; if none were loaded yet the card reads "Dashboard figures are unavailable offline."
- **My buildings [مبانيّ]** lists your buildings with "occupied / total beds · n rooms" and an occupancy chip. Press a
  building to open its floors ([5.2](#52-floors-and-rooms)).

## 5. Inventory: buildings, floors, rooms and the room count

### 5.1 Buildings

**Where:** **Inventory** tab → **Buildings**.

![Buildings](images/guide/field-05-inventory-buildings.png)

Each row shows the building code, its name, the site, the number of rooms and "occupied / total beds", with the
occupancy chip. While online the list is live; it is also saved on the device.

**Saving a building for offline use.** There is no separate download button: every building, floor and room you open
while online is saved on the device (beds, workers expected in them, room QR codes). Before you go into an area without
coverage, open each building you will work in once while online. A building never opened online shows **No saved
data** — "This building has not been opened while online yet. Connect to the network to load it."

### 5.2 Floors and rooms

1. Press a building. The app bar shows the building name and "site · occupied / total beds"; the list shows each
   **Floor** with its rooms and beds, and a chip "counted / total" once counting has started on that floor (green when
   complete).
2. Press a floor. Type in **Search** to find a room number. Each room shows "Room 202 · Standard", the capacity and
   "Counted: x / y"; a red chip with a triangle gives the number of discrepancies recorded, a green tick a room fully
   counted, otherwise the room's state.
3. Press a room to count it (needs Inventory Edit; technicians use Scan or Maintenance instead).

When the office has entered the building's address, a **Location** row sits above the floors. Press it: a sheet shows
the pin on Google Maps, the address and the Short Address, and **Open in Google Maps** hands the place to the Google
Maps app for directions. The map needs a connection and the Google Maps key the office enters under **Settings ›
Google Maps** in the office app (the field app fetches it from the server; nothing is typed on the device). Without
the key, or offline, the sheet says so and the address and the button still work.

![Floors of a building](images/guide/field-07-inventory-floors.png)

![Rooms of a floor](images/guide/field-08-inventory-rooms.png)


When the saved copy of the building is older than 24 hours a yellow box warns: "The data you are counting against is
older than 24 hours. Connect to the network to refresh it before submitting."

### 5.3 Count a room

**When:** during an inventory walk; one count per room.

**Where:** a room page (`Room 202`, building name under it), or **Scan** → **Count beds in this room**.

![Room count](images/guide/field-09-room-count.png)


1. Read the header: "0 of 4 beds counted" and **Capacity**. Each bed is a tile with its code, an icon and colour for the
   expected state and the name of the worker expected in it. The legend explains the five states — **Available**,
   **Occupied**, **Reserved**, **Under maintenance**, **Out of service** — and **Counted**.
2. Press a bed. The sheet "Bed C" shows:
   - **Expected [المتوقع]**: the state (and worker with employee number) the system holds;
   - **Observed [الفعلي]**: five buttons, preselected with the expected state — press what you actually see;
   - **Discrepancy [الفرق]**: **No discrepancy**, **Bed empty, expected occupied**, **Bed occupied, expected empty**,
     **Different worker in bed**, **Bed damaged**, **Bed missing**, **Other**;
   - **Employee number found in bed** (only for **Bed occupied, expected empty** and **Different worker in bed**): the
     number on the worker's card;
   - **Note**.
   Press **Save [حفظ]**. If you changed **Observed** but left **No discrepancy**, the app picks the discrepancy itself
   (empty / occupied / other).

![Bed sheet](images/guide/field-10-bed-sheet.png)

3. The tile is marked counted (a red marker when it carries a discrepancy) and the header count goes up.
4. For every bed that matches, press **All as expected [الكل مطابق]**: the beds not yet counted are counted as expected.
5. Optionally type a room **Note**, then press **Submit room [إرسال الغرفة]**.

**Afterwards:** toast "Room count submitted" and the floor list opens again. The count goes to the server through the
sync queue (straight away when online, later when offline: [9](#9-working-offline)); on the floor list the room shows
"Counted: 0 / n" again because the observations have left the device with the count. The office resolves the
discrepancies on the web (office guide 2.10).

**Common mistakes**

| What happened | Message |
|---|---|
| **Submit room** with no bed counted | the button stays disabled; "Count at least one bed first" |
| Saved copy older than 24 hours | "The data you are counting against is older than 24 hours. Connect to the network to refresh it before submitting." — connect, reopen the building, count again |
| Wrong employee number typed for a worker found in a bed | the office cannot confirm the line; it is resolved on the web |

## 6. Scan a room label

Every room door carries a QR label printed from the office app. Under the code the label shows the room's code, for
example `B1-202-C5857368`. Scanning (or typing) it opens the room so you can report a fault or count it.

**Where:** the round **Scan** button in the middle of the tab bar (users with Maintenance View).

**On a phone or tablet**

1. Press **Scan room code [مسح رمز الغرفة]** ("Point the camera at the QR code on the room door to open the room or report
   an issue."). Allow camera access the first time.
2. Hold the camera over the label until it is read.

**Typing the code (every device; the only way on Windows)**

1. On a phone press **Type the code instead [اكتب الرمز بدلًا من ذلك]**. On Windows there is no camera scanning: the page
   says "Camera scanning is not available on Windows. Type the code printed under the QR code on the room door." and
   shows the field directly.
2. In **Room code or link printed under the QR code** type the code (for example `B1-202-C5857368`) or paste the full
   link of the label.
3. Press **Find room [بحث عن الغرفة]** or Enter.

![Scan page on Windows with a typed code](images/guide/field-11-scan-typed.png)


**Afterwards:** the card **Scanned room** shows the room number, the building (code) and the floor, with:

- **Report an issue [الإبلاغ عن مشكلة]** (Maintenance Edit) — opens **New maintenance request** with the building and
  room already filled ([7.3](#73-report-a-new-fault));
- **Count beds in this room [جرد أسرّة هذه الغرفة]** (Inventory Edit) — opens the room count ([5.3](#53-count-a-room));
- **Scan another code**.

![Scanned room](images/guide/field-12-scan-result.png)


Offline, the room is found in the saved buildings.

| What happened | Message |
|---|---|
| The text is not a room code (too short, spaces, other characters) | "That is not a room code" |
| The code is unknown, or the building is not saved on the device and you are offline | "Room not found. Open the building once while online, or connect to the network." ([5.1](#51-buildings)) |
| Camera refused | "Camera access was denied" — allow it in the phone settings, or type the code |

## 7. Maintenance requests

### 7.1 The request list

**Where:** **Maintenance** tab. The first switch chooses **Requests [الطلبات]** or **Preventive [الوقائية]** (the red
number on **Preventive** counts visits due today or overdue); the second chooses **Assigned to me [المسندة إليّ]** or
**All [الكل]**.

![Request list](images/guide/field-14-maintenance-list.png)


- Technicians start on **Assigned to me**; everyone else starts on **All**. An empty **Assigned to me** reads "No
  requests assigned to you — Work appears here once a request is assigned to you." with **Show all requests**.
- Each row: category icon, request number and description, "building / room · priority · Due date", a red **Overdue**
  when past due, and the status chip (**New**, **Assigned**, **In progress**, **On hold**, **Completed**,
  **Cancelled**).
- **Load more** at the bottom fetches the next 50. On a tablet or a wide window the list becomes a table with **Open**
  buttons.
- The round arrow reloads. When the list comes from the device instead of the server a grey line says "Showing saved
  data from n min ago".

**Filters.** The funnel icon opens **Filters [تصفية]**: **Status**, **Building**, **Overdue** → **Apply**; **Clear** removes
them. The funnel turns blue while a filter is on.

![Filters](images/guide/field-15-filters.png)


### 7.2 Open a request

Press a row. The page shows the request number (app bar) with building / room, the chips (status, priority, **Overdue**,
**Affects bed availability**, and the yellow **Pending sync** chip when a change of yours is still waiting to be sent),
the description, **Category**, **Asset**, **Building**, **Room** (and bed), **Reported** (time and by whom), **Due**,
**Technician** (or **Unassigned**), **Repair cost**, the **Photos** and the **History [السجل]** (newest first, each line
with time, person, status and text such as "Assigned to …", "Bed D set to under maintenance").

![Request detail](images/guide/field-16-request-detail.png)


### 7.3 Report a new fault

**When:** you find a fault that has no request yet.

**Where:** **Maintenance** → **Requests** → the round **+** button (bottom right), or **Scan** → **Report an issue**.

1. **Building** (filled when you came from Scan).
2. **Room**: press the field and pick the room in the list (**Search** filters by number). Optional.
3. **Category** (Electrical, Plumbing, Air conditioning, Furniture, Civil works, Cleaning, Other) and **Priority** (Low,
   Normal, High, Urgent).
4. **Description**.
5. **Affects bed availability [يؤثر على توفر السرير]** when the room cannot be used ("The bed or room is moved to Under
   Maintenance and operational capacity is updated.").
6. **Photos**: the camera button takes a photo, the pictures button picks one from the gallery; × removes one (up to 5).
7. **Submit [إرسال]**.

![New maintenance request opened from Scan](images/guide/field-13-new-request.png)


**Afterwards:** toast "Request created" and the new request opens with status **New**. The office assigns it (or you do,
[7.4](#74-update-the-status)).

Offline: "Saved offline. It will be sent when you are back online." and the list opens; the request is created when the
queue is sent. Photos need a connection: "Photos are only uploaded while online; the request was saved without them."
— add them later with a status update.

### 7.4 Update the status

**When:** you start a job, pause it, finish it, or assign it (managers).

1. Open the request and press the pencil in the app bar (it is not shown on **Completed** or **Cancelled** requests, nor
   to users without Maintenance Edit).
2. The sheet **Update status [تحديث الحالة]** proposes the next step (New → **Assigned**, Assigned → **In progress**,
   otherwise **Completed**). Change **Status** if needed: **Assigned**, **In progress**, **On hold**, **Completed**,
   **Cancelled**.
3. For **Assigned** choose the **Technician**. For **Completed** type the **Repair cost [تكلفة الإصلاح]** (optional).
4. Type a **Note** saying what was done or why, and add up to 3 **Photos**.
5. **Save**.

![Update status](images/guide/field-17-update-status.png)

**Afterwards:** toast "Status updated"; the history gains the line. **Completed** or **Cancelled** releases the bed and
the asset that were held. Offline: "Status change saved offline", the page shows the new status with the yellow
**Pending sync** chip until the queue has sent it. A change the server refuses (for example a status that is not
allowed from the current one) shows its reason, or "The request was rejected".

**Common mistakes:** choosing **Cancelled** for a job waiting for parts (use **On hold**); completing without a note.

## 8. Preventive visits

**Where:** **Maintenance** → **Preventive**. The list shows open visits (scheduled or in progress) with the plan title,
building / room or asset tag, category, due date, **Overdue** in red, the checklist progress ("1/3") and the status chip.
**Assigned to me** / **All** and **Filters** work as for requests; the status filter offers **Open visits** (default),
each status, or **All**. Visits are created by the system from the plans the office sets up; you never create one.

![Preventive visits](images/guide/field-18-preventive-list.png)


1. Press a visit. The page shows the status, **Overdue**, the frequency (for example "Monthly"), the plan description,
   **Category**, **Building**, **Room** / **Asset**, **Due**, **Technician**, and later **Started**, **Completed** or
   **Skipped**, and **Next due**.
2. **Start [بدء]** at the bottom → "Visit started"; status **In progress**.
3. Tick each **Checklist [قائمة الفحص]** item as you do it (done items are struck through; the counter shows "2/3") and
   type **Notes**.
4. **Complete [إنجاز]** → "Visit completed". The next visit is created and shown under **Next due**.
5. A visit that cannot be done: once started, **Skip [تجاوز]** replaces **Start**; type the **Reason for skipping** and
   press **Skip** → "Visit skipped".
6. Found a defect? **Raise a request [رفع طلب صيانة]** ("Found a defect during this visit? Open a corrective request
   linked to it.") opens the new-request form with "This request is raised from a preventive visit; building and
   category come from its plan."; fill room, priority, description and submit. The visit then shows the linked `MR-…`
   chip.

![A visit in progress with its checklist](images/guide/field-19-preventive-visit.png)

Offline every action is saved ("Saved offline. It will be sent when you are back online.") and the visit shows
**Pending sync**. An empty **Assigned to me** list reads "No preventive tasks assigned to you" with **Show all visits**.

## 9. Working offline

The app keeps working when the network drops or the server does not answer. One strip under the app bar tells you
which situation you are in; press it to open **Pending sync**.

| Strip | Meaning |
|---|---|
| **Offline [غير متصل]** … **Changes will sync when back online** | the device has no network |
| **Server not reachable [تعذر الوصول إلى الخادم]** … **Changes will sync when back online** | the network is up but the server does not answer |
| … **Pending: n** at the right | n changes are waiting to be sent |
| **Pending: n** (with an arrow) or **Syncing: n** | you are online and the queue is being sent |
| **Showing saved data from n min ago** | the screen shows the copy saved on the device |

![Request list from saved data while the server is unreachable](images/guide/field-24-offline-list.png)

![A request opened from saved data](images/guide/field-23-offline-detail.png)


What works offline:

- **Inventory** and **Scan**: buildings, floors, rooms and room labels you opened while online; room counts are queued.
- **Maintenance**: lists and requests you opened while online (with "Showing saved data from …"); new requests, status
  changes and preventive actions are queued and marked **Pending sync**. Photos are not sent offline.
- **Home**: the last figures. **Reports**: need a connection (**Download** is disabled offline).

![A status change saved offline: Pending sync chip and Pending: 1 in the strip](images/guide/field-25-pending-chip.png)

A list or request never opened while online shows **Could not load data** ("You are offline. This list needs a
connection.") with **Retry**.

**Sending the queue.** Queued changes are sent in the order they were made: as soon as the network comes back or the
server answers again, when you press **Sync now**, and automatically every 45 seconds while something is pending. Each
change carries a key so that a retry never creates a second request or count. See [10.4](#104-sync-now) for changes that
need your attention.

## 10. More: settings, reports and sync

**Where:** **More** tab. The header shows your name and roles, and **My buildings** (`*` = all buildings).

![More](images/guide/field-20-more.png)


### 10.1 Language, appearance, Hijri dates

- **Language [اللغة]**: **English** | **العربية**. The app reloads on **Home** in the chosen language ([11](#11-arabic-and-right-to-left)).
- **Appearance [المظهر]**: **System** (follows the device), **Light**, **Dark**.
- **Show Hijri dates [عرض التاريخ الهجري]**: "Umm al-Qura calendar shown next to Gregorian dates", with today's Hijri date
  as an example. When on, the Hijri date appears under the date on Home and under **Reported**, **Due** and **Next due**
  on requests and visits.

All three choices are kept on the device.

### 10.2 Server

**Server: Development** with its address opens the server picker ([2](#2-installing-launching-and-choosing-the-server)).

### 10.3 Download a report

**Where:** **More** → **Download report [تنزيل تقرير]** ("Occupancy, maintenance, inventory and workers as PDF, Excel or
CSV"; users with Reports Print / export).

1. Pick a report. The list contains only the reports your role may export (an administrator sees all eleven): Daily
   access grants and revokes, Accommodation history, Asset register, Employer contracts, Expected check-outs, Inventory
   discrepancies, Maintenance requests, Movements, Bed occupancy, Preventive maintenance, Worker roster.

![Reports](images/guide/field-21-reports.png)


2. Fill the parameters in the sheet (**Building** or **All buildings**, **Status**, **From date** / **To date** — "Tap to
   choose a date", switches such as **Overdue only**). Parameters that need a person or a count to be picked from a list
   (technician, a single inventory count) are only offered on the web.
3. Choose the **Format [الصيغة]**: **PDF**, **Excel** or **CSV**, and press **Download [تنزيل]**.

![Report parameters](images/guide/field-22-report-sheet.png)


**Afterwards:** toast "Report ready: occupancy-….pdf" and the device opens or shares the file. If the server cannot build
it: "The report could not be produced". No reports listed: "No reports available — Your role has no report permissions,
or the server did not answer." with **Retry**.

### 10.4 Sync now

**Where:** **More** → **Sync now [مزامنة الآن]** (the line reads "Everything is synced" or "Pending: n"), or any offline
strip, or the **Pending** card on Home. The page is called **Pending sync [المزامنة المعلقة]**.

![Pending sync with one queued status change](images/guide/field-26-pending-sync.png)


- Each waiting change is listed as "kind · summary", for example "Inventory report · B1 / 202: 4 beds", "Status change ·
  MR-2026-0003: Completed", "New maintenance request", "Start / Complete / Skip preventive visit", "Request from
  preventive visit", with **Created** (how long ago), **Attempts** and the last error.
- The round arrows at the top right send the queue now (disabled while offline).
- A change marked with a red triangle **needs attention**: the server refused it, or it failed 8 times. **Retry** sends
  it again; **Discard** deletes it from the device (the change is lost — note what it was first).
- With nothing waiting: "Everything is synced — No pending operations".

Pending changes stay on the device when you sign out and are sent after you sign in again; they are deleted when the
server is switched.

## 11. Arabic and right-to-left

Switching to **العربية** reloads the app on **Home** right-to-left: the tab bar is mirrored (**الرئيسية** at the right,
**المزيد** at the left), back arrows point the other way, bottom sheets and lists are Arabic. Codes stay left-to-right:
employee numbers, bed codes, room numbers, request numbers (`MR-2026-0001`) and room codes. Names come in your language:
buildings, floors, employers, workers, assets and roles carry an English and an Arabic name entered in the office app,
and the app shows the Arabic one when it exists and the English one otherwise (lists fetched while in English keep
the English names of related rows until they are refreshed). Descriptions typed in English and some history lines
from the server stay in English. Switch back with
**المزيد → اللغة → English**.

![Home in Arabic](images/guide/field-27-arabic-home.png)

![Request list in Arabic](images/guide/field-28-arabic-maintenance.png)


## 12. Troubleshooting

| Problem | What to do |
|---|---|
| Cannot sign in: "Incorrect user or password." | check the employee number; use **Forgot password?**; after repeated failures the account is locked for 15 minutes — wait or ask the administrator |
| Cannot sign in: "No connection to the server. Check your network." | check Wi-Fi or mobile data; check **Server:** at the bottom of the sign-in screen is the one IT gave you |
| The code step says "The code is incorrect or expired." | press **Back to sign in** and sign in again to get a new code |
| **Could not load data** with **Retry** | the server did not answer and nothing is saved for this screen ("The server did not answer and nothing is saved on this device yet."); reconnect and press **Retry** |
| "Room not found. Open the building once while online, or connect to the network." | open the building once while online, then scan again |
| **No saved data** on a building | the building was never opened while online on this device |
| A request or visit keeps the yellow **Pending sync** chip | it is waiting in the queue; open **More → Sync now**; it is sent automatically every 45 seconds once the server answers |
| A red triangle on **Pending sync** | the change was refused or failed 8 times; read the error, press **Retry**, or **Discard** it and redo it online |
| "The data you are counting against is older than 24 hours…" | connect, reopen the building so it is refreshed, then count and submit |
| **Something went wrong** | "The error was recorded and will be sent to the server the next time the app starts." Restart the app; tell IT the time and the screen |
| **Update required** | install the new version (**Update now**) or ask IT support |

---

## 13. Revision history

| Date | What changed |
|---|---|
| 8 December 2026 | First version, written from the field-app pages in `src/Accommodation.Mobile`, `docs/uat-runbook.md` (1.2, T09–T14, B15) and the running Windows build (Development server, demo estate, administrator account, English UI, light theme except the sign-in and offline screens). Screenshots in `docs/images/guide/field-*.png`. |
| 8 December 2026 | Where the app and the runbook or earlier notes differ, this guide follows the app: (1) the typed-code link reads **Type the code instead**; (2) there is no separate "download building" action: a building is saved on the device when it is opened online. Two app texts were corrected while writing it: the second sign-in step said "from your authenticator app" although the code is e-mailed, and "Room not found" asked for a download that does not exist. |
| 9 December 2026 | Building **Location** row on the floors page (§5.2): map pin, address, Short Address and Open in Google Maps; the Google Maps key comes from the server's Settings, not from the app. |
| 9 December 2026 | Names in both languages (§11): building, floor, employer, worker, asset and role names are shown in Arabic under the Arabic UI when the office entered an Arabic name, else in English. |
