# Mobile distribution — building, signing and shipping `Accommodation.Mobile`

Workers' Accommodation Management System, CPC Holding. This document is phase 10 of the plan in
[technical-design.md](technical-design.md) (section 9) and the engineering side of open decision 6 (section 10).
It covers what the repository can do today: pick the API server per environment, build release packages for
Android, iOS and Windows, keep the signing material out of the repo, and detect crashes and old versions without
adding a NuGet package. What CPC must still decide (device fleet, MDM, whether movements belong on mobile, how long
the app must work offline) is listed in section 6 as options, not as choices made here.

Status: 8 December 2026. The environment picker, the crash and update strategy (section 5) and the Windows Debug
build/run are verified; no release package has been produced yet because no signing material exists (section 3).

---

## 1. API environments

The app ships with three named servers. The addresses are build-time constants (MSBuild properties in
`src/Accommodation.Mobile/Accommodation.Mobile.csproj`, baked into the assembly as `[AssemblyMetadata]` and read by
`AppConfig.cs`); the server actually used is chosen at run time by `Services/Api/ApiEnvironmentService` and stored in
`Preferences` under `api_environment`.

| Environment | Address | Where it comes from |
|---|---|---|
| Development | `https://localhost:7201/`; `https://10.0.2.2:7201/` on Android (emulator loopback to the host); in Debug builds the `ACCOMMODATION_API_URL` environment variable overrides it on desktop | `AppConfig.DevelopmentUrl` / `DevelopmentAndroidUrl` |
| Staging | `$(ApiStagingUrl)`, default `https://accommodation-api-staging.cpc.example.com/` | csproj property, `-p:ApiStagingUrl=https://host/` |
| Production | `$(ApiProductionUrl)`, default `https://accommodation-api.cpc.example.com/` | csproj property, `-p:ApiProductionUrl=https://host/` |

`$(ApiEnvironment)` names the **default** server of a build: Development in Debug, Production in Release, or whatever
`-p:ApiEnvironment=Staging` says. A tester can still pick another server on the device:

- The sign-in page footer shows `Server: <name>` and `Version <display> (<build>)`; tapping the server line opens the
  picker (`Components/Shared/ServerPicker.razor`). The same row is under More → Settings for a signed-in user.
- Choosing another server asks for confirmation (and states how many pending offline changes would be lost), then:
  signs out against the **old** server (`api/auth/logout` revokes the refresh token, SecureStorage is cleared), deletes
  every SQLite cache file including the sync queue (`LocalDb.DeleteAllAsync`), forgets the remembered building, stores
  the choice and returns to sign-in. Culture, theme and Hijri preferences are kept.
- Both `HttpClient`s take their `BaseAddress` from the service when they are created, and `ApiBaseAddressHandler`
  (outermost handler on both) re-targets every request at the server chosen now, so the typed client held by the
  singletons (`SyncQueue`, `InventoryStore`, `PreventiveStore`) follows a switch without a restart. Sign-in, MFA, token
  refresh (`AuthHeaderHandler`) and the queue therefore never cache a URL.

Release builds keep full TLS validation (`MauiProgram.CreatePrimaryHandler`): the staging and production APIs need a
certificate the device trusts (public CA, or the enterprise root pushed by MDM). Only Debug builds on Android/iOS accept
the developer machine's self-signed certificate.

Replace the two `cpc.example.com` defaults with the real host names once CPC IT assigns them (open decision 2,
hosting); until then pass them with `-p:` on the publish command line.

## 2. Release packages per platform

All commands run from the repository root. Versions: `ApplicationDisplayVersion` (what users see, `1.0`) and
`ApplicationVersion` (an integer that must increase on every Android and iOS upload) live in the csproj and can be set
on the command line (`-p:ApplicationDisplayVersion=1.1 -p:ApplicationVersion=2`). The build machine needs the .NET 11
SDK with the `maui-android`, `maui-ios`/`maui-maccatalyst` (Mac only) and `maui-windows` workloads; nothing is restored
from npm. Client-side assets come from `libman.json` on build (internet needed once).

