# Workers' Accommodation Management System — Technical Design and Phased Plan

CPC Holding. This is the "first deliverable" asked for in the development prompt (technical design, phased
implementation plan, entity model, API endpoints, screen lists, roles and permissions matrix, approval workflows,
integration and migration plans, open decisions). It is written from the code as it stands on `main`: every file
path cited exists. The acceptance-test matrix (T01–T16) is in [traceability-matrix.md](traceability-matrix.md).

Status: 8 December 2026. Integration suite `tests/Accommodation.Api.Tests`: 120 tests passing.

---

## 1. Architecture overview

### 1.1 Projects

| Project | Kind | Role |
|---|---|---|
| `src/Accommodation.Api` | ASP.NET Core minimal API, .NET 11, EF Core, SQL Server | The only place business rules, authorization and building scope are enforced. Hosts the background dispatchers, report renderers and the public QR form endpoints. |
| `src/Accommodation.Contracts` | Class library | DTOs, enums and the feature/permission catalogue (`Features.cs`) shared by the API and both clients. No logic. |
| `src/Accommodation.Web` | Blazor Web App (interactive Server render mode), Bootstrap 5.3, QuickGrid, EditForm | The office application. A thin client: it calls the API server-to-server and never talks to the database. |
| `src/Accommodation.Mobile` | .NET MAUI Blazor Hybrid (Android, iOS, Mac Catalyst, Windows), Bootstrap 5 | The field application: bed inventory, maintenance, preventive visits, QR scanning, offline cache and sync queue. |
| `tests/Accommodation.Api.Tests` | xUnit, `WebApplicationFactory<Program>` | Integration tests that boot the API in-process against its own LocalDB database. |
| `deploy/` | Scripts and templates | `publish.ps1`, production `appsettings` templates for API and web. |

No DevExpress package, component, control or reporting tool is used anywhere (requirement). PDF is
PDFsharp/MigraDoc, XLSX is ClosedXML, QR codes are rendered by `src/Accommodation.Web/Helpers/QrCode.cs`.

### 1.2 How the parts talk

```mermaid
flowchart LR
    subgraph Clients
        WEB[Accommodation.Web<br/>Blazor Server, office]
        MOB[Accommodation.Mobile<br/>MAUI Blazor Hybrid, field]
        QR[Resident's phone<br/>browser, no account]
    end
    subgraph API[Accommodation.Api]
        EP[Minimal API endpoints<br/>JWT bearer + permission policies + BuildingScope]
        SVC[Services<br/>MovementService, ContractService,<br/>NotificationService, AccessControlService,<br/>ReportCatalog + renderers]
        BG[Hosted services<br/>MovementScheduler, PreventiveMaintenanceScheduler,<br/>NotificationDispatcher, AccessControlDispatcher]
    end
    DB[(SQL Server<br/>EF Core migrations)]
    FILES[(Attachments folder<br/>/files)]
    SMTP[SMTP server<br/>or pickup directory]
    ACP[Access-control platform<br/>vendor API, to be confirmed]

    WEB -- "HTTPS, bearer token from server-side session" --> EP
    MOB -- "HTTPS, bearer token from SecureStorage,<br/>Idempotency-Key on POSTs" --> EP
    QR -- "HTTPS, anonymous, rate limited<br/>api/public/rooms/{token}" --> EP
    EP --> SVC
    SVC --> DB
    BG --> SVC
    SVC --> FILES
    BG --> SMTP
    BG -- "IAccessControlProvider" --> ACP
```

