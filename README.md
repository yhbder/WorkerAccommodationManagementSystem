| API | `Email__Password` | SMTP password for the relay in `Email` (host, port, user and sender live in `appsettings.Production.json`). MFA codes, password resets, notifications and scheduled reports all go through it; with no host configured, mails are only written to `Email:PickupDirectory`. |
| API | `Notifications__WebBaseUrl` | Public address of the office web app, used in e-mail links such as the password-reset link. Can also sit in `appsettings.Production.json`. |
| API | `MobileApp__MinimumVersion`, `MobileApp__LatestVersion`, `MobileApp__DownloadUrl`, `MobileApp__Message` | Field-app version gate served by `GET api/public/app-version` (see `docs/mobile-distribution.md` section 5): below `MinimumVersion` the app blocks with its update page, below `LatestVersion` it shows a banner. Usually set in `appsettings.Production.json` (picked up without a restart); raise `MinimumVersion` in the deployment that changes an endpoint the old app uses. |
| API | `AccessControl__ApiKey` | Bearer key for the access-control vendor API, once the platform is confirmed and the mode is switched to API in Settings. |
# Workers' Accommodation Management System

CPC Holding. Manages workers, accommodation capacity, check-in, transfers, check-out,
maintenance, access permissions and reporting from one platform.

