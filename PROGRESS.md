# Progress

Status per workstream. `[x]` implemented and verified, `[~]` implemented but only partially verified,
`[ ]` outstanding. Verification means: built and covered by an executed test (unit or isolated PostgreSQL).

## Sprint G — Windows one-click installer and final release engineering (8 December 2026)

- [x] Updated the Sprint D expiry suite to the approved model. It now has two explicit scenarios: RSA-only expiry
      (no subscription) and owner-subscription expiry, both asserting status, `hasSubscription`, 402 management
      writes, permitted historical reports and unchanged door state.
- [x] Fixed genuine harness regressions without weakening assertions: device-state cleanup before Sprint D, wizard
      state reset and auxiliary quarantine/alarm seeding in Sprint C, the renamed vendor-renewal action, and the
      Sprint E legacy-RSA panel expansion/new onboarding flow.
- [x] Fresh regression: unit 83/83, PostgreSQL/API 47/47 on a fresh database, browser Sprint C 34/34, Sprint D 8/8,
      Sprint E 3/3, Sprint F 20/20 (65/65 total).
- [x] Fresh Windows x64 self-contained publications: API 112 MB, Worker 108 MB, Setup 107 MB, frontend 608 KB.
- [x] Offline PostgreSQL 16.10 x64 payload (trimmed official binaries, 41 MB) and Microsoft VC++ 2015-2022 x64
      runtime (24 MB) bundled with verified SHA-256 hashes.
- [x] Completed Inno Setup installer source: offline extraction, initdb, localhost-only PostgreSQL, generated
      least-privilege DB/JWT/device/superuser secrets, all migrations, automatic PostgreSQL/API/Worker services,
      restart actions, service dependencies, dynamic free ports, firewall option, automatic browser launch,
      upgrade preservation and default uninstall data preservation.
- [x] Completed GitHub Actions workflow and exact owner procedure for macOS credential provisioning and Windows
      installer compilation.
- [ ] Installer executable compilation and execution: **BLOCKED** in this macOS environment (no Windows/Inno Setup).
- [ ] Windows acceptance: clean offline install, reboot, LAN, repair/upgrade, uninstall preservation: **BLOCKED**
      until a Windows build and acceptance run is executed.
- [ ] Physical Hikvision/ZKTeco: **BLOCKED / unsupported**; no physical door command was performed.
- [x] Customer package staging with PDFs, LICENSE, third-party notices, release notes, known limitations and
      SHA-256 checksums. The installer executable is intentionally absent because it was not compiled.

## Sprint F — owner-controlled activation and renewal (8 December 2026)

- [x] Owner activation credential: interactive `owner-credential set|verify|path`, minimum 24 characters, salted
      BCrypt cost 12 hash file, mode 600 on Unix; no default or generated credential.
- [x] No plaintext credential in source, frontend, API responses, logs, audit details or PostgreSQL; request type
      redacts `ToString`; masked password input; request bodies are not logged.
- [x] Failed-attempt auditing (`license.activation-failed`) and per-client rate limiting (5 failures / 15 minutes).
- [x] First-install flow: `/onboarding` activation → six-month subscription → loopback-only one-time administrator
      signup (advisory lock, permanently closed afterwards) → company setup → dashboard.
- [x] Backend login returns the subscription summary; expired users go to `/renew`, not signup.
- [x] Professional renewal screen: branding, expiry, verified account, data-safety explanation, masked credential,
      loading/validation, success/failure, provider contacts, logout and permitted report/attendance access.
- [x] Atomic idempotent renewal: expired from renewal date, early from existing expiry; duplicate request id applies
      once; renewal timestamp + audit event; automatic dashboard redirect with the session kept.
- [x] 15-day reminder, dismissible seven-day grace, restricted mode after grace; backend enforcement retains
      historical attendance/report/backup/renewal/passive ingestion and never changes door state.
