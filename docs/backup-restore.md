# Backup and restore — the Accommodation database and attachments

Workers' Accommodation Management System, CPC Holding. This document closes the "daily backups and tested restore"
item of phase 11 in [technical-design.md](technical-design.md) (section 9) and replaces the one-line `sqlcmd`
suggestion in `README.md` (Deployment › What to know before going live). It describes what the three scripts in
`deploy/` do, how to schedule them, how to restore — for a check and during an incident — and what the quarterly
restore test records.

Status: 8 December 2026. Both scripts were run end to end on LocalDB (section 8). Nothing has been scheduled on a CPC
server yet; the open choices for operations are in section 9.

| Script | Purpose |
|---|---|
| `deploy/Backup-Accommodation.ps1` | One backup set: full database backup (verified), optional transaction-log backup, copy of the attachments folders, retention, one log line. |
| `deploy/Restore-Accommodation.ps1` | Restores a set to any database name (side by side, or over the live database with `-Replace`) and the attachments to any folder. |
| `deploy/Register-AccommodationBackupTask.ps1` | Registers the daily Task Scheduler job (and an optional every-N-minutes log-backup job). |

All three are PowerShell 7 scripts with no module dependency (`System.Data.SqlClient` from the runtime; `robocopy`
when present). They use Windows authentication only and never take, print or store a password or connection string.

---

## 1. What is backed up and where

