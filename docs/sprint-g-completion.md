# Sprint G — Windows one-click installer and final release engineering

Date: 8 December 2026
Environment: macOS (arm64), .NET 8.0.428, Node 24, PostgreSQL 16.15, Chrome via playwright-core, Inno Setup /
Windows runtime **not available**.

## 1. Final regression

The outdated Sprint D RSA-only expiry scenario was updated to the approved subscription model and split into two
meaningful scenarios:

1. **RSA-only expiry** (`hasSubscription=false`): no subscription row, signed license expired beyond grace. Asserts
   `Expired`, read-only, reports/dashboard/renewal-request allowed, employee/device/unlock writes 402, no unlock audit
   row, and unchanged door state.
2. **Owner subscription expiry** (`hasSubscription=true`): both license and subscription expired, subscription is the
   effective source. Asserts `Expired`, reports allowed, employee/device writes 402, no door state change.

Genuine harness regressions were fixed without deleting assertions:

- Sprint C: the vendor renewal label changed to **Request vendor renewal**; the suite now resets wizard state and
  seeds its quarantine/alarm fixtures so repeated runs are independent.
- Sprint D: stale device rows from previous runs were cleaned before the run; both expiry scenarios are meaningful.
- Sprint E: legacy RSA activation now expands the collapsible *Existing installation* panel; warning/grace/expiry
  checks use the new dashboard banner and `/renew` routing; the installer source assertion now checks the owner
  onboarding hash/flow instead of the removed bootstrap action.
- Sprint E test users were re-seeded after recreating the integration database.

### Results

| Suite | Result |
|---|---|
| Release build | 0 warnings / 0 errors |
| Frontend TypeScript | 0 errors |
| Frontend production build | success |
| Unit tests | **83/83** |
| PostgreSQL/API integration tests (fresh database) | **47/47** |
| Browser Sprint C | **34/34** |
| Browser Sprint D | **8/8** |
| Browser Sprint E | **3/3** |
| Browser Sprint F | **20/20 checks** |
| Total browser | **65/65** |
| PowerShell syntax parse (3 scripts) | pass |
| Workflow YAML parse | pass |
| Inno Setup compile | **BLOCKED** (no Windows/Inno Setup) |

Evidence files:

- `docs/e2e-results.json` (Sprint C)
- `docs/e2e-results-sprint-d.json`
- `docs/e2e-results-sprint-e.json`
- `docs/e2e-results-sprint-f.json`

## 2. Owner credential from macOS

The owner runs the published Setup tool from a normal Terminal:

```bash
cd /path/to/attendenceoffline
dotnet publish tools/AttendanceSystem.Setup -c Release -r osx-arm64 --self-contained true -o /secure/setup-macos
/secure/setup-macos/AttendanceSystem.Setup owner-credential set
```

- Prompts twice with masked input; the value cannot be passed as an argument or redirected input.
- Requires 24–72 UTF-8 bytes (BCrypt truncates at 72, so longer values are rejected).
- Writes only a salted BCrypt hash (cost 12) to `~/.config/attendance-system/owner-credential.hash`, mode 600.
- `owner-credential verify` checks a value without printing it; `owner-credential path` prints the file path.
- The macOS self-contained Setup tool was published at `publish/setup-macos` (112 MB) and
  `owner-credential path` was executed successfully. The interactive `set` prompt could not be exercised in this
  sandbox because PTY creation is blocked; the BCrypt write/verify logic is covered by executed tests.

Copy only the hash file to the Windows build machine, or store its contents as the GitHub secret
`OWNER_CREDENTIAL_HASH`. Never send or commit the plaintext.

### Rotation

Run `owner-credential set` again and deploy the new hash to each server (or rebuild/redeploy the installer). Existing
subscriptions are not reset. A server that is not updated continues to accept the old credential, so update every
server after a suspected leak. The hash is a verifier, not plaintext, but remains sensitive.

## 3. Windows publication

Fresh self-contained Windows x64 publications, built from the latest source:

| Artifact | Path | Size | Notes |
|---|---|---|---|
| API | `publish/api` | 112 MB | self-contained, frontend in `wwwroot`, 368 top-level files |
| Worker | `publish/worker` | 108 MB | self-contained Windows service |
| Setup | `publish/setup` | 107 MB | migrate/backup/restore/owner-credential CLI |
| Frontend | `publish/api/wwwroot` | 608 KB | latest production build |
| macOS Setup (owner only) | `publish/setup-macos` | 112 MB | for owner credential provisioning, not shipped |

- Executables verified as `PE32+ x86-64` Windows binaries.
- All eight migrations are compiled into `AttendanceSystem.Infrastructure.dll` (verified: `InitialCreate`,
  `AddOutboxAndInstallationState`, `AddLicenseClockRollbackGuard`, `Phase1CoreBackend`, `Phase2HardwareAccess`,
  `Phase4SecurityDiagnostics`, `SprintECommercialLicense`, `SprintFOwnerSubscription`).
- The API now calls `UseWindowsService()` so the service content root, configuration and `wwwroot` resolve when the
  Service Control Manager starts it.
- `publish/api/appsettings.Production.json` contains the commercial licensing/branding template with empty secrets;
  the installer generates the real protected configuration at install time.
- No `.lic`, private key, VendorTool or test account is present in the publication.