- [x] Migration 8 adds `subscriptions` and `subscription_events`; subscription survives restart, migration re-run,
      upgrade, repair and database backup/restore. Clock rollback protection retained and activation/renewal refused
      while rolled back.
- [x] Preserved RSA-signed license import and previously issued valid licenses; later expiry wins.
- [x] Verification: Release build 0 warnings/0 errors, `tsc` 0 errors, production frontend build, 83 unit tests,
      47 PostgreSQL/API integration tests, 20/20 browser checks in real Chrome; screenshots `f01`–`f10`,
      `docs/e2e-results-sprint-f.json`.
- [ ] Windows installer executable/clean install/reboot/repair/upgrade (source updated; requires Windows + Inno Setup).
- [ ] Physical hardware (unchanged).
- [x] "Backup and restore" of the subscription was verified with a real PostgreSQL `pg_dump`/`pg_restore` into a
      fresh database and a second API instance; expiry, login and customer rows matched and status was Active.
- [ ] Repair-installation and Windows reboot remain unverified outside the source-level installer review.

## Phase 1 — core backend and attendance engine

- [x] .NET 8 SDK available, `AttendanceSystem.sln` + `global.json` created, full solution builds.
- [x] Central installation time zone service (`Asia/Karachi` default, IANA and Windows identifiers).
- [x] Shift boundaries converted local → UTC; attendance dates derived in the installation zone.
- [x] No `SpecifyKind(..., Utc)` on wall-clock values anywhere in attendance code.
- [x] Two-punch, four-punch, infinite punch policies; direction-aware pairing; positional fallback.
- [x] Duplicate filter, `MaxPunchesPerDay` that preserves the last-out punch, missing-in / missing-out repair.
- [x] Grace period, lateness, early departure, overtime, break deduction, half-day rule.
- [x] Overnight shifts, DST gaps/overlaps, holiday calendar integration, scheduled working days.
- [x] Absence only on scheduled working days; employees without a shift are never marked absent.
- [x] Employee → department → global punch policy selection.
- [x] Deterministic, idempotent recompute; outbox event only when the computed result changes.
- [x] Safe ingestion: deterministic event key, DB uniqueness, per-device advisory lock, quarantine + replay.
- [x] Per-device persisted sync cursor (`devices.sync_cursor`).
- [x] Daily finalizer: settings-driven cron, time-zone aware, never finalizes a day before its latest shift end,
      catch-up after downtime, persisted `LastFinalizedAttendanceDate`.
- [x] Departments, shifts, users, system settings APIs (backend only).
- [x] Employee department/shift/punch-policy assignment through the API; default shift applied only at creation.
- [x] EF migration `Phase1CoreBackend` applied to an isolated PostgreSQL 16 database.
- [x] Idempotent `configure-defaults` setup command (policy, shift, department, time zone) — no users seeded.
- [x] Unit tests: 36 passing. Isolated PostgreSQL tests: 4 passing (concurrent ingestion, last admin, master data).
- [x] Frontend attendance status filter aligned with the API vocabulary.

## Phase 2 — hardware integration and access control

- [x] Device configuration fields, validation, enable/disable, history-safe delete.
- [x] Credential encryption at rest (AES-GCM), write-only API, ciphertext verified in PostgreSQL.
- [x] Capability-aware driver contract and structured error codes; ZKTeco explicit platform/SDK failure.
- [x] Hikvision ISAPI: info, paginated events, vendor ids, device time zone, employee/card sync, door status/control.
- [x] Shared sync service with cursor, per-device interval, exponential backoff, failure isolation.
- [x] Employee/device sync with per-pair status; no device-user deletion; no biometric storage.
- [x] Access decision service (overrides, level, weekly schedule, holiday, 24/7).
- [x] Door-event ingestion with dedupe + alarms; alarm acknowledge/resolve with audit.
- [x] Safe door operations (confirm, reason, role, capability, licence, anti-repeat, audit).
- [x] Worker-level licence enforcement via one shared policy.
- [x] Unit tests 65 passing; PostgreSQL tests 8 passing; solution build 0 warnings/0 errors.
- [ ] Physical Hikvision/ZKTeco verification (Phase 4); ZKTeco SDK unavailable on macOS.
- [ ] Hikvision access-schedule template authoring; fingerprint/face enrolment over ISAPI.
- [ ] Frontend confirmation dialogs and diagnostics screens (Phase 3).