| What | Source | In the set as | Notes |
|---|---|---|---|
| Database | `CpcAccommodation` on the production instance | `<Database>.bak` | `BACKUP DATABASE ... WITH CHECKSUM, INIT, FORMAT` (+ `COMPRESSION` on Standard/Enterprise; Express, Web and LocalDB do not support it and the script omits it after reading `SERVERPROPERTY('EngineEdition')`). Verified with `RESTORE VERIFYONLY ... WITH CHECKSUM`. |
| Transaction log | same database, FULL recovery model only | `<Database>_log_yyyyMMdd_HHmmss.trn` | `-WithLog` right after the full backup; `-LogOnly` runs add further files to the newest set. Each is verified. Under the SIMPLE model the step is skipped with a warning. |
| Photos | `Attachments:RootPath` (`Attachments__RootPath`), served under `/files` | `attachments\` or `attachments.zip` | Maintenance and inventory photos, `yyyy/MM/<id>.<ext>`. Checked by file count and total bytes (zip: entry count). |
| Worker documents | `<Attachments:RootPath>-private` | `attachments-private\` or `attachments-private.zip` | Private sibling of the photo folder, streamed through an authorised endpoint; included automatically when the folder exists. |
| Manifest | — | `manifest.json` | Database, edition, recovery model, file names, sizes, time taken. |

One run makes one **set folder** `<BackupRoot>\<Database>_yyyyMMdd_HHmmss\` holding all of the above, and appends one
line to `<BackupRoot>\backup.log` (`OK ...` with sizes and duration, or `FAIL ... error=...`). A run that fails after the
set folder was created renames it to `<set>.failed`; such a folder is never used by `-LogOnly`, never counted as a
good set, and is aged out by retention like the others.

**Not in the set, and must exist elsewhere before a rebuild:** `appsettings.Production.json` of both sites (copied from
`deploy/*.example.json` and edited on the server), the environment variables listed in `README.md` (`ConnectionStrings__Default`,
`Jwt__SigningKey`, `Email__Password`, `AccessControl__ApiKey`, ...), the web app's data-protection key ring
(`DataProtection__KeysPath`; without it every signed-in browser is signed out after a web rebuild, nothing else is lost),
and the TLS certificates. Keep the settings files and the key-ring folder in the server-level file backup; keep the
secrets in the secret store they came from. The JWT signing key is the one value that cannot be regenerated without
signing every user out, so make sure it is recorded.

---

## 2. Schedule and retention

| Job | When | Command (registered by `Register-AccommodationBackupTask.ps1`) |
|---|---|---|
| Full set | daily, 02:00 server time (`-At`) | `Backup-Accommodation.ps1 -ServerInstance ... -Database CpcAccommodation -BackupRoot ... -AttachmentsPath ... -RetentionDays 14 [-WithLog] [-ZipAttachments]` |
| Log backup (optional) | every 15 minutes (`-LogEveryMinutes 15`), FULL recovery model only | `Backup-Accommodation.ps1 ... -LogOnly` |

- **Retention** (`-RetentionDays`, default 14) deletes set folders whose timestamp is older than N days — only after a
  successful full backup, so a broken night never removes the sets that still exist, and only folders named
  `<Database>_yyyyMMdd_HHmmss` or `...failed`. Nothing else under the backup root is touched.
- **Point-in-time recovery** needs the FULL recovery model (`ALTER DATABASE [CpcAccommodation] SET RECOVERY FULL`) and
  the log job; then the loss after an incident is at most the log interval. Under SIMPLE the loss is up to one day. The
  log job must keep running: under FULL, a database whose log is never backed up grows its log file without bound.
- **Size.** The 8 December volume test (design document, section 11) put a realistic estate at about 300 MB of data;
  a full backup of that is well under 100 MB compressed (or roughly the data size on Express). Photos dominate: budget
  the photo folder's size per set, or use `-ZipAttachments` (photos compress little, so the gain is a single file per
  set, not space). Fourteen daily sets of a 2 GB attachments folder are 28 GB of backup disk.
- **Off-site copy.** The scripts write to one folder. Copy that folder off the server (a second machine, a file share
  in another building, or object storage) with the tooling CPC already uses for file backups — the set folders are
  plain files and the `manifest.json` names what belongs together. A backup on the same disk as the database is not a
  backup against a disk failure.

### Setting it up

1. Create the backup root (local disk when SQL Server runs on the same machine, otherwise a UNC share that both the
   SQL Server service account and the task account can write to; the `.bak` is written by SQL Server itself).
2. Grant the permissions in section 3.
3. In an elevated PowerShell 7 on the server:

   ```powershell
   pwsh ./deploy/Register-AccommodationBackupTask.ps1 -At 02:00 -RunAs 'CPC\svc-accommodation-backup' -LogonType S4U `
       -ServerInstance 'SQLHOST\ACCOMMODATION' -Database CpcAccommodation -BackupRoot 'D:\Backups\Accommodation' `
       -AttachmentsPath 'D:\CpcAccommodation\attachments' -RetentionDays 14 -WithLog -LogEveryMinutes 15
   ```

   `-LogonType S4U` runs whether the account is logged on or not and stores no password, but cannot reach network
   shares; for a UNC backup root use a gMSA or a virtual account with `-LogonType ServiceAccount`. The four main values
   can also come from the environment variables `ACCOMMODATION_SQL_SERVER`, `ACCOMMODATION_SQL_DATABASE`,
   `ACCOMMODATION_BACKUP_ROOT` and `ACCOMMODATION_ATTACHMENTS_PATH`; the registration script resolves them and writes
   the values into the task so it does not depend on the scheduler's environment.
4. Run it once by hand (`Start-ScheduledTask -TaskName 'Accommodation backup'`), then read `backup.log`: one `OK` line
   with the `.bak` size, the attachments count and the duration. `Get-ScheduledTaskInfo` must show `LastTaskResult 0`.
5. Put the `backup.log` under monitoring: a day without an `OK` line, or any `FAIL` line, is an alert (section 7).

---

## 3. Required permissions

| Account | Needs | Why |
|---|---|---|
| Task Scheduler principal (`-RunAs`) | SQL login with `db_backupoperator` on `CpcAccommodation` (or `sysadmin`); `VIEW SERVER STATE` is not needed | `BACKUP DATABASE`, `BACKUP LOG`, `RESTORE VERIFYONLY`, reading `sys.databases` |
| Task Scheduler principal | Read on the attachments folders; modify on the backup root | copies the folders, writes `backup.log`, `manifest.json`, deletes aged sets |
| SQL Server service account | Modify on the backup root | SQL Server writes the `.bak`/`.trn` files itself, as its own service account, at the path the script passes |
| Whoever restores | `dbcreator` for a side-by-side copy; `sysadmin` (or `db_owner` of the existing target plus `CREATE DATABASE`) for `-Replace`; modify on the attachments target; the SQL service account needs modify on `-DataPath` | `RESTORE DATABASE ... WITH MOVE`, `ALTER DATABASE ... SET SINGLE_USER` |

The API's own account (`ConnectionStrings__Default`) is not involved in backups and does not need any of this.

---

## 4. Restore: the two shapes

`Restore-Accommodation.ps1` prints its plan first (source, what the backup contains and when it was taken, the target
name, every `MOVE` clause, whether `REPLACE` will be used, the attachments source and target) and does nothing more with
`-WhatIf`. It never prompts: an existing target database or a non-empty attachments folder is an error unless `-Replace`
is given, and the check happens before anything is touched. Data and log files are named after the **target** database
(`<Target>.mdf`, `<Target>_log.ldf`) in `-DataPath` (default: the instance's default data and log folders), so a copy
next to the live database never collides with its files. With `-Replace` over an existing database the files of that
database are reused.

### 4.1 Side-by-side copy (a check, an audit question, "what did this look like last Tuesday")

```powershell
pwsh ./deploy/Restore-Accommodation.ps1 -ServerInstance 'SQLTEST' `
    -BackupSet 'D:\Backups\Accommodation\CpcAccommodation_20261208_020000' `
    -TargetDatabase CpcAccommodation_RestoreCheck -DataPath 'D:\RestoreCheck\data' `
    -AttachmentsTarget 'D:\RestoreCheck\attachments' -CheckDb
```

Add `-NoLogs` to stop at the full backup, or let the `.trn` files in the set be applied in name order (the default). Then
point a test API at it, with nothing that writes to the live system:

```
ConnectionStrings__Default=Server=SQLTEST;Database=CpcAccommodation_RestoreCheck;Trusted_Connection=True;TrustServerCertificate=True
Attachments__RootPath=D:\RestoreCheck\attachments
Database__MigrateOnStartup=false   Seed__Enabled=false
Notifications__DispatcherEnabled=false   AccessControl__DispatcherEnabled=false   AccessControl__UseStub=true
Email__Host= (empty; mails go to Email__PickupDirectory)
```

and run the post-restore check (section 5). Drop the copy afterwards (`DROP DATABASE`, delete the folder) or keep it
while the question is open; it is not touched by the nightly job.

### 4.2 Full replacement during an incident (corrupted database, failed migration, bad import, disk lost)

1. **Stop writes.** Stop the API site (IIS: stop the app pool; Kestrel: stop the service). The web app can stay up — it
   only shows an error page while the API is down. Note the time and what happened in the incident log.
2. **Protect the evidence.** If the live database is still readable, take one more set of it *now*
   (`Backup-Accommodation.ps1 -WithLog`, to a different `-BackupRoot` if space is tight) so nothing is lost by the
   restore itself; under FULL recovery that log backup captures the minutes since the last scheduled one.
3. **Pick the set.** Newest `OK` line in `backup.log` before the incident; for a bad import or a wrong bulk action, the
   set *before* the action and, under FULL recovery, only the `.trn` files up to that time (`-LogBackups` with an explicit
   list, or move the later ones out of the set folder).
4. **Restore over the live database and folder:**

   ```powershell
   pwsh ./deploy/Restore-Accommodation.ps1 -ServerInstance 'SQLHOST\ACCOMMODATION' `
       -BackupSet 'D:\Backups\Accommodation\CpcAccommodation_20261208_020000' `
       -TargetDatabase CpcAccommodation -AttachmentsTarget 'D:\CpcAccommodation\attachments' -Replace -CheckDb
   ```

   `-Replace` drops the remaining connections (`SINGLE_USER WITH ROLLBACK IMMEDIATE`), restores `WITH REPLACE`, applies
   the log backups, brings the database back to `MULTI_USER`, and copies the attachments over the live folder. Files
   that were uploaded after the backup stay on disk (nothing is deleted) but have no database row; they are harmless
   and can be removed later.
5. **Start the API** and run the post-restore check (section 5). `GET /health/ready` must answer `Healthy`.
6. **Tell the users** what was lost: everything between the backup (or the last log backup) and the incident has to be
   re-entered — movements, maintenance updates, uploads. The audit log of the restored database ends at the backup time;
   the next sign-ins start a new chapter.
7. **Record** in the incident log: set used, the restore's `restore.log` line (it holds target, source, logs applied,
   duration), who approved the data loss, when the API came back.

### 4.3 Moving to a new server

Same as 4.2 without `-Replace`: restore the set on the new instance under the production name, copy the attachments
to the new folder, deploy the two sites from `deploy/publish.ps1`, set the environment variables and
`appsettings.Production.json` from the server-level backup (section 1), and run the post-restore check. `Jwt__SigningKey`
must be the old one or every mobile device signs in again.

---

## 5. Post-restore check (ten minutes)

Against the restored database and attachments, with the API started as in 4.1 (or the live API after 4.2):

| # | Step | Expected |
|---|---|---|
| 1 | `GET /health/ready` | `Healthy` |
| 2 | Sign in as an administrator (web app, or `POST api/auth/login` → `POST api/auth/mfa`) | Tokens issued; MFA mail lands in the pickup folder (test) or the inbox (live) |
| 3 | Open the dashboard | The twelve indicators show the numbers of the backup time; compare "workers housed" and "open requests" with the last figures known before the incident |
| 4 | Open a maintenance request that has a photo (the newest with a photo before the backup) | The photo renders; its `GET /files/yyyy/MM/<id>.<ext>` answers 200 with the right size |
| 5 | Open a worker who has a document under Workers › Documents | The document downloads (this exercises the private folder) |
| 6 | Look for the newest movement, request or upload *before* the backup time and the first *after* it | The former is present, the latter absent — that is what the backup time means |
| 7 | Side-by-side copy only: nothing was written to the live system (no notification mails sent, access-control dispatcher off) | `Notifications__DispatcherEnabled=false`, `AccessControl__DispatcherEnabled=false` were set |

Step 4 and 5 fail in the same way when the attachments were restored to a folder other than the one in
`Attachments__RootPath`: the rows exist, the files answer 404. Fix the setting, not the data.

---

## 6. Quarterly restore test

Before go-live and then once a quarter (first working week of January, April, July, October), the operations owner
restores the newest set side by side (4.1) on the **test** SQL instance with `-CheckDb`, starts a test API against it and
runs section 5. A backup that was never restored is not a backup. Record, in the operations log and in the table below
in this document (newest first):

| Date | Set (name) | `.bak` size | Attachments (files, size) | Restore time | CHECKDB | Section 5 result | Tester |
|---|---|---|---|---|---|---|---|
| 2026-12-08 | LocalDB rehearsal (section 8) | 10.3 MB | 2 files 80 KB + 1 private document 12 KB | 2 s database, 2 min 7 s CHECKDB, under 1 s attachments | clean | all seven steps pass | engineering |

Also record anything that had to be looked up, asked or guessed — that is the gap to close in this document before the
next quarter.

---

## 7. If a backup or a restore fails

| Symptom | Where to look | What to do |
|---|---|---|
| No line in `backup.log` for a day | Task Scheduler › History of "Accommodation backup"; `Get-ScheduledTaskInfo` | The task did not start (server off, account locked or password changed, task disabled). Run it by hand, fix the trigger or the principal. A missed night is one day of exposure, not a data loss: take a set by hand now. |
| `FAIL ... error=Cannot open backup device` / `Operating system error 5` | the error text | SQL Server's service account cannot write to the backup root. Grant it modify, or move the root. |
| `FAIL ... error=Login failed` / `The server was not found` | the error text | The task account has no SQL login or the instance name changed. Grant `db_backupoperator`; check `ACCOMMODATION_SQL_SERVER` / the task's arguments. |
| `FAIL ... RESTORE VERIFYONLY` / checksum error | the error text; `.failed` folder | The backup file is damaged or the disk is failing. Run `DBCC CHECKDB` on the live database, check the disk, take another set to a different disk. Do not delete the `.failed` folder until the next good set exists. |
| `FAIL ... Copy of ... differs` / robocopy exit code 8 or more | the error text | A file changed or was locked during the copy, or the destination is full. Re-run; if it persists, check free space and antivirus exclusions on the attachments folder. |
| Backup `OK` but suddenly much smaller | `manifest.json` of the two sets | Compare `backupBytes` and the attachments count with the previous night. A shrinking database or folder is an incident, not a success. |
| Restore: `already exists ... pass -Replace` | — | Expected protection. Use another name for a check; use `-Replace` only when overwriting is the intent. |
| Restore: `Exclusive access could not be obtained` | — | Something re-connected after `SINGLE_USER`. Stop the API (and SQL Agent jobs or SSMS sessions on that database) and run again. |
| Restore: `The log in this backup set begins at LSN ... too recent` | names of the `.trn` files | A log backup is missing from the chain (a run failed or a file was removed). Restore with `-NoLogs`, or with `-LogBackups` listing only the contiguous files. |
| Restore: `Directory lookup for the file ... failed` | the MOVE lines of the plan | `-DataPath` does not exist on the SQL Server host or its service account cannot write there. Create it or choose another path. |
| Restored API starts but photos answer 404 | `Attachments__RootPath` | Points at the wrong folder (section 5). |
| Restored API refuses to start: pending migrations | API log | The set is older than the deployed build. Either deploy the build that matches the backup, or start with `Database__MigrateOnStartup=true` once (the migrations are forward-only and were already applied to production once). |

When in doubt during an incident: restore side by side first (4.1), look, then replace (4.2). The side-by-side copy
costs minutes and removes the guesswork.

---

## 8. Rehearsal of 8 December 2026 (LocalDB)

Run on a developer machine against SQL Server 2025 Express LocalDB (edition 17.0, no backup compression), a scratch
database created by the API with the demo seed (72 MB data file), the API built from commit `f038cdb` and started with
the development settings, one maintenance request with a 40 KB photo uploaded through `POST api/attachments` and
`POST api/maintenance`, plus one document placed in the private sibling folder. Full backup 10.3 MB, taken and verified
in under a second; the two attachment folders (2 files, 80 KB; 1 file, 12 KB) copied and count-checked in under a
second; one `OK` line in `backup.log` and a `manifest.json` in the set. The same script was then run with the database
switched to the FULL recovery model, with `-WithLog` and `-ZipAttachments` (log backup 172 KB), and with `-LogOnly`
after a further change (108 KB into the same set).

Two more maintenance requests were created after the first backup. Restoring that set side by side to a second
database name with `-CheckDb` took 2 s for the database, 2 min 7 s for `DBCC CHECKDB` (a cold LocalDB instance; a
production instance with its own memory is far quicker) and under a second for the attachments; a second API started
against the restored database and folder answered `GET api/maintenance/{id}` with 404 for both later requests, listed
only the request from before the backup, and served its photo under `/files/...` with HTTP 200 and the original 40,960
bytes. Restoring the later set *with* its two log backups to a third name took 2 s and showed all three requests, which
is the point-in-time path. `-Replace` over that third database (connections dropped, both logs applied, zip expanded
over the non-empty folder) took 2 s. The refusal paths were exercised: an existing target without `-Replace`, a
non-empty attachments folder without `-Replace`, a database that does not exist, a missing attachments folder (the set
was renamed `.failed`, retention later removed an artificially old one). The Task Scheduler registration was tested with
an interactive principal: the daily task and the 15-minute log task both ran with result 0 (21 s and 16 s including
PowerShell start-up) and were removed again. Three script defects found by the rehearsal were fixed before this document
was written (a `DataTable` unrolled by PowerShell, `-LiteralPath` with a wildcard in the zip and copy paths). Scratch
databases, folders and processes were removed afterwards.

---

## 9. What operations must decide

1. **Retention.** 14 daily sets is the script default and the README's minimum. Longer local retention costs disk
   (section 2); a monthly set kept for a year off-site answers audit questions about employer billing and occupancy
   history without inflating the nightly folder.
2. **Off-site copy.** Which existing CPC mechanism copies the backup root off the server, how often, and who checks that
   it ran. The scripts do not do this.
3. **Recovery model and log frequency.** SIMPLE (default) means up to one day of re-entry after an incident; FULL with
   `-LogEveryMinutes 15` means fifteen minutes, at the cost of the log job and a growing log file if that job ever stops.
   For a camp estate where movements are also recorded on paper key logs, SIMPLE may be acceptable; for one where the
   system is the only record, choose FULL.
4. **Where the backup root lives** (local disk of the SQL host, or a UNC share) and therefore which `-LogonType` and
   account the task runs as (section 2, step 3).
5. **Folder copy or zip** for the attachments (`-ZipAttachments`): a folder copy is browsable and lets a single photo be
   fetched back; a zip is one file per set for the off-site copy.
6. **Who holds the quarterly test** (section 6) and where its results are kept.
