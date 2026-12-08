# Mobile distribution — building, signing and shipping `Accommodation.Mobile`

Workers' Accommodation Management System, CPC Holding. This document is phase 10 of the plan in
[technical-design.md](technical-design.md) (section 9) and the engineering side of open decision 6 (section 10).
It covers what the repository can do today: pick the API server per environment, build release packages for
Android, iOS and Windows, keep the signing material out of the repo, and detect crashes and old versions without
adding a NuGet package. What CPC must still decide (device fleet, MDM, whether movements belong on mobile, how long
the app must work offline) is listed in section 6 as options, not as choices made here.

Status: 8 December 2026. The environment picker and the Windows Debug build/run are verified; no release package has
been produced yet because no signing material exists (section 3).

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

## 5. Crash and update strategy (no new packages)

Visual Studio App Center was retired in 2025 and no crash-reporting SDK is referenced by this project; the following uses
only .NET, MAUI Essentials and the existing API.

### 5.1 Crash capture

1. **Hook the unhandled paths** in `MauiProgram.CreateMauiApp` / `App`: `AppDomain.CurrentDomain.UnhandledException`,
   `TaskScheduler.UnobservedTaskException`, and on Android `AndroidEnvironment.UnhandledExceptionRaiser`. Blazor render
   errors are already contained by `blazor-error-ui` in `wwwroot/index.html`; wrapping `Routes` in an `<ErrorBoundary>`
   that logs the exception gives them the same treatment.
2. **Write a crash file** under `FileSystem.AppDataDirectory/crashes/<utc-timestamp>.txt` with: exception type, message,
   stack trace, `AppInfo.Current.VersionString`/`BuildString`, `DeviceInfo` (platform, version, model), culture, the
   environment name (never the token, never the user's credentials). Cap the folder at, say, the last 20 files.
3. **Send on next start**: when online, `POST api/client-logs` (an authenticated endpoint to add; body = the file text,
   size-limited to 64 KB; the API writes it through `ILogger` with the user's employee number so it lands in the server
   log next to everything else) and delete the file on 2xx. Nothing is shown to the user. The endpoint is a few lines in
   a new `Endpoints/ClientLogEndpoints.cs`; the DTO goes in `Accommodation.Contracts`.
4. **Manual diagnostics**: a "Send diagnostics" row in More that shares the newest crash file and the pending-operation
   list through `Share.Default.RequestAsync` (MAUI Essentials) — useful on the first devices before step 3 exists.
5. **Free complements**: Play Console → Android vitals and Xcode Organizer → Crashes already collect native crashes for
   store/TestFlight/Custom-App builds; Windows Event Viewer shows .NET crashes under Application → .NET Runtime.

### 5.2 Version check and forced update

The API knows what it accepts; the app asks at start-up and after each sign-in.

1. **API side**: a `MobileApp` section in `appsettings.Production.json` (per environment), e.g.
   `{ "MinimumVersion": "1.0", "LatestVersion": "1.0", "Message": "...", "DownloadUrl": { "android": "...", "ios": "...", "windows": "..." } }`,
   exposed anonymously as `GET api/public/app-version` next to the QR endpoints in `Endpoints/PublicEndpoints.cs`
   (same rate limit), returning an `AppVersionDto` added to `Accommodation.Contracts/Public/PublicContracts.cs`.
   Changing the value is a configuration change on the API, no redeploy of the app.
2. **App side**: `AppInfo.Current.Version` (from `ApplicationDisplayVersion`) is compared with `System.Version`.
   Below `MinimumVersion` → navigate to a blocking page `/update-required` (its own layout like `LoginLayout`, no tab
   bar) with the message and a button that opens `DownloadUrl` for the platform through `Launcher.Default.OpenAsync`
   (the MDM portal, the Play/App Store page, or the `.appinstaller` URL). Below `LatestVersion` → a dismissible banner
   on Home. Strings go in both `SharedResource.resx` files like every other message.
3. **Fail open when offline**: the field app must work without a connection, so an unreachable API skips the check and
   the last answer (kept in `Preferences`) is used; a *successful* answer that says "too old" is what blocks.
4. **Pair it with the server contract**: when a release of the API removes or changes an endpoint the old app uses, raise
   `MinimumVersion` in the same deployment so old devices are told to update instead of failing on 404s.
5. **Delivery of the update itself** is the distribution route of section 4: MDM push (required app), managed Play
   auto-update, TestFlight/Custom App update, Intune supersedence or App Installer polling on Windows.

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
10. **Crash and update**: force a crash on the staging device once the hooks of section 5.1 exist and confirm the log
    arrives; set `MobileApp:MinimumVersion` above the installed version on staging and confirm the forced-update page.
11. **Record**: device model and OS version, app version and build, environment, MDM enrolment status, who holds the
    signing material, the date — in the UAT log for phase 11.
