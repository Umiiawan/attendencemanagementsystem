# Windows installer build and acceptance

The AAA Attendance Management System Windows installer **1.2.0** is built on a **Windows x64** machine (or the provided GitHub Actions Windows runner). The
macOS build environment cannot produce or execute `AAA Safety & Security Setup.exe`; this document is the exact
procedure for the owner.

> **H13 update:** Follow [the H13 acceptance ledger](h13-windows-installer-acceptance-plan.md) for the new candidate filename, default Program Files path, owner-only integrity enrollment, encrypted upgrade backup, dependency rights review and delivery gates. The old automated acceptance and production approval path is not sufficient for H13. Use the build-only candidate workflow or local Windows build with a synthetic owner verifier.

## What the installer contains

- self-contained .NET 8 API, Worker and Setup applications (Windows x64; no .NET runtime install required);
- the compiled React frontend in the API web root;
- all schema migrations (compiled into `AttendanceSystem.Infrastructure.dll`);
- the trimmed official PostgreSQL **16.16** Windows x64 binaries (`pgsql/bin`, `pgsql/lib`, `pgsql/share`);
- the Microsoft Visual C++ 2015-2022 x64 runtime installer;
- the owner activation credential **BCrypt verifier** only;
- installation, uninstallation and one-click launcher PowerShell helpers;
- the seven-resolution AAA Windows icon (16, 24, 32, 48, 64, 128, 256) and branded wizard image;
- customer PDF manuals and updated H08.1 installation/upgrade/dependency guides, commercial license, third-party notices, release notes and known limitations;
- a generated `build-manifest.json` and SHA-256 checksum file in the customer package.

Nothing is downloaded during customer installation.

## 1. Owner credential from macOS

> The customer `AttendanceSystem.Setup.exe` is built with `CUSTOMER_BUILD` and does **not** include the
> `owner-credential set/verify/path` command. The owner uses the macOS/vendor Setup tool to create the hash. The
> customer tool still provides migrate, backup, restore and the legacy one-time `admin-bootstrap` recovery command.

The software owner configures the personal activation credential on their own macOS machine. Do **not** send the
plaintext to the customer or store it in the repository.

```bash
cd /path/to/attendenceoffline

# Option A - with the .NET 8 SDK:
dotnet run -c Release --project tools/AttendanceSystem.Setup -- owner-credential set

# Option B - self-contained macOS build (recommended when no SDK is installed):
dotnet publish tools/AttendanceSystem.Setup -c Release -r osx-arm64 --self-contained true -o /secure/setup-macos
/secure/setup-macos/AttendanceSystem.Setup owner-credential set
```

The command asks twice with masked input, requires 24-72 UTF-8 bytes, and writes only a salted BCrypt hash to:

```
~/.config/attendance-system/owner-credential.hash
```

Check it without revealing the credential:

```bash
/secure/setup-macos/AttendanceSystem.Setup owner-credential verify
/secure/setup-macos/AttendanceSystem.Setup owner-credential path
```

The file is mode `600`. Keep the plaintext credential separate from the hash. Copy only the hash file to the
Windows build machine through a protected channel, or store its contents as the GitHub Actions secret
`OWNER_CREDENTIAL_HASH`.

The interactive `owner-credential set` command could not be exercised inside the sandboxed build environment
(PTY creation is blocked there). The BCrypt hash/write/verify implementation is covered by executed tests, and
`owner-credential path` is non-interactive. Run the command in a normal Terminal on the owner's Mac.

### Credential rotation

- Run `owner-credential set` again and rebuild/redeploy the installer, or deploy the new hash to
  `License:OwnerCredentialHashPath` on each server.
- Existing subscriptions are not reset or shortened.
- A customer server keeps accepting the old credential until its hash file is replaced. Rotation is therefore only
  effective on systems where the new hash is deployed.
- If the credential may have leaked, rotate immediately and update every customer server; the old credential remains
  valid on any server that was not updated.
- The hash is a verifier, not the plaintext. Treat it as sensitive and protect it with SYSTEM/Administrators ACLs.

## 2. Windows build

Prerequisites on the authorized Windows 11 x64 build machine:

- Administrator rights.
- .NET 8 SDK.
- Node.js 20+ and npm.
- Inno Setup 6 (`iscc`).
- Git and the repository checkout.
- `installer/postgres/postgresql-16.16-1-windows-x64-minimal.zip` (44 MB, SHA-256 below).
- `installer/postgres/VC_redist.x64.exe` (24 MB, SHA-256 below).