### 2.1 Android (AAB for Play / managed Google Play, APK for MDM sideloading)

Signing material (section 3): a keystore file plus its store password, key alias and key password. They are passed as
MSBuild properties whose values come from environment variables; the `env:` prefix makes the Android build read the
password from the named variable so it never appears on the command line or in a log.

```powershell
# PowerShell on the build machine; the four variables are set by the CI secret store or typed in the session, never committed.
# $env:ANDROID_KEYSTORE_PATH  = 'D:\secure\cpc-accommodation-upload.jks'
# $env:ANDROID_KEY_ALIAS      = 'cpc-accommodation'
# $env:ANDROID_STORE_PASS     = '...'
# $env:ANDROID_KEY_PASS       = '...'
dotnet publish src/Accommodation.Mobile -f net11.0-android -c Release `
  -p:ApiEnvironment=Production -p:ApiProductionUrl=https://<api-host>/ -p:ApiStagingUrl=https://<staging-host>/ `
  -p:AndroidPackageFormats=aab `
  -p:AndroidKeyStore=true `
  -p:AndroidSigningKeyStore=$env:ANDROID_KEYSTORE_PATH `
  -p:AndroidSigningKeyAlias=$env:ANDROID_KEY_ALIAS `
  -p:AndroidSigningStorePass=env:ANDROID_STORE_PASS `
  -p:AndroidSigningKeyPass=env:ANDROID_KEY_PASS `
  -o artifacts/mobile/android
```

- `-p:AndroidPackageFormats=apk` produces a signed APK instead (MDM sideloading, first devices); `aab;apk` produces both.
- A staging build for testers is the same command with `-p:ApiEnvironment=Staging`; the picker still allows every server.
- Output: `artifacts/mobile/android/com.cpc.accommodation.mobile-Signed.aab` (or `.apk`).
- Create the keystore once, on a machine of the person who will own it, with the JDK that ships with the Android
  workload: `keytool -genkeypair -v -keystore cpc-accommodation-upload.jks -alias cpc-accommodation -keyalg RSA -keysize 2048 -validity 10000`.
  **Losing it means installed apps can never be updated** (APK/MDM path). With Google Play App Signing, Google holds
  the app signing key and this keystore is only the upload key, which can be reset through Play support.
- `AndroidManifest.xml` already sets `allowBackup=false` (SecureStorage keys must not travel to another device).

### 2.2 iOS (IPA)

iOS packages are built on a Mac with Xcode, or from Windows paired to a Mac build host (`-p:ServerAddress`,
`-p:ServerUser`, `-p:ServerPassword=env:MAC_BUILD_PASSWORD`). Signing needs an Apple Developer Program membership
(section 3): a distribution certificate installed in the Mac's keychain and a provisioning profile that matches the
bundle id `com.cpc.accommodation.mobile` and the distribution route (App Store / Custom App, Ad Hoc, or In-House).

```bash
# On the Mac (or with the ServerAddress/ServerUser/ServerPassword properties from Windows)
dotnet publish src/Accommodation.Mobile -f net11.0-ios -c Release -p:RuntimeIdentifier=ios-arm64 \
  -p:ApiEnvironment=Production -p:ApiProductionUrl=https://<api-host>/ -p:ApiStagingUrl=https://<staging-host>/ \
  -p:ArchiveOnBuild=true \
  -p:CodesignKey="Apple Distribution: CPC Holding (<TEAMID>)" \
  -p:CodesignProvision="CPC Accommodation Distribution" \
  -o artifacts/mobile/ios