* **Authentication.** `POST api/auth/login` returns an access JWT (60 min) and a rotating refresh token (30 days,
  stored hashed; refresh is refused once the account's `ValidUntil` has passed). Administrators get an MFA challenge
  first: a random 6-digit code is e-mailed through `IEmailSender` and stored hashed on the user (`MfaCodeHash`,
  `MfaCodeExpiresAt`, `MfaAttempts`; 10 minutes, 5 attempts), and `POST api/auth/mfa` verifies it. Password reset
  mails a one-hour one-time link (`api/auth/forgot-password` → `api/auth/reset-password`), stored hashed in
  `PasswordResetTokenHash`/`PasswordResetExpiresAt`; a successful reset revokes every refresh token. Settings in
  `src/Accommodation.Api/Auth/AuthOptions.cs` (section `Auth`: `MfaAcceptAnyCode`, `MfaCodeMinutes`,
  `MfaMaxAttempts`, `PasswordResetMinutes`); `MfaAcceptAnyCode` is on only in `appsettings.Development.json`
  and the API logs a warning if it is on anywhere else. The JWT carries `sub`, `name`, `role[]`, `permission[]`
  (`*` for Administrator), `building[]` (`*` for all buildings) and `sensitive`.
  Code: `src/Accommodation.Api/Auth/TokenService.cs`, `src/Accommodation.Api/Endpoints/AuthEndpoints.cs`.
* **Authorization.** Every endpoint declares `RequireAuthorization("Feature.Action")`; the policy is resolved by
  name in `src/Accommodation.Api/Auth/Permissions.cs` (`PermissionPolicyProvider`, `PermissionHandler`) with no
  per-policy registration. Both clients use the same pattern for `[Authorize(Policy = "...")]` and `AuthorizeView`.
* **Building scope.** `src/Accommodation.Api/Auth/BuildingScope.cs` filters every building-bound query
  (`Apply`) and guards single-record access (`EnsureAsync`, 403 "Building outside your scope"). Scheduled reports
  run with the creator's scope through `ActAs`.
* **Web session.** The office app parks tokens in a server-side `TokenSessionStore`; the browser only holds an
  HttpOnly cookie with the claims. `src/Accommodation.Web/Services/Auth/`.
* **Mobile offline.** `src/Accommodation.Mobile/Services/Data/` caches building snapshots in SQLite and queues
  POSTs with an `Idempotency-Key`; the API's `IdempotencyFilter`
  (`src/Accommodation.Api/Infrastructure/IdempotencyFilter.cs`) replays the stored 2xx for a repeated key from the
  same user.
* **Errors.** RFC 7807 problem details everywhere (`ProblemExceptionHandler`, `ApiProblemException`).
* **Audit.** `AuditInterceptor` stamps `CreatedBy/ModifiedBy` and writes an `AuditEntries` row per changed row
  inside HTTP requests; `AuditLog` writes semantic events (login, MFA, logout, password reset requested / done /
  failed, role and building changes).
* **Localization.** EN and AR resources in both clients (`Resources/`), RTL through `bootstrap.rtl.min.css`,
  optional Hijri (Umm al-Qura) secondary date.

### 1.3 Background work (all in the API process)

| Hosted service | Period | What it does | Code |
|---|---|---|---|
| `MovementScheduler` | 10 min; daily part once a day | Expires lapsed reservations (`ExpireReservationsAsync`); refreshes the employers' cached contract summaries. | `Infrastructure/MovementService.cs`, `Infrastructure/ContractService.cs` |
| `PreventiveMaintenanceScheduler` | 1 h | Safety net: every active plan has exactly one open occurrence and `NextDueAt`. | `Infrastructure/PreventiveScheduling.cs` |
| `NotificationDispatcher` | 1 min; daily part once a day | Every minute: overdue requests and visits, expiring reservations, drains the e-mail outbox (`EmailMessages`, at most 50 per pass, backoff 1 min / 5 min / 15 min / hourly, `Notifications:MaxEmailAttempts` = 5), runs due report schedules, purges old client logs. Once a day (first pass after midnight UTC): the "approaching" events with their configured lead time (`PreventiveVisitDue`, `ContractExpiring`, `IdentityExpiring`, `BedEndDateApproaching`) and the expired contracts and identity documents. | `Infrastructure/NotificationService.cs`, `Infrastructure/EmailOutbox.cs`, `Infrastructure/ReportScheduleRunner.cs` |
| `AccessControlDispatcher` | 1 min; daily part once a day | Sends pending access commands through the provider with backoff; daily: revokes for expired contracts, reconciles with the platform. | `Infrastructure/AccessControlService.cs` |

The test host switches the dispatchers off (`Notifications:DispatcherEnabled`, `AccessControl:DispatcherEnabled`)
and calls `RunOnceAsync` directly; the `POST api/access-control/run` endpoint does the same for operators.
Every outgoing mail is first a row in the outbox (`EmailOutbox.Enqueue`). Notification copies wait for the dispatcher;
MFA codes, password-reset links and scheduled reports use `EnqueueAndSendNowAsync`, which tries once inside the request
and leaves the row queued for the dispatcher when the server is down (an MFA code still answers 503 unless
`Auth:MfaAcceptAnyCode` is on). Which account the sender uses is decided per attempt by `EmailAccountResolver`: the
account saved under Setup › Email account when it is enabled and complete, otherwise the `Email:*` configuration,
otherwise `.eml` files in the pickup folder.

---

## 2. SQL Server entity model

Tables are the EF Core `DbSet` names in `src/Accommodation.Api/Data/AppDbContext.cs`; configuration is split
over `Data/AppDbContext.cs`, `Data/MovementsModel.cs`, `Data/PreventiveMaintenanceModel.cs`, `Data/AssetsModel.cs`,
`Data/NotificationsModel.cs`, `Data/AccessControlModel.cs`, `Data/AuditModel.cs`. Entities live in
`src/Accommodation.Api/Data/Entities/`. Migrations are under `src/Accommodation.Api/Data/Migrations` and are applied
at start-up (`Database:MigrateOnStartup`).

### 2.1 Diagram

```mermaid
erDiagram
    Sites ||--o{ Buildings : has
    Buildings ||--o{ Floors : has
    Buildings ||--o{ Rooms : has
    Floors ||--o{ Rooms : has
    Rooms ||--o{ Beds : has
    Workers o|--o| Beds : "occupies (filtered unique WorkerId)"
    Workers o|--o{ Beds : "reserved for"
    Employers ||--o{ Workers : employs
    Employers ||--o{ EmployerContracts : signs
    EmployerContracts ||--o{ ContractBuilding : "allocated in"
    Buildings ||--o{ ContractBuilding : ""
    EmployerContracts ||--o{ ContractRooms : "specific rooms"
    Rooms ||--o{ ContractRooms : ""
    Workers ||--o{ Movements : "subject of"
    Beds o|--o{ Movements : "from bed"
    Beds o|--o{ Movements : "to bed"
    Buildings ||--o{ MaintenanceRequests : "in"
    Rooms o|--o{ MaintenanceRequests : "in"
    Beds o|--o{ MaintenanceRequests : "affects"
    Assets o|--o{ MaintenanceRequests : "repairs"
    Users o|--o{ MaintenanceRequests : "technician"
    MaintenanceRequests ||--o{ MaintenanceEvents : "history"
    Buildings ||--o{ Assets : "in"
    Rooms o|--o{ Assets : "in"
    Buildings ||--o{ PreventivePlans : "for"
    PreventivePlans ||--o{ PreventiveOccurrences : "schedules"
    PreventiveOccurrences o|--o| MaintenanceRequests : "raised request"
    Buildings ||--o{ InventoryReports : "counted"
    InventoryReports ||--o{ InventoryReportLines : "lines"
    Beds ||--o{ InventoryReportLines : "counted bed"
    InventoryReportLines o|--o| MaintenanceRequests : "raised request"
    Attachments }o--|| MaintenanceRequests : "photos (EntityType/EntityId)"
    Users ||--o{ UserRoles : ""
    Roles ||--o{ UserRoles : ""
    Roles ||--o{ RolePermissions : ""
    Permissions ||--o{ RolePermissions : ""
    Users ||--o{ UserBuildings : "scope"
    Buildings ||--o{ UserBuildings : ""
    Users ||--o{ RefreshTokens : ""
    Users ||--o{ Notifications : "inbox"
    Users ||--o{ ReportSchedules : "created by, runs as"
    Buildings o|--o{ AccessGroups : "door group"
    Workers ||--o{ AccessCommands : ""
    AccessGroups ||--o{ AccessCommands : ""
    Movements o|--o{ AccessCommands : "caused by"

    Beds {
        guid Id PK
        guid RoomId FK
        string Code
        enum Status "Available Occupied Reserved UnderMaintenance OutOfService"
        guid WorkerId FK "filtered unique"
        guid ReservedForWorkerId FK
        datetimeoffset ReservedUntil
    }
    Workers {
        guid Id PK
        guid EmployerId FK
        string EmployeeNumber UK
        string FullName
        string NationalId "masked unless Workers.ViewSensitive"
        date NationalIdExpiry
        string Nationality
        string Phone
        enum Category "Labour Skilled Supervisor Driver Staff Other"
        enum Shift "Day Night Rotating"
        date ExpectedCheckOut
        bool IsActive
    }
    Movements {
        guid Id PK
        string Number UK "MV-yyyy-nnnn"
        enum Type "Reservation CheckIn Transfer CheckOut MoveOut"
        enum Status "Requested Approved Rejected Executed Cancelled Expired"
        guid WorkerId FK
        guid FromBedId FK
        guid ToBedId FK
        string FromLocation "snapshot B1 / 105 / A"
        string ToLocation
        bool OverContract
        string ExceptionReason
        bool RequiresApproval
        guid RequestedByUserId
        guid DecidedByUserId
        datetimeoffset ExecutedAt
        guid BatchId
    }
    EmployerContracts {
        guid Id PK
        guid EmployerId FK
        string Number UK
        date StartDate
        date EndDate
        string Unit
        int ContractedBeds
        int ContractedRooms
        int BedsPerRoom
        bool IsActive
    }
    MaintenanceRequests {
        guid Id PK
        string Number UK
        guid BuildingId FK
        guid RoomId FK
        guid BedId FK
        guid AssetId FK
        enum Category
        enum Priority
        enum Status "New Assigned InProgress OnHold Completed Cancelled"
        datetimeoffset DueAt
        guid TechnicianId FK
        decimal Cost
        bool AffectsBedAvailability
    }
    AccessCommands {
        guid Id PK
        enum Type "Grant Revoke"
        enum Status "Pending Confirmed Failed ManuallyCompleted Cancelled"
        enum Trigger
        guid WorkerId FK
        guid AccessGroupId FK
        guid MovementId FK
        int Attempts
        datetimeoffset NextAttemptAt
        string DedupeKey "filtered unique"
    }
    Users {
        guid Id PK
        string EmployeeNumber UK
        string Email UK
        bool IsActive
        bool MfaRequired
        string MfaCodeHash
        datetimeoffset MfaCodeExpiresAt
        int MfaAttempts
        string PasswordResetTokenHash
        datetimeoffset PasswordResetExpiresAt
        bool AllBuildings
        datetimeoffset ValidUntil
    }
```

### 2.2 Tables by area

| Area | Table | Entity file | Notes |
|---|---|---|---|
| Accommodation | `Sites`, `Buildings`, `Floors`, `Rooms`, `Beds` | `Entities/Facility.cs` | Unique codes per level; `Rooms.QrToken` unique (printed QR); `Beds.WorkerId` filtered unique index guarantees one bed per worker at the database. Room state is derived from its beds. Maintained through `api/estate` (section 3): a room never holds more beds than its `Capacity`, and a bed or room with an occupant, a reservation or any history cannot be deleted. |
| Setup | `LookupItems` | `Entities/Setup.cs` (model `Data/SetupModel.cs`) | The office-managed reference lists, one table for six kinds (`Kind`: Nationality, WorkerCategory, RoomType, MaintenanceCategory, AssetManufacturer, AssetModel): `Code` (unique per kind, fixed once created, stored on the business rows), `Name`, `NameAr`, `SortOrder`, `IsActive` (a retired item leaves the dropdowns, rows keep it), `IsBuiltIn` (the codes the API gives behaviour to: `RoomType.Supervisor/Isolation` in bed scoring, `MaintenanceCategory.Electrical/Plumbing` priority from the QR form, `WorkerCategory.Supervisor`; constants in `Contracts/Enums.cs`, never deletable), `ParentId` (an asset model's manufacturer). `Rooms.Type`, `Workers.Nationality`/`Category`, `MaintenanceRequests.Category`, `PreventivePlans.Category`, `Assets.Manufacturer`/`Model` hold codes and are validated against the active items by every writer (API, QR form, import); reports print the names. Seeded by `DbSeeder.SeedLookupsAsync` (built-ins with Arabic names, 36 nationalities, demo makes and models) which also adopts any value already present in the data (upgrade safety). Migration `20261208200208_AddSetupLookups.cs`. |
| Localization | `LocalizationResources` | `Entities/Setup.cs` (model `Data/SetupModel.cs`) | Every user-facing text of both apps: `Key` (unique; the resource key the code asks for, reused wherever the meaning is the same), `English`, `Arabic` (null = not translated, the clients show English), `DefaultEnglish` / `DefaultArabic` (what the release shipped) and `IsCustomized`. `Infrastructure/LocalizationSeeder.cs` runs at every start-up in every environment: the office and field apps' `SharedResource.resx` / `.ar.resx` are embedded in the API assembly (project file, `Type="Non-Resx"`), new keys are added, untouched rows follow a release's new wording, edited rows keep their text and only their defaults move; a field-app key whose English differs from the office's is stored as `Mobile:Key`. Migration `20261208210522_AddLocalizationResources.cs`. |
| Bilingual names | `NameAr` on `Sites`, `Buildings`, `Floors`, `Employers`, `Assets`, `AccessGroups`, `Roles`; `FullNameAr` on `Workers`, `Users` | `Entities/Facility.cs`, `Assets.cs`, `AccessControl.cs`, `Security.cs` | Every human-readable name is stored twice: the existing `Name` / `FullName` column is the English name (required, unchanged), the new nullable column (200; 100 for floors and roles) is the Arabic name, the same convention as `LookupItems.NameAr` and `EmployerContacts.FullNameAr`. Writers trim it and store blanks as null (`Infrastructure/Names.Clean`, 400 past the length). The primary DTOs (`SiteDetailDto`, `BuildingDto`, `FloorDto`, `EmployerDto`, `WorkerDto`, `AssetDto`, `AccessGroupDto`, `RoleDto`, `UserDto`, `LookupDto`) carry both plus a client-side `DisplayName` (`Contracts/Common/Bilingual.Display`: the UI language's name, falling back to the other when empty); the related-name fields of every other DTO (`EmployerName`, `BuildingName`, `SiteName`, `TechnicianName`, `WorkerName`, `AssetName`, report columns) carry one value, resolved per request by `Infrastructure/Names.cs` from the UI culture that `UseRequestLocalization` reads from `Accept-Language` (`Program.cs`; UI culture `en` or `ar` only, the thread culture stays `en` so numbers and dates are unchanged); both clients send the header (`Services/Auth/BearerTokenHandler.cs`, mobile `AuthHeaderHandler.cs`), reports take their `lang` parameter. Searches match both names (workers, assets, users, employers). Seeded rows have Arabic names; migration `20261209094653_AddArabicNames.cs` adds the columns and backfills the seeded rows by code (new installs get them from `DbSeeder`). `BilingualNameTests`. |
| Workers and employers | `Employers`, `Workers` | `Entities/Facility.cs` | `Workers.EmployeeNumber` unique. `Workers.NationalIdExpiry` (date, optional), `Category` (a `WorkerCategory` code from `LookupItems`) and `Shift` (`WorkShift`) feed the identity-expiry sweep and bed recommendations. `Employers` carries the legacy contact columns (`ContactName`, `ContactPhone`, `ContactEmail`, kept in step with the primary row of `EmployerContacts`) and a cached contract summary (`ContractedBeds`, `ContractStart`, `ContractEnd`) refreshed by `ContractService`. |
| Addresses | columns on `Buildings`, `Employers`, `EmployerContacts` | `Entities/Facility.cs` (`Address`, model `Data/AddressModel.cs`) | Owned value object shared by the three tables, in the Saudi National Address layout: `BuildingNumber` (4 digits), `Street` (200), `District` (200), `City` (100), `Region` (100), `Country` (100), `PostalCode` (5 digits), `AdditionalNumber` (4 digits), `ShortAddress` (4 letters + 4 digits, typed by hand and never derived from the map), `Latitude`, `Longitude`, `PlaceId`, and `AddressLine` (500): Google's formatted address when the pin was picked on the map, otherwise the parts composed in order by `AddressValidation` ("6658 King Fahad Road, Ash Sharafiyah, Jeddah 23213 – 3327, Makkah Province, Saudi Arabia"). Always materialised (required owned type), every field optional. Migrations `AddAddressesAndEmployerContacts`, `AddNationalAddressPartsAndContactPhones`. `Infrastructure/AddressValidation.cs` validates and copies it; the audit interceptor folds its changes into the owner's entry as `address.line`, `address.shortAddress`, … |
| Employer contacts | `EmployerContacts` | `Entities/Facility.cs` (model `Data/AddressModel.cs`) | People at an employer: `FullName` and `FullNameAr`, `JobTitle` and `JobTitleAr` (the Arabic pair is shown under the Arabic UI when filled), `Phone` (office landline, Saudi 01x or international + form) and `Mobile` (stored as typed; Saudi mobile or international + form accepted), `Email`, an `Address`, `IsPrimary`. Index on `EmployerId`; filtered unique index `IX_EmployerContacts_EmployerId_Primary` (`WHERE IsPrimary = 1`) guarantees one primary per employer. Cascade-deleted with the employer. Migration `AddAddressesAndEmployerContacts`. |
| Contracts | `EmployerContracts`, `ContractBuilding`, `ContractRooms` | `Entities/Movements.cs` | Contract number unique. `Unit` is `Beds`, `Rooms` (a number of rooms × `BedsPerRoom`) or `SpecificRooms` (the rows in `ContractRooms`); whatever the unit, `ContractedBeds` holds the beds the contract gives, recomputed on save and in the daily pass, so every capacity figure sums one column. Buildings allocation is informational; occupancy is counted per employer estate-wide, except that the rooms of a `SpecificRooms` contract are that employer's alone while it is in force. |
| Movements | `Movements`, `SystemSettings` | `Entities/Movements.cs` | Append-only history; a wrong movement is corrected by a new one. `SystemSettings` is one row (approval switches, reservation expiry hours, over-contract policy, contract warning days, identity expiry warning days — `NationalIdExpiryWarningDays`, default 30 — access-control mode). |
| Maintenance | `MaintenanceRequests`, `MaintenanceEvents`, `Attachments` | `Entities/Maintenance.cs` | Events are the status trail. Attachments are linked by `EntityType`/`EntityId` (requests, inventory lines, worker documents). Worker documents (`EntityType = WorkerDocument`) are written under the private sibling of the attachments root (`AttachmentStorage.PrivateRootFullPath`, `<RootPath>-private`), which the static-file middleware never serves. |
| Assets | `Assets` | `Entities/Assets.cs` | Unique `Tag`; `UnderMaintenance` set automatically while a request is open. |
| Preventive maintenance | `PreventivePlans`, `PreventiveOccurrences` | `Entities/PreventiveMaintenance.cs` | Exactly one open occurrence per active plan; checklist stored as JSON. |
| Inventory | `InventoryReports`, `InventoryReportLines` | `Entities/Inventory.cs` | One line per counted bed (expected vs observed, discrepancy kind, resolution). |
| Security | `Users`, `Roles`, `Permissions`, `RolePermissions`, `UserRoles`, `UserBuildings`, `RefreshTokens`, `ProcessedIdempotencyKeys` | `Entities/Security.cs` | Permissions are `Feature.Action` plus `Workers.ViewSensitive`. `Users` holds the hashed MFA code and password-reset token with their expiries; the latest migration, `Migrations/20261208051047_AddEstateWorkerProfilesAndSecurity.cs`, adds these and the worker/employer/settings columns above (no new tables). |
| Audit | `AuditEntries` + `CreatedOnUtc/CreatedByUserId/ModifiedOnUtc/ModifiedByUserId` on every business row | `Entities/Audit.cs` | Append-only. |
| Numbering | `NumberSequences` | `Entities/NumberSequence.cs` | One counter row per prefix (`MV-2026-`, `MR-2026-`); `Infrastructure/NumberSequences.cs` allocates with a single-row `UPDATE … OUTPUT` that always continues above the highest number in use, so concurrent check-ins, maintenance requests and imports never collide (section 11.1). |
$1| E-mail and notification setup | `EmailAccountSettings`, `EmailMessages`, `NotificationEventSettings`, `UserNotificationPreferences`; `Users.PreferredLanguage` | `Entities/Email.cs` (model `Data/EmailModel.cs`) | One-row SMTP account (`Id` = 1) with the password as a Data Protection payload (`PasswordProtected`, purpose `EmailAccount.Password`, masked in the audit log). `EmailMessages` is the outbox: recipients, subject, body, optional attachment bytes, `Status` Pending / Sent / Failed, `Attempts`, `LastError`, `NextAttemptAt`, `SentAt`, `SentVia`, `Kind` (Notification, Auth, Report, Test), links to the user and the `Notifications` row (whose `EmailStatus` columns are kept in step); indexes on `Status + NextAttemptAt`, `CreatedAt`, `NotificationId`, filtered `UserId + DedupeKey`. `NotificationEventSettings` holds one row per catalogue event (`EventKey` PK): channels, roles and user ids as JSON, scope switches, `LeadDays`, `Optional`, EN/AR subject and body. `UserNotificationPreferences` (`UserId` + `EventKey`) are the user's mutes for optional events. Migration `AddEmailAndNotificationSetup`. |
| Access control | `AccessGroups`, `AccessCommands` | `Entities/AccessControl.cs` | One door group per building (created on first use) plus restricted groups; commands are the idempotent command log. |

---

## 3. API endpoint catalogue

All routes are relative to the API host. "Permission" is the policy on the endpoint; "auth" means any signed-in
user. Building scope applies to every building-bound endpoint in addition to the permission. POSTs marked
*idem* accept an `Idempotency-Key` header.

### Auth, profile, health (`Endpoints/AuthEndpoints.cs`, `MeEndpoints.cs`, `NotificationEndpoints.cs`, `Program.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| POST | `api/auth/login` | anonymous | Sign in with e-mail or employee number + password; returns tokens or an MFA challenge |
| POST | `api/auth/mfa` | anonymous | Complete the MFA challenge with the 6-digit code e-mailed at sign-in (10-minute expiry, 5 attempts; a fresh sign-in issues a new code) |
| POST | `api/auth/refresh` | anonymous | Rotate the refresh token (refused for deactivated or expired accounts) |
| POST | `api/auth/logout` | anonymous | Revoke the refresh token |
| POST | `api/auth/forgot-password` | anonymous | Always 200 (no account enumeration); mails a one-hour one-time reset link to a known, active address |
| POST | `api/auth/reset-password` | anonymous | `ResetPasswordRequest(Token, NewPassword)`: sets the password, clears the token, revokes every refresh token |
| GET | `api/me` | auth | Profile as seen through the token |
| GET / PUT | `api/me/preferences` | auth | E-mail copy switch |
| GET | `/health`, `/health/ready` | anonymous | Liveness; readiness (database) |

### Accommodation and inventory (`Endpoints/InventoryEndpoints.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/buildings/mine` | auth (scoped) | Buildings in scope with live bed counts |
| GET | `api/buildings/{id}` | auth (scoped) | One building |
| GET | `api/inventory/buildings/{id}/snapshot` | `Inventory.View` | Full floor/room/bed hierarchy for the bed map and offline counting |
| POST *idem* | `api/inventory/reports` | `Inventory.Edit` | Submit a room or building count |
| GET | `api/inventory/reports` | `Inventory.View` | Counts in scope (`unresolvedOnly`, building) |
| GET | `api/inventory/reports/{id}` | `Inventory.View` | Count detail with lines, photos, resolution |
| POST *idem* | `api/inventory/reports/{id}/resolve` | `Inventory.Edit` | Confirm / Dismiss / RaiseMaintenance per line |
| GET | `api/rooms/by-qr/{token}` | auth (scoped) | Resolve a room QR token (mobile scan) |
| GET | `api/workers` | `Workers.View` | Housed workers in scope; `search` matches name, employee number, the national ID (exactly or by its last 4+ digits) and the bed code or `B1 / 105 / A` location; `identityExpiring=true` lists workers whose ID expires within `NationalIdExpiryWarningDays`; national ID masked unless `Workers.ViewSensitive` |
| GET | `api/workers/{id}` | `Workers.View` | One worker |

### Estate setup (`Endpoints/EstateEndpoints.cs`; DTOs in `src/Accommodation.Contracts/Inventory/EstateContracts.cs`)

`Inventory.View` to read, `Inventory.Edit` to change, `Inventory.Delete` to delete. Sites and buildings need access to
every building (`AllBuildings`); floors, rooms and beds are checked against the caller's building scope. Room
capacity is enforced both ways (no more beds than `Capacity`; capacity cannot drop below the beds present). A bed's
state can only be set to Available, UnderMaintenance or OutOfService — occupancy and reservations come from
movements. Beds or rooms with an occupant, a reservation or any history (movements, maintenance, assets, inventory
counts) are refused with 409.

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET / POST *idem* | `api/estate/sites` | `Inventory.View` / `Inventory.Edit` | Sites with their buildings; create (`SaveSiteRequest`: code, English name, city, optional `NameAr`) |
| PUT / DELETE | `api/estate/sites/{id}` | `Inventory.Edit` / `Inventory.Delete` | Update; delete (only when empty) |
| GET | `api/estate/buildings` | `Inventory.View` | Every building in scope, inactive ones included; optional `siteId` |
| POST *idem* | `api/estate/buildings` | `Inventory.Edit` | Create a building (code, English name, optional `NameAr`); optional `Address` (`AddressDto`: formatted line, Short Address, latitude/longitude, place id) validated by `AddressValidation` (Short Address `^[A-Z]{4}[0-9]{4}$`, coordinates in range and in pairs) |
| PUT / DELETE | `api/estate/buildings/{id}` | `Inventory.Edit` / `Inventory.Delete` | Update (an omitted `Address` keeps the stored one, an empty one clears it); a building with rooms or history is deactivated instead of deleted |
| POST *idem* | `api/estate/buildings/{id}/floors` | `Inventory.Edit` | Add a floor (number, optional English and Arabic names) |
| PUT / DELETE | `api/estate/floors/{id}` | `Inventory.Edit` / `Inventory.Delete` | Update / delete a floor |
| POST *idem* | `api/estate/buildings/{id}/rooms` | `Inventory.Edit` | Add a room (number, type, capacity, floor) |
| PUT / DELETE | `api/estate/rooms/{id}` | `Inventory.Edit` / `Inventory.Delete` | Update / delete a room (409 with history) |
| POST *idem* | `api/estate/rooms/{id}/beds` | `Inventory.Edit` | Add a bed |
| PUT / DELETE | `api/estate/beds/{id}` | `Inventory.Edit` / `Inventory.Delete` | Update code / state; delete (409 with occupant or history) |
| POST *idem* | `api/estate/buildings/{id}/beds/bulk` | `Inventory.Edit` | Bulk bed creation for a room, a floor or the whole building; continues each room's code pattern (A, B, C or 1, 2, 3), never past room capacity |
| GET | `api/beds/recommend?workerId=&buildingId=&take=` | `Inventory.View` | Free beds ranked for a worker: same employer in the room, same worker category and shift, rooms already partly filled before empty ones; penalties for mixing employers or shifts and for supervisor and isolation rooms |

### Setup (`Endpoints/SetupEndpoints.cs`, `Infrastructure/LookupService.cs`; DTOs in `src/Accommodation.Contracts/Setup/SetupContracts.cs`)

The reference lists of section 2.2's `LookupItems`. Any signed-in user reads them (the apps fill their dropdowns and
translate codes to names from one call); `Setup.Edit` changes them, `Setup.Delete` deletes. `{kind}` is the
`LookupKind` name. A value sent to any writer (room type, nationality, worker category, maintenance category,
manufacturer, model) may be the code, the English name or the Arabic name of an **active** item, matched
case-insensitively; the canonical code is stored. An unknown value is a 400 naming the Setup screen to add it under
("Unknown room type: 'Penthouse'. Add it under Setup › Room types first. Known: …").

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/setup/lookups` | signed in | Every list, retired items included (`LookupItemDto`: code, name, Arabic name, sort order, active, built-in, parent) |
| GET | `api/setup/lookups/{kind}` | signed in | One list with `UsageCount` per item (rows that store the code) |
| POST *idem* | `api/setup/lookups/{kind}` | `Setup.Edit` | Create (`SaveLookupItemRequest`); codes of the three built-in kinds are one word `[A-Za-z][A-Za-z0-9_-]*` (max 30), nationalities free text (max 60), makes and models free text (max 100); a model needs `ParentId` = a manufacturer; 409 on a duplicate code |
| PUT | `api/setup/lookups/{kind}/{id}` | `Setup.Edit` | Rename, translate, reorder, retire or reactivate; the code is ignored (fixed); a model in use cannot move to another manufacturer (409) |
| DELETE | `api/setup/lookups/{kind}/{id}` | `Setup.Delete` | 204; 409 for a built-in item, an item in use (with the count) or a manufacturer that still has models |
| GET | `api/public/maintenance-categories` | anonymous | The active maintenance categories for the public QR form (`PublicEndpoints.cs`) |

### Localization (`Endpoints/LocalizationEndpoints.cs`; DTOs in `src/Accommodation.Contracts/Setup/LocalizationContracts.cs`)

The editable texts of section 2.2's `LocalizationResources`. The bundle is anonymous because the sign-in page and
the public QR form need their labels before anyone is signed in; it carries an ETag (`Version`: row count and
latest change) and answers 304 to a matching `If-None-Match`, so the office app polls it once a minute and the
field app every few minutes at no cost. Clients: `Services/Ui/LocalizationStore.cs` + `DbStringLocalizer<T>` in the
office app (registered in place of the resx `IStringLocalizer<T>`; the static `Helpers/ValidationText.cs` messages
read the `Validation.*` keys from the same store), `Services/Data/TranslationStore.cs` + `ServerStringLocalizer<T>`
in the field app (JSON-cached for offline starts; looks up `Mobile:Key` before `Key`). In both, Arabic falls back to
the English text when empty and a key the bundle does not hold falls back to the embedded resx.

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/localization` | anonymous | `LocalizationBundleDto`: version + every key with its English and Arabic text; `ETag`, `Cache-Control: no-cache`, 304 on `If-None-Match` |
| GET | `api/setup/localization?search=&missingArabic=&customized=&skip=&take=` | `Setup.View` | Paged `LocalizationResourceDto` (text, shipped text, customized flag); `search` matches the key, the English or the Arabic text |
| PUT | `api/setup/localization/{key}` | `Setup.Edit` | `SaveLocalizationRequest(English, Arabic)`; English required (it is the fallback), both at most 4000 characters, every `{n}` placeholder of the shipped text must stay in both; sets `IsCustomized` |
| POST | `api/setup/localization/{key}/reset` | `Setup.Edit` | Back to the shipped texts, `IsCustomized` off |

### Workers and employers (`Endpoints/WorkerAdminEndpoints.cs`, `Endpoints/WorkerDocumentEndpoints.cs`, `Endpoints/ContractEndpoints.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/employers` | `Workers.View` | Employers with contracted beds, head count, the legacy contact person, `Address` and `Contacts` (primary first; `EmployerDto.PrimaryContact`) |
| POST *idem* / PUT | `api/employers`, `api/employers/{id}` | `Contracts.Edit` | Create / update an employer: code, English name, optional Arabic name (`NameAr`), `Address`, and `Contacts` (`SaveEmployerContactRequest`: `Id` null for a new one, full name required, job title, mobile, e-mail, `Address`, `IsPrimary`, Arabic name and job title, office phone). `Contacts` null leaves them unchanged; a list is reconciled by id (update / add / remove the rest); at most one `IsPrimary` (400 otherwise), none flagged makes the first listed primary; a change of primary is saved in two steps so the filtered unique index is never violated. The legacy `ContactName`/`ContactPhone`/`ContactEmail` mirror the primary contact when there is one (`ContactPhone` is its mobile, else its office phone) (the three request values are then ignored, so reports and the contract-expiry e-mails keep working), otherwise they are stored as sent |
| POST *idem* | `api/workers` | `Workers.Edit` | Create a worker (no bed yet); employee number must be unique; `FullNameAr`, `Category`, `Shift`, `NationalIdExpiry` optional; `GET api/workers?search=` matches the English or Arabic name |
| PUT | `api/workers/{id}` | `Workers.Edit` | Update master data |
| POST *idem* | `api/workers/{id}/bed` | `Workers.Edit` | Assign or release a bed (recorded as a movement) |
| DELETE | `api/workers/{id}` | `Workers.Delete` | Deactivate and release the bed |
| GET | `api/workers/{id}/documents` | `Workers.ViewSensitive` | The worker's documents (metadata only) |
| POST *idem* | `api/workers/{id}/documents` | `Workers.ViewSensitive` + `Workers.Edit` | Upload a PDF, JPEG, PNG or WebP (base64 in JSON, attachment size limit) to the private folder |
| GET | `api/workers/{id}/documents/{docId}/content` | `Workers.ViewSensitive` | Streams the file; never served as a static file |
| DELETE | `api/workers/{id}/documents/{docId}` | `Workers.ViewSensitive` + `Workers.Edit` | Remove a document |

### Contracts and capacity (`Endpoints/ContractEndpoints.cs`, `Endpoints/MovementEndpoints.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/contracts` | `Contracts.View` | Contracts with contracted vs used beds (`employerId`, `includeInactive`, `expiringWithinDays`, or `expiringOnly=true` for the configured warning window) |
| GET | `api/contracts/expiring` | `Contracts.View` | Contracts ending within N days (default: configured window, 60) with the affected workers |
| GET | `api/contracts/{id}` | `Contracts.View` | One contract |
| POST *idem* / PUT | `api/contracts`, `api/contracts/{id}` | `Contracts.Edit` | Create / update; `Unit` = `Beds` (`ContractedBeds`), `Rooms` (`ContractedRooms` × `BedsPerRoom`) or `SpecificRooms` (`RoomIds`; 409 "Room already contracted" when a room is in another active contract for any day of the period) |
| DELETE | `api/contracts/{id}` | `Contracts.Delete` | Terminate (kept for history) |
| GET | `api/movements/capacity/{employerId}` | `Movements.View` | Contracted vs occupied and reserved beds, the over-contract policy, the employer's contracted room ids and the beds it may still take outside them |

### Movements (`Endpoints/MovementEndpoints.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/movements` | `Movements.View` | Paged list (`workerId`, `buildingCode`, `type`, `status`, `pending`, dates, search) |
| GET | `api/movements/{id}` | `Movements.View` | One movement with its trail |
| POST *idem* | `api/movements` | `Movements.Edit` | Request a reservation, check-in, transfer, check-out or move-out |
| POST *idem* | `api/movements/bulk` | `Movements.Edit` | Bulk check-in or transfer (≤ 200 items) |
| POST *idem* | `api/movements/{id}/approve` | `Movements.Edit` | Approve and execute (not your own request) |
| POST *idem* | `api/movements/{id}/reject` | `Movements.Edit` | Reject |
| POST *idem* | `api/movements/{id}/cancel` | `Movements.Edit` | Withdraw a pending request or release an active reservation |
| GET | `api/workers/{id}/movements` | `Movements.View` | Individual accommodation history |

### Maintenance (`Endpoints/MaintenanceEndpoints.cs`, `Endpoints/AttachmentEndpoints.cs`, `Endpoints/PublicEndpoints.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/maintenance` | `Maintenance.View` | Paged list (`assignedToMe`, `status`, `buildingCode`, `overdue`, search, sort) |
| GET | `api/maintenance/technicians` | `Maintenance.View` | Users in the Technician role |
| GET | `api/maintenance/{id}` | `Maintenance.View` | Detail with events and photos |
| POST *idem* | `api/maintenance` | `Maintenance.Edit` | Create a request; `AffectsBedAvailability` moves the bed to Under Maintenance |
| POST *idem* | `api/maintenance/{id}/status` | `Maintenance.Edit` | New → Assigned → InProgress → Completed, OnHold, Cancelled; completion releases the bed |
| POST / GET | `api/attachments`, `api/attachments/{id}` | auth | Upload a photo (base64) / read metadata |
| GET | `api/public/rooms/{token}` | anonymous, rate limited | Confirm the room behind a QR code |
| POST | `api/public/rooms/{token}/issues` | anonymous, rate limited | Report a fault; returns the request number |
| GET | `api/public/app-version` | anonymous, rate limited | Minimum and latest field-app version, download link and message (`MobileApp` section); the app blocks below the minimum and shows a banner below the latest |

### Preventive maintenance (`Endpoints/PreventiveMaintenanceEndpoints.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/maintenance/preventive/plans` | `Maintenance.View` | Plans (`buildingCode`, `category`, `includeInactive`) |
| GET | `api/maintenance/preventive/plans/{id}` | `Maintenance.View` | One plan |
| POST *idem* / PUT / DELETE | `api/maintenance/preventive/plans[/{id}]` | `Maintenance.Edit` | Create (schedules the first visit) / update (reschedules) / deactivate |
| GET | `api/maintenance/preventive/occurrences` | `Maintenance.View` | Visits (`assignedToMe`, `status`, `open`, due range, `overdue`, `planId`) |
| GET | `api/maintenance/preventive/occurrences/{id}` | `Maintenance.View` | One visit |
| POST *idem* | `.../occurrences/{id}/start`, `/complete`, `/skip`, `/raise-request` | `Maintenance.Edit` | Visit workflow; complete and skip schedule the next visit |

### Assets (`Endpoints/AssetEndpoints.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/assets` | `Assets.View` | Paged register (`buildingCode`, `roomId`, `category`, `status`, `includeDisposed`, search) |
| GET | `api/assets/{id}` | `Assets.View` | Asset with its corrective requests |
| POST *idem* / PUT | `api/assets`, `api/assets/{id}` | `Assets.Edit` | Create / update |
| DELETE | `api/assets/{id}` | `Assets.Delete` | Delete when no history (409 otherwise) |

### Dashboard and reports (`Endpoints/DashboardEndpoints.cs`, `Endpoints/ReportEndpoints.cs`, `Endpoints/ReportScheduleEndpoints.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/dashboard/summary` | `Dashboard.View` | The 12 indicators plus operational capacity and contractual gap; optional `buildingCode`, `siteCode` and `employerId` (with an employer, occupied beds and expected check-outs count that employer's workers only) |
| GET | `api/reports` | `Reports.View` | Report catalogue with parameters and formats |
| GET | `api/reports/{name}?format=pdf\|xlsx\|csv` | `Reports.Export` + the report's own permission | Run a report |
| GET / POST *idem* / PUT / DELETE | `api/reports/schedules[/{id}]` | `Reports.Export` | Scheduled e-mail delivery |
| POST | `api/reports/schedules/{id}/run` | `Reports.Export` | Render and e-mail now |

Reports (`src/Accommodation.Api/Reports/Builders/`): `occupancy`, `workers` (`Workers.View`), `movements`
(`Movements.View`), `accommodation-history` (`Movements.View`), `contracts` (`Contracts.View`),
`expected-check-outs` (`Workers.View`), `maintenance` (`Maintenance.View`, includes costs),
`preventive-maintenance` (`Maintenance.View`), `inventory-discrepancies` (`Inventory.View`), `assets`
(`Assets.View`), `access-control-daily` (`AccessControl.View`).

### Inquiries (`Endpoints/InquiryEndpoints.cs`; DTOs in `src/Accommodation.Contracts/Inquiries/InquiryContracts.cs`)

The two worker inquiry forms of the office app. One query per form serves the paged grid and the file export, so the
rows are the same; every filter is applied in SQL (`InquiryEndpoints.Apply`): `employerId`, `nationality` (a Setup
code), `search` (employee number or name), `workerIds` (repeatable, movement history), and the ID / Iqama expiry as
`expiryOp` (`DateOperator`: `GreaterThan`, `LessThan`, `Equal`, `LessOrEqual`, `GreaterOrEqual`, `NotEqual`, `Between`)
with `expiryDate` and, for Between, `expiryTo` (both ends included; `NotEqual` also matches workers without an expiry
date; a missing date or a reversed Between is a 400 naming the field). Building scope as on `GET api/workers`: a scoped
user sees the workers housed in their buildings and the movements touching them; whole-estate users also see unhoused
workers. National ID is masked without `Workers.ViewSensitive`.

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/inquiries/worker-beds?…&skip=&take=` | `Inquiries.View` | `PagedResult<WorkerBedInquiryRowDto>`: identity, employer, ID expiry, phone, category, shift, current bed (site › building › floor › room › bed), `BedStart` (the executed check-in / transfer into the bed, else `CheckedInAt`), `BedEndDate` (= `Worker.ExpectedCheckOut`, the planned end of the assignment: beds point at workers, there is no assignment row), `ContractNumber` / `ContractEnd` (the employer's contract by specific rooms holding the room, else its contract in force with the latest end) |
| GET | `api/inquiries/worker-beds/export?format=pdf\|xlsx\|csv&lang=en\|ar&…` | `Inquiries.Export` | The same rows as a file |
| GET | `api/inquiries/worker-movements?…&skip=&take=` | `Inquiries.View` | `WorkerMovementInquiryResultDto`: paged **by worker** (a page holds whole histories), oldest movement first; `Start` = executed (else requested) time, `End` = execution time of the later movement that took the worker out of the bed this one gave (a reservation ends with the next executed movement), `RecordedBy` = executed-by, else decided-by, else requested-by |
| GET | `api/inquiries/worker-movements/export?format=&lang=&…` | `Inquiries.Export` | The history as a file |

Exports reuse the report pipeline (`Reports/ReportModel.cs` + `Renderers/`): `ReportDocument` gained `Company`,
`RightToLeft` and `ReportLabels` (the renderer's own words: generated, by, page, of, no rows, summary). The PDF prints a
company header with the generation stamp, the title, the filter summary as subtitle, a facts strip, the table with a
repeating header and a bold totals row, and "Page x of y" footers; under `lang=ar` the columns run right to left and
paragraphs are right-aligned (Arabic shaping as before through `ArabicShaper`). The XLSX gets right-to-left sheets and
the company on the Summary sheet; the CSV a company line. `Infrastructure/ReportTexts.cs` supplies the texts: it reads
the office app's resource keys from `LocalizationResources` (so Setup › Localization edits reach the files), falls back to
the embedded .resx, and resolves nationality / category codes to their English or Arabic Setup names. Worker, employer, site, building and
floor names are resolved inside the EF projections the way the rest of the API does it (`Names.Of`): the Arabic name when
the request culture (Accept-Language) or the export `lang` is Arabic and one was entered, else the English name. The permission
feature `Inquiries` (`Features.cs`) is seeded like the others; Camp Manager gets View / Edit / Export through the
catalogue rule, Inventory Clerk View + Export (`DbSeeder.SeedRolesAsync`), Technician nothing.

### Notifications (`Endpoints/NotificationEndpoints.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/notifications`, `api/notifications/unread-count` | auth | Inbox, unread count |
$1| GET / PUT | `api/me/notification-preferences` | auth | `MyNotificationPreferencesDto`: e-mail switch, `PreferredLanguage` (`ar`, or null for English), every event that reaches the user with `Optional`, availability per channel and the user's own in-app / e-mail switches; PUT saves language (`en`/`ar`/null, 400 otherwise) and the switches of optional events (`NotificationSetupEndpoints.cs`) |

### Notification setup (`Endpoints/NotificationSetupEndpoints.cs`; DTOs in `src/Accommodation.Contracts/Notifications/NotificationSetupContracts.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/setup/notifications` | `NotificationSetup.View` | The catalogue (`Infrastructure/NotificationCatalog.cs`, 19 events in 7 categories) merged with the stored rows: channels, recipients, scope support flags, lead time, `Optional`, current and shipped EN/AR templates, placeholders |
| PUT | `api/setup/notifications/{key}` | `NotificationSetup.Edit` | Save one event; placeholders are checked against the event's list (400 names the field and the unknown names), roles and user ids must exist, lead time 0–365 only for events that support it |
| POST | `api/setup/notifications/{key}/reset` | `NotificationSetup.Edit` | Back to the shipped defaults |
| POST | `api/setup/notifications/{key}/preview` | `NotificationSetup.View` | Renders the given templates with sample values in both languages and lists unknown placeholders |

### Email setup (`Endpoints/EmailSettingsEndpoints.cs`; DTOs in `src/Accommodation.Contracts/Settings/EmailContracts.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET / PUT | `api/settings/email` | `EmailSetup.View` / `EmailSetup.Edit` | The SMTP account: enabled, host, port, security (None / STARTTLS / SSL), username, `HasPassword`, from address and name, reply-to, who saved it, the server fallback and which source is active. The password is never returned; on PUT an empty `Password` keeps the stored one and `ClearPassword` removes it; host and addresses are validated, an enabled account needs host and from address |
| POST | `api/settings/email/test` | `EmailSetup.Edit` | Sends a test message through the saved account (or the fallback) right away and answers `Succeeded`, the error as the administrator should read it (never the credentials), duration and the log row id |
| GET | `api/settings/email/outbox`, `.../outbox/summary`, `.../outbox/{id}` | `EmailSetup.View` | The e-mail log, newest first (`status`, `search`, `skip`, `take` ≤ 200); counts of waiting, failed and sent in 24 h; one message with its body (sign-in codes and reset links are never shown: `EmailOutbox.RedactedBody`) |
| POST | `api/settings/email/outbox/{id}/retry` | `EmailSetup.Edit` | Queue a failed or waiting message again with a fresh attempt budget |

### Access control (`Endpoints/AccessControlEndpoints.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/access-control/summary` | `AccessControl.View` | Mode, provider availability, pending/failed counts, last reconciliation |
| GET / POST *idem* / PUT | `api/access-control/groups[/{id}]` | View / Edit | Door and restricted-area groups |
| GET | `api/access-control/commands`, `.../commands/{id}` | `AccessControl.View` | Command log with filters |
| POST | `.../commands/{id}/retry`, `/complete`, `/cancel` | `AccessControl.Edit` | Retry now; record manual completion; cancel |
| POST | `api/access-control/run` | `AccessControl.Edit` | Run the dispatcher now including the daily sweep and reconciliation |

### Administration (`Endpoints/AdminUserEndpoints.cs`, `AdminRoleEndpoints.cs`, `AuditEndpoints.cs`, `SettingsEndpoints.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/admin/users`, `api/admin/users/{id}` | `Users.View` | Paged users, detail |
| POST *idem* / PUT | `api/admin/users[/{id}]` | `Users.Edit` | Create (initial password, roles, buildings) / update (MFA, validity) |
| PUT | `api/admin/users/{id}/roles`, `/buildings`, `/active`, `/password` | `Users.Edit` | Roles (Administrator needs `*`), building access (inside caller's scope), suspend/activate, reset password |
| GET | `api/admin/users/{id}/audit` | `Users.View` | A user's audit history |
| GET | `api/admin/audit` | `Users.View` | Estate-wide audit log (scoped) |
| POST | `api/client-logs` | any signed-in user | Field-app crash report (`Endpoints/ClientLogEndpoints.cs`; exception text capped at 4,000 characters), logged at Error and kept 90 days in `ClientLogs` |
| GET | `api/admin/client-logs?take=` | Administrator | Newest crash reports with user, employee number, device and last screen (take 1–200) |
| GET | `api/admin/permissions` | `Roles.View` | Permission catalogue |
| GET / POST *idem* / PUT / DELETE | `api/admin/roles[/{id}]` | View / Edit / Edit / Delete | Custom roles; system roles keep their name, Administrator is read-only |
| GET / PUT | `api/settings` | `Settings.View` / `Settings.Edit` | Approval switches, reservation expiry, over-contract policy, contract warning days, identity expiry warning days (1–365), access-control mode, `GoogleMapsApiKey` (browser key for the address card; on PUT null keeps the stored key, "" clears it, a value with whitespace or over 200 characters is 400; masked as `***` in the audit log) |
| GET | `api/settings/maps` | any signed-in user | `GoogleMapsSettingsDto(ApiKey)`: the stored Google Maps key for the address card, null when none is stored (the web then falls back to its `GoogleMaps:ApiKey` configuration); the field app reads it too, for the building Location sheet |

### Import (`Endpoints/ImportEndpoints.cs`)

| Method | Route | Permission | Purpose |
|---|---|---|---|
| GET | `api/import/datasets` | signed in | The datasets the caller may import, in cutover order |
| GET | `api/import/{dataset}/template` | per dataset Edit permission | Download the XLSX template |
| POST | `api/import/{dataset}` with `dryRun = true` (idempotent) | per dataset Edit permission | Dry run: per-row results and reconciliation of counts by building |
| POST | `api/import/{dataset}` | per dataset Edit permission | Real run, applied in one transaction |

One dataset each for: accommodation structure (site → bed), employers and contracts, workers with current bed
assignment, assets, open maintenance requests. See section 8.

---

## 4. Screen lists

### 4.1 Office web app (`src/Accommodation.Web/Components/Pages/`)

Navigation: `Components/Layout/NavMenu.razor` (each entry wrapped in `AuthorizeView Policy="Feature.View"`).

Dialog and form conventions: every pop-up of the office app is `Components/Shared/Modal.razor` (sizes `sm`/`md`/`lg`/`xl`;
header with an icon tile, title and one-line `Subtitle`; scrollable body; sticky footer with Cancel at the start and the
primary action at the end, which is the submit button of the `EditForm` named by `FormId` or a plain button calling
`OnPrimary`; `Busy` shows a spinner and blocks closing; `Error` renders the save error above the buttons; `FooterStart`
holds extra buttons such as Delete or Reset; `Level` stacks a dialog above another). The shell closes on Esc, submits on
Enter from a text input (`data-enter="off"` opts a search box out), autofocuses the first field, traps Tab inside the
dialog and returns focus to the opener (`app.dialog` in `wwwroot/js/app.js`); a form dialog shows a "* required" note in
the footer. Fields follow one standard: `Components/Shared/FieldLabel.razor` (label above the input, red `*` for
`Required`, "Optional" hint, info icon with `Help`), `Components/Shared/FormSection.razor` (section heading with icon
and divider for forms of more than about six fields), Bootstrap `row g-3` with `col-md-6` / `col-md-4` so the columns
are equal, bilingual pairs side by side with the Arabic input `dir="rtl" lang="ar"` and an Arabic placeholder, help
text under the field and `ValidationMessage` under the input (`.field-*`, `.form-section*` and `.app-dialog` rules in
`wwwroot/app.css`). `Components/Shared/ConfirmDialog.razor` is the same shell with a question or warning icon.

Address and contacts: `Components/Shared/AddressCard.razor` (bound to `Helpers/AddressModel.cs`) is a labels-above
National Address form (Building No., Street, District, Country, City, Region with datalists, Postal Code, Additional
No., Short Address, Latitude, Longitude) with three actions: **Pick on map** opens a nested `Modal` (`Level="1"`, the
modal's `Level` parameter raises its z-index) holding a Google Places search box and a map with a draggable pin through
`wwwroot/js/address-map.js` (loads the Maps JavaScript API once with the key `Services/Ui/GoogleMapsKeys.cs`
resolves: the key stored under Settings via `GET api/settings/maps`, else `GoogleMaps:ApiKey` from
`Services/Ui/GoogleMapsOptions.cs`, cached a minute per circuit; the button is disabled with a hint when no key is configured), **OK** applies the
pin: coordinates, Google's one-line address, place id and the parts Google reports (street number as building
number only when it is 4 digits, route, sublocality as district, locality, administrative area 1 as region, country,
5-digit postal code; the Short and Additional numbers are never touched); **Use my location** takes
`navigator.geolocation` (reverse-geocoded when a key exists) and **Open in Google Maps** links the pin
(`https://www.google.com/maps/search/?api=1&query=lat,lng`). `Components/Shared/ContactCard.razor` (bound to
`Helpers/ContactModel`) is the "Contact person" dialog above the employer form (full name required, job title, both in
Arabic too, e-mail, office phone and mobile with the Saudi patterns, Primary switch, the optional AddressCard; OK /
Cancel); `EmployerEditor.razor` keeps the contacts in memory, lets one be primary (choosing another clears the rest)
and saves them with the employer in one request. `Components/Shared/AddressText.razor` is the read-only rendering
(`AddressDto.Display`: Google's line or the composed parts, Short Address badge, maps link). The audit log labels the new entity through the
`Entity.EmployerContact` resource key.

| Route | Page file | Permission | Content |
|---|---|---|---|
| `/login`, `/forgot-password`, `/reset-password` | `Account/Login.razor`, `Account/ForgotPassword.razor`, `Account/ResetPassword.razor` | anonymous | Sign-in with the e-mailed MFA code (`LoginLayout`); request a reset link; set a new password from the link's token |
| `/` | `Home.razor` | signed in | Dashboard: 12 indicators, per-building occupancy; site, building and employer selectors |
| `/profile`, `/notifications`, `/notifications/preferences` | `Account/Profile.razor`, `Account/Notifications.razor`, `Account/NotificationPreferences.razor` | signed in | Profile and e-mail switch; inbox (bell in `Shared/NotificationBell.razor`); My notifications: language of notification texts, e-mail switch and per-event in-app / e-mail switches for the events the administrator left optional (mandatory ones shown with a lock) |
| `/inventory` | `Inventory/Buildings.razor` | `Inventory.View` | Buildings with bed counts |
| `/inventory/estate` | `Inventory/Estate.razor` | `Inventory.Edit` | Estate setup: sites, buildings, floors, rooms (type, capacity) and beds; the building editor carries `Shared/AddressCard.razor` (Places search, draggable pin, Short Address, coordinates); bulk bed creation; deactivate / delete with the history guards |
| `/inventory/{id}` | `Inventory/BuildingDetail.razor` | `Inventory.View` | Colour-coded bed map (five states), address card with Short Address and "Open in Google Maps" (`Shared/AddressText.razor`), inventory counts list |
| `/inventory/{id}/qr-labels` | `Inventory/QrLabels.razor` | `Inventory.View` | Printable room QR labels |
| `/inventory/reports/{id}` | `Inventory/InventoryReportDetail.razor` | `Inventory.View` (resolve needs `Inventory.Edit`) | Count detail, per-line Confirm / Dismiss / Raise maintenance |
| `/maintenance`, `/maintenance/{id}`, `/maintenance/new` | `Maintenance/MaintenanceList.razor`, `MaintenanceDetail.razor`, `NewMaintenance.razor` | `Maintenance.View` / `Maintenance.Edit` (new) | Corrective requests, status workflow, photos, technician assignment |
| `/maintenance/preventive`, `/maintenance/preventive/visits/{id}` | `Maintenance/Preventive/PreventiveVisits.razor`, `PreventiveVisitDetail.razor` | `Maintenance.View` | Visits with checklist / start / complete / skip / raise request |
| `/maintenance/preventive/plans`, `/maintenance/preventive/plans/new`, `/maintenance/preventive/plans/{id}` | `Maintenance/Preventive/PreventivePlans.razor`, `PreventivePlanEditor.razor` | `Maintenance.View` (save needs Edit) | Plans and editor |
| `/assets`, `/assets/{id}` | `Assets/Assets.razor`, `Assets/AssetDetail.razor` (+ `AssetEditor.razor` dialog) | `Assets.View` | Register, detail with repair history |
| `/workers` | `Workers/Workers.razor` (+ `WorkerEditor.razor`, `WorkerHistory.razor`, `WorkerDocuments.razor` dialogs) | `Workers.View` (documents need `Workers.ViewSensitive`, upload `Workers.Edit`) | Master data incl. category, shift and ID expiry; lookup by name, number, ID digits or bed code; bed assignment via `Shared/BedSelector.razor` (recommended beds listed first); accommodation history; identity documents |
| `/workers/import` | `Workers/WorkerImport.razor` (hosts `Shared/ImportPanel.razor`) | `Workers.Edit` | Excel worker import with dry run |
| `/movements` | `Movements/Movements.razor` (+ `MovementDialog.razor`, `BulkMovementDialog.razor`, `MovementDetail.razor`) | `Movements.View` | Approval queue, requests, bulk check-in/transfer, detail |
| `/contracts` | `Contracts/Contracts.razor` (+ `ContractEditor.razor`, `EmployerEditor.razor`) | `Contracts.View` | Employers with contact person (primary contact with badge, maps link), contracts, expiring contracts with affected workers |
| `/access-control`, `/access-control/groups` | `AccessControl/AccessCommands.razor`, `AccessGroups.razor` | `AccessControl.View` | Command log with retry / complete / cancel; door groups |
| `/reports` | `Reports/Reports.razor` (+ `ReportParameterFields.razor`, `ReportSchedules.razor`, `ReportScheduleEditor.razor`) | `Reports.View` | Run PDF/XLSX/CSV; scheduled deliveries |
| `/inquiries`, `/inquiries/worker-beds`, `/inquiries/worker-movements` | `Inquiries/InquiriesHome.razor` (redirect), `Inquiries/WorkerBedsInquiry.razor`, `Inquiries/WorkerMovementsInquiry.razor` (+ `Inquiries/InquiryFilters.razor`, `Shared/InquiryTabs.razor`) | `Inquiries.View` (export `Inquiries.Export`) | Worker data with bed end date (QuickGrid, 50 per page) and worker movement history (grouped by worker, 20 workers per page); shared filter bar: employer, nationality, ID / Iqama expiry with operator and one or two dates, search, worker picker (chips); Export PDF / Excel in the UI language |
| `/setup` | `Setup/SetupHome.razor` | `Setup.View` | Cards for the four sections (`Helpers/SetupSections.cs`): Workers setup (Nationalities, Employers, Worker categories), Accommodation setup (Room types), Maintenance setup (Maintenance request categories), Asset setup (Asset manufacturers, Asset models) |
| `/setup/nationalities`, `/setup/worker-categories`, `/setup/room-types`, `/setup/maintenance-categories`, `/setup/asset-manufacturers`, `/setup/asset-models` | `Setup/LookupList.razor` (+ `Shared/SetupTabs.razor`) | `Setup.View` (save `Setup.Edit`, delete `Setup.Delete`) | One reference list: search, show retired, manufacturer filter for models; code (locked after creation), name, Arabic name, sort order, in-use count, built-in / retired badges; modal editor; delete only when unused and not built-in. Dropdowns elsewhere read the lists through `Services/Ui/LookupCatalog.cs` (`Name(kind, code)` picks the Arabic name under `ar`) |
| `/setup/employers` | `Setup/SetupEmployers.razor` (reuses `Contracts/EmployerEditor.razor`) | `Setup.View` (save `Contracts.Edit`) | Employers with contacts (primary contact column with name, title, mobile, e-mail and **Primary** badge; address column with Short Address and maps link), contract summary and active workers; link to `/contracts?employerId=` |
$1| `/setup/email-account` | `Setup/EmailAccount.razor` | `EmailSetup.View` (save / test `EmailSetup.Edit`) | Outgoing mail server (enabled switch, host, port, security with the usual port suggested, username, password field that never shows the stored value, remove-password tick) and sender identity (from address and name, reply-to); side card with the active mail source and a **Send test e-mail** box that reports the server's answer and links to the log. Listed on the Setup home and tabs only for holders of the permission (`SetupScreen.Policy`) |
| `/setup/email-log` | `Setup/EmailLog.razor` | `EmailSetup.View` (retry `EmailSetup.Edit`) | Waiting / failed / sent-in-24-hours tiles, status and search filters, 25 per page with recipient, subject, kind, status with next attempt or sent time, attempts and error; detail dialog with the body (redacted for sign-in mails) and **Retry** |
| `/setup/notifications` | `Setup/NotificationSetup.razor` | `NotificationSetup.View` (save / reset `NotificationSetup.Edit`) | The event catalogue grouped by category with an enabled switch per row, channel badges, recipients summary and lead time; editor dialog (xl) with sections Delivery (in-app, e-mail, push and SMS shown as not available, optional for users, lead time), Recipients (people concerned, roles, named users) and Texts (EN/AR subject and body, placeholder chips, shipped wording, **Preview** in both languages), **Reset to defaults** |
| `/admin/users`, `/admin/users/new`, `/admin/users/{id}` | `Admin/Users.razor`, `Admin/UserEdit.razor` | `Users.View` | Users, roles, building access, suspension, validity, per-user audit |
| `/admin/roles`, `/admin/roles/new`, `/admin/roles/{id}` | `Admin/Roles.razor`, `Admin/RoleEdit.razor` | `Roles.View` | Roles and permission matrix |
| `/admin/audit` | `Admin/AuditLog.razor` | `Users.View` | Estate-wide audit log |
| `/admin/settings` | `Admin/Settings.razor` | `Settings.View` | Approval switches, reservation expiry, over-contract policy, contract and identity-expiry warning days, access-control mode |
| `/admin/migration` | `Admin/DataMigration.razor` (hosts `Shared/ImportPanel.razor`) | `Settings.View` for the page; each import needs its dataset's Edit permission | Templates, dry-run reconciliation by building, cutover |
| `/report/{Token}` | `Public/ReportIssue.razor` (`PublicLayout`) | anonymous | The form a room QR code opens |

### 4.2 Mobile app (`src/Accommodation.Mobile/Components/Pages/`)

Shell: bottom tabs on phones, rail on tablets, sidebar on desktop (`Components/Layout/MainLayout.razor`,
`NavMenu.razor`). Offline banner, toasts, FAB, bottom sheets in `Components/Shared/`.

| Route | Page file | Permission | Content |
|---|---|---|---|
| `/login`, `/forgot-password` | `Account/Login.razor`, `Account/ForgotPassword.razor` | anonymous | Sign-in, MFA, tokens in SecureStorage |
| `/` | `Home.razor` | signed in | KPIs, assigned work, sync state |
| `/inventory` | `Inventory/Buildings.razor` | `Inventory.View` | Buildings in scope (cached in SQLite) |
| `/inventory/buildings/{BuildingId}` | `Inventory/Floors.razor` | `Inventory.View` | Floors; a **Location** row (`Shared/BuildingLocation.razor`) when the office entered an address: a bottom sheet with the pin on Google Maps (`wwwroot/js/maps-view.js`, key from `GET api/settings/maps` through `Services/Data/GoogleMapsKeys.cs`, JSON-cached and re-read every 15 minutes), the address, the Short Address and **Open in Google Maps** (`Launcher`); the address columns live on `CachedBuilding` |
| `/inventory/floors/{FloorId}` | `Inventory/Rooms.razor` | `Inventory.View` | Rooms with derived state |
| `/inventory/rooms/{RoomId}` | `Inventory/RoomInventory.razor` | `Inventory.Edit` | Room-by-room count: observed state, worker found, note, photos; queued for sync |
| `/maintenance`, `/maintenance/{Id}`, `/maintenance/new` | `Maintenance/MaintenanceList.razor`, `MaintenanceDetail.razor`, `NewMaintenance.razor` | `Maintenance.View` / `Maintenance.Edit` | "Assigned to me" list, status changes, camera photos |
| `/maintenance/preventive/{Id}` | `Maintenance/PreventiveDetail.razor` | `Maintenance.View` | Visit checklist, start / complete / skip |
| `/scan` | `Scan.razor` (+ `ScanPage.xaml`) | `Maintenance.View` | Room QR scan → room → new request or inventory |
| `/more`, `/more/sync`, `/more/reports` | `More/More.razor`, `SyncStatus.razor`, `Reports.razor` | signed in / `Reports.Export` | Language (EN/AR, RTL), theme, Hijri, sync queue, report download |

Texts: every `L["Key"]` goes through `ServerStringLocalizer<T>`, which serves the office-edited wording from
`TranslationStore` (loaded at start-up in `Routes.razor`, JSON-cached, re-checked every minute while the app is open and on reconnect; the shell re-renders at once and a screen already open shows the new wording when it is next opened) and falls back
to the embedded resx; the shell re-renders when a newer bundle arrives.

---

## 5. Roles and permissions matrix (as seeded)

Source: `src/Accommodation.Api/Data/Seeding/DbSeeder.cs` (`SeedPermissionsAsync`, `SeedRolesAsync`) and
`src/Accommodation.Contracts/Features.cs`. The catalogue is `Features.All × {View, Edit, Delete, Export}` plus
`Workers.ViewSensitive`. System roles are kept in step with the catalogue at start-up (new permissions are added,
nothing is removed); custom roles are managed under Administration › Roles. A user may hold several roles; the
effective permission set is the union. Building scope is per user (`AllBuildings` or `UserBuildings`), not per role.

| Feature | Administrator | Camp Manager | Technician | Inventory Clerk |
|---|---|---|---|---|
| Dashboard | * | View, Edit, Export | View | View |
| Inventory | * | View, Edit, Export | View | View, Edit, Export |
| Beds | * | View, Edit, Export | View | View, Edit |
| Workers | * | View, Edit, Export, **ViewSensitive** | — | View |
| Maintenance | * | View, Edit, Export | View, Edit | View, Edit |
| Assets | * | View, Edit, Export | View | — |
| Movements | * | View, Edit, Export | — | — |
| Contracts | * | View, Edit, Export | — | — |
| Reports | * | View, Export | View, Export | View, Export |
| Inquiries | * | View, Edit, Export | — | View, Export |
| AccessControl | * | View, Edit, Export | — | — |
| Setup | * | View, Edit, Export | — (reads the lists and texts) | — (reads the lists and texts) |
| Users | * | — | — | — |
| Roles | * | — | — | — |
$1| EmailSetup | * | — | — | — |
| NotificationSetup | * | — | — | — |
| Delete (any feature) | * | — | — | — |

`*` = `GrantsAllPermissions`, emitted as the single `*` permission claim. Administrators are the only users who
can grant the Administrator role, and a scoped user administrator can only grant buildings inside their own scope
(`AdminUserEndpoints.cs`). `Workers.ViewSensitive` unmasks national ID / Iqama in JSON and in reports; everyone
else sees a masked value.

---

## 6. Approval workflows

Rules live in `src/Accommodation.Api/Infrastructure/MovementService.cs`; switches in `SystemSettings`
(Administration › Settings). Every write runs in one **read-committed** transaction that first takes update locks,
in a fixed order, on the movement, the worker's employer, the worker and the beds involved (so two requests for one
bed, one worker or one employer's last contracted bed take turns while every reader, under read-committed
snapshot, carries on), with a retry on deadlock or number collision; the filtered unique index on `Beds.WorkerId`
backs "one bed per worker" at the database. The other bed writers (estate edits, maintenance holds and releases,
inventory confirmation) lock the bed rows the same way through `Infrastructure/RowLocks.cs`. Section 11.1 records
why this replaced serializable isolation.

### 6.1 Single movement: request → approval → execution

```mermaid
sequenceDiagram
    actor R as Requester (Movements.Edit)
    participant API as POST api/movements
    participant MS as MovementService
    participant DB as SQL Server (read-committed tx, row locks)
    participant N as NotificationService
    participant AC as AccessControlService
    actor A as Approver (Movements.Edit, not the requester)

    R->>API: RequestMovementRequest (type, worker, toBed, reason, exceptionReason)
    API->>MS: RequestAsync
    MS->>DB: load worker, current bed, target bed (tracked)
    MS->>MS: LoadAndCheck: scope, bed free, worker has no other bed, contract capacity
    alt settings require approval for this type, or over-contract exception
        MS->>DB: insert Movement(Requested, RequiresApproval = true)
        MS->>N: MovementApprovalRequested → approvers in the building (not the requester)
        A->>API: POST api/movements/{id}/approve (note)
        API->>MS: ApproveAsync
        MS->>MS: 403 if approver == requester (self-approval)
        MS->>MS: LoadAndCheck again (409 if the bed or worker changed since the request)
        MS->>DB: apply beds, Movement(Executed)
        MS->>AC: OnMovementExecuted → queue Grant / Revoke commands
        MS->>N: MovementDecided → requester
    else no approval needed
        MS->>DB: apply beds, Movement(Executed)
        MS->>AC: OnMovementExecuted → queue Grant / Revoke commands
    end
    MS-->>R: MovementDto with the full trail
```

What "apply" does per type (`ApplyAsync`):

| Type | Beds | Worker | Access commands |
|---|---|---|---|
| Reservation | target → Reserved for the worker until `ReservedUntil` (default now + `ReservationExpiryHours`, 48 h) | — | — |
| CheckIn | target → Occupied; any other bed held for the worker is released | `CheckedInAt`, `IsActive = true` | Grant at the target building |
| Transfer | current → Available (or keeps UnderMaintenance / OutOfService), target → Occupied | — | Revoke at the old building and Grant at the new one when the building changes |
| CheckOut | current → Available | `CheckedInAt = null` | Revoke |
| MoveOut | current released, other reservations released | `IsActive = false` | Revoke |

Both locations are stored as text snapshots (`FromLocation`, `ToLocation`, e.g. `B1 / 105 / A`) so the history
survives later changes to the estate. Key and card handover and the check-out inspection are recorded on the movement.

### 6.2 Movement states

```mermaid
stateDiagram-v2
    [*] --> Requested : request, approval required
    [*] --> Executed : request, no approval required
    Requested --> Approved : approve (not by requester)
    Approved --> Executed : beds applied in the same transaction
    Requested --> Rejected : reject (note)
    Requested --> Cancelled : requester withdraws
    Executed --> Cancelled : reservation released by hand
    Executed --> Expired : reservation lapsed (MovementScheduler, every 10 min)
    Rejected --> [*]
    Cancelled --> [*]
    Expired --> [*]
    Executed --> [*] : corrected only by a new movement
```

### 6.3 Bulk check-in and transfer

`POST api/movements/bulk` (≤ 200 items, each worker and bed at most once). Every item is validated first
(`BuildAsync`), with per-item errors returned as `Items[i]` validation problems; nothing is written if any item
fails. If any item needs approval, the whole batch waits (`RequiresApproval` on all, one `BatchId`, one
notification per approver); otherwise all are executed in one transaction. Approval is per movement
(`/approve` on each), so an approver can still reject one line of a batch.

### 6.4 Reservation expiry

```mermaid
sequenceDiagram
    participant S as MovementScheduler (10 min)
    participant MS as MovementService.ExpireReservationsAsync
    participant DB as SQL Server
    participant N as NotificationService
    S->>MS: now
    MS->>DB: beds Reserved with ReservedUntil < now
    loop each bed
        MS->>DB: reservation movement → Expired ("Reservation expired")
        MS->>N: ReservationExpired → requester
        MS->>DB: bed → Available (ReservedForWorkerId, ReservedUntil cleared)
    end
```

The `NotificationDispatcher` sweep also warns about reservations that are about to expire (`ReservationExpiring`).
A worker who checks in elsewhere gives up any reservation still held for them.

### 6.5 Over-contract policy

`ContractService.CapacityAsync` compares the employer's contracted beds in force today with the beds its workers
occupy or hold (reservations count). For a Reservation or CheckIn that would exceed the contract:

| `OverContractPolicy` (Settings) | Behaviour |
|---|---|
| `Warn` (default) | Allowed as an exception: `ExceptionReason` is required, `OverContract = true`, and the movement always goes through approval regardless of the type switches. |
| `Block` | Refused with 409 until the employer's contracted beds are raised. |

`GET api/movements/capacity/{employerId}` lets the clients show the warning before the request is sent
(`Movements/MovementDialog.razor`). The contract expiry warning window (`ContractExpiryWarningDays`, default 60)
drives `GET api/contracts/expiring`, the dashboard's "contracts nearing expiry" and the daily notification sweep.

**Contracts by rooms** (`ContractUnit`, 8 December 2026). A contract by a *number of rooms* is a bed contract in
disguise: `ContractedBeds = ContractedRooms × BedsPerRoom`, counted estate-wide like any other. A contract by
*specific rooms* lists the rooms (`ContractRooms`); its `ContractedBeds` is the number of beds in them, and while it
is in force those rooms belong to the employer:

* a Reservation, CheckIn or Transfer of another employer's worker into one of them is refused with 409 "Room is
  contracted to another employer" (`MovementService.LoadAndCheckAsync`, `ContractService.RoomHolderAsync`), whatever
  the over-contract policy, and `GET api/beds/recommend` never proposes such a room (its own rooms score +80 for the
  employer's workers, reason `ContractedRoom`);
* a bed inside the employer's own rooms is never over contract; a bed outside them draws on the employer's bed and
  room-count contracts only (`Capacity.FreeOutsideRooms = Contracted − RoomBeds − UsedOutsideRooms`), so with no other
  contract it is an exception under `Warn` and refused under `Block`;
* a room is in one active contract at a time for overlapping periods, for any employer (409 "Room already
  contracted" on save and on import);
* the daily pass recomputes `ContractedBeds` of the room contracts from the beds now in their rooms before the
  employer summaries (`ContractService.RefreshAllSummariesAsync`).

`tests/Accommodation.Api.Tests/ContractRoomTests.cs` covers both units.

### 6.6 Maintenance and inventory workflows (for completeness)

* Corrective request: `New → Assigned → InProgress → Completed`, with `OnHold` and `Cancelled`; 409 on an invalid
  transition. `AffectsBedAvailability` moves the bed to Under Maintenance on creation and releases it on completion
  or cancellation, which changes operational capacity immediately. An open request against an asset holds the asset
  `UnderMaintenance`.
* Preventive visit: `Scheduled → InProgress → Completed | Skipped`; completing or skipping materialises the next
  occurrence from the plan's frequency and interval, skipping slots already in the past.
* Inventory count: lines with a discrepancy are resolved by the office (`Confirmed` applies the observed state,
  `Dismissed` keeps the system, `RaiseMaintenance` opens a linked request); the report is `Resolved` once every
  discrepancy line has an action.

---

## 7. Integration plan

### 7.1 E-mail

`src/Accommodation.Api/Infrastructure/Email.cs`: `IEmailSender` with one implementation, `SmtpEmailSender` (BCL
`SmtpClient`; port 465 "SSL/TLS" is implicit TLS, which `SmtpClient` does not speak, so `ImplicitTlsSmtp` opens an
`SslStream` itself and sends the message `SmtpClient` serialised). `EmailAccountResolver` picks the account per
send: the row saved under **Setup › Email account** (`EmailAccountSettings`, password protected with ASP.NET Core
Data Protection, `AddDataProtection().SetApplicationName("Accommodation.Api")` with the same optional
`DataProtection:KeysPath` / DPAPI settings as the web app, so a farm must share the key folder) when it is enabled and
has a host and a from address; else the `Email:*` configuration (`Email:Password` from user-secrets or an environment
variable, never `appsettings`); else `.eml` files in `Email:PickupDirectory` (`App_Data/mail`), which development and
the test host use. **Send test e-mail** on the setup page tries the saved account at once and logs the outcome.

Every mail is a row of the outbox (`Infrastructure/EmailOutbox.cs`, table `EmailMessages`, Setup › Email log):
notification copies are drained by the dispatcher with backoff (1 min, 5 min, 15 min, then hourly; `Failed` after
`Notifications:MaxEmailAttempts` attempts, an administrator can **Retry**); the administrator MFA code, the
password-reset link (`{Notifications:WebBaseUrl}/reset-password?token=...`) and scheduled reports
(`ReportScheduleRunner`, attachment per run, subject prefixed `[CPC Accommodation]`) are tried inside the request and
fall back to the queue. Sign-in and reset mails (`Kind` = Auth) keep their text only while a retry may need it: the
log shows them redacted. The test factory runs with `Auth:MfaAcceptAnyCode` off and reads the code from the pickup
mail; `tests/Accommodation.Api.Tests/EmailSetupTests.cs` also drives a throw-away SMTP listener on the loopback
interface to prove the saved account is used.

Remaining: production SMTP host, port, TLS, sender address and credentials (`Email__Password` as an environment
variable or user-secret, see `README.md` and `deploy/api.appsettings.Production.example.json`), and
`Notifications:WebBaseUrl` set to the public address of the office app so the reset link resolves.

### 7.2 Access-control platform

Contract (`src/Accommodation.Api/Infrastructure/AccessControlProviders.cs`):

```csharp
public interface IAccessControlProvider
{
    Task<string> GrantAsync(AccessCredentialRequest request, CancellationToken ct);   // returns the platform reference
    Task<string> RevokeAsync(AccessCredentialRequest request, CancellationToken ct);
    Task<IReadOnlyList<ExternalCredential>> ListAsync(string groupCode, CancellationToken ct); // for reconciliation
}
public sealed record AccessCredentialRequest(Guid CommandId, string EmployeeNumber, string WorkerName, string GroupCode, string? GroupExternalId, string? BuildingCode);
public sealed record ExternalCredential(string EmployeeNumber, string GroupCode);
```

`CommandId` is the idempotency key: implementations must be safe to call again with the same id, because the
dispatcher retries. Biometric data never passes through this interface; enrolment and storage stay in the platform.

Implementations:

* `StubAccessControlProvider` — in-memory; records calls, can be told to fail; used by tests and demos
  (`AccessControl:UseStub`).
* `HttpAccessControlProvider` — skeleton JSON client to be adapted to the confirmed vendor:
  `POST {base}/credentials/grant`, `POST {base}/credentials/revoke`, `GET {base}/credentials?group=`; API key as a
  bearer token from `AccessControl:ApiKey` (user-secrets). Non-2xx throws, which the dispatcher turns into a retry.

Flow (`src/Accommodation.Api/Infrastructure/AccessControlService.cs`):

1. **Queue inside the movement transaction.** `OnMovementExecutedAsync` writes `AccessCommands` rows: Grant on
   check-in, Revoke + Grant on a transfer between buildings, Revoke on check-out and move-out. One door group per
   building (`AccessGroups`, created on first use); restricted groups are managed separately. An open command of
   the same kind for the same worker and group is not queued twice.
2. **Dispatch** (`AccessControlDispatcher`, every minute, mode `Api` only): sends due commands through the provider;
   success → `Confirmed` with the platform reference; failure → `Attempts++`, `NextAttemptAt = now + backoff`
   (1 min, 5 min, 15 min, 1 h, then 4 h), `Failed` after the limit. Operators can `retry`, `complete` by hand or
   `cancel` from Access control › Commands.
3. **Daily sweep**: workers still housed under an employer contract that has ended, with no other contract in
   force, get a Revoke (`Trigger = ContractExpired`, one per worker and contract via `DedupeKey`).
4. **Daily reconciliation**: `ListAsync` per building group is compared with the beds' occupants; a credential
   whose holder no longer lives there gets a Revoke, an occupant without one gets a Grant
   (`Trigger = Reconciliation`).
5. **Manual fallback** (mode `Manual`, the default until the vendor is confirmed): nothing is sent; commands stay
   `Pending` and the `access-control-daily` report (`Reports/Builders/AccessControlDailyReportBuilder.cs`) lists
   the day's grants and revokes for the security desk, who confirm each with `POST .../commands/{id}/complete`
   (status `ManuallyCompleted`, with their name and note). This report can be scheduled by e-mail like any other.

Remaining: vendor and licence confirmation, the real request/response mapping in `HttpAccessControlProvider`,
mapping of `AccessGroups.ExternalId`, and a connectivity check for the summary's `ProviderAvailable`.

### 7.3 Notifications

`Infrastructure/NotificationCatalog.cs` is the catalogue of events the system raises, each built from a real trigger in
the code: maintenance request created / assigned / completed / overdue, preventive visit due / overdue, movement
approval requested (single and batch), movement decided, reservation expiring / expired, contract expiring / expired,
identity document expiring / expired, bed end date approaching, inventory count submitted, user account created,
password changed. A definition carries the category, the `NotificationType` shown in the inbox, the placeholders, which
scope rules it supports (managers of the building, the assigned technician, the requester), whether it has a lead
time, and the shipped defaults: channels, recipients, lead days (1 / 60 / 30 / 7) and EN/AR templates. The seeder
writes one `NotificationEventSettings` row per event; administrators edit them under **Setup › Notifications**.

Trigger points call `INotificationService.RaiseAsync(eventKey, NotificationContext)` (`Infrastructure/NotificationService.cs`,
helpers such as `RequestAssignedAsync`, `MovementDecidedAsync`, `UserAccountCreatedAsync`): the context carries the
placeholder values as `TemplateValue(En, Ar)` pairs (bilingual names fall back to English), the building code, the
requester and technician ids, users to exclude (the actor is never told about their own action), the link and a
dedupe key. `RaiseAsync` reads the event's settings, resolves recipients (building managers = holders of the event's
`ManagerPermission` in that building, roles, named users, technician with a fallback to the managers when nobody is
assigned, requester), drops excluded users and users already notified for the dedupe key, applies the user's mutes
when the event is optional, renders subject and body in each recipient's `PreferredLanguage` (`ar`, else English; an
empty Arabic template falls back to the English one; unknown placeholders render as nothing) and writes the
`Notifications` row (`Code` null, so the office shows the stored text) plus an outbox row when the e-mail channel is on
and the user has `EmailNotifications`. `SweepAsync(now, ct, daily)` runs the overdue and reservation checks every
minute and the "approaching" checks once a day with the configured lead days; dedupe keys per record and date make
them idempotent. The web app shows the bell, `/notifications` and `/notifications/preferences`; e-mail links are made
absolute with `Notifications:WebBaseUrl`.

**Language of server-generated texts** (dry-run defect D-017). Notifications are now rendered by the API in the
recipient's own language from the administrator's templates (above), so a row carries the final text and no code.
Maintenance timeline entries are still written without knowing the reader's language; each such text is
therefore stored twice: as an English sentence (`Title`/`Body`, `MaintenanceEvent.Text`), which e-mails, old rows and
clients that do not know a code fall back to, and as a message code with a JSON argument list (`Code`/`Args`,
`Infrastructure/ServerText.cs`, factory `MaintenanceEvents`). The office app renders the code from its own resources
(`N.{Code}.Title`, `N.{Code}.Body`, `E.{Code}`; `Helpers/ServerText.cs`): an argument of the form `@Enum.Member` is
localised through the enum's resource, and a `.One` variant of the resource is used when the first argument is `1`,
which is how "1 check-in movement awaits approval" and "3 check-in movements await approval" agree in number (D-012).
A user's own note (a status change with a note, a decision note) is free text and is shown as written.

### 7.4 Not in scope of the initial release (per the prompt)

Billing and ZATCA, spare-parts inventory and purchasing, employer portal, automated HR integration, additional
access-control platforms, formal inspection rounds. The design keeps the seams for them (employer and worker
entities, `IAccessControlProvider`, the report catalogue) but none is started.

---

## 8. Migration plan

### 8.1 Templates

One XLSX template per dataset, generated by `src/Accommodation.Api/Infrastructure/Import/ImportTemplates.cs` and
downloadable from the web pages `Admin/DataMigration.razor` (all datasets) and `Workers/WorkerImport.razor`
(workers only). Shared DTOs: `src/Accommodation.Contracts/Import/ImportContracts.cs`.

| Dataset | Sheet columns (summary) | Target tables |
|---|---|---|
| Accommodation structure | Site code/name/city; building code/name; floor number/name; optional "Site name (Arabic)", "Building name (Arabic)", "Floor name (Arabic)"; room number, type (a Setup › Room types code or name), capacity; bed code | `Sites`, `Buildings`, `Floors`, `Rooms`, `Beds` (room `QrToken` generated) |
| Employers and contracts | Employer code/name, optional "Employer name (Arabic)"; contract number, start, end, "Unit" (Beds, Rooms or Specific rooms), contracted beds (by beds), "Contracted rooms" and "Beds per room" (by rooms), "Rooms" as building code/room number pairs (by specific rooms), allocated building codes | `Employers`, `EmployerContracts`, `ContractBuilding`, `ContractRooms`. The template carries no address or contact people: those are entered on the Employer form (address card, contacts) after the import |
| Workers and current assignments | Employee number, full name, optional "Full name (Arabic)", nationality, national ID / Iqama, "National ID expiry", phone, employer code, expected check-out, "Category" (a Setup › Worker categories code or name; built-in Labour, Skilled, Supervisor, Driver, Staff, Other), "Shift" (Day, Night, Rotating), building / room / bed of the current bed | `Workers`, `Beds.WorkerId` (+ an executed `CheckIn` movement with reason "Migrated from Excel"; no access-control command is queued, the daily reconciliation covers migrated occupants) |
| Assets | Tag, name, optional "Name (Arabic)", category, serial, manufacturer and model (Setup › Asset manufacturers / models; the model must belong to the manufacturer), purchase date and cost, warranty end, building / room / bed, status | `Assets` |
| Open maintenance requests | Building / room / bed, category (Setup › Maintenance request categories), priority, description, reported at, due at, technician employee number, cost | `MaintenanceRequests` + first `MaintenanceEvent` |

### 8.2 Import rules (`Infrastructure/Import/ImportService.cs`, `Endpoints/ImportEndpoints.cs`)

* `POST api/import/{dataset}` in dry-run mode parses the file and returns per-row results (row number, key,
  outcome and messages) and a **reconciliation of counts by building** (by employer for contracts) — so the trial can be
  compared with the source system before cutover. The dry run applies the rows inside a transaction and rolls it back,
  so database constraints are checked too; nothing is written.
* The real run applies the same file in **one transaction**; any row error rolls everything back and returns the
  same per-row report.
* Workers: a national ID / Iqama that appears twice in the file, or already exists in the database, is **rejected**
  (duplicate-ID rule); an employee number that already exists **links** to the existing worker (master data updated,
  no duplicate row) rather than creating a second one. `POST`/`PUT api/workers` enforce the same national-ID
  uniqueness (409). Housing a worker counts against the employer's contracted beds exactly like a check-in, so
  employers and contracts are imported before workers.
* Lookups are by business code (building code, room number, bed code, employer code, employee number), never by GUID.
* Reference values (room type, nationality, worker category, maintenance category, manufacturer, model) must be
  the code or the English or Arabic name of an active item of the Setup lists (`LookupService`); the row error names
  the screen to add a missing item under, so a new nationality or category is added once in Setup and the file is
  re-checked. The nationality and the worker category are optional in the Workers sheet.
* Movement (`MV-`) and request (`MR-`) numbers for the rows of an import are reserved up front from the same
  counters the live screens use (`NumberSequences`), on a connection of their own that commits at once, so a
  running import never makes a check-in or a new request wait; a dry run, a rejected import or rows that do not
  house anyone leave the reserved numbers unused, which shows as a gap in the sequence and is harmless.
* Required permission: the Edit permission of the dataset's feature (`Settings.Edit` for the structure, `Contracts.Edit`,
  `Workers.Edit`, `Assets.Edit`, `Maintenance.Edit`); rows for buildings outside the caller's scope are rejected.

### 8.3 Trial migration and cutover checklist

1. Agree the source extracts and their formats (see Open decisions) and fill the five templates from them.
2. Load the **test environment** (`test-db` / `test-api` launch profiles locally, or the staging site published with
   `deploy/publish.ps1 -Environment Staging` and started the first time with `Seed__DemoData=false`, section 8.4) in order:
   structure → employers and contracts → workers and assignments → assets → open requests.
3. For each dataset run the dry run, fix the file until it has zero errors, then run for real.
4. **Reconcile counts by building**: beds per state, workers housed per building and per employer, contracted vs
   occupied per employer, open requests per building — against the source system and against
   `GET api/dashboard/summary` and the `occupancy`, `workers`, `contracts` and `maintenance` reports.
5. Walk the bed map of two buildings room by room with the camp team; run one mobile inventory count per building
   and resolve the discrepancies — the result is the first acceptance of the migrated data.
6. **Pre-cutover full backup.** Before the production import, take a full set of the production database and its
   (still empty) attachments folders with `deploy/Backup-Accommodation.ps1 -WithLog` so that a failed or wrong final
   import is undone with `deploy/Restore-Accommodation.ps1 -Replace` instead of by hand (`docs/backup-restore.md`,
   section 4.2). Keep this set outside the retention window until the go-live set exists.
7. Freeze movements in the old process; take the final extracts; repeat steps 3–4 on the production database
   (`Seed:DemoData` off — the Production publish and the API both refuse it — `Seed:Enabled` on for the first
   administrator only, then off). The production sites run the build that passed UAT, promoted with
   `deploy/publish.ps1 -Environment Production -PromoteFrom <staging folder>` (section 8.4).
8. Print the room QR labels (`/inventory/{id}/qr-labels`) and distribute; create users, roles and building
   access; set Administration › Settings (approvals, reservation hours, over-contract policy, contract and identity
   warning days, access-control mode). Later changes to the estate are made under Inventory › Estate setup
   (`/inventory/estate`), not by re-importing.
9. **Go-live backup and post-restore check.** Take the go-live set (`Backup-Accommodation.ps1 -WithLog`), restore it
   side by side on the test SQL instance (`Restore-Accommodation.ps1 -CheckDb`, `docs/backup-restore.md` section 4.1),
   start a test API against the copy and run the post-restore check (section 5 there: health, sign-in, dashboard
   figures against the reconciled counts of step 4, one photo, one worker document). Register the daily task
   (`Register-AccommodationBackupTask.ps1`), confirm the first `OK` line in `backup.log`; go live.

### 8.4 Staging and production environments

Two environments, each with its own API and web sites, SQL database, attachment and key-ring folders and
`Jwt__SigningKey`. Both run the same binaries; only `ASPNETCORE_ENVIRONMENT` and the settings it selects differ.

| | Staging | Production |
|---|---|---|
| Publish folder | `artifacts/publish/staging/{api,web}` (`deploy/publish.ps1 -Environment Staging`) | `artifacts/publish/production/{api,web}` (`-Environment Production`, normally `-PromoteFrom` the staging folder) |
| Environment | `ASPNETCORE_ENVIRONMENT=Staging` in the generated `web.config` | `ASPNETCORE_ENVIRONMENT=Production` in the generated `web.config` |
| Settings files | `appsettings.json` + `appsettings.Staging.json` (repo, shipped): seed and demo estate on, real MFA code, mail to the pickup folder, both dispatchers on with the stub access-control provider, ASP.NET Core request logging at Information; web `Api:BaseUrl` placeholder | `appsettings.json` + `appsettings.Production.json` (from `deploy/*.appsettings.Production.example.json`): seed off after the first administrator, SMTP relay, vendor access control, ASP.NET Core logging at Warning; `appsettings.Staging.json` is not shipped |
| From the host (environment variables) | API: `ConnectionStrings__Default`, `Jwt__SigningKey`, `Attachments__RootPath` (absolute), `Notifications__WebBaseUrl`, `Seed__Users__<n>__Password`; web: `Api__BaseUrl`, `DataProtection__KeysPath` | the same, plus `Email__Password`, `AccessControl__ApiKey`, and for the first start only `Seed__Enabled=true` and `Seed__Users__0__Password` |
| Field app | "Staging" in the server picker | "Production" in the server picker (default of a Release build) |

Fail-fast: in Staging and Production the API stops at startup with an `InvalidOperationException` naming every missing
setting among `ConnectionStrings:Default`, `Jwt:SigningKey`, an absolute `Attachments:RootPath` and a non-placeholder
`Notifications:WebBaseUrl` (`*.example.*` hosts count as placeholders); in Production it also refuses `Seed:DemoData`
and `Auth:MfaAcceptAnyCode`. The web app refuses a missing or placeholder `Api:BaseUrl`. `appsettings.json` carries no
connection string and no API address; Development's are in `appsettings.Development.json`.

Promotion: a build that passed UAT on staging is promoted with `-PromoteFrom`, which copies the staging folders
unchanged, drops `appsettings.Staging.json`, rewrites the environment in `web.config` and refuses the result if the
API settings would seed demo data or accept any MFA code. The build identifier (`1.0.0+<commit>`, the product version
of `Accommodation.Api.dll`) is printed and is the same on both sides.

---

## 9. Phased implementation plan

| Phase | Scope | Status |
|---|---|---|
| 0 — Foundations | Solution layout, Contracts, EF Core model and migrations, seeder, JWT + refresh + admin MFA, permission policies, building scope, problem details, idempotency, audit interceptor and log, health endpoints, deployment templates | **Delivered** |
| 1 — Inventory and maintenance (field first) | Site → bed hierarchy with five states, bed map, mobile inventory count with offline cache and sync, discrepancy resolution, corrective maintenance with photos, technician assignment, statuses, overdue, repair cost, QR scan | **Delivered** |
| 2 — Workers, employers, contracts | Worker and employer master data, masking of identity data, contracts with bed limits and expiry window, capacity arithmetic | **Delivered** |
| 3 — Movements | Reservation with expiry, check-in, transfer, check-out, move-out; configurable approvals, no self-approval, over-contract policy, bulk movements, key/card handover, check-out inspection, full history | **Delivered** |
| 4 — Reports and dashboard | 12 indicators, operational capacity and contractual gap, 11 reports in PDF/XLSX/CSV, scheduled e-mail delivery | **Delivered** |
| 5 — Preventive maintenance and assets | Plans, occurrences, checklists, hourly scheduler, asset register with automatic UnderMaintenance | **Delivered** |
| 6 — Notifications | In-app inbox and e-mail copies, sweeps for overdue/expiring conditions, user preference | **Delivered** |
| 7 — Access control | Provider abstraction, command log, dispatcher with backoff, contract-expiry revokes, daily reconciliation, manual fallback report, groups | **Delivered** (stub provider; vendor client is a skeleton) |
| 8 — Excel import and migration | Five templates, dry run with per-row results and reconciliation by building, transactional run, duplicate national ID rejection, linking of existing employee numbers, web pages, tests | **Delivered** |
| 8b — Estate setup and worker profiles | Site → bed maintenance through the API and the Estate page (capacity enforcement, history guards, bulk beds), bed recommendations in the bed picker, worker category / shift / ID expiry, identity-expiry alerts with a configurable window, private worker documents, lookup by ID digits and bed code, employer contacts, dashboard filters by site and employer; one migration (`20261208051047_AddEstateWorkerProfilesAndSecurity`) | **Delivered** (`EstateTests`, `WorkerProfileTests`) |
| 9 — Production readiness | Real MFA: e-mailed one-time code, hashed, 10 min, 5 attempts (`Auth:MfaAcceptAnyCode` only in Development, warning elsewhere); password-reset mail and `/reset-password` page; refresh refused after account expiry; `Auth`, `Email`, `Notifications`, `AccessControl` sections in the production template; `README.md` covers `Email__Password`, `Notifications__WebBaseUrl`, `AccessControl__ApiKey`, the MFA requirement, a backup job, a restore drill and the test/production separation. Arabic in PDF reports: `Reports/Renderers/ArabicShaper.cs` shapes letters into presentation forms (lam-alef ligatures, diacritics kept) and reorders right-to-left runs for MigraDoc, which draws glyphs left to right; `PdfRenderer` applies it to every text and right-aligns Arabic cells (`ArabicShaperTests`). Sign-in hardening: an account locks for `Auth:LockoutMinutes` (15) after `Auth:LockoutAttempts` (5) wrong passwords (423 with a `locked` flag and `retryAfterSeconds`; the wrong-password answer itself stays 401 so accounts cannot be probed; audit `AccountLocked`; a good password or an administrator reset clears it), and `api/auth/login|mfa|forgot-password|reset-password` share a sliding-window limit of `Auth:RequestsPerMinute` (20) per client address (429, `Retry-After: 60`) — `LockoutTests`. Deployment rehearsed end to end on a developer machine with the published Release builds in the Production environment (migrations, first-administrator seed, mailed MFA, dashboard, PDF report, attachment, restart with seeding off); the steps are the "Rehearsal checklist" in `README.md`; the web key ring is DPAPI-protected on Windows (`DataProtection:ProtectKeysWithDpapi`). **Remaining:** production SMTP values filled in; real access-control vendor contract in `HttpAccessControlProvider`; font resolver for Linux hosting (Arial carries the Arabic glyphs on Windows) | **Mostly delivered** (`SecurityTests`, `ArabicShaperTests`, `LockoutTests`) |
| 9b — Volume and concurrency checks | Realistic estate loaded through the import templates (25 buildings, 6,000 beds, 5,000 workers, 3,000 assets, 500 requests); every interactive call timed under 110 ms warm; the long PDF reports were quadratic in MigraDoc and are now chunked (section 11). 25 simultaneous users for five minutes: an isolation level leaking onto pooled connections, a whole-row building update under every maintenance and inventory write, and serializable deadlocks on the movement number index were found and fixed (isolation reset interceptor, plain idempotency insert, read-committed movements with ordered row locks, `NumberSequences` counters, in-memory report sorts, two list indexes); afterwards no failures, p95 under 350 ms for every interactive call and 303 requests/s in a burst (section 11.1) | **Delivered** (`PdfRendererTests`, `ConcurrencyTests`) |
| 10 — Mobile distribution | Named API environments (Development / Staging / Production) with build-time hosts and a server picker on the sign-in page that signs out and wipes the device cache on switch; crash capture (AppDomain, unobserved tasks, platform handlers, Blazor `ErrorBoundary`) to a crash file posted on the next start to `POST api/client-logs`, logged at Error and listed for administrators; version gate (`GET api/public/app-version`, `MobileApp` section) with a blocking update page and a daily banner, fail-open offline; per-platform publish and signing commands, secret handling, MDM-versus-store options and a first-device checklist in `docs/mobile-distribution.md`. **Remaining:** signing material and real host names, CPC's platform/MDM decision, Android/iOS verification of the crash hooks | **In progress** (environments, picker, crash and update strategy delivered and verified on Windows; no release package yet; `ClientLogTests`) |
| 11 — UAT and go-live | `docs/uat-runbook.md`: staging setup, T01–T16 as scripted steps with expected results against the real routes and controls, bilingual/RTL/Hijri checklist, sign-off page and defect log. The three gaps writing it exposed are closed: `/movements/{id}` opens the Movements page with that movement's detail dialog (the target of notification and access-command links); the dashboard tile and the Contracts page's "Expiring only" switch follow the contract-expiry setting (`expiringOnly` on `api/contracts`, `ContractExpiryWarningDays` on the dashboard summary, `ContractExpiryWindowTests`); the asset register and daily access reports have Arabic names. Dry run of 8 December 2026 (runbook section 6): T01–T16 and the bilingual checklist executed end to end on a local staging setup from the built binaries; all office steps pass after nine web fixes made during the run (D-001 to D-009: a discarded "Reserved until" value, a missing access-denied page, a reset page that called a policy rejection an invalid link, and six cosmetic/Arabic defects); the ten S3 defects it logged (D-010 to D-019) were closed the same day (bed-picker counts, the access KPI, report labels and columns, audit filter entries, bulk-dialog field, QuickGrid padding rows, reserved-for names, and server texts rendered in the user's language, see 7.3); twenty step-level corrections were made to the runbook text. The field-app steps (T10 step 5, T11 step 9, T12 step 7, T14 steps 1–5, B15) were then driven on the Windows build of the field app in a phone-sized window, with the API stopped to rehearse the offline queue and the idempotent replay: all pass; the pass logged five mobile defects (D-020 to D-024: no camera preview on Windows, the offline strip hiding the pending count, an empty state instead of an offline hint when the API is unreachable, no pending marker on a request changed offline, and a bidi glitch for English text in the Arabic UI), all closed the same day (a typed room code where the platform has no camera, an offline strip that also covers an unreachable API and carries the pending count, cached request lists, a queued change applied at once with a "Pending sync" chip, bidi-safe free text and localised role names and timeline entries, each checked by hand on the Windows build); a sixth defect found while writing the user guides, D-025 (Confirm count placed a worker in a bed without a movement or an access grant), was closed the same day: the confirmation goes through `MovementService.RecordFromInventoryAsync`, so a worker found in a bed is checked in with a movement and a Grant and a worker missing from a bed is checked out with a movement and a Revoke (`InventoryResolutionTests`). Not exercised: scanning on a device with a camera, a snapshot older than 24 h, true flight mode, device photos, the Android and iOS builds, a real mail relay and the access-control vendor platform. Daily backups and the tested restore are delivered: `deploy/Backup-Accommodation.ps1`, `Restore-Accommodation.ps1` and `Register-AccommodationBackupTask.ps1`, rehearsed end to end on LocalDB on 8 December 2026, with the procedure, permissions, incident restore and quarterly test in `docs/backup-restore.md`. Separate test and production environments are delivered: `appsettings.Staging.json` in the API and web app, `deploy/publish.ps1 -Environment Staging|Production` with separate folders, the environment written into `web.config`, a `-PromoteFrom` promotion of the tested build and a refusal to publish Production with demo data, and a startup check that names every host-supplied setting missing in Staging or Production (section 8.4). User guides are delivered: `docs/user-guide-office.md` (the office app, task by task per role) and `docs/user-guide-field.md` (the field app: sign-in, inventory counts, scanning, maintenance, working offline), with screenshots under `docs/images/guide/`. **Remaining:** run it on the staging site with the migrated trial data and the field devices; cutover checklist (section 8.3) | **Runbook delivered and dry-run on a local staging setup**; execution on the real staging site not started |

Items outside the initial release (billing/ZATCA, spare parts, employer portal, HR integration, more access-control
platforms, inspection rounds) are not scheduled.

### 9.1 Gaps against the functional scope found while writing this document

The gaps found when this document was first written — accommodation setup through the UI/API with bulk bed
creation, bed recommendations, worker identity expiry with documents and configurable alerts, worker lookup by
identity number or bed code, employer contacts, and dashboard filters by site and employer — are now implemented
(phase 8b above; `EstateEndpoints.cs`, `WorkerDocumentEndpoints.cs`, `InventoryEndpoints.cs`,
`NotificationService.cs`, `DashboardEndpoints.cs`). What is still open:

* **Occupancy-rate denominator** — implemented as operational capacity (section 10); to be confirmed.
* **Access-control vendor client** — `HttpAccessControlProvider` remains a skeleton until the platform is confirmed.
* **Mobile store distribution** and **UAT** — phases 10 and 11 (Arabic shaping in PDF reports is now in phase 9).

---

## 10. Open decisions

| # | Decision | Current position in the code | Needed from |
|---|---|---|---|
| 1 | **Access-control vendor and API licence** | Mode `Manual` by default; `HttpAccessControlProvider` assumes `credentials/grant`, `credentials/revoke`, `credentials?group=` with a bearer API key. The daily manual report is the fallback. | CPC security / vendor: platform name, API availability and licence cost, group model, whether the API is idempotent by reference |
| 2 | **Hosting** | IIS in-process or Kestrel behind a reverse proxy; SQL Server with memory of its own (at least 4 GB `max server memory`; the concurrency check in section 11.1 shows what a starved instance does); sticky sessions needed for Blazor Server with more than one web node; attachments on a shared folder. `deploy/` has publish script and templates. | CPC IT: on-premises vs cloud, SQL Server edition, certificates, backup tooling, who runs migrations |
| 3 | **Approval authorities** | Approval is per movement type (five switches) and granted to anyone with `Movements.Edit` other than the requester; over-contract exceptions always need approval. No approval limits by amount, employer or building. | Camp management: who approves what, whether approvals should be a separate permission or role, escalation and SLA |
| 4 | **Existing data formats** | Five XLSX templates (section 8); lookups by business codes. | Data owners: current source (spreadsheets, HR export, access-control export), identity formats (national ID vs Iqama, 10 digits), employee-number uniqueness across employers |
| 5 | **Expected user volumes** | Designed for one company, several buildings, > 3,000 beds; measured at 25 buildings / 6,000 beds / 5,000 workers with every interactive call under 110 ms warm (section 11) and with 25 simultaneous users: no failures, p95 under 350 ms, 303 requests/s in a burst (section 11.1); 200-item bulk batches; Blazor Server circuits cost about 3–4 MB per open tab. | CPC: concurrent office users, number of field devices, number of technicians, peak check-in days |
| 6 | **.NET MAUI scope and distribution** | Android, iOS, Mac Catalyst and Windows targets build; scope is inventory, maintenance, preventive visits, scanning, reports. API URL per environment (Development / Staging / Production) selectable on the device; distribution routes, signing and update strategy documented as options in `docs/mobile-distribution.md`; no store or MDM path chosen. | CPC: device fleet (Android-only?), MDM in use, whether movements (check-in by scan) belong on mobile, offline duration |
| 7 | **Occupancy-rate denominator** | Occupied ÷ operational capacity (total − under maintenance − out of service), rounded to 0.1 %. | Confirm, or switch to total beds / contracted beds |
| 8 | **MFA delivery** | **Decided: e-mail one-time code.** A random 6-digit code is mailed at sign-in, stored hashed, valid 10 minutes, 5 attempts (`Auth` options). Needs a working SMTP relay in production. | Optional later: an authenticator app (TOTP) as a second method for administrators without reliable mail |
| 9 | **Arabic PDF** | **Decided: own shaping layer.** `ArabicShaper` renders Arabic correctly in PDF without a new package (contextual forms, lam-alef, bidi reordering); XLSX/CSV carried Arabic already. | Review a few real reports with the office before UAT; a Linux host needs a font with Arabic glyphs registered |
| 10 | **Hijri display** | Optional secondary line in both clients (Umm al-Qura). | Default on or off per user |

---

## 11. Capacity check (volume test, 8 December 2026)

**Dataset.** An empty database loaded through the five import templates of section 8, so the figures cover the
migration path as well: 2 sites, 25 buildings, 100 floors, 1,500 rooms (15 per floor, one supervisor room per
floor), 6,000 beds (4 per room, about 4 % under maintenance or out of service), 40 employers with one contract
each, 5,000 workers of whom 4,500 housed (one executed check-in movement each), 3,000 assets, 500 open
maintenance requests.

**Method.** Debug build of the API on a developer laptop against LocalDB (16 GB machine, short of free memory
during the run), one administrator with all buildings, HTTPS over loopback, times measured by the client; one cold
call, then three warm calls with the median reported. Not measured: the in-process notification sweeps (they run
the same queries as the identity-expiry and overdue lists below) and concurrent users.

**Interactive endpoints** (ms, warm median / cold):

| Call | Warm | Cold |
|---|---|---|
| Dashboard summary, whole estate | 46 | 208 |
| Dashboard summary, one building | 21 | 85 |
| Dashboard summary, site + employer | 75 | 119 |
| My buildings | 60 | 30 |
| Inventory snapshot, one building (240 beds) | 62 | 281 |
| Estate buildings | 27 | 110 |
| Workers page of 50: no filter / name / ID suffix / identity expiring | 68 / 75 / 105 / 42 | 88 / 214 / 137 / 97 |
| Worker detail / worker movements | 12 / 15 | 95 / 183 |
| Bed recommendations: estate / one building | 67 / 25 | 198 / 101 |
| Movements page of 50 | 25 | 321 |
| Employer capacity | 28 | 95 |
| Assets page of 50: no filter / search | 46 / 65 | 184 / 153 |
| Maintenance page of 50: no filter / overdue | 15 / 22 | 203 / 150 |
| Audit, latest 50 | 104 | 271 |
| Access-control daily sweep + reconciliation (one run) | 63 | — |

**Reports** (ms, warm median / cold; size):

| Report | Rows | XLSX | PDF |
|---|---|---|---|
| Occupancy | 25 buildings | 144 / 1,426 (13 KB) | 180 / 209 (108 KB) |
| Worker roster | 5,000 | 996 / 1,750 (239 KB) | 2,323 / 13,947 (1.6 MB, 149 pages) |
| Movements | 4,500 | 1,087 / 1,041 (295 KB) | 3,445 / 3,194 (2.2 MB, 238 pages) |
| Assets | 3,000 | 517 / 455 (182 KB) | 2,002 / 2,206 (1.4 MB) |
| Maintenance | 500 | 120 / 112 (38 KB) | 753 (318 KB) |
| Contracts | 40 | — | 73 / 103 |
| Expected check-outs | — | — | 28 / 100 |

**Imports** (whole file, committed): structure 6,000 rows 4.7 s; employers and contracts 80 rows 1.7 s; workers
5,000 rows with 4,500 check-ins 38.5 s on a cold instance, about 3 s per 1,000 rows warm (dry run of a second
1,000-row file); assets 3,000 rows 4.9 s; maintenance 500 rows 2.4 s. The worker import's time is SQL round
trips (EF batches of inserts and bed updates, two capacity counts per employer), roughly 3 ms per row; a one-off
migration step, left as is.

**Found and fixed.** PDF rendering: MigraDoc lays a table out again for every page it spans, so one table per
section cost quadratic time: the roster took 18–42 s and the movements report 31 s. `PdfRenderer` now cuts a
long section into consecutive tables of 120 rows that flow as one (the header row repeats at every page top and
at each chunk start): 2.3 s and 3.4 s. `PdfRendererTests` pins a 5,000-row render under 20 s and a short report
to one page.

**Observed, not changed.**

* The first large PDF after a process start costs about 10 s more (heap growth, font cache); later ones are at
  the warm figures. The movements PDF, 238 pages, stays a little over 3 s; for very long outputs XLSX is the
  better format, or filter by building.
* LocalDB under memory pressure dropped its plan cache between runs, producing one-off 6–8 s executions of the
  roster and asset queries that otherwise take 0.1–0.5 s. A production SQL Server with its own memory does not
  behave this way, but the host needs memory headroom.
* No index or query change was needed: every list, picker and dashboard query stayed under 110 ms warm at this
  size with the indexes of section 2.

**Headroom.** Interactive calls are far below one second, so an estate two to three times this size (15,000
beds) should stay interactive; reports grow linearly, about 0.5 s per 1,000 PDF rows and 0.2 s per 1,000 XLSX
rows. The import ceiling of 20,000 rows per file holds at about one minute per file.

### 11.1 Concurrency check (25 simultaneous users, 8 December 2026)

**Method.** The same estate as above (reloaded through the import templates), the Debug API and LocalDB on the same
laptop, and a load driver (a scratch console program, not kept) playing 25 clients at once for five minutes: 6
office users (administrator and camp managers: dashboard, worker search and detail, movements list, bed
recommendations, check-in requests approved by a different manager, asset list), 8 inventory clerks on their own
buildings (building snapshot, room counts submitted through `api/inventory/reports`, maintenance list, new
maintenance requests), 6 technicians (my requests, overdue, request detail), 2 report clients (XLSX and PDF of the
workers, movements, assets, maintenance and occupancy reports every 5 s) and 3 dashboard viewers; every write
carried an `Idempotency-Key`; each client paused 0.5–2 s between calls. A second, one-minute phase ran the same
clients with no pause and no reports. SQL Server's `sys.dm_exec_requests` was sampled twice a second throughout.

**First run: what 25 users found.** 7.7 requests/s, no HTTP failures, but every reader stalled for 20–25 s at a
time (dashboard p95 22 s, workers page p95 25 s, movements page median 25 s) and a check-in took 3.4 s at the median
and 14 s at p95. The samples showed three distinct causes, all in code:

1. **Isolation level leaking onto pooled connections.** Plain list queries were running `SERIALIZABLE` with no
   transaction open: the level set by a serializable transaction stays on the SQL Server session, and the pooled
   connection carried it into later requests, where ordinary reads took range locks and waited on writers.
   Fixed by `Infrastructure/IsolationResetInterceptor.cs`, which puts the session back to `READ COMMITTED` when any
   transaction that raised the level ends, including one disposed without a commit or rollback.
2. **Every maintenance request and inventory count rewrote its building's row.** `IdempotencyFilter` stored the
   processed key with `SaveChanges` on the request's `DbContext`; the handlers had hung an untracked `Building`
   instance on the entity they returned, so change detection saved it as a modified row (every column) under an
   exclusive lock, and all writes in a building queued on it. The key is now written with a plain `INSERT`, and
   `BuildingScope.EnsureAsync` returns a tracked instance.
3. **Serializable movements deadlocked on the number index.** Two concurrent check-ins both read the highest
   `MV-` number under serializable isolation and both inserted; SQL Server detected the deadlock after its 5 s
   interval, the loser retried, and meanwhile their range locks held up everything else. `MovementService` now
   runs `READ COMMITTED` (the databases use read-committed snapshot, so readers never wait) and takes update locks
   itself, always in the same order (movement, employer, worker, beds), so one bed, one worker and one employer's
   contract count are serialised and nothing else is; movement and maintenance numbers come from one counter row
   per prefix (`NumberSequences`, migration `20261208081057_AddNumberSequences`, also used by the import) that
   jumps past any number written by another route. `ConcurrencyTests` race eight workers for one bed (exactly one
   201, seven 409), twelve check-ins into twelve beds (twelve distinct numbers, no 500) and checks the pooled
   connection is back at read committed after a serializable transaction.

A second run then showed queues for **query memory grants**, not locks: the movements report asked SQL Server for a
334 MB sort grant (14 MB used), the roster 81 MB and the asset register 74 MB, because they sorted wide joined rows
in SQL; on an instance with little free memory every other query waited behind them. The three builders now sort in
memory, and `IX_Workers_FullName` and `IX_Movements_RequestedAt` (migration `20261208084133_AddListSortIndexes`)
remove the sorts behind the paged worker and movement lists. The largest grant left is 44 MB for the paged asset
list.

**After the fixes** (ms, median / p95, 0 failures in 5,914 calls over five minutes, 19.7 requests/s):

| Call | Median | p95 |
|---|---|---|
| Dashboard summary | 31 | 94 |
| Workers page (with searches) | 60 | 141 |
| Worker detail / worker movements | 5 / 6 | 28 / 46 |
| Bed recommendations | 66 | 345 |
| Check-in request (155 executed; 43 refused with 409 because a concurrent client had just taken the recommended bed) | 28 | 114 |
| Inventory snapshot / count submitted | 34 / 16 | 112 / 57 |
| Maintenance page / mine / overdue / detail | 13 / 7 / 15 / 5 | 43 / 27 / 43 / 26 |
| Maintenance request created | 16 | 59 |
| Movements page | 11 | 58 |
| Reports under this load: workers XLSX / PDF | 583 / 3,345 | 2,647 / 7,853 |
| Reports under this load: movements XLSX, assets PDF, occupancy PDF | 874 / 2,908 / 120 | 9,947 / 3,381 / 287 |

Lock waits in the samples fell to a dozen, all check-ins queuing a few tens of milliseconds behind another check-in
for the same bed or employer. The one-minute burst with no pauses and no reports handled 18,259 calls (303
requests/s) with no failures and a p95 of 634 ms on the slowest call (workers page); the API used 19 % CPU and
LocalDB 47 %. The API's working set was 300–860 MB with workstation GC (`DOTNET_gcServer=0`) and up to 1.2 GB
with the default server GC; the maximum latencies of 5–7 s seen a handful of times in five minutes coincide with
GC and LocalDB checkpoints on the shared laptop.

**Blazor Server memory.** The office web app (`src/Accommodation.Web`) held 82 MB idle, 121 MB with the first
signed-in tab, 140 MB with six open tabs and 151 MB with ten circuits (six connected, four recently closed and
retained): about 3–4 MB per additional open tab, so 100 office tabs need roughly half a gigabyte on the web node.

**Environment limit.** Two of the four runs were invalidated by the laptop itself: with the machine compressing
2–3 GB of memory, LocalDB's query-workspace pool shrank to 17–43 MB, every query waited for a memory grant
(`RESOURCE_SEMAPHORE`, 262 grants forced after a timeout), commands hit the 30 s timeout and the API returned 500s
while using 0.2 % CPU. A production SQL Server must have memory of its own (at least 4 GB `max server memory`
for this estate, more if the big reports are run concurrently) and must not share a host with the build or test
tooling; the figures above come from the run after the compiler servers were shut down and the pool had grown back.

**Review before UAT (same day).** A second read of the two commits above, with its own tests, found and fixed six
more defects: an approval that had waited for a concurrent check-in still saw the bed as free, because the worker
and beds loaded before the locks were not re-read after them (now re-read; `ConcurrencyTests` holds the bed in a
SQL transaction until the approval blocks on it); reservation expiry locked beds before movements, the opposite
order to a cancel (now movements first); the isolation reset missed transactions that end by disposal without a
commit or rollback and used the request's cancellation token (now marked per connection, also run when EF closes
or disposes the connection, never cancelled, never throws); `PdfRenderer` threw on a section or last chunk of one
row (`KeepWith` capped to the rows present; `PdfRendererTests` covers 1, 120, 121 and 241 rows with and without a
footer); requests raised from preventive visits still numbered themselves from the highest number instead of the
counter (now `SaveWithNumberAsync`); and the idempotency key was stored with the request's cancellation token, so a
client timeout after a committed write could let the sync queue run it twice (now stored uncancellable). Two
behaviours were made explicit rather than changed: the worker roster lists workers without a bed last (the old SQL
sort put them first under the server collation), and the mobile `ApiBaseAddressHandler` only re-targets addresses
built against a known environment. The two notes the review left are closed as well: every bed writer outside the
movement workflow (estate bed edit and delete, room delete, the maintenance hold raised from the office, a
preventive visit or the public QR form, the release on completion or cancellation, and the inventory
confirmation) now runs through `Infrastructure/RowLocks.cs`, which update-locks the bed rows inside one
read-committed transaction and re-reads them before the check, so a hold raised while a check-in commits waits
and then leaves the occupied bed alone (`ConcurrencyTests`); and the Excel import reserves its movement and request
numbers on a connection of its own, committed at once, so an import holds the counter row for milliseconds and a
check-in raised during an import gets its number without waiting (`ConcurrencyTests`; numbers reserved by a run
that rolls back are never used, so a dry run or a rejected import leaves a gap in the sequence).
