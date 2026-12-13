# Release status

**Classification: PILOT RELEASE CANDIDATE — installer 1.1.0 source hardened; Windows execution still blocked. Not production-ready.**
Last updated: 13 December 2026 (Sprint I).

## Sprint I installer stabilization

- Installer version **1.1.0**; Initdb password-file ACL rewritten under a protected temporary directory, atomic resumable state, protected DB/JWT credential persistence, idempotent PostgreSQL port/SCRAM settings, and independent cluster/service/role/database/config/schema recovery.
- Added Windows/admin/disk/pending-reboot/port/existing-service/path/VC++ preflight, service content roots, PostgreSQL dependency/recovery policies, LocalService/NetworkService permissions, API health/Worker checks, sanitized diagnostics and actionable recovery errors.
- Added GitHub Actions runtime acceptance (fresh install, repair, interrupted-configuration recovery, uninstall data preservation) with isolated test activation secrets. **The workflow has not been executed in this macOS environment. A GitHub Windows Server runner is not a Windows 10/11 desktop.**
- No installer executable was compiled here. Windows runtime, reboot persistence, desktop acceptance and physical hardware remain BLOCKED.

## Verified in Sprint G (Windows release engineering)

- Sprint D's RSA-only expiry scenario was updated to the approved subscription model and split into two explicit
  scenarios: RSA-only expiry and owner-subscription expiry. Both assert expiry status, `hasSubscription`, rejected
  management writes (402), permitted historical reports and unchanged door state.
- Fresh regression: Release build 0 warnings/0 errors, 83 unit tests, 47 PostgreSQL/API integration tests on a fresh
  database, browser Sprint C 34/34, Sprint D 8/8, Sprint E 3/3, Sprint F 20/20 (65/65).
- Fresh Windows x64 self-contained publications: API 112 MB, Worker 108 MB, Setup 107 MB; frontend 608 KB; all
  eight migrations compiled into the Infrastructure assembly.
- Offline PostgreSQL 16.10 x64 payload (trimmed official binaries, 41 MB,
  SHA-256 `fd1a539d...e28643`) and Microsoft VC++ 2015-2022 x64 runtime (24 MB,
  SHA-256 `cc0ff0eb...6b713b`) bundled.
- Completed Inno Setup installer source and helper scripts: offline install, bundled PostgreSQL/VC++,
  generated least-privilege DB/JWT/device/superuser secrets, initdb, localhost-only PostgreSQL, all migrations,
  automatic PostgreSQL/API/Worker services with restart actions and dependencies, dynamic free ports, firewall
  option, automatic browser launch, upgrade preservation and uninstall data preservation.
- Completed GitHub Actions Windows build workflow and the exact macOS owner credential procedure. The macOS
  self-contained Setup tool was published (112 MB) and its non-interactive `owner-credential path` was executed.
- Customer package staging prepared with four PDFs, LICENSE, third-party notices, release notes, known limitations
  and SHA-256 checksums. **The installer executable is intentionally absent because it was not compiled.**

## Not verified — do not claim (Sprint G)

- **Installer executable:** not compiled. No Windows host or Inno Setup in this environment. Do not ship a
  placeholder.
- **Windows acceptance:** clean offline installation, owner activation, admin signup, login, dashboard, employee,
  reports, expiry/renewal, restart/reboot, LAN access, repair/upgrade and uninstall preservation are **BLOCKED**.
- **Physical hardware:** Hikvision physical devices and door commands are unverified; ZKTeco TCP pull is code-complete but physically unverified. No
  physical door command was performed.
- The interactive `owner-credential set` prompt was not executed in the sandbox (PTY creation blocked); its BCrypt
  write/verify logic is covered by tests, and `owner-credential path` was executed from the macOS publication.
- Absolute tamper prevention on an offline customer-controlled machine is not claimed.

## Verified in Sprint F (owner-controlled activation and renewal)

- Confidential reusable owner activation credential: interactive provisioning, minimum 24 characters, salted BCrypt
  cost 12 hash file (mode 600 on Unix), never in source, frontend, API responses, logs, audit details or PostgreSQL.
- Failed-attempt auditing and per-client rate limiting (5 failures / 15 minutes), masked inputs, redacted request
  type and no request-body logging.
- First-install flow on `/onboarding`: owner activation → six-month subscription → loopback-only one-time
  administrator signup (advisory-lock serialized, permanently closed afterwards) → company setup → dashboard.
- Backend login verifies subscription status and returns it with the session; expired users go to the professional
  renewal screen, never to signup.
- Professional renewal screen with branding, expiry, verified account, data-safety explanation, masked credential,
  loading/validation, success/failure, provider contacts, logout and permitted reports/attendance access.
- Renewal is atomic and idempotent: expired renewals extend from the renewal date, early renewals from the existing
  expiry, duplicate request ids never double-extend; renewal timestamp and audit event recorded; automatic
  dashboard redirect without re-login.
- 15-day reminder, dismissible seven-day grace and restricted mode after grace with backend enforcement; historical
  attendance/report/backup/renewal/passive ingestion remain available and no door state changes automatically.