```

- `CodesignProvision` is the provisioning profile's **name** as shown in Xcode / the developer portal; the profile must
  be installed on the Mac (`~/Library/MobileDevice/Provisioning Profiles`).
- Upload to App Store Connect / TestFlight with Transporter or `xcrun altool --upload-app -f <ipa> --apiKey <id> --apiIssuer <issuer>`
  using an App Store Connect API key (`.p8`, section 3), never an Apple ID password in a script.
- `Platforms/iOS/Info.plist` declares the camera use (`NSCameraUsageDescription`) and the orientations; Apple review
  (TestFlight external, Custom Apps) needs a test account: give them an employee number of a dedicated reviewer account on
  staging and the staging server pre-selected (`-p:ApiEnvironment=Staging` for that build).

### 2.3 Windows (MSIX, or an unpackaged folder)

The csproj currently builds **unpackaged** (`WindowsPackageType=None`), which is what `dotnet build -t:Run` uses on a
developer machine. For distribution to Windows tablets build an MSIX; it needs a code-signing certificate (`.pfx`) whose
subject equals the `Publisher` attribute in `Platforms/Windows/Package.appxmanifest` (today the template placeholder
`CN=User Name`; replace `Identity Name`, `Publisher`, `PublisherDisplayName` and `DisplayName` before the first package).

```powershell
# $env:WINDOWS_PFX_PATH = 'D:\secure\cpc-accommodation-codesign.pfx'
# $env:WINDOWS_PFX_PASS = '...'
dotnet publish src/Accommodation.Mobile -f net11.0-windows10.0.19041.0 -c Release -p:RuntimeIdentifierOverride=win10-x64 `
  -p:ApiEnvironment=Production -p:ApiProductionUrl=https://<api-host>/ -p:ApiStagingUrl=https://<staging-host>/ `
  -p:WindowsPackageType=MSIX -p:GenerateAppxPackageOnBuild=true `
  -p:AppxPackageSigningEnabled=true `
  -p:PackageCertificateKeyFile=$env:WINDOWS_PFX_PATH `
  -p:PackageCertificatePassword=$env:WINDOWS_PFX_PASS `
  -o artifacts/mobile/windows