```powershell
cd C:\build\attendenceoffline
$env:OWNER_CREDENTIAL_HASH_PATH = 'C:\secure\owner-credential.hash'
$env:VENDOR_PUBLIC_KEY_PATH = 'C:\secure\vendor-public.pem'   # optional; legacy signed .lic import
$env:VENDOR_PROVIDER_NAME = '<provider>'
$env:VENDOR_SUPPORT_EMAIL = '<email>'
$env:VENDOR_SUPPORT_PHONE = '<phone>'
$env:VENDOR_WHATSAPP = '<number>'
$env:VENDOR_WEBSITE = '<url>'
$env:VENDOR_RENEWAL_INSTRUCTIONS = '<instructions>'
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```

Output:

```
release\customer\AAA Safety & Security Setup.exe
release\customer\build-manifest.json
release\customer\SHA256SUMS.txt
```

The build script publishes the API, Worker and Setup for `win-x64` self-contained, builds the frontend, copies it
into the API web root, validates the owner hash, writes the commercial licensing configuration, rejects vendor tools,
private keys, `.lic` files, development settings and mutable data directories, verifies required native files and
PostgreSQL backup tools, compiles the Inno Setup installer, and writes the immutable build manifest and checksum file.
It does not print the owner credential. The application version is read from `frontend/package.json` and passed to Inno Setup with `/DAppVersion=`; the supported build script must be used (Inno Setup requires this define).

The branded installer preserves AppId, publisher, service identifiers, database identifiers and licensing product strings. It installs an **AAA Attendance** desktop shortcut and Start Menu entry that use the installed launcher, the original AAA ICO, quoted arguments and the application working directory. The helper checks/starts the three services, waits for API health, then opens the installed local URL. `Test-InstallerBranding.ps1` validates the static configuration and every required ICO resolution.

## 3. GitHub Actions (no Windows machine required)

The workflow is `.github/workflows/windows-installer.yml`. It runs only on an authorized repository runner.

1. Create the owner hash on macOS as above.
2. In the repository settings, add the secret `OWNER_CREDENTIAL_HASH` with the **BCrypt hash string** (not plaintext).
3. Add isolated acceptance secrets `TEST_OWNER_CREDENTIAL` and `TEST_OWNER_CREDENTIAL_HASH`. Never use the production owner credential for testing.
4. Optionally add `VENDOR_PUBLIC_KEY_PEM` and the `VENDOR_*` branding secrets.
5. Open **Actions → windows-installer → Run workflow** (or push a `v*` tag).
6. The `acceptance` job runs the generated installer on a clean Windows Server runner. It tests fresh installation, services, migrations, health, frontend, activation, administrator signup/login, repair, controlled interrupted-configuration recovery and uninstall data preservation.
7. Download the approved artifact **AttendanceSystem-Customer-Package-Approved** only after the acceptance job passes. Extract and verify `SHA256SUMS.txt`.

The workflow first runs a source regression gate (frontend typecheck/build, backend build, unit and integration tests).
It then verifies the bundled PostgreSQL/VC++ payload hashes, writes the owner verifier to an ephemeral runner file,
builds the installer with native/payload checks, verifies the generated manifest, checks that the artifact is a real
>50 MB executable, and assembles/uploads the customer package. The package includes `build-manifest.json`, the H08.1
guides, release notes and a package SHA256SUMS file. It does not upload source code to an external service. The separate acceptance job
replaces the installed verifier with the isolated test verifier before exercising activation; the production hash
in the shipped installer is never used for the test. A Windows Server runner is **not** a Windows 10/11 desktop:
desktop testing remains a required manual acceptance step.

## 4. Optional code signing

Windows SmartScreen warns on unsigned installers. Sign the finished executable on the Windows build machine with
the vendor's code-signing certificate (do not place the private key in the repository):

```powershell
signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 ^
  /f C:\secure\vendor-codesign.pfx /p <password> ^
  release\customer\AAA Safety & Security Setup.exe
```

Then recompute `SHA256SUMS.txt`. Code signing is optional and was not performed in this environment.

## 5. Offline PostgreSQL payload

- Source: official EnterpriseDB PostgreSQL 16.16-1 Windows x64 binaries zip.
- The installer uses a trimmed copy containing only `pgsql/bin`, `pgsql/lib` and `pgsql/share` (no pgAdmin,
  StackBuilder, documentation or headers).
- File: `installer/postgres/postgresql-16.16-1-windows-x64-minimal.zip`
- SHA-256: `d0d2a5f8eb5f001936cdb70a961da03664c53576656bb4b40ef831765bd900a7`
- Microsoft VC++ 2015-2022 x64 runtime: `installer/postgres/VC_redist.x64.exe`
- SHA-256: `cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b`

