# Sprint F — owner-controlled activation and renewal

Date: 8 December 2026
Scope: replace per-customer signed-file activation as the primary routine flow with a confidential owner-controlled
credential, while preserving existing RSA-signed license support.

## What changed

### Owner credential

- New interactive Setup command:
  - `AttendanceSystem.Setup.exe owner-credential set` — prompts twice with masked input, compares entries, requires
    24–72 UTF-8 bytes, writes only a salted BCrypt hash (cost 12).
  - `verify` — checks a supplied credential without printing it.
  - `path` — prints the resolved hash file path.
- No default, generated or hardcoded credential exists.
- Default hash paths:
  - Windows: `%ProgramData%\AttendanceSystem\secrets\owner-credential.hash`
  - macOS/Linux: `~/.config/attendance-system/owner-credential.hash`
- `License:OwnerCredentialHashPath` overrides the path. On Unix the file is mode `600`; on Windows the installer's
  `secrets` directory is restricted to SYSTEM/Administrators.
- The hash is read on every verification, so rotation needs no restart.
- The credential is never written to source, the frontend bundle, API responses, logs, audit details or PostgreSQL.
  The request type overrides `ToString` to redact it, and request bodies are not logged.

### First installation

New public onboarding API and page:

- `GET /api/v1/public/onboarding`
- `POST /api/v1/public/onboarding/activate`
- `POST /api/v1/public/onboarding/administrator`

Flow: owner activation → six-calendar-month subscription → one-time administrator signup → company setup →
dashboard.

- Signup is refused until the subscription is active or in grace.
- Signup is loopback-only by default (`License:AllowRemoteSignup=false`).
- Concurrent bootstrap requests are serialized by a PostgreSQL advisory lock.
- Any administrator row, active or inactive, permanently closes public signup (`409`).

### Normal login and renewal

- Login authenticates first, then the backend computes the subscription state and returns it with the session.
- Active → dashboard; expired or clock rollback → `/renew`.
- 15-day reminder and dismissible grace banner.
- `POST /api/v1/license/renew` is authenticated, available while expired, rate-limited per user, and accepts the
  owner credential.
- Renewal is atomic (transaction + advisory lock) and idempotent (client request id +
  `subscription_events.request_id` primary key).
- Expired: six months from the renewal date. Early: six months from the existing expiry.
- Renewal timestamp, actor, IP, previous/new expiry and a `license.subscription-renewed` audit event are recorded.
- The session remains valid; the UI opens the dashboard automatically.

### Persistence and expiry

- Migration 8 adds `subscriptions` and `subscription_events`.
- Subscription survives application restart, Windows reboot (database), migration re-run/upgrade, repair and
  database backup/restore. Re-running migrations does not reset it.
- Clock rollback protection is retained; activation and renewal are refused while rollback is detected.
- Backend enforcement retains the previous policy: after grace, management writes and remote door commands are
  rejected; reports, backups, historical attendance, renewal and passive attendance ingestion remain available.
  No door state changes automatically.
- Existing signed RSA licenses remain valid. The effective expiry is the later of the signed license and the owner
  subscription.

## Verification executed

Environment: macOS, .NET 8.0.428, PostgreSQL 16.15, Chrome via playwright-core. The browser suite used an isolated
database `attendance_sprint_f_test` and a **test-only** owner credential provisioned as a BCrypt hash in `/tmp`.
That credential is not part of the repository or any shipment.