```

- Alternative without a `.pfx` on disk: import the certificate into the build account's certificate store and pass
  `-p:PackageCertificateThumbprint=<thumbprint>` instead of the key file and password.
- Unpackaged folder (no certificate, no clean updates; fine for one or two pilot tablets):
  `dotnet publish src/Accommodation.Mobile -f net11.0-windows10.0.19041.0 -c Release -p:RuntimeIdentifierOverride=win10-x64 -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true -o artifacts/mobile/windows-unpackaged`,
  then zip the folder; it runs from any location.
- Install an MSIX by double-click or `Add-AppxPackage .\Accommodation.Mobile_1.0.0.0_x64.msix`; the signing certificate's
  root must be trusted on the device (an enterprise PKI root pushed by GPO/Intune, or a public code-signing CA).

### 2.4 One script for all of it (optional)

`deploy/publish.ps1` publishes the API and the web app. A sibling `deploy/publish-mobile.ps1` that wraps the three
commands above (parameters: `-Platform android|ios|windows`, `-Environment Staging|Production`, `-DisplayVersion`,
`-Build`) is the natural next step once the signing material exists; like `publish.ps1` it must read nothing secret
itself, only forward the environment variable names.

## 3. Signing secrets: what exists and where it lives

Nothing below may be committed, pasted into an issue or printed by a script. `src/Accommodation.Mobile/.gitignore`
rejects `*.jks`, `*.keystore`, `*.p12`, `*.pfx`, `*.p8`, `*.mobileprovision` and `*.cer` as a last line of defence.

| Platform | Secret | Lives in | Passed to the build as | Owner / backup |
|---|---|---|---|---|
| Android | Upload (or app signing) keystore `.jks` | Password manager or Azure Key Vault secret (base64) restored to the build agent at run time; one offline copy in CPC IT's safe | `AndroidSigningKeyStore` ← `ANDROID_KEYSTORE_PATH` | One named owner; **two** copies, tested |
| Android | Store password, key alias, key password | Same vault entry | `AndroidSigningStorePass=env:ANDROID_STORE_PASS`, `AndroidSigningKeyAlias` ← `ANDROID_KEY_ALIAS`, `AndroidSigningKeyPass=env:ANDROID_KEY_PASS` | Same |
| Android | Google Play Console account (if a Play route is chosen) | CPC-owned Google account with 2-step verification; developer registration fee | Not used by the build | CPC IT |
| iOS | Apple Developer Program / Apple Business Manager account | CPC-owned Apple ID, enrolled with the company D-U-N-S number | Not used by the build | CPC IT; at least two Account Holders / Admins |
| iOS | Distribution certificate + private key (`.p12` export, password) | Mac keychain of the build host; `.p12` and password in the vault | `CodesignKey` (certificate name) | Renew yearly |
| iOS | Provisioning profile (`.mobileprovision`) | Installed on the Mac; regenerated from the portal, not backed up | `CodesignProvision` (profile name) | Renew yearly / when devices change (Ad Hoc) |
| iOS | App Store Connect API key (`.p8`, key id, issuer id) | Vault; used by the upload step only | `altool --apiKey` | Can be revoked and re-issued |
| Windows | Code-signing certificate (`.pfx`, password) or thumbprint in the agent's store | Vault / enterprise PKI | `PackageCertificateKeyFile` ← `WINDOWS_PFX_PATH`, `PackageCertificatePassword` ← `WINDOWS_PFX_PASS` | Renew per CA term |
| All | API host names | Not secret; csproj defaults or `-p:ApiStagingUrl` / `-p:ApiProductionUrl` | | |

The app itself contains **no secret**: a release package is readable by anyone who has it. Users authenticate with their
credentials; the JWT signing key stays on the API (`Jwt__SigningKey`, see `README.md` → Deployment).

## 4. MDM versus store: the options for CPC

None of these is chosen. Each row says what CPC must provide; the choice depends on the fleet decision in section 6.

### Android

| Route | How it works | Needs from CPC | Fits when |
|---|---|---|---|
| **MDM with managed Google Play (private app)** — Intune, Workspace ONE, SOTI MobiControl, Samsung Knox Manage… | The AAB is uploaded to the Play Console as a private app for the organisation (or via the MDM's Managed Google Play iframe); the MDM installs and updates it on enrolled devices, including kiosk/"work profile" setups | MDM licence and tenant; Android Enterprise enrolment (a Google account owned by CPC); Play Console registration; the list of devices | CPC already runs an MDM or buys devices for this purpose; most controlled option, automatic updates |
| **MDM sideloading (APK)** | The signed APK is uploaded to the MDM as a line-of-business app and pushed; updates are new uploads with a higher `ApplicationVersion` | MDM only; a policy that allows the MDM (and only it) to install from unknown sources | No Google account on the devices (Chinese-market devices, no Play services) |
| **Public Google Play** | Ordinary listing | Play Console account, store listing, privacy policy URL, Google review | Not suited: the app is internal; everyone could install it (sign-in still protects data) |
| **Manual APK install** | Copy the APK, allow the installer, install | Nobody but a person | First two or three pilot devices only; no update mechanism |

### iOS

| Route | How it works | Needs from CPC | Fits when |
|---|---|---|---|
| **Apple Business Manager + Custom Apps** (private App Store distribution) | The IPA is uploaded to App Store Connect, marked as a Custom App for CPC's ABM organisation, reviewed by Apple, then assigned to devices or users through the MDM (or redeemed with codes) | Apple Developer Program (fee), ABM enrolment (D-U-N-S), an MDM that supports ABM/VPP, review-ready build with a staging test account | The standard route for a company-internal iOS app in 2026 |
| **TestFlight** | Builds expire after 90 days; up to 10,000 testers by e-mail or public link; external testers need a light Apple review | Apple Developer Program; testers' Apple IDs or a link | Pilots and UAT, not production |
| **Apple Developer Enterprise Program (in-house)** | IPA signed with an in-house profile, distributed by MDM or a web link, no Apple review | Enterprise Program eligibility (100+ employees, Apple vetting, higher fee), MDM | Only when Custom Apps are not acceptable; Apple restricts new enrolments |
| **Ad Hoc** | Up to 100 registered device UDIDs per year | Device UDIDs, a developer account | First devices before ABM is in place |

### Windows (tablets or laptops, if they are in the fleet at all)

| Route | How it works | Needs from CPC | Fits when |
|---|---|---|---|
| **MSIX through Intune / the MDM** | Signed MSIX uploaded as a line-of-business app; Intune installs it and later versions supersede it | Intune or another MDM with Windows support; a code-signing certificate trusted by the devices | Managed Windows devices exist |
| **MSIX + App Installer file on a file share or HTTPS URL** | `Accommodation.Mobile.appinstaller` points at the MSIX; Windows checks the URL for updates (`HoursBetweenUpdateChecks`) and installs them without MDM | A share or an internal HTTPS host, the certificate as above | A few tablets without MDM; still gives automatic updates |
| **Unpackaged folder** | Zip from section 2.3 copied to the device | Nothing | Developer and pilot machines only |
| **Microsoft Store** | Public listing (private line-of-business via Store for Business is retired) | Partner Center account | Not suited for an internal app |

## 5. Crash and update strategy (no new packages) — as built

Visual Studio App Center was retired in 2025 and no crash-reporting SDK is referenced by this project; the following uses
only .NET, MAUI Essentials and the existing API. Built on 8 December 2026 and verified on the Windows build against a
local API (5.3).

### 5.1 Crash capture

1. **Hooks** — `Services/Device/CrashReporter.cs`, installed from `MauiProgram.CreateMauiApp` right after
   `builder.Build()`: `AppDomain.CurrentDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException` (not marked
   observed; the runtime's default behaviour is unchanged) and the platform handler — `AndroidEnvironment.UnhandledExceptionRaiser`
   on Android, `ObjCRuntime.Runtime.MarshalManagedException` on iOS/Mac Catalyst, `Microsoft.UI.Xaml.Application.Current.UnhandledException`
   on Windows. Blazor render and event-handler errors are contained by `Components/Shared/CrashBoundary.cs` (an
   `ErrorBoundary` around `@Body` in `MainLayout`): the layout and tab bar stay, the user sees "Something went wrong" with
   a Home button, and the exception is recorded like a crash.
2. **Crash file** — `FileSystem.AppDataDirectory/crashes/<utc-timestamp>.json`, written synchronously because the process
   may be dying: the environment name plus a `ClientLogRequest` (`Accommodation.Contracts/Diagnostics/ClientLogContracts.cs`)
   with app version and build, platform, manufacturer and model, OS version, UTC time, the last route shown
   (`CrashReporter.LastScreen`, kept current by `Routes.razor`) and the exception text prefixed with
   `[source] culture=… env=…`, capped at 4000 characters. Never the token, never credentials. The folder keeps the newest 20 files.
3. **Upload on the next start** — the first render of `MainLayout` calls `CrashReporter.UploadPendingAsync()` next to
   `SyncQueue.FlushAsync()`: a no-op when offline or signed out; otherwise each file goes through the typed client
   (`AccommodationApiClient.PostClientLogAsync` → `POST api/client-logs`, bearer and refresh as for every call) and is
   deleted on 2xx (or on 400/413, which would never succeed); a transient failure stops the pass and leaves the rest for
   the next start. A file written against another server is deleted, not posted, and a server switch deletes pending files
   together with the caches. Nothing is shown to the user.
4. **API side** — `Endpoints/ClientLogEndpoints.cs`: `POST api/client-logs` (any signed-in user) validates, caps every
   field, stores a `ClientLog` row (migration `AddClientLogs`, table `ClientLogs`; no foreign key to users, so a deleted
   account does not take the history with it) and writes the report through `ILogger` at **Error** level with the
   employee number, so it lands in the server log next to the API's own errors. `GET api/admin/client-logs?take=`
   (1–200, newest first, with user name and employee number) is for administrators only (the `*` permission claim). The
   notification dispatcher's pass purges rows older than `ClientLog.RetentionDays` (90). Tests:
   `tests/Accommodation.Api.Tests/ClientLogTests.cs`.
5. **Debug builds only** — More → Diagnostics offers "Provoke a screen error" (Blazor path) and "Crash the app"
   (background-thread exception → AppDomain hook → the process ends) and shows the number of pending crash files.
   Compiled out in Release. The "Send diagnostics" share-sheet row of the original design was not built: the upload covers it.
6. **Free complements** (unchanged): Play Console → Android vitals and Xcode Organizer → Crashes for native crashes of
   store/TestFlight/Custom-App builds; Windows Event Viewer → Application → .NET Runtime.

### 5.2 Version check and forced update

1. **API side** — `Infrastructure/MobileAppOptions.cs`, section `MobileApp` (`MinimumVersion`, `LatestVersion`,
   `DownloadUrl`, optional `Message`; defaults `1.0` / `1.0` / no link), exposed anonymously as `GET api/public/app-version`
   in `Endpoints/PublicEndpoints.cs` with the same per-address rate limit as the QR form and returning `AppVersionDto`
   (`Accommodation.Contracts/Public/PublicContracts.cs`). The options are read through `IOptionsMonitor`, so editing
   `appsettings.Production.json` takes effect without restarting the API; `deploy/api.appsettings.Production.example.json`
   carries the section. `DownloadUrl` is one address (the MDM portal, a store page or an `.appinstaller` URL): nothing
   store-specific is assumed while CPC's fleet decision is open, and per-platform addresses can be added later without
   touching the app's flow.
2. **App side** — `Services/Device/AppVersionService.cs`. `Routes.razor` runs `CheckAsync()` on its first render (the
   environment is known by then) and again after a server switch; the request uses the plain auth client with a
   5-second budget. `AppInfo.Current.Version` is compared with `System.Version` parses of the answer (`"1"` counts as
   `1.0`). Below `MinimumVersion` → `Nav.NavigateTo("/update-required")`: `Components/Pages/Account/UpdateRequired.razor`
   on `LoginLayout` (no tab bar; the language and server pickers stay reachable because the wrong server is one reason to
   land there) shows the message (`MobileApp:Message` or the app's default string), the installed and required
   versions, "Update now" (opens `DownloadUrl` through `Launcher.Default.OpenAsync`; without a URL an "ask IT support"
   hint) and "Check again"; a `RegisterLocationChangingHandler` refuses navigation elsewhere while the state is
   UpdateRequired. Below `LatestVersion` only → `Components/Shared/UpdateBanner.razor` under the offline banner in
   `MainLayout` ("Version X is available", Update now, dismiss); dismissing hides it for the rest of the day (`Preferences`).
3. **Fail open when offline** — an unreachable API (offline, timeout, not our API) falls back to the last answer stored
   in Preferences for the same server, and to "unknown" on a fresh install; only an answer that says "too old" blocks.
   The comparison is always made against the version installed now, so an app updated while offline is not blocked by a
   stale stored answer.
4. **Pair it with the server contract** (unchanged): when a release of the API removes or changes an endpoint the old
   app uses, raise `MinimumVersion` in the same deployment so old devices are told to update instead of failing on 404s.
5. **Delivery of the update itself** (unchanged) is the distribution route of section 4.
6. **Strings** are in both `SharedResource.resx` files (`UpdateRequired`, `UpdateRequiredText`, `InstalledVersion`,
   `RequiredVersion`, `UpdateNow`, `UpdateNoLink`, `CheckAgain`, `UpdateAvailable`, `Dismiss`, `SomethingWentWrong`,
   `SomethingWentWrongHint`, `Diagnostics`, `TestCrashBlazor`, `TestCrashProcess`, `TestCrashHint`, `PendingCrashFiles`).

### 5.3 Verified on 8 December 2026 (Windows Debug build, a local API on a scratch database)

- `MobileApp:MinimumVersion=2.0` → the app opens on `/update-required` with "Installed version 1.0.0.1 (1) / Required
  version 2.0" and the default message; a Blazor-intercepted link to `/login` is refused; after the value is lowered to
  `1.0` in the API's settings file (picked up without a restart), "Check again" returns to sign-in.
- `MobileApp:LatestVersion=1.5` → after sign-in, Home shows "Version 1.5 is available / Update now"; dismissing removes it.
- More → Diagnostics → "Provoke a screen error" → "Something went wrong" inside the layout and a `[Blazor]` crash file;
  "Crash the app" → the process ends and an `[AppDomain]` crash file exists. On the next start both files were posted
  (`202 Accepted`), deleted on the device, logged by the API at Error level with `EMP1001 (Ali Hassan)`, device model,
  OS version and screen, and listed by `GET api/admin/client-logs`; a technician asking for the list gets 403.
- API stopped → the app starts to Home from its cache; nothing blocks.
- Not verified in this pass: the Android and iOS hooks (no device build), `Launcher` opening a real portal address,
  and a stored "too old" answer blocking while offline.

## 6. What CPC must decide (open decision 6 — options, not choices)

| Question | Options | What depends on it |
|---|---|---|
| **Device fleet** | (a) Android-only company devices; (b) Android + iPhone BYOD; (c) Windows tablets for clerks as well | Which packages are built and signed (section 2), which routes apply (section 4), whether a Mac build host is needed |
| **MDM in use** | (a) Intune; (b) another MDM (Workspace ONE, SOTI, Knox…); (c) none yet | Private Play/ABM Custom Apps need an MDM for silent install and updates; without one, APK sideload / TestFlight / Ad Hoc for pilots and a store route later |
| **Movements on mobile** (check-in / transfer / check-out by scan) | (a) stay office-only (today's scope: inventory, maintenance, preventive, scanning, reports); (b) add check-in by scanning the bed QR with the approval rules of section 6 of the design; (c) add view-only occupant information | Scope and permissions of the app, QR content, offline rules (a movement cannot be queued offline without conflict handling) |
| **Offline duration** | (a) hours (today's design: the 24 h `MaxSnapshotAge` for counts and live-first caches); (b) days (needs bigger caches, conflict rules for maintenance status changes, a refresh-token lifetime ≥ the offline window — `Jwt:RefreshTokenDays` is 30) | Cache policy, sync-queue retention, token lifetimes, UAT scenarios |

## 7. First-device checklist

Run on the first device of each platform before any wider roll-out; tick and date each line.

1. **Build**: `-c Release -p:ApiEnvironment=Staging` with the real staging host, version bumped; the package is signed
   with the material of section 3 and the keystore/certificate backup exists and was restored once from the vault.
2. **Network**: the staging API is reachable from the device's network over HTTPS with a certificate the device trusts —
   open `https://<staging-host>/health` in the device browser first (`Healthy`, no certificate warning).
