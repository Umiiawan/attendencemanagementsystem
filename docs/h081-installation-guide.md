# AAA Attendance Management System 1.2.0 — offline Windows installation guide

This guide covers the Inno Setup 6 one-click installer for Windows 10 1809+ / Windows 11 x64. The installer is
prepared from the existing repository installer source. A compiled Windows installer executable is produced only on a
Windows build machine or the GitHub Windows runner; see `installer/README.md` and `docs/windows-installer-build.md`.

## What is installed

- Self-contained Windows x64 API, Worker and Setup applications (no .NET runtime installation).
- Built frontend assets served by the API from `Api\wwwroot` on the same origin.
- PostgreSQL **16.16** x64 server binaries, `initdb`, `pg_ctl`, `pg_dump`, `pg_restore` and required share/runtime files.
- Microsoft Visual C++ 2015-2022 x64 runtime.
- SkiaSharp native Windows library (`libSkiaSharp.dll`) for employee photo/image processing.
- Compiled EF Core migrations (13 at this baseline), licensing components, PowerShell install/launcher helpers, the AAA icon and customer docs.

## Customer installation

1. Copy `AttendanceSystem-Setup-x64.exe` to the Windows computer. No internet connection is required.
2. Right-click and **Run as administrator**.
3. Choose the installation folder (default `C:\AttendanceSystem`).
4. Choose whether to explicitly allow LAN browsers. **LAN is off by default**; the default API binding is
   `127.0.0.1` and no firewall rule is created. The branded **AAA Attendance** desktop and Start Menu shortcuts are
   created automatically.
5. The installer checks architecture, disk space, pending restart, ports and existing PostgreSQL services.
6. It stops prior Attendance System services, installs the new binaries, extracts PostgreSQL, preserves an existing
   cluster/data directory under `C:\ProgramData\AttendanceSystem\PostgreSQL\data` (or initializes one on a fresh
   installation), preserves existing credentials on repair (while generating dedicated credentials on a fresh
   installation), applies migrations (after verifying a pre-upgrade backup when the database already exists), writes
   protected configuration, and creates or reuses:
   - `AttendanceSystemPostgres`
   - `AttendanceSystemApi`
   - `AttendanceSystemWorker`

   Repair/upgrade reuses existing service registrations and effective application configuration. It does not delete
   service registrations or silently regenerate existing database, JWT or device credentials.
7. Installation succeeds only when PostgreSQL, the API health endpoint, the frontend and the activation screen pass.
   If a required service is unhealthy, the installer reports failure and leaves diagnostics. The Finish page offers an
   unchecked **Launch AAA Attendance** option.

Installed layout:

```
C:\AttendanceSystem\
  Api\                    self-contained API + wwwroot frontend
  Worker\                 self-contained Worker
  Setup\                  customer Setup utility
  PostgreSQL\             bundled PostgreSQL runtime
  Installer\              install/uninstall and one-click launcher helpers
  Branding\               original AAA icon and wizard image
  Docs\                   installation, licenses and notices
C:\ProgramData\AttendanceSystem\
  config\                 protected production configuration
  secrets\                generated DB/JWT/device keys and owner verifier
  PostgreSQL\data\        mutable database data (never under Program Files)
  employee_photos\        mutable employee images
  attendance_snapshots\   attendance snapshots
  backups\                backups and pre-upgrade backups
  logs\                   install/service/diagnostic logs
```

## First run

1. Double-click the **AAA Attendance** desktop or Start Menu shortcut. The installed launcher checks/starts the
   required services, waits for the local health endpoint and opens the configured application URL. The application
   shows login or first-run onboarding.
2. The software owner enters the confidential owner activation credential. Only its BCrypt verifier is installed;
   no plaintext credential is shipped.
3. The customer creates the one-time administrator account. Public signup closes after the first administrator.
4. Configure organization information, departments, shifts, employees and employee photos.
5. Authorize network interfaces explicitly for discovery; do not silently authorize interfaces or auto-register devices.
6. Discover or manually configure ZKTeco TCP / Hikvision ISAPI devices, then start synchronization.

## Ports and networking

- The database binds only to `127.0.0.1` by default.
- Without the LAN task, the API binds to `127.0.0.1` and is reachable only from the server.
- With LAN explicitly selected, the API binds on the API port and the installer adds only the scoped
  `Attendance System API (<port>)` Domain/Private firewall rule.
- The installer never changes DNS, DHCP, default gateways, unrelated firewall rules or network adapters.
- Automatic device discovery runs in the API process only.

## Silent install

```powershell
AttendanceSystem-Setup-x64.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
# The branded desktop and Start Menu shortcuts are created regardless of tasks.
# Explicit LAN opt-in:
AttendanceSystem-Setup-x64.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS="firewall"
```

## Failure reporting

Install logs are written under `C:\ProgramData\AttendanceSystem\logs`. The installer reports actionable failures for
insufficient disk, port conflict, database initialization/migration failure, service startup failure, missing native
dependencies, unsupported architecture and permission failure. It does not report success when required services are
unhealthy.

## Verification status

Local macOS verification covers source regression, Windows cross-publish artifacts, dependency inventory and checksums.
**Windows execution, installer compilation, service startup and fresh installation remain BLOCKED until the Windows
workflow or a Windows host executes them.** See `docs/windows-installer-build.md` and `docs/h081-windows-acceptance-checklist.md`.