## 4. Offline PostgreSQL and runtime payload

| Payload | Path | Size | SHA-256 |
|---|---|---|---|
| PostgreSQL 16.10-1 Windows x64, trimmed to `pgsql/bin`, `pgsql/lib`, `pgsql/share` | `installer/postgres/postgresql-16.10-1-windows-x64-minimal.zip` | 41 MB | `fd1a539d8161379fa3b338e09be50f20eb8ee6e12f6827d3916d97bcb6e28643` |
| Microsoft VC++ 2015-2022 x64 runtime | `installer/postgres/VC_redist.x64.exe` | 24 MB | `cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b` |

The original 322 MB EnterpriseDB zip was trimmed to remove pgAdmin, StackBuilder, headers and documentation. The
installer evaluates `initdb`, `pg_ctl`, `psql` and the runtime DLLs from this payload. Nothing is downloaded during
customer installation.

## 5. Offline installer source

Completed files:

- `installer/AttendanceSystem.iss` — offline Inno Setup 6 package.
- The customer Setup tool is published with `CUSTOMER_BUILD`; the owner `owner-credential` command is absent from the
  customer installer. The owner uses the macOS/vendor Setup build. The customer tool retains migrate, backup, restore
  and the legacy one-time `admin-bootstrap` recovery command.
- `installer/windows/Install-AttendanceSystem.ps1` — extracts PostgreSQL, runs `initdb`, configures localhost-only
  access, registers/starts PostgreSQL, creates the least-privilege role/database, generates protected DB/JWT/device/
  superuser secrets, merges the protected configuration, applies all migrations/defaults, registers API/Worker
  services with restart actions and dependencies, sets service `Production` environment, chooses free ports, adds an
  optional firewall rule, starts the services, waits for `/health`, creates the URL shortcut and opens the owner
  activation screen.
- `installer/windows/Uninstall-AttendanceSystem.ps1` — stops/deletes services and removes the firewall rule; preserves
  `C:\ProgramData\AttendanceSystem` (database, subscription, config, secrets, logs, backups).
- `installer/windows/BeforeInstall.txt` — customer-facing offline installation notice.
- `installer/build-installer.ps1` — fresh publish, frontend copy, owner hash validation/staging, licensing config,
  vendor/private-key/`.lic` exclusion checks, Inno compile, installer hash.
- `.github/workflows/windows-installer.yml` — authorized Windows build, payload hash verification, owner hash from
  secret, artifact size/contents checks, customer package assembly and upload.

Installer behavior:

- Fully offline; no Node.js, .NET SDK, Docker or PostgreSQL installation required.
- Bundled PostgreSQL 16.10 x64 and VC++ runtime.
- Automatic database creation, all migrations/defaults, protected generated credentials.
- Automatic PostgreSQL/API/Worker services, automatic start after reboot, restart actions and dependencies.
- Desktop and Start Menu shortcuts, automatic browser launch, owner activation screen.
- Administrator signup only after activation (enforced by the backend).
- Repair/upgrade preserves database, subscription and encryption keys.
- Uninstall preserves customer data by default.

## 6. Actual installer

**Not compiled.** The macOS environment has no Windows host, Inno Setup, or PowerShell service environment, and the
sandbox blocks the interactive owner credential PTY. No placeholder executable was created.

Expected path when compiled on Windows:

```
release\customer\AttendanceSystem-Setup-x64.exe
```

The GitHub Actions workflow uploads `AttendanceSystem-Customer-Package.zip` containing the compiled installer and the
customer documents with SHA-256 checksums. See [windows-installer-build.md](windows-installer-build.md) for the exact
procedure.

## 7. Customer package staging

`release/customer/package` (4.7 MB) contains:

- Quick-Start-Guide.pdf (22 pages)
- User-Manual.pdf (30 pages)
- Installation-Guide.pdf (18 pages)
- Hardware-Compatibility.pdf (11 pages)
- LICENSE (commercial agreement)
- THIRD-PARTY-NOTICES.md
- release-notes.txt
- known-limitations.md
- commercial-license.md
- SHA256SUMS.txt
- PACKAGE-README.md (states the installer must be added after a Windows build)

The installer executable is intentionally absent. Do not ship the staging folder as a complete installer package.

## 8. Windows acceptance

**BLOCKED** — no Windows environment. The checklist in
[windows-installer-build.md](windows-installer-build.md#6-windows-acceptance-checklist) covers clean offline install,
activation, signup, login, dashboard, employee, reports, expiry/renewal, restart/reboot, LAN, repair/upgrade and
uninstall preservation. No item is marked PASS without an executed Windows run.

## 9. Hardware

- Hikvision: code-level ISAPI only; physical devices, firmware, access-schedule authoring, biometric enrolment and
  physical door commands are **unverified**.
- ZKTeco: **unsupported** (vendor SDK absent).
- No physical door command was performed.

## 10. Remaining blockers

1. Compile and sign (optional) the installer on Windows or run the GitHub Actions workflow.
2. Execute the Windows acceptance checklist, including a clean offline VM, reboot, LAN and repair/upgrade/uninstall.
3. Provide the real legacy RSA public key as `VENDOR_PUBLIC_KEY_PEM` if signed `.lic` import must remain available.
4. Physical hardware acceptance remains outstanding; do not claim Hikvision/ZKTeco compatibility.