3. **Install** through the chosen route (section 4), not by cable; note how long the install took and who approved it.
4. **Sign-in page**: shows `Server: Staging` and the expected version/build; tapping the server line lists the three
   addresses correctly; Arabic ↔ English switch works and the layout flips to RTL.
5. **Sign in** with a staging test account (by employee number; an administrator receives the MFA code by e-mail);
   a wrong password gives "Incorrect user or password" — proof the request reached the server; the correct one opens Home.
6. **Permissions**: camera prompt on the first scan; a room QR resolves; a photo attaches to a maintenance request.
7. **Offline**: flight mode → open a building already visited → count a room → back online → More → Pending operations
   empties; the report appears in the web app.
8. **Token refresh**: leave the app signed in for longer than `Jwt:AccessTokenMinutes` (60) and use it again; no re-login.
9. **Switch server** to Production (when it exists): confirmation sheet, sign-out, caches gone, sign-in page shows
   `Server: Production`; switch back for the pilot.
10. **Crash and update**: force a crash on the staging device (a Debug build has More → Diagnostics; a Release build
    needs a real fault) and, after the next start, confirm the row in `GET api/admin/client-logs`; set
    `MobileApp:MinimumVersion` above the installed version on staging and confirm the forced-update page (section 5).
11. **Record**: device model and OS version, app version and build, environment, MDM enrolment status, who holds the
    signing material, the date — in the UAT log for phase 11.