## Phase 3 — enterprise frontend

- [x] Design system, shell, grouped navigation, guards, session/expiry handling, login polish.
- [x] Dashboard, live monitoring, diagnostics, alarms, employees + drawer, departments, shifts, punch policies, holiday calendars, doors confirmation flow, overrides, users, settings.
- [x] Realtime subscriptions with reconnect and query invalidation.
- [x] TypeScript 0 errors; production build success; backend 0 warnings; 65 unit + 8 PostgreSQL tests pass.
- [ ] Device tabbed configuration/diagnostics panel; attendance monthly + quarantine UI; license renewal file download; browser/e2e tests.

## Phase 4 — closure, security, installer

- [x] Diagnostics endpoint + worker heartbeat + backup metadata + disk/migration/outbox/licence state.
- [x] Manual verified backup endpoint; restore CLI with safety backup and explicit confirmation.
- [x] Token-version session invalidation, login throttling, security headers/CSP/HSTS, optional HTTPS redirect, confirmed legacy device-door commands.
- [x] Access-level time zone, renewal-request download, alarm severity, report notice fix.
- [x] Inno Setup installer source + Windows build script, macOS launcher, release packaging, vendor license guide.
- [x] Migration 6 verified on a fresh PostgreSQL 16 database (29 tables).
- [x] Build 0 warnings/errors, 65 unit + 8 PostgreSQL tests pass, frontend typecheck/build pass.
- [ ] Windows installer executable not built (requires Windows + Inno Setup); Windows runtime unverified.
- [ ] Browser/E2E tests unavailable; physical hardware not available.
- [ ] Monthly attendance UI, quarantine UI and device tabbed configuration panel remain unimplemented.

## Phase 5 — closure, hardware, release gates

- [x] Device management UI with 7 tabs, credentials, diagnostics, sync and employee sync.
- [x] Monthly attendance endpoint + UI, per-employee calendar, monthly export.
- [x] Quarantine list + authorised reprocessing UI.
- [x] First-run wizard with server-persisted progress.
- [x] Device-network restriction policy + tests; session invalidation tests; licence-policy tests.
- [x] Same-origin SPA hosting with API/health/ws exclusion; verified by HTTP status checks.
- [x] Backup→restore drill executed on isolated databases (verified dump, counts, FK, summary, ciphertext, API health).
- [x] Windows installer CI workflow added.
- [ ] ZKTeco real integration (SDK blocked), physical Hikvision, browser E2E, PDFs, installer executable, Windows runtime.

## Phase 6 — final release engineering

- [x] First real browser execution (Playwright Core + Chrome): login, dashboard, 11 routes with refresh, department and shift creation; screenshots captured.
- [x] Fixed `/door-events` 500 (nullable-Guid join), dev static assets 404, `TimeOnly` shift binding.
- [x] Windows x64 self-contained publish of API, Worker and Setup with compiled frontend in `wwwroot`.
- [ ] Installer executable, clean Windows install, full browser coverage, PDFs, macOS launcher run, ZKTeco/hardware.

## Sprint A — backend repair (completed)