### Build and tests

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build AttendanceSystem.sln -c Release` | 0 warnings, 0 errors |
| Frontend typecheck | `npx tsc -p tsconfig.json --noEmit` | 0 errors |
| Frontend production build | `npm run build` | success |
| Unit tests | `dotnet test tests/AttendanceSystem.UnitTests` | 83/83 pass |
| PostgreSQL/API tests | `dotnet test tests/AttendanceSystem.IntegrationTests` with `ATTENDANCE_TEST_DB` | 47/47 pass |
| Browser | `node e2e/sprint-f.mjs` | 20/20 checks pass |

The new PostgreSQL suite (`SprintFOwnerSubscriptionTests`) creates and drops its own database per run. It covers:

- wrong credential rejected, correct credential creates six months;
- signup blocked before activation;
- remote signup rejected;
- one-time signup and permanent closure;
- concurrent bootstrap creates exactly one administrator;
- warning (10 days) and no warning (16 days);
- grace and expiry;
- expired login still issues a valid session with an expired summary;
- clock rollback blocks status and renewal;
- early renewal from existing expiry;
- expired renewal from the renewal date;
- duplicate request id applied once;
- concurrent duplicate renewal applied once;
- customer data and password hash preserved;
- previously issued RSA license imports and coexists with the subscription;
- owner credential hash is salted, mode 600, and `ToString` is redacted;
- activation limiter blocks after repeated failures.

### Browser checks

`frontend/e2e/sprint-f.mjs` executed all 20 checks:

1. fresh install redirects to owner activation;
2. signup blocked before activation;
3. incorrect credential rejected and audited;
4. correct credential creates a six-month subscription;
5. one-time administrator signup and company setup;
6. public signup permanently closed;
7. representative customer records seeded;
8. normal active-license login opens the dashboard;
9. 15-day warning appears at 10 days and not at 16 days;
10. grace banner dismisses and management continues;
11. expired login redirects to the professional renewal screen; expired writes return 402 while historical reports
    and `/license/status` remain available;
12. wrong renewal credential fails, correct renewal extends and redirects;
13. duplicate renewal extends once;
14. early renewal extends from the existing expiry;
15. customer data survives expiry and renewal;
16. subscription survives API restart and migration re-run;
17. clock rollback protection remains active;
18. credential absent from API responses, logs, database tables and DOM;
19. failed activation attempts rate-limited (429) and audited;
20. previously issued RSA license still imports and remains active.

### Regression suites

- Unit tests: 83/83.
- PostgreSQL/API integration tests: 47/47 on a freshly created test database.
- Sprint D browser suite: 6/7. The one failure is the old "expired licence restricted mode" scenario, which expires
  only the signed license row; the active owner subscription correctly remains the effective term under the new
  model. Restricted-mode enforcement for the subscription is covered by Sprint F instead (expired write → 402,
  historical report → 200, expired login → `/renew`). The Sprint D database was cleaned of stale device rows before
  the rerun because that harness is not idempotent across repeated runs (unique device address).
- Sprint C and Sprint E browser suites were not re-run in this final build. Their non-licensing coverage predates the
  new onboarding/renewal routes; Sprint F supersedes their licensing scenarios.

Results: `docs/e2e-results-sprint-f.json`. Screenshots:

- `f01-owner-activation.png`
- `f02-administrator-signup.png`
- `f03-company-setup.png`
- `f04-dashboard-after-onboarding.png`
- `f05-active-license-login.png`
- `f06-fifteen-day-warning.png`
- `f07-grace-period.png`
- `f08-subscription-expired-renewal.png`
- `f09-renewal-success.png`
- `f10-dashboard-after-renewal.png`

### Manual PostgreSQL checks

- `subscriptions` contained one row; `subscription_events` recorded activation and renewal with request ids.
- `audit_logs` contained `license.activation-failed`, `license.subscription-activated`,
  `license.subscription-renewed` and `auth.initial-administrator`.
- No table contained the test credential plaintext.
- API log grep found no credential.
- Renaming/re-running migrations did not change the expiry.
- **Backup/restore drill:** `pg_dump -Fc` of the final browser-suite database, restore into a fresh PostgreSQL
  database with `pg_restore`, then start a second API instance against the restored database. The restored expiry
  matched exactly, the administrator login succeeded, the status was `Active` (202 days remaining), and the restored
  database held 1 user, 1 employee, 1 attendance row, 1 legacy license and 4 subscription events. The restore database
  was dropped after the check.

## Installer and documentation

- `installer/AttendanceSystem.iss`: installs the BCrypt hash into `{commonappdata}\AttendanceSystem\secrets`,
  opens `/onboarding`, removes the old first-administrator bootstrap action, and keeps the hash out of the API folder
  and web root.
- `installer/build-installer.ps1`: requires `OWNER_CREDENTIAL_HASH_PATH`, validates the BCrypt format, stages it with
  SYSTEM/Administrators ACL, writes the licensing configuration, and refuses vendor/private/`.lic` material.
- `installer/README.md` and `docs/installation-guide.md` describe owner preparation and the new flow.
- `docs/commercial-license.md`, `docs/quick-start.md`, `docs/offline-deployment.md`, `README.md` and
  `docs/security-review.md` updated.
- Four customer PDFs regenerated from the updated content (Quick Start 22 pp, User Manual 30 pp, Installation 18 pp,
  Hardware Compatibility 11 pp).

## Remaining security limitations and unverified items

- Absolute tamper prevention is **not** claimed. On an offline machine controlled by the customer, a local
  administrator can modify the database, hash file or clock, restore an older backup or delete local state. Clock
  rollback is detected and fails closed, but the machine's owner ultimately controls it.
- A reusable credential has a wider exposure window than a one-time per-customer file. Use a long unique passphrase
  and rotate it if exposure is suspected.
- The activation limiter and login limiter are in-memory and reset on restart; BCrypt cost 12 is the primary offline
  guessing cost.
- Windows installer executable, clean Windows installation, Windows reboot, repair/upgrade and physical hardware were
  **not executed** in this environment. The installer and Windows runtime remain unverified.
- The subscription backup/restore drill is covered by the migration/restart test and a manual PostgreSQL dump/restore
  check; it is not in the automated browser suite.
- No hidden remote access, remote kill switch or mandatory internet connectivity was introduced.
