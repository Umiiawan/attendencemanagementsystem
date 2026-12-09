# Changelog

## Sprint G — Windows one-click installer and final release engineering (8 December 2026)

- Fresh Windows x64 self-contained publications of the API, Worker and Setup, with the compiled frontend and all
  eight migrations.
- Bundled offline PostgreSQL 16.10 x64 (trimmed official binaries) and Microsoft VC++ 2015-2022 x64 runtime, with
  verified SHA-256 payload hashes.
- Completed the offline Inno Setup installer: initdb, localhost-only PostgreSQL, generated least-privilege database
  role and database, protected generated secrets, migrations/defaults, automatic PostgreSQL/API/Worker services,
  restart actions, service dependencies, dynamic free ports, firewall option, automatic browser launch, upgrade
  preservation and uninstall data preservation.
- Added the Windows API `UseWindowsService` host so service content roots, configuration and `wwwroot` resolve when
  launched by the Service Control Manager.
- Completed the GitHub Actions Windows build workflow and exact macOS owner credential procedure; published a macOS
  self-contained Setup tool for owner credential provisioning.
- Updated the Sprint D expiry tests to the approved subscription model with separate RSA-only and owner-subscription
  expiry scenarios; fixed Sprint C/D/E harness regressions without removing assertions.
- Fresh regression: 83 unit, 47 PostgreSQL/API, 65/65 browser (C 34, D 8, E 3, F 20).
- Prepared the customer package staging with PDFs, LICENSE, notices, release notes, known limitations and checksums.
  The installer executable was **not compiled** in the macOS environment; Windows acceptance remains BLOCKED.

## Sprint F — owner-controlled activation and renewal (8 December 2026)

- Confidential, reusable owner activation credential provisioned by the owner (`owner-credential set|verify|path`):
  masked input, BCrypt cost 12 hash file with restrictive permissions, no plaintext in source, frontend, API
  responses, logs or PostgreSQL; minimum 24 characters.
- First-installation flow: owner activation at `/onboarding` → six-calendar-month subscription → one-time
  administrator signup (loopback only, advisory-lock serialized, permanently closed afterwards) → company setup →
  dashboard.
- Normal login verifies the subscription on the backend and returns the status; expired users are routed to the
  professional renewal screen instead of signup. 15-day reminders, dismissible grace notice, and backend restricted
  mode after grace.
- Professional renewal screen with branding, expiry, verified account, data-safety explanation, masked owner
  credential, loading/validation, success/failure, provider contacts, logout and permitted reports/attendance.
- Renewal is atomic and idempotent: expired renewals extend from the renewal date, early renewals from the existing
  expiry, duplicate request ids never extend twice; renewal timestamp and audit event recorded; dashboard opens
  automatically.
- Subscription persistence tables (`subscriptions`, `subscription_events`) added by migration 8; survives restart,
  reboot, upgrade, repair and backup/restore. Clock rollback protection retained; activation/renewal refused while
  rolled back.
- Legacy RSA-signed `.lic` support retained and HTTP tests prove previously issued licenses still import; the later
  of the signed license and owner subscription is effective.
- Installer source updated: ships only the owner BCrypt hash under `ProgramData`, opens `/onboarding`, removes the
  old first-administrator bootstrap action, and never places the hash in the API folder or web root.
- Verification: 0 warnings/0 errors, 83 unit tests, 47 PostgreSQL/API integration tests, 20/20 browser scenarios in
  real Chrome, screenshots `docs/screenshots/f01`–`f10`, results `docs/e2e-results-sprint-f.json`.

## Sprint E — commercial licensing and vendor control (8 December 2026)

- Proprietary commercial LICENSE and third-party notices; six-calendar-month subscription licenses.
- Signed payload extended with product name, validity start, expiry and grace; migration 7.
- Login activation experience with hardware ID, request download, signed-file import, vendor contacts and lifecycle
  notices; anonymous activation endpoints are rate-limited and import requires an administrator.
- Vendor graphical console (macOS-compatible, loopback) plus existing CLI; protected private key and issuance history;
  vendor tooling and private keys excluded from the customer installer.
- Installer source: unactivated start, first-administrator action, public-key/branding configuration, license
  preservation on repair/upgrade; executable still unverified.
- Customer manuals regenerated with licensing workflows.


## 1.0.0 — Initial release

- Added ASP.NET Core API, JWT authentication, authorization, license guard, and SignalR hubs.
- Added device, door, employee, attendance, report, licensing, scheduling, and audit APIs.
- Added Windows background workers for device sync, attendance finalization, license monitoring, and PostgreSQL backups.
- Added RSA-PSS vendor license CLI and React dashboard foundations and management screens.
- Added punch processing unit tests and PostgreSQL-backed API integration test project.