- [x] Root cause 1: self-referential `IDeviceDriverFactory` DI registration removed (employee/device hangs).
- [x] Root cause 2: employee/daily/monthly queries rewritten to scalar projections + batched lookups.
- [x] Root cause 3: credential-key directory permissions no longer chmod a pre-existing shared directory.
- [x] Acceptance: employees/devices/daily/monthly all 2xx in 9–159 ms; persistence verified; zero 500s.
- [x] Fresh build 0/0, 83 unit tests, 8 PostgreSQL integration tests.
- [x] Browser: login and employee creation pass.
- [ ] Targeted browser scenarios for edit/deactivate/device create/daily; new PostgreSQL tests for these endpoints.
- [ ] Windows publications stale — republish required.

## Sprint B — functional closure

- [x] Access-level employee picker + assignment (backend apply verified by PostgreSQL test).
- [x] Quarantine identity mapping endpoint + UI, idempotent and audited, duplicate-safe.
- [x] Expired-licence import guard; licence replacement regression test (invalid signature, wrong HWID, expired, renewal, restart).
- [x] PostgreSQL regression suite: 6 tests (employees, devices, attendance totals/filters, quarantine, access-level, concurrency).
- [x] Fresh: build 0/0, 83 unit tests, 7 new PostgreSQL tests green.
- [x] Restored-credential decryption drill (completed in Sprint D).
- [ ] Browser tests for picker/quarantine; Windows republish.

## Sprint C — browser verification

- [x] Harness fixed (row-scoped locators, isolated scenarios, bounded timeouts, unique data).
- [x] Product fixes: dashboard pageSize 400 storm; unreachable quarantine mapping modal.
- [x] 32/34 browser scenarios pass; 4 responsive viewports; offline localhost-only login+dashboard; 16 screenshots.
- [ ] Wizard step advance defect; employee deactivate harness assertion; credential recovery drill; restricted mode/role tests.

## Sprint D — final application fixes, launcher, documentation

- [x] Setup wizard root cause fixed (`SetupController` record validation metadata returned 500 on
      `POST /setup/progress`); completion flag and refresh/API-restart resume added; duplicate submission guarded.
      Browser PASS through all nine steps, Back/Next, validation, refresh, API restart and dashboard hand-off.
- [x] Device editing UI: Edit action in list and drawer, reuses create form and `PUT /devices/{id}`; all
      configuration fields editable; credentials blank = preserved; role-aware controls. Browser + PostgreSQL PASS.
- [x] Server-side dashboard aggregation (`GET /attendance/dashboard`) replaces the 100-row page as the KPI/trend
      source; zero-filled window; 150-summary regression test PASS.
- [x] Restored credential recovery drill automated (real `pg_dump`/`pg_restore`, key backup, production resolver,
      wrong/missing-key failure, 600/700 permissions, plaintext-absence checks).
- [x] Browser gaps: employee deactivation assertion fixed and state confirmed in PostgreSQL; non-admin role
      restrictions; SignalR authenticated connect and automatic reconnect; expired-licence restrictions including
      reports/renewal allowed, management and door writes rejected, no door-state change.
- [x] macOS launcher rewritten: SDK detection, protected config, PostgreSQL readiness, migrations, API + Worker,
      SPA, health, browser open, auto-restart, graceful shutdown, port-conflict fallback. Executed end to end.
- [x] Four customer PDFs generated with Chrome print-to-PDF: Quick Start (17 pp), User Manual (27 pp),
      Installation (18 pp), Hardware Compatibility (11 pp).
- [x] Fresh regression: Release build 0/0, `tsc` 0 errors, production frontend build, 83 unit, 33 integration,
      34/34 Sprint C browser, 7/7 Sprint D browser, 4 responsive viewports, offline localhost-only.
- [ ] Windows publications stale and installer executable not compiled/verified (deferred to Sprint F).
- [ ] Physical Hikvision/ZKTeco verification; ZKTeco read-only TCP pull implemented with simulated tests; access-schedule authoring and biometric enrolment absent.

## Sprint E — commercial licensing and vendor control

