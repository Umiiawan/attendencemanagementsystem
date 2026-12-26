# Installation guide (Windows)

> **Licensing:** this is commercial software under [LICENSE](../LICENSE). The subscription is six calendar months
> and is activated by the software owner with a confidential credential. See
> [commercial-license.md](commercial-license.md).

> **H11.7D branding:** the installer now presents AAA Attendance Management System / AAA Attendance / AAA Attendance Setup with the original AAA Safety & Security icon. Branded desktop and Start Menu shortcuts target the installed one-click launcher. Windows runtime acceptance remains pending; see [h11.7d-installer-branding.md](h11.7d-installer-branding.md).
>
> **Status (installer 1.2.0):** the offline installer source, bundled PostgreSQL 16.16 payload, VC++ runtime,
> recovery/diagnostics logic and GitHub Actions build plus runtime-acceptance workflow are complete. The executable
> was **not compiled or executed in this macOS build environment**. Windows installation, reboot, repair, upgrade,
> uninstall and Windows 10/11 desktop acceptance remain **BLOCKED** until the workflow and desktop checklist in the
> owner-facing Windows installer build/acceptance guide are actually executed. A GitHub Windows Server runner is
> not a Windows 10/11 desktop.

## Requirements

- Windows 10/11 or Windows Server 2019+ x64, Administrator rights.
- 4 GB RAM minimum (8 GB recommended), 20 GB free disk plus database/backup capacity.
- A stable LAN address; internet access is **not** required during installation or operation.
- Supported browser: current Edge, Chrome, Firefox or Safari.
- **No separate installation of Node.js, .NET SDK, Docker or PostgreSQL is required.** The installer bundles the
  self-contained applications, PostgreSQL 16.16 x64 and the VC++ runtime.

## Owner preparation (before delivery)

The software owner creates the activation credential hash, never the customer. The plaintext is never built,
logged, returned by the API or stored in the database. Only the salted BCrypt verifier is packaged.

### From macOS (vendor machine)

```bash
cd /path/to/attendenceoffline

# With the .NET 8 SDK:
dotnet run -c Release --project tools/AttendanceSystem.Setup -- owner-credential set

# Or a self-contained macOS build:
dotnet publish tools/AttendanceSystem.Setup -c Release -r osx-arm64 --self-contained true -o /secure/setup-macos
/secure/setup-macos/AttendanceSystem.Setup owner-credential set
```