| Part | Project | Status |
|---|---|---|
| Shared contracts (DTOs, enums, feature/permission catalog) | `src/Accommodation.Contracts` | scaffolded |
| Mobile field app (.NET MAUI Blazor Hybrid, Bootstrap 5, **no DevExpress**) | `src/Accommodation.Mobile` | scaffolded |
| Web API (ASP.NET Core minimal API, EF Core, SQL Server LocalDB, JWT) | `src/Accommodation.Api` | auth, inventory, maintenance, attachments, dashboard, reports, user/role/worker administration, seeder; integration tests in `tests/Accommodation.Api.Tests` |
| Office web app (Blazor Web App, interactive Server, Bootstrap 5 + QuickGrid, **no DevExpress**) | `src/Accommodation.Web` | login + MFA, shell (EN/AR RTL, light/dark, Hijri), dashboard, inventory, maintenance (corrective + preventive, photos), workers, reports, users, roles & permissions, audit log |
| Deployment | `deploy/` | publish script, production settings templates, health endpoints; see [Deployment](#deployment) |

Both clients call the API; authorization and business rules are enforced on the backend.
DevExpress packages, components, controls and reporting are excluded by requirement.

## Documentation

- [docs/technical-design.md](docs/technical-design.md): architecture, SQL Server entity model, API endpoint
  catalogue, web and mobile screen lists, roles and permissions matrix, approval workflows, integration and
  migration plans, phased implementation plan and open decisions.
- [docs/traceability-matrix.md](docs/traceability-matrix.md): acceptance tests T01–T16 mapped to requirements,
  implementing code and automated tests, with manual steps and the requirements not yet covered by a test.
- [docs/uat-runbook.md](docs/uat-runbook.md): the user-acceptance runbook for the staging site: setup, T01–T16 as
  numbered steps with the exact screens, controls and expected results, a bilingual/RTL/Hijri checklist, sign-off
  page and defect log.
- [docs/user-guide-office.md](docs/user-guide-office.md): the task-based user guide for the office web app, by role
  (Camp Manager, Inventory Clerk, Technician, Administrator): signing in, language and Hijri dates, every daily task
  with its route, steps, system effects and common messages, with screenshots in `docs/images/guide/`.
- [docs/user-guide-field.md](docs/user-guide-field.md): the user guide for the field app (technicians, inventory
  clerks, camp managers): server choice, signing in, Home, inventory walk and room count, room QR scan, maintenance
  requests and preventive visits, working offline and the sync queue, settings and reports, with screenshots in
  `docs/images/guide/`.
- [docs/mobile-distribution.md](docs/mobile-distribution.md): building and signing the field app per platform
  (Android AAB/APK, iOS, Windows MSIX), where signing secrets live, MDM-versus-store options, crash and update
  strategy, API environments and the server picker, first-device checklist.
- [docs/backup-restore.md](docs/backup-restore.md): what is backed up and where (database, photos, private worker
  documents), the nightly Task Scheduler job and its retention, required permissions, the restore procedure (side-by-side
  check and full replacement during an incident), the post-restore check, the quarterly restore test and the LocalDB
  rehearsal of 8 December 2026; scripts `deploy/Backup-Accommodation.ps1`, `Restore-Accommodation.ps1`,
  `Register-AccommodationBackupTask.ps1`.

## Mobile app (`Accommodation.Mobile`)

Initial scope: **bed inventory** in the field (live from the API, silently cached in SQLite for offline use,
room-by-room count with discrepancies, submitted through an idempotent sync queue) and
**maintenance** (requests with photos, status changes, room QR scanning). English and
Arabic with full RTL, optional Hijri dates, bottom-tab mobile shell, light/dark theme.

### Prerequisites

- .NET 11 SDK with MAUI workloads (`android`, `ios`, `maccatalyst`, `maui-windows`).
- Client-side assets (Bootstrap RTL build, Bootstrap Icons) are declared in
  `src/Accommodation.Mobile/libman.json` and are **not** committed. The
  `Microsoft.Web.LibraryManager.Build` package restores them from cdnjs automatically on
  every `dotnet build`, so the first build needs internet access. To restore by hand instead:

```bash
dotnet tool install -g Microsoft.Web.LibraryManager.Cli
```

```bash
cd src/Accommodation.Mobile && libman restore
```

### Run

```bash
dotnet build src/Accommodation.Mobile -t:Run -f net11.0-windows10.0.19041.0
```

```bash
dotnet build src/Accommodation.Mobile -t:Run -f net11.0-android
```

The API environments are in `src/Accommodation.Mobile/AppConfig.cs` and the project file (`ApiEnvironment`,
`ApiStagingUrl`, `ApiProductionUrl`); the default is Development (`https://localhost:7201/`, `10.0.2.2` from
the Android emulator) and a tester can switch servers from the sign-in page footer. Start the API first (below),
then sign in with one of the seeded test accounts. The full list of endpoints the app calls is in
`Services/Api/AccommodationApiClient.cs`.

### Where things live

- `MauiProgram.cs` composition root; `App.xaml.cs` applies the persisted culture before first render.
- `wwwroot/index.html` host page: picks the LTR/RTL Bootstrap build and theme before Blazor starts.
- `Components/Layout` shell: `MainLayout` (bottom tabs / rail / sidebar), `LoginLayout`.
- `Components/Shared` mobile components: `AppBar`, `ListItem`, `StatusChip`, `BottomSheet`, `Modal`, `Fab`, `PhotoStrip`, `ToastHost`, `OfflineBanner`, `HijriDate`.
- `Components/Pages` screens: Home, Account (login, forgot password), Inventory (buildings, floors, rooms, room count), Maintenance (list, detail, new), Scan, More (settings, sync).
- `Services/Auth` JWT + refresh in SecureStorage, `MauiAuthStateProvider`, `AuthHeaderHandler`.
- `Services/Authorization` permission policies (`Feature.Action` claims, building scope).
- `Services/Api` typed API client and problem-details handling.
- `Services/Data` SQLite cache (`sqlite-net`), `InventoryStore`, `SyncQueue` (Idempotency-Key).
- `Services/Device` back button, toasts, culture, theme, viewport, photos, QR scanning (`ScanPage.xaml`).
- `Resources/Strings` `SharedResource.resx` / `.ar.resx`.

## Web API (`Accommodation.Api`)

ASP.NET Core minimal API (net11.0) over SQL Server with EF Core. Both clients call it; business
rules, authorization and building scope are enforced here. No DevExpress.

### Prerequisites

- .NET 11 SDK. SQL Server LocalDB (`(localdb)\MSSQLLocalDB`, installed with Visual Studio) or any
  SQL Server: change `ConnectionStrings:Default` in `src/Accommodation.Api/appsettings.Development.json`.
- The ASP.NET Core HTTPS development certificate must be trusted so the mobile app accepts
  `https://localhost:7201`:

```bash
dotnet dev-certs https --trust
```

### Run

```bash
dotnet run --project src/Accommodation.Api --launch-profile https
```

On start the API applies the EF Core migrations, seeds the permission catalog
(`Features.All` × `PermissionAction`), the system roles (Administrator = `*`, Technician,
Inventory Clerk, Camp Manager), the Setup reference lists (room types, worker and maintenance categories with Arabic
names, nationalities; demo manufacturers and models), the editable texts (every key of the office and field apps'
`SharedResource.resx` / `.ar.resx`, which the API embeds, into `LocalizationResources`; edited under Setup › Localization), the test users and, when the database is empty, a demo estate:
1 site, 2 buildings × 3 floors, 20 rooms, 80 beds in all five states with workers and employers,
10 maintenance requests. Swagger UI is at `https://localhost:7201/swagger` (Development only).

### Secrets (one-time per developer)

The JWT signing key and the test-user passwords are **not** in the repo. They live in .NET user
secrets (`%APPDATA%\Microsoft\UserSecrets\accommodation-api-dev\secrets.json`). Generate them once
with the script, which prints the generated passwords a single time:

```bash
pwsh src/Accommodation.Api/setup-dev-secrets.ps1
```

The API refuses to start without `Jwt:SigningKey`, and a seed user without a password is skipped
with a warning. To rotate everything later run the script with `-Force`, drop the database and
start the API again.

Test accounts (e-mail or employee number) are listed under `Seed:Users` in
`src/Accommodation.Api/appsettings.Development.json`; their passwords come from user secrets as
`Seed:Users:<index>:Password`. Administrators get an MFA challenge after the password; any 6-digit
code is accepted in this phase. Passwords are applied only when a user is first created; to reseed
from scratch drop the database:

```bash
dotnet ef database drop --project src/Accommodation.Api --force
```

### Tests

`tests/Accommodation.Api.Tests` is an xunit integration suite that boots the API in-process with
`WebApplicationFactory` against its own LocalDB database (`CpcAccommodation_Tests`, dropped and
reseeded on every run) and test-only credentials defined in `ApiFactory.cs`, so it needs no user
secrets. It covers sign-in and MFA, refresh rotation, JWT claims, building scope and permission
403s, national-ID masking, the maintenance workflow with idempotent replay and bed availability,
inventory submission and resolution, attachments, the dashboard formula and every report in every format.
Stop a running API first: the test build has to copy the API binaries. When an API instance must keep
running, build and test into a scratch folder instead:

```bash
dotnet test tests/Accommodation.Api.Tests --artifacts-path /tmp/cpc-artifacts
```

The suite drops and recreates `CpcAccommodation_Tests`, so do not run it while another process uses that
database. The launch profiles `test-db` (API on 7221 against `CpcAccommodation_Tests`) and `test-api` (web app
on 7321 pointed at that API) let you drive the UI against the seeded test data and the test accounts without
dev secrets for passwords (`.claude/launch.json` has matching `api-test` / `web-test` entries).

### Inventory counts and their resolution

A device submits a count with `POST api/inventory/reports` (one line per bed: expected vs observed status,
`DiscrepancyKind`, the employee number found in the bed, note, photos). `GET api/inventory/reports` lists the
counts in scope; `GET api/inventory/reports/{id}` returns the detail with every line, its photos and its
resolution. The office closes discrepancies with `POST api/inventory/reports/{id}/resolve` (`Inventory.Edit`,
idempotent, building scope): each line gets one `InventoryResolutionAction`: `Confirmed` applies the observed
state to the bed (Occupied needs a registered worker who has no other bed, Available/Reserved release the
current worker), `Dismissed` keeps the system as it is, `RaiseMaintenance` opens a Furniture request for the
bed with the note as description and links it to the line. Lines can be resolved over several calls; the
report becomes `Resolved` once every discrepancy line has an action. A `409` explains why a `Confirmed` line
could not be applied (unknown worker, worker registered elsewhere, no occupant recorded).

### Migrations

```bash
dotnet ef migrations add <Name> --project src/Accommodation.Api -o Data/Migrations
```

The globally installed `dotnet-ef` 10.x works against the EF Core 11 runtime (it prints a version
warning). Migrations are applied automatically at start-up (`Database.MigrateAsync()`).

### Where things live

- `Program.cs` composition root: JSON (camelCase, enums as strings), problem details, JWT bearer,
  permission policies, static `/files` folder for attachments, Swagger, migrate + seed.
- `Auth/` `TokenService` (access JWT with `name`, `role[]`, `permission[]`, `building[]`,
  `sensitive`; rotating refresh tokens stored hashed; MFA challenge token), `PermissionPolicyProvider`
  (`RequireAuthorization("Inventory.View")` with no registration), `BuildingScope` (data scope from
  the `building` claims, `*` = all).
- `Data/Entities` Site → Building → Floor → Room → Bed, Employer, Worker, MaintenanceRequest +
  events, Attachment, InventoryReport + lines, users/roles/permissions/user-buildings, refresh
  tokens, processed idempotency keys. `Data/Migrations`, `Data/Seeding/DbSeeder.cs`.
- `Endpoints/` one static class per area: Auth, Me, Inventory (buildings, snapshot, reports with
  detail and resolve, rooms by QR, workers with masked national ID), Maintenance (list/detail/create/status/technicians),
  Attachments (base64 upload → `/files/yyyy/MM/{id}.ext`), Dashboard (operational capacity =
  total beds − under maintenance − out of service).
- `Infrastructure/` `IdempotencyFilter` (replays the stored 2xx response for a repeated
  `Idempotency-Key` from the same user), `ProblemExceptionHandler` (RFC 7807 for 400/403/404/409),
  `AttachmentStorage`.
- `Reports/` renderer-neutral report model (`ReportDocument` = title, facts, tables), one builder per
  report under `Builders/` (`occupancy`, `maintenance`, `inventory-discrepancies`, `workers`) and the
  `Renderers/` for PDF (PDFsharp/MigraDoc, MIT), XLSX (ClosedXML, MIT) and CSV. No DevExpress Reporting.
- Uploaded files are written to `src/Accommodation.Api/App_Data/attachments` (ignored by git).

### Audit trail

Every business row carries `CreatedOnUtc`, `CreatedByUserId`, `ModifiedOnUtc` and `ModifiedByUserId`
(`AuditableEntity`), filled by `AuditInterceptor` on `SaveChanges` from the signed-in user; rows written by the
seeder or the scheduler have a time but no user. Inside an HTTP request the same interceptor appends an
`AuditEntries` row per created, modified or deleted row with the changed values as JSON (password and token
hashes are masked). `AuditLog` records the events a row diff cannot express: `Login`, `LoginFailed` (with the
reason), `MfaChallenged`, `MfaFailed`, `Logout`, `RolesChanged`, `BuildingAccessChanged`.
`GET api/admin/users/{id}/audit` (needs `Users.View`, honours building scope) returns a user's history,
newest first: what they did and what was done to their account; filters `action`, `from`, `to`, `skip`, `take`.
`GET api/admin/audit` is the estate-wide log with the same permission and the extra filters `entityType`,
`entityId` and `search` (actor name or user id); a scoped administrator only sees entries about users inside
their buildings. The web app shows the per-user history at the bottom of the user page and the full log under
Administration > Audit log.

### Reports

`GET api/reports` lists the available reports with their parameters (needs `Reports.View`).
`GET api/reports/{name}?<parameters>&format=pdf|xlsx|csv` returns the file (needs `Reports.Export`
plus the report's own permission, e.g. `Workers.View`); `format` defaults to `pdf`. Building scope and
national-ID masking apply exactly as in the JSON endpoints. Adding a report means one class
implementing `IReportBuilder`; the three renderers pick it up automatically. PDF text is Latin only
for now: MigraDoc does not shape Arabic, so an Arabic PDF needs a shaping layer later; XLSX and CSV
carry Arabic unchanged. On Linux/macOS register an `IFontResolver` with shipped TTFs in
`PdfRenderer` before deploying there.

## Office web app (`Accommodation.Web`)

Blazor Web App (net11.0, interactive Server render mode, prerendering off) for the office: plain
Bootstrap 5.3 + Bootstrap Icons, Microsoft QuickGrid and EditForm. No DevExpress. It is a thin
client over the API: every rule, permission and building scope is enforced server side.

### Run

Start the API first (above), then:

```bash
dotnet run --project src/Accommodation.Web --launch-profile https
```

The app listens on `https://localhost:7301` and calls the API at `Api:BaseUrl`
(`appsettings.json`, default `https://localhost:7201/`). Bootstrap and Bootstrap Icons are declared in
`src/Accommodation.Web/libman.json` and restored into `wwwroot/lib` by the
`Microsoft.Web.LibraryManager.Build` package on build (not committed). Sign in with a seeded account;
administrators get the MFA step (any 6-digit code in this phase).

**Google Maps (optional).** The address card on the Building, Employer and Contact person forms loads the Maps
JavaScript API with a browser key when the office clicks **Pick on map**. An administrator enters the key under
**Settings › Google Maps** in the office app (stored in `SystemSettings`, masked in the audit log, served to signed-in
users by `GET api/settings/maps`). The field app reads the same key through that endpoint (nothing is built into the
package) and shows the building's pin under **Location** on the floors page, so the key also needs the field app's
WebView origin among its HTTP referrers (`https://0.0.0.0/*` on Android, `https://0.0.0.1/*` on Windows). When no key is stored, the web app falls back to `GoogleMaps:ApiKey` from its
configuration: the repo keeps that empty; for development put it in the web project's user secrets (id
`accommodation-web-dev`), on a server set `GoogleMaps__ApiKey`. Enable the Maps JavaScript API, Places API and
Geocoding API on the key and restrict it to the office app's HTTP referrers. Without a key the **Pick on map** button is disabled with a hint and the National Address parts, Short Address and
coordinates are typed by hand (**Use my location** still works through the browser's own geolocation).

```bash
dotnet user-secrets set GoogleMaps:ApiKey "<browser key>" --project src/Accommodation.Web
```

### How sign-in works

The login page is interactive and posts to `api/auth/login` / `api/auth/mfa`. The returned access and
refresh tokens never reach the browser: they are parked in a server-side `TokenSessionStore` under a
one-time ticket, and `/auth/establish` turns that ticket into an HttpOnly cookie that carries the JWT
claims (`sub`, `name`, `role`, `permission`, `building`) plus an opaque session id. Each circuit's
`BearerTokenHandler` adds the session's bearer token to API calls and refreshes it once on 401.
`[Authorize(Policy = "Users.Edit")]` resolves by name through the same `PermissionPolicyProvider`
pattern as the API and the mobile app. `/auth/logout` revokes the refresh token and clears the cookie;
a restart of the web app ends every session (the store is in memory).

### Language, direction, theme, Hijri

`/culture/set?culture=ar` writes the ASP.NET Core culture cookie and reloads; a signed-in circuit
sends a one-time session ticket along, so the reload re-issues the session cookie for this instance
(browsers key cookies by host, not port, so another local instance may have overwritten it; in
Development the cookie name also carries the port). `App.razor` then
renders `dir="rtl"` with `bootstrap.rtl.min.css` (exactly one Bootstrap build is loaded). Strings
live in `Resources/SharedResource.resx` / `.ar.resx` (`IStringLocalizer<SharedResource>`). Light/dark
is `data-bs-theme` kept in `localStorage`; the Hijri (Umm al-Qura) secondary date line is a cookie
(`cpc.hijri`) read on the full page load.

### Where things live

- `Components/Layout` `MainLayout` (app bar + responsive sidebar), `LoginLayout`, `NavMenu`.
- `Components/Pages` `Home` (dashboard), `Inventory/` (buildings, building detail with the five bed
  states, the inventory counts list with an unresolved-only switch, and `InventoryReportDetail` at
  `/inventory/reports/{id}`: every counted bed with expected vs observed state, discrepancy, photos, and
  for `Inventory.Edit` a per-line Confirm / Dismiss / Raise maintenance action posted in one Resolve call),
  `Maintenance/` (list, detail with status workflow and photo upload, new request;
  `Preventive/` visits list and detail with checklist / start / complete / skip / raise-request, plans
  list and editor), `Workers/` (master data, bed assignment), `Reports/` (download PDF/XLSX/CSV),
  `Admin/` (users, roles & permission matrix, audit log).
- `Components/Shared/PhotoUploader` streams browser-picked images to the circuit and posts them to
  `api/attachments`; the owning request links them on save (`AttachmentIds`).
- `Services/Auth` session store, ticket/cookie endpoints, bearer handler, revalidating auth state.
- `Services/Authorization` permission policies and `ClaimsPrincipal` helpers.
- `Services/Api/AccommodationApiClient` every API route the web app calls.

## Deployment

Two ASP.NET Core sites, the API and the web app, plus a SQL Server database. Both apps are
framework-dependent (`net11.0`) and run under IIS (in-process, `web.config` is generated on publish) or
plain Kestrel behind a reverse proxy. Nothing secret is in the repo or in the published folders: secrets
arrive as environment variables.

### Two environments: Staging and Production

| | Staging (UAT, training) | Production |
|---|---|---|
| Publish | `pwsh ./deploy/publish.ps1 -Environment Staging` | `pwsh ./deploy/publish.ps1 -Environment Production -PromoteFrom artifacts/publish/staging` |
| Folders | `artifacts/publish/staging/api`, `.../staging/web` | `artifacts/publish/production/api`, `.../production/web` |
| `ASPNETCORE_ENVIRONMENT` | `Staging`, written into each generated `web.config` | `Production`, written into each generated `web.config` |
| Settings files | `appsettings.json` + `appsettings.Staging.json` (in the repo, shipped) | `appsettings.json` + `appsettings.Production.json` (from `deploy/*.appsettings.Production.example.json`, edited per server; `appsettings.Staging.json` is removed) |
| Seed | on, demo estate in an empty database, the five test users of `appsettings.Staging.json` (each needs `Seed__Users__<n>__Password`); for UAT on migrated trial data start the first time with `Seed__DemoData=false` | off; on for the first start only to create the first administrator. `Seed:DemoData` refused |
| MFA | real e-mailed code (`Auth:MfaAcceptAnyCode` false; any-code acceptance exists only in Development) | real e-mailed code; `Auth:MfaAcceptAnyCode` refused |
| Mail | no relay: `.eml` files in `App_Data/mail` (set `Email__Host` to test a relay) | SMTP relay from `appsettings.Production.json`, password in `Email__Password` |
| Dispatchers | notifications and access control on; access control talks to the stub provider (`AccessControl:UseStub` true) | both on; `AccessControl:UseStub` false, vendor key in `AccessControl__ApiKey` |
| Logging | `Microsoft.AspNetCore` at Information (request lines for defect analysis) | `Microsoft.AspNetCore` at Warning |
| Database, attachments, keys | own database, own attachment and key-ring folders, own `Jwt__SigningKey` | own database, own folders, own `Jwt__SigningKey` |
| Field app | server picker entry "Staging" (build default with `-p:ApiEnvironment=Staging`) | server picker entry "Production" (default of every Release build) |

**Promotion path.** The build that passed UAT on staging goes to production unchanged: `-PromoteFrom` copies the
staging folders into the production folders without rebuilding, removes `appsettings.Staging.json`, writes
`ASPNETCORE_ENVIRONMENT=Production` into `web.config` and checks the settings. Only the environment and its settings
differ. The script prints the build (`1.0.0+<commit>`, also the `Accommodation.Api.dll` product version) so both sides
can be compared. A fresh Production publish (`-Environment Production` without `-PromoteFrom`) builds the same commit.

**Settings that must come from the host.** In Staging and Production the API refuses to start, naming the setting,
without `ConnectionStrings__Default`, `Jwt__SigningKey`, an absolute `Attachments__RootPath` and a real
`Notifications__WebBaseUrl` (the `*.example.*` placeholders count as missing); in Production also when
`Seed:DemoData` or `Auth:MfaAcceptAnyCode` is on. The web app refuses to start without an absolute `Api__BaseUrl`
that is not the placeholder (`appsettings.json` holds none; Development sets localhost). `appsettings.json` no longer
carries a connection string: Development's is in `appsettings.Development.json`.

### Publish

```bash
pwsh ./deploy/publish.ps1 -Environment Staging
pwsh ./deploy/publish.ps1 -Environment Production -PromoteFrom artifacts/publish/staging
```

Writes `artifacts/publish/<environment>/api` and `.../web` (Release, `win-x64`; pass `-Runtime linux-x64` for Linux,
where the service definition sets `ASPNETCORE_ENVIRONMENT` instead of `web.config`; `-Output` changes the root,
`-ArtifactsPath` the intermediate build folder). For Production, copy `deploy/api.appsettings.Production.example.json`
and `deploy/web.appsettings.Production.example.json` next to each app as `appsettings.Production.json` and edit the
host names and paths, or pass the edited copies with `-ApiSettings` / `-WebSettings` so the script ships and checks
them. Production is refused, and its folder removed, when the published API settings have `Seed:DemoData` or
`Auth:MfaAcceptAnyCode` on.

### Environment variables

| Site | Variable | Purpose |
|---|---|---|
| API | `ConnectionStrings__Default` | SQL Server connection string (a SQL login or the app pool's Windows account with `Trusted_Connection=True`). The account needs `db_owner` while `Database:MigrateOnStartup` is on. |
| API | `Jwt__SigningKey` | HS256 key, at least 32 characters, random. Rotating it signs every mobile and web user out. |
| API | `Attachments__RootPath` | Absolute folder for uploaded photos, outside the site folder so redeploys keep them. |
| API | `Notifications__WebBaseUrl` | Public address of the office web app, used in e-mail links. Required in Staging and Production. |
| API | `Seed__Enabled`, `Seed__Users__0__Password` | Production, first start only: creates the administrator listed under `Seed:Users` in `appsettings.Production.json`. Turn `Seed:Enabled` off afterwards and remove the variable; the password is applied only when the user is first created. Staging seeds on every start; set `Seed__Users__<n>__Password` for each test user wanted. |
| API | `Database__MigrateOnStartup` | `true` (default) applies pending migrations at startup. Set `false` when several API instances start together or schema changes ship separately (`dotnet ef migrations script`); the API then refuses to start while migrations are pending. |
| Web | `Api__BaseUrl` | The API's public HTTPS address with a trailing slash. Server to server; the browser never calls the API. |
| Web | `DataProtection__KeysPath` | Folder for the data-protection key ring that protects the auth cookie. Required when more than one web node runs; otherwise cookies from one node are invalid on another. Restrict the folder to the app's account. |
| Web | `GoogleMaps__ApiKey` | Optional fallback. Google Maps browser key for the address card (Places search, map pin) when none is stored under Settings › Google Maps; restricted to the site's referrers. Empty: the card works with manual entry. |
| Both | `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` | Only when a reverse proxy (Nginx, YARP, a load balancer) terminates TLS in front of Kestrel. Restores the client IP recorded in the audit trail and the HTTPS scheme. IIS in-process hosting does not need it. |
| Both | `AllowedHosts` | Host names the site answers to; set in `appsettings.Production.json`. |

### Health endpoints

| Endpoint | Meaning |
|---|---|
| `GET /health` | Process is up. No dependencies checked. Use for liveness and the load balancer. |
| `GET /health/ready` | API: the database accepts a connection. Web: the API answers `/health`. Use for readiness. |

Both return plain text `Healthy` / `Unhealthy` with 200 / 503 and need no authentication.

### What to know before going live

- **Sticky sessions.** The web app is Blazor Server: each browser tab holds a SignalR circuit and the API
  tokens for that sign-in live in the node's memory (`TokenSessionStore`). With more than one web node,
  the load balancer must pin a client to a node (ARR affinity on IIS, `ip_hash`/cookie affinity on
  Nginx). A node restart signs its users out; they sign in again. The API is stateless and scales freely.
- **WebSockets.** Enable the WebSocket Protocol feature on IIS (Blazor Server falls back to long polling
  without it, which is slower). Kestrel behind Nginx needs `proxy_http_version 1.1` and the
  `Upgrade`/`Connection` headers forwarded.
- **HTTPS everywhere.** Both apps redirect to HTTPS and the web app sends HSTS and `Secure` cookies
  outside Development. The web app must reach the API over HTTPS with a certificate it trusts.
- **Database schema.** Migrations are under `src/Accommodation.Api/Data/Migrations`. For a DBA-driven
  rollout: `dotnet ef migrations script --idempotent --project src/Accommodation.Api -o schema.sql`.
- **SQL Server memory.** Give the production instance memory of its own, at least 4 GB `max server memory`
  for an estate of this size, and keep it off hosts that run builds or other heavy tooling. The concurrency
  check (design document, section 11.1) showed what a starved instance does: queries queue for memory
  grants, hit the 30 s command timeout and the API answers 500 while idle. LocalDB is for development only.
- **Swagger** is served only in Development. Demo data (`Seed:DemoData`) is for Development and Staging; the API
  refuses to start with it in Production and logs a warning in any other environment.
- **Administrator MFA.** Administrators receive a one-time 6-digit code by e-mail at every sign-in (valid
  10 minutes, 5 attempts). It needs a working `Email` relay; keep `Auth:MfaAcceptAnyCode` off outside
  Development (Production refuses to start with it on; other environments log a warning). Password resets use the same relay and the
  link points at `Notifications:WebBaseUrl`.
- **Backups.** Three things to back up: the SQL database (full backup nightly, transaction log every 15
  minutes if point-in-time recovery is wanted), the attachments folder and its private sibling
  `<RootPath>-private` (worker documents). The web app's key-ring folder is worth keeping too, otherwise
  every cookie is invalidated after a restore. `deploy/Backup-Accommodation.ps1`, registered as a daily Task
  Scheduler job by `deploy/Register-AccommodationBackupTask.ps1`, takes the database and attachment backups,
  verifies them and keeps 14 days by default; the procedure, permissions and restore steps are in
  [docs/backup-restore.md](docs/backup-restore.md). Copy the backup folder off the server.
- **Restore drill (before go-live and every quarter).** Restore the newest backup to the test SQL instance
  under another name, point a test API at it (`ConnectionStrings__Default`, `Database__MigrateOnStartup=false`),
  sign in, open the dashboard and a worker document, and record the time it took. A backup that was never
  restored is not a backup.
- **Test and production.** Separate databases, separate attachment folders, separate sites with their own
  host names and `Jwt__SigningKey`; demo data only on staging. See "Two environments" above: publish with
  `-Environment Staging`, promote the tested folders with `-Environment Production -PromoteFrom`.

### Rehearsal checklist (done once on a developer machine before the first server)

A full dry run of the deployment takes about ten minutes and catches configuration mistakes while they are
cheap. It was last run on 8 December 2026 against the published Release builds; every step below passed.

1. `pwsh ./deploy/publish.ps1 -Environment Production -Output <scratch>\publish` (about 2 minutes). Check that each
   folder under `production` holds `web.config` (with `ASPNETCORE_ENVIRONMENT=Production`), `appsettings.json` and
   the app's DLL, and that `appsettings.Development.json` and `appsettings.Staging.json` are absent.
2. Copy the two `deploy/*.appsettings.Production.example.json` files next to the apps as
   `appsettings.Production.json`; set `AllowedHosts`, `Api:BaseUrl`, `Notifications:WebBaseUrl`, the attachment,
   mail pickup and key-ring paths. Leave `Email:Host` empty for the dry run so MFA codes land in the pickup folder.
3. Start the API with `ASPNETCORE_ENVIRONMENT=Production`, `ASPNETCORE_URLS`, `ConnectionStrings__Default`
   (a fresh database name), `Jwt__SigningKey` (random, 32+ characters), `Seed__Enabled=true` and
   `Seed__Users__0__Password` (the first administrator's password) as environment variables only. The log must
   show every migration applied, "Seeded user EMP0001 (Administrator)" and no warning about
   `Auth:MfaAcceptAnyCode` or `Seed:DemoData`. `GET /health` and `GET /health/ready` answer `Healthy`.
4. Start the web app with `ASPNETCORE_ENVIRONMENT=Production`, `ASPNETCORE_URLS`, `Api__BaseUrl` and
   `DataProtection__KeysPath`; `GET /health/ready` answers `Healthy` and one key file appears in the key-ring
   folder. (HSTS is not sent to `localhost` by design; it appears on a real host name.)
5. Sign in on the web app as EMP0001: the password step produces a `.eml` in the pickup folder with the 6-digit
   code, the code completes the sign-in and the (empty) dashboard loads. Through the API: a PDF report downloads,
   a photo uploads and is served under `/files`.
6. Stop the API, start it again with `Seed__Enabled=false` and without the password variable: the data is still
   there, the administrator still signs in, nothing is re-seeded.
7. Stop both processes, drop the rehearsal database and delete the scratch folders. No generated secret may end
   up in the repository, a settings file or a log.