The install helper validates the payload, extracts PostgreSQL, runs `initdb` with a temporary password file whose
ACL is restricted to the elevated process, rewrites the managed localhost/port block idempotently, verifies SCRAM
authentication, registers `AttendanceSystemPostgres` under `NT AUTHORITY\NetworkService` (LocalSystem fallback only
if the service cannot start), and grants only the data-directory access the service needs. On an existing database it creates and verifies a pre-upgrade
backup (`pg_dump` custom format, `pg_restore --list`, SHA-256 manifest) before applying migrations. It creates the
`attendance_app` role and `attendance` database independently, verifies the application login without altering an
existing password, applies migrations, writes protected configuration with ProgramData photo/snapshot/backup paths,
and creates API/Worker services with explicit content roots, PostgreSQL dependencies, automatic startup, restart
recovery, least-privilege `NT AUTHORITY\LocalService` identities where possible, and the bundled PostgreSQL bin directory
on the service PATH. By default the API binds `127.0.0.1`; the scoped Domain/Private firewall rule and all-interface
binding occur only when the LAN task is explicitly selected. It does not report success until PostgreSQL, API and Worker
are running, the API health endpoint returns 200, and the frontend and activation screen are reachable.

## 6. Windows acceptance checklist

The GitHub Actions acceptance job is implemented but **has not been executed in this macOS build environment**.
Run it on the repository runner, then repeat the desktop checks on clean Windows 10 and Windows 11 x64 machines.
The current build environment is macOS, so every item below is **BLOCKED** here until that execution evidence exists.

| Check | Status in this environment |
|---|---|
| Clean offline installation (network disabled) | BLOCKED - no Windows host |
| Default localhost-only mode and explicit LAN opt-in | BLOCKED |
| Pre-upgrade backup created and verified before migrations | BLOCKED |
| PostgreSQL service, database creation, migrations | BLOCKED |
| Owner activation with the owner credential | BLOCKED |
| One-time administrator signup | BLOCKED |
| Login and dashboard | BLOCKED |
| Employee creation | BLOCKED |
| Reports | BLOCKED |
| Expiry and renewal | BLOCKED |
| API/Worker restart persistence | BLOCKED |
| Windows reboot and automatic service startup | BLOCKED |
| LAN browser access from a second machine | BLOCKED |
| Repair installation preserves data/subscription | BLOCKED |
| Upgrade installation preserves data/subscription | BLOCKED |
| Uninstall preserves `C:\ProgramData\AttendanceSystem` | BLOCKED |
| Physical Hikvision/ZKTeco | BLOCKED / unverified |

For each check, record the Windows version, installer SHA-256, event log entries, service states and
`C:\ProgramData\AttendanceSystem\logs\install-*.log`. Do not mark an item PASS without the executed evidence.

## 7. Uninstall behavior

The uninstaller stops and deletes `AttendanceSystemApi`, `AttendanceSystemWorker` and `AttendanceSystemPostgres`,
removes the installed service binaries and shortcuts, and **preserves**:

```
C:\ProgramData\AttendanceSystem\
  config\appsettings.Production.json   (contains generated DB/JWT secrets)
  secrets\owner-credential.hash
  secrets\device-credentials.key
  secrets\postgres-superuser.txt
  PostgreSQL\data\
  backups\
  logs\
```

Deleting that folder is a separate, explicit destructive action. It removes the database, subscription, secrets and
backups.

## 8. Troubleshooting

- Install log: `C:\ProgramData\AttendanceSystem\logs\install-<timestamp>.log`.
- Sanitized diagnostic bundle: `...\logs\diagnostics-<timestamp>.zip`; failure summary: `...\logs\last-install-error.txt`.
- Stage output/error logs: `...\logs\<stage>.out.log` and `<stage>.err.log`.
- Migration/setup output: `...\logs\database-migrate.*` and `database-defaults.*`.
- Service status: `Get-Service AttendanceSystemApi,AttendanceSystemWorker,AttendanceSystemPostgres`.
- PostgreSQL readiness: `C:\AttendanceSystem\PostgreSQL\pgsql\bin\pg_isready.exe -h 127.0.0.1 -p <port>`.
- API health: `http://localhost:<port>/health`; the actual URL is in the Start Menu shortcut and
  `C:\ProgramData\AttendanceSystem\install-url.txt`.
- If the owner credential hash is missing, activation fails closed with a clear message; signed legacy license import
  remains available.