The command prompts twice with masked input, requires 24-72 UTF-8 bytes (BCrypt's 72-byte limit), and writes only a
salted BCrypt hash to `~/.config/attendance-system/owner-credential.hash` with mode `600`. Verify without revealing
the credential:

```bash
/secure/setup-macos/AttendanceSystem.Setup owner-credential verify
/secure/setup-macos/AttendanceSystem.Setup owner-credential path
```

Copy only the hash file to the Windows build machine through a protected channel, or store its contents as the
GitHub Actions secret `OWNER_CREDENTIAL_HASH`.

### From Windows (owner/vendor build machine)

The customer Setup tool is built with `CUSTOMER_BUILD` and does not expose the owner-credential command. Use a
vendor/owner build of the same tool (or the macOS build above):

```powershell
dotnet publish tools/AttendanceSystem.Setup -c Release -o C:\secure\setup-owner
C:\secure\setup-owner\AttendanceSystem.Setup.exe owner-credential set
# Default: %ProgramData%\AttendanceSystem\secrets\owner-credential.hash
$env:OWNER_CREDENTIAL_HASH_PATH = 'C:\secure\owner-credential.hash'
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```

The build refuses a missing file or a value that is not a BCrypt hash. Inno Setup installs the verifier into
`C:\ProgramData\AttendanceSystem\secrets` with SYSTEM/Administrators-only permissions. It is never placed in the
application folder or web root.

### Credential rotation

Run `owner-credential set` again and deploy the new hash to each customer server (or rebuild/redeploy the installer).
Existing subscriptions are not reset. A server that is not updated continues to accept the previous credential, so
rotate every installed system if the credential may have leaked. See
[windows-installer-build.md](windows-installer-build.md#credential-rotation).

## Installation steps

1. Run `AttendanceSystem-Setup-x64.exe` as an administrator on the server. It checks Windows x64, administrator
   rights, disk space, an existing installation and the offline payloads.
2. Choose the installation directory (default `C:\AttendanceSystem`).
3. The installer copies the self-contained API, Worker, Setup, compiled frontend, docs and PDFs; it creates
   `C:\ProgramData\AttendanceSystem\{config,secrets,logs,backups,PostgreSQL,employee_photos,attendance_snapshots}` with restrictive ACLs.
4. It extracts the bundled PostgreSQL 16.16 payload, initializes the data directory, configures localhost-only
   access and starts the `AttendanceSystemPostgres` service.
5. It creates a unique `attendance_app` role and `attendance` database, generates the JWT key, database password and
   device-credential key, writes protected configuration, and applies **all compiled migrations** (13 at this
   baseline) plus default master data.
6. It registers `AttendanceSystemApi` and `AttendanceSystemWorker` as automatic Windows services with restart
   actions, a PostgreSQL dependency and service-specific `Production` environment settings.
7. It chooses a free API port (starting at 5000). By default the API binds `127.0.0.1`; only when the LAN task is
   explicitly selected does it bind all interfaces and add the scoped Domain/Private firewall rule. It stores the
   application URL and creates the branded shortcuts. The Finish page offers an optional launch; otherwise open the
   **AAA Attendance** shortcut. The launcher starts required services, waits for health and opens the URL, which
   displays login or first-run onboarding.
8. The software owner enters the confidential activation credential. The backend creates the six-calendar-month
   subscription.
9. The customer creates the one-time administrator account. Signup is accepted only from the server itself and is
   permanently disabled afterwards.
10. The customer sets the company name and installation time zone and opens the dashboard.

No terminal commands are required from the customer. A legacy signed `.lic` file can be imported later from the
License page or the collapsible *Existing installation* section on the login page.

## After installation

- Services start automatically on boot: `AttendanceSystemPostgres`, `AttendanceSystemApi`,
  `AttendanceSystemWorker`.
- Application version: read from `frontend/package.json` at build time (`1.2.0` at this baseline) and shown consistently in the UI and installer.
- URL: `C:\ProgramData\AttendanceSystem\install-url.txt` and the installed **AAA Attendance** desktop/Start Menu shortcut. The shortcut runs the installed launcher, which checks the services and health before opening the local URL.
- Logs: `C:\ProgramData\AttendanceSystem\logs` (API, Worker, install, migration and PostgreSQL logs are separate).
- Backups: `C:\ProgramData\AttendanceSystem\backups`.
- Database data: `C:\ProgramData\AttendanceSystem\PostgreSQL\data`.
- Secrets: `C:\ProgramData\AttendanceSystem\secrets` (owner hash, device key, PostgreSQL superuser password) and
  `config\appsettings.Production.json` (generated database/JWT secrets), accessible only to SYSTEM and
  Administrators. If a custom non-administrator service account is used, grant it read access to those files.
- Health: `http://localhost:<port>/health`; LAN clients use `http://SERVER-IP:<port>` from the Domain/Private network.

## Upgrade and repair

Run the newer installer. It stops the services before replacing binaries, preserves
`C:\ProgramData\AttendanceSystem` (database, subscription, config, secrets, logs, backups, employee photos and snapshots),
creates and verifies a pre-upgrade database backup under `backups\pre-upgrade`, applies new migrations,
re-registers the services with the current paths and restarts them. Do not delete the ProgramData folder during an
upgrade; doing so destroys the subscription and customer data.

## Uninstall

The uninstaller stops and deletes the three services, removes the installed service binaries and shortcuts, and
**preserves** `C:\ProgramData\AttendanceSystem` by default, including the database, subscription, configuration,
protected secrets, logs and backups. Deleting that folder is a separate, explicit destructive action.

## If the installer cannot run

Build it on an authorized Windows x64 machine with the .NET 8 SDK, Node.js 20+, Inno Setup 6 and the repository:

```powershell
$env:OWNER_CREDENTIAL_HASH_PATH = 'C:\secure\owner-credential.hash'
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```

Output: `release\customer\AttendanceSystem-Setup-x64.exe` plus `SHA256SUMS.txt`. The GitHub Actions workflow
(`.github/workflows/windows-installer.yml`) builds the same artifact on a Windows runner; see
the owner-facing Windows installer build/acceptance guide in the source release for the exact owner procedure, secrets, offline payload
hashes and Windows acceptance checklist.

## Secure credential-key recovery

The device-credential key is a 32-byte random value stored base64-encoded in
`C:\ProgramData\AttendanceSystem\secrets\device-credentials.key` (SYSTEM/Administrators only; mode 600 on Unix).
It is created on first install and is excluded from database dumps.

1. Keep a protected copy of the key **separately** from database backups. Record its SHA-256 checksum with the
   backup manifest.
2. To recover, stop the API and Worker, restore the database, then copy the original key into the configured
   `Security:DeviceCredentialKeyPath`.
3. Set owner-only permissions (SYSTEM/Administrators; Unix mode 600).
4. Start the API and run Diagnostics for each device. A wrong key fails closed with a decryption error; it never
   silently substitutes a new key during a read.
5. If the original key is irrecoverable, do **not** keep the old ciphertext: clear/re-enter each device password,
   rotate it on the device, and re-run Diagnostics.

Verified by `SprintDCredentialRecoveryTests`: real `pg_dump`/`pg_restore`, restored key, production resolver equality,
wrong-key failure, missing-key failure without altering the preserved backup key, restrictive permissions, and no
plaintext credentials in responses, config, audit details or logs.

## Vendor branding and legacy public key

Configure the customer server with optional branding and, only when legacy signed files are needed, the vendor
**public** key:

```json
{
  "License": {
    "PublicKeyPem": "<optional legacy vendor public key>",
    "ProductName": "Attendance System",
    "WarningDays": 15,
    "GraceDays": 7,
    "OwnerCredentialHashPath": "",
    "AllowRemoteSignup": false
  },
  "Vendor": {
    "ProviderName": "<provider>", "SupportEmail": "<email>", "SupportPhone": "<phone>",
    "WhatsApp": "<number>", "Website": "<url>", "RenewalInstructions": "<instructions>"
  }
}
```

The installer writes this configuration with the owner hash path, protected secrets and generated database/JWT keys.
Never place a private signing key on a customer server. The application has no setting for one. The activation and
renewal screens display the configured contacts; empty fields are hidden.

## Activation lifecycle

- Active: normal login, expiry date and remaining days.
- Warning: begins 15 days before expiry.
- Grace: seven days after expiry by default, normal management continues and the notice can be dismissed.
- Expired: management writes and remote door commands are rejected; reports, backups, historical attendance,
  renewal and passive ingestion remain available.
- Clock rollback: restricted until corrected; activation and renewal are refused.

## Persistence and security limits

The subscription is stored in PostgreSQL and survives restart, reboot, upgrade, repair and database backup/restore.
Re-running migrations does not reset it. The installation is fully offline; there is no remote kill switch or
mandatory internet connection. A local administrator still controls the machine and can tamper with the database,
hash file or clock, so absolute protection is not claimed. See
[commercial-license.md](commercial-license.md#security-limitations-in-an-offline-customer-controlled-environment)
and [known-limitations.md](known-limitations.md).