- Migration 8 adds `subscriptions` and `subscription_events`; persistence verified across restart and a migration
  re-run; clock rollback protection retained and activation/renewal refused while rolled back.
- Legacy RSA-signed `.lic` files still import and valid previously issued licenses remain effective; the later of the
  signed license and owner subscription is used.
- Installer source updated to ship only the BCrypt hash under `ProgramData`, open `/onboarding`, and remove the old
  first-administrator bootstrap action. **The installer executable is still not compiled or verified.**
- Verification: Release build 0 warnings/0 errors, 83 unit tests, 47 PostgreSQL/API integration tests, 20/20 browser
  checks in real Chrome; screenshots `docs/screenshots/f01`–`f10`, results `docs/e2e-results-sprint-f.json`.

## Verified in Sprint E (commercial licensing)

- Proprietary commercial LICENSE and third-party notices; six-calendar-month signed subscription with product name,
  validity start, expiry, grace and RSA-PSS signature. Migration 7 applied.
- Login activation experience: HWID/copy, license request download, signed-file import with administrator
  credentials, vendor contacts, expiry/remaining days, 15-day warning, seven-day grace and expired renewal notice.
  Activation works offline and without an existing license; import is rate-limited and server-authorized.
- Vendor GUI/CLI issues and renews six-month licenses, imports requests, searches/exports issuance history and keeps
  the private key mode 600 on the vendor machine. The tool and key are excluded from the customer installer.
- Installer source: unactivated start, first-administrator action, public-key/branding config generation, no test
  accounts/licenses, license preserved on repair/upgrade. **Installer executable still not compiled or verified.**

## Verified in Sprint D

- Backend Release build: 0 warnings, 0 errors. Frontend TypeScript: 0 errors. Frontend production build: success.
- 83 unit tests and 33 PostgreSQL/API integration tests pass on isolated databases.
- Browser suites: Sprint C 34/34, Sprint D 7/7 (41 scenarios) with real Chrome; four responsive viewports; offline
  localhost-only login and dashboard; no external requests.
- First-run setup wizard: all nine steps, validation, Back/Next, duplicate prevention, progress persistence,
  refresh resume, API-restart resume, completion state and dashboard navigation.
- Device editing UI: current values load, all configuration fields update through `PUT /devices/{id}`, values persist
  in PostgreSQL, credentials stay encrypted and unchanged when blank, role restrictions enforced.
- Dashboard KPIs and seven-day trend use server-side aggregation and are accurate beyond 100 rows (150-row test).
- Restored credential recovery: real dump/restore, protected key restoration, production resolver equality,
  wrong-key and missing-key failures, restrictive permissions, plaintext absence.
- Expired-licence behaviour: reports, dashboard and renewal remain available; management writes and remote door
  commands are rejected (402); no door state changes.
- macOS launcher executed end to end: `scripts/run-macos.command`, verified at `http://127.0.0.1:5001` because port
  5000 was occupied; health, SPA, API, Worker, restart, graceful shutdown and port fallback all pass.
- Four customer PDFs generated (Chrome print-to-PDF): Quick Start 19 pp, User Manual 28 pp, Installation 18 pp,
  Hardware Compatibility 11 pp.

## Not verified — do not claim

- Windows installer executable: **not compiled or verified**. Windows runtime, clean installation, reboot, repair,
  upgrade preservation and the new owner-onboarding installer flow remain source-level only.
- Physical Hikvision devices: code-level ISAPI implementation only.
- ZKTeco: read-only TCP/IP attendance pull implemented and simulated-transport tested; physical hardware and employee sync unverified.
- Access-schedule template authoring and biometric enrolment over ISAPI: not implemented.
- Leave records: not implemented.
- Absolute tamper prevention on a customer-controlled machine: **not claimed**. A local administrator can modify the
  database, clock or hash file or delete local state; see the documented limitations.

## Open defects / debt

- Windows publications are stale; republish and re-verify on Windows.
- The verified Mac launch used the temporary `/tmp/dotnet-sdk` fallback (warning shown); install a permanent SDK.
- Customer PDF screenshots include the synthetic test administrator label used during verification.
- Single-host deployment only; no clustering.
- Hikvision access-schedule capability flag is informational and must not be advertised.

## Release decision

Pilot/software scope only. The application, database migrations, browser workflows, owner activation/renewal,
backup/restore, credential recovery, launcher and documentation are exercised. The customer Windows installer,
Windows runtime and physical hardware remain unverified. **No production-readiness claim is made.**

## Sprint F evidence

83 unit tests, 47 PostgreSQL/API integration tests (including the new Sprint F owner-subscription suite),
20/20 Sprint F browser checks in real Chrome, and screenshots `docs/screenshots/f01`–`f10`. See
`docs/e2e-results-sprint-f.json` and `docs/commercial-license.md`.

## Sprint E evidence

83 unit tests, 37 PostgreSQL/API integration tests, 44/44 browser scenarios (Sprint C 34, Sprint D 7, Sprint E 3),
four PDFs, and the vendor GUI were executed. See `docs/sprint-e-completion.md` and `docs/e2e-results.json`.