- [x] Proprietary commercial [LICENSE](LICENSE), third-party notices, commercial-license guide; no MIT for app code.
- [x] Six-month signed licenses extended with product name, validity start and expiry; migration 7 applied;
      import rejects >6 months, wrong machine, invalid signature, duplicate, future start and expired files.
- [x] Login activation panel: HWID/copy, request download, signed-file import with admin credentials, success/failure,
      vendor contacts, expiry/remaining days, 15-day warning, grace and expired renewal notices.
- [x] Anonymous activation status/request/import endpoints, IP rate limiting, administrator authorization,
      middleware whitelist; activation works without an active license.
- [x] Vendor GUI on macOS (loopback browser console): issue/renew six-month licenses, import requests, history
      search/export, copy details, protected private key (mode 600); CLI retained.
- [x] Installer source: unactivated start, admin bootstrap action, public-key/branding config generation,
      vendor/private-key/.lic packaging guard, license preservation on repair/upgrade.
- [x] Verification: 83 unit, 37 integration, 44/44 browser scenarios; all 14 mandatory licensing checks executed
      (installer check is source-level; executable still unverified).
- [ ] Windows installer executable/clean install/repair/upgrade (requires Windows + Inno Setup).
- [ ] Physical hardware, access-schedule authoring, biometric enrolment (unchanged).

## Known gaps (not regressions)

- [ ] Frontend screens for departments, shifts, users, settings, holiday calendars, punch policies (Phase 3).
- [ ] Door-event ingestion and alarm generation; no producer writes `door_events` yet (Phase 2).
- [ ] Hardware: ZKTeco read-only TCP pull is implemented with simulated tests; physical Hikvision/ZKTeco devices
      remain unverified. ZKTeco employee/card/door writes are not implemented.
- [ ] License is enforced by API middleware only; workers keep writing after expiry (Phase 2 decision needed).
- [ ] Leave records and approved-leave status do not exist; `leave` is intentionally not produced.
- [ ] Access-level/override evaluation and access-rule push to devices (Phase 2/3).
- [ ] Testcontainers suite (`DevicesApiTests`) not executed in this environment (no Docker); it predates Phase 1.

## Phase 7 — bug-fix sprint (partial, stopped by budget)

### Headline blocker: authenticated employee/device endpoints hang (not a frontend bug)
- Browser capture proves the client sends `POST /api/v1/employees`; the request never completes.
- Direct curl with a valid admin JWT: `GET /employees`, `GET /employees/{id}`, `POST /employees` and `GET /devices`
  hang (>20 s, no EF command logged); `/departments`, `/punch-policies`, `/users`, `/license/status` return in ms.
- `/employees` without auth returns 401 immediately, so authentication is fine.
- `IDeviceCredentialProtector` and `DeviceCredentialResolver` resolve in <40 ms via temporary probes (since removed),
  so DI construction of the credential stack is not the cause.
- Remaining suspects: the first EF query inside `EmployeeService.ListAsync` / `DeviceService.ListAsync` and the
  attendance projection translation; Npgsql `InvalidOperationException` on nullable-Guid group joins is confirmed
  for `/attendance/daily`.
- Fix applied but unverified: `AttendanceService.DailyQuery` rewritten to a navigation-based projection;
  `AppAttendanceSummary.Employee` navigation added. `/attendance/daily` still returned 500 in the last run.

### Next session (do not repeat): 
1. Run the API with `Logging:LogLevel:Microsoft.EntityFrameworkCore=Debug` and call `GET /employees?pageSize=1` to see
   whether a command is issued; if not, dump the stack with `dotnet-stack` or add breadcrumb logging in
   `EmployeeService.ListAsync`.
2. Check whether `Npgsql` nullable-Guid joins affect `ListAsync`'s `Project()` (it joins three navigations):
   replace the projection with plain entity columns + lookup dictionaries, as already done for `EventQueryService`.
3. Then re-run `frontend/e2e/phase6.mjs` (split per scenario) to complete browser coverage.
