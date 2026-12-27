# Windows installer source

The Inno Setup script builds the **AAA Attendance Management System offline customer installer 1.2.0** for Windows x64. The executable can only be compiled
on Windows with Inno Setup 6. This repository contains the complete source, the offline PostgreSQL/VC++ payloads and
a GitHub Actions workflow; the executable was not compiled in the macOS build environment.

## H13 candidate (Windows acceptance pending)

The expected candidate is `release/customer/AAA Safety & Security Setup.exe` (Windows x64). New installations default to Program Files; saved installation paths remain in use. H13 requires a separately held vendor Setup executable for interactive, reviewed license integrity enrollment before activation, plus independently held recovery-key and seal copies. Do not distribute or activate a customer installation until the [H13 acceptance ledger](../docs/h13-windows-installer-acceptance-plan.md) is satisfied. Build and test with synthetic credentials first; an unsigned candidate is not an approved release.

## Owner preparation (macOS)

> The customer Setup tool is built with `CUSTOMER_BUILD` and does **not** include the owner-credential command.
> Use the macOS/vendor Setup tool to create the hash.

The software owner creates the activation credential hash on their own Mac; only the hash is used by the build:

```bash
cd /path/to/attendenceoffline
dotnet run -c Release --project tools/AttendanceSystem.Setup -- owner-credential set
# or publish the Setup tool for macOS and run the same command
dotnet publish tools/AttendanceSystem.Setup -c Release -r osx-arm64 --self-contained true -o /secure/setup-macos
/secure/setup-macos/AttendanceSystem.Setup owner-credential set
```

Default output: `~/.config/attendance-system/owner-credential.hash` (mode 600). The command asks twice with masked
input, requires 24-72 UTF-8 bytes and writes only a salted BCrypt hash. Never send the plaintext to the customer or
commit it. Copy only the hash to the Windows build machine or store it as the GitHub secret
`OWNER_CREDENTIAL_HASH`.

## Build

```powershell
$env:OWNER_CREDENTIAL_HASH_PATH = 'C:\secure\owner-credential.hash'   # required; BCrypt hash only
$env:VENDOR_PUBLIC_KEY_PATH = 'C:\secure\vendor-public.pem'            # optional; legacy .lic import
$env:VENDOR_PROVIDER_NAME = '<provider>'
$env:VENDOR_SUPPORT_EMAIL = '<email>'
$env:VENDOR_SUPPORT_PHONE = '<phone>'
$env:VENDOR_WHATSAPP = '<number>'
$env:VENDOR_WEBSITE = '<url>'
$env:VENDOR_RENEWAL_INSTRUCTIONS = '<instructions>'
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```

The build publishes API/Worker/Setup self-contained for `win-x64`, builds the frontend, copies it into the API web
root, validates the owner hash, writes `publish\api\appsettings.Production.json` with the optional legacy public key
and branding, stages the owner verifier under `publish\secrets` with SYSTEM/Administrators ACLs, rejects vendor
tools/private keys/`.lic` files and compiles the installer. It verifies required native files (`libSkiaSharp.dll`,
PostgreSQL `pg_dump.exe`/`pg_restore.exe`), validates the seven-resolution AAA ICO and launcher, writes
`release\customer\build-manifest.json`, and produces `release\customer\SHA256SUMS.txt`. The application version is read
from `frontend/package.json`; the build passes the same value to Inno Setup as `AppVersion`.

## What the installer does

- Installs the self-contained API, Worker, Setup, frontend, docs and PDFs.
- Extracts the bundled PostgreSQL 16.16 x64 payload, runs `initdb`, configures localhost-only access, registers and
  starts the `AttendanceSystemPostgres` service.
- Creates the `attendance_app` role and `attendance` database with generated credentials.
- Generates the JWT key, device-credential key and PostgreSQL superuser password; stores them only in protected files
  under `C:\ProgramData\AttendanceSystem`.
- Applies all migrations and default master data.
- Registers `AttendanceSystemApi` and `AttendanceSystemWorker` as automatic Windows services with restart actions and
  a dependency on PostgreSQL.
- Chooses a free API port if 5000 is occupied, stores the local URL, and binds the API to `127.0.0.1` by default.
  The Domain/Private LAN firewall rule and all-interface binding are enabled only when the explicit LAN task is selected.
- Creates a branded **AAA Attendance** desktop shortcut and Start Menu entry. Both use the original AAA ICO and target
  the installed one-click PowerShell launcher, which starts stopped services, waits for health and opens the configured
  local URL. The Finish page offers launch selected by default.
- Keeps the installer title **AAA Attendance Setup**, product **AAA Attendance Management System** and client brand
  **AAA Safety & Security** while preserving the existing AppId, publisher, service and database identifiers.
- Creates an authenticated encrypted pre-upgrade database backup and manifest before migrations; preserves the database, subscription,
  configuration, secrets, images, logs and backups during repair/upgrade.
- Preserves `C:\ProgramData\AttendanceSystem` by default during uninstall.

The owner credential verifier is installed under `C:\ProgramData\AttendanceSystem\secrets`. No plaintext credential,
development account, test license or private signing key is shipped.

## Offline payloads

| Payload | Path | SHA-256 |
|---|---|---|
| PostgreSQL 16.16 x64 (trimmed official binaries) | `installer/postgres/postgresql-16.16-1-windows-x64-minimal.zip` (44 MB) | `d0d2a5f8eb5f001936cdb70a961da03664c53576656bb4b40ef831765bd900a7` |
| Microsoft VC++ 2015-2022 x64 runtime | `installer/postgres/VC_redist.x64.exe` (24 MB) | `cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b` |

The PostgreSQL payload contains only `pgsql/bin`, `pgsql/lib` and `pgsql/share`; pgAdmin, StackBuilder, headers and
documentation are omitted. Nothing is downloaded during customer installation.

## GitHub Actions

Run the **windows-installer** workflow with the `OWNER_CREDENTIAL_HASH` secret and isolated `TEST_OWNER_CREDENTIAL`/`TEST_OWNER_CREDENTIAL_HASH` acceptance secrets. It builds the installer on a Windows
runner, verifies the payload hashes and uploads `AttendanceSystem-Customer-Package`. See
[../docs/windows-installer-build.md](../docs/windows-installer-build.md) for the full procedure, Windows Server acceptance job and desktop Windows acceptance
checklist.

## Code signing

Optional. Sign the finished installer on the Windows build machine with the vendor code-signing certificate, then
recompute `SHA256SUMS.txt`. Never commit the signing private key.

The vendor GUI/CLI (`tools/AttendanceSystem.VendorTool`) is built and run only on vendor-controlled machines. It is
not referenced by the API, Worker, Setup project or this installer.
