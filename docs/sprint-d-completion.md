# Sprint D — final application fixes, macOS launcher and customer documentation

Completed: 7 December 2026. Environment: macOS, PostgreSQL 16 (Homebrew), .NET 8 SDK, Chrome + Playwright Core.
All dynamic verification used isolated databases (`attendance_sprint_d_test`, `attendance_sprint_d_it`,
`attendance_e2e` for the pre-existing fixture suite). No production licensing rule was changed.

## 1. Setup wizard

**Root cause:** `SetupController.ProgressRequest` applied `[Required]`/`[StringLength]` to record *properties*
(`[property: ...]`). ASP.NET Core rejected the model at binding time with
`InvalidOperationException: validation metadata defined on property 'Step' will be ignored`, returned 500, and no
action ran — so `POST /setup/progress` never persisted. The browser had already saved settings and therefore
appeared stuck.

**Fix:** validation attributes now target the constructor parameter. Two product defects were fixed alongside it:
completion posted `step=completed` with `completed=false` (so `completedAt` was never written), and refresh always
started at step 1 because `currentStep` was never used to resume. The wizard now validates required fields, prevents
duplicate submission with a busy guard, persists every step, resumes after refresh/API restart, writes the completion
timestamp, and navigates to the dashboard. Unknown step names are rejected with 400.

**Verification (real browser + isolated PostgreSQL):** all nine steps (company, time zone, licence, department,
shift, policy, employee, device, finish) executed; Back/Next navigation; empty-field validation; double-click
created exactly one department; browser refresh resumed at step 3; API restart resumed at step 6; completion state
and created employee/device rows asserted in PostgreSQL; dashboard reached. PASS.

## 2. Device editing UI

The create-device form already sent `PUT /devices/{id}` when an `editing` object existed, but nothing set it.
An **Edit** action was added to the device card and to the drawer's Configuration tab, reusing the existing form and
API. The form loads current values and supports name, manufacturer, model, serial number, IP/hostname, port,
protocol, device time zone, timeout, sync interval and enabled status. Credentials are not prefilled; blank
credential fields omit `credentials` from the request, so the server preserves the existing encrypted values.
Non-admin roles no longer see Edit/credentials controls, and the drawer's hard-coded `admin = true` was replaced
with the real role check.

**Verification:** browser edit changed every configuration field, `PUT` observed, PostgreSQL row asserted, drawer and
refresh showed the new values, ciphertext hash unchanged, plaintext absent from API responses, disabled status
persisted, guard role saw no Edit/Add and received 403 from the API. PASS.

## 3. Browser gaps and licence/role restrictions

- Employee deactivation: `SUF` is now passed explicitly into `page.evaluate`; API and PostgreSQL both report
  `inactive`.
- New Sprint D browser scenarios: complete wizard, device editing, licence restricted mode, non-admin roles and
  SignalR connection/reconnection (dashboard KPI reached **Live**, went non-Live when the API was killed, and returned
  to **Live** after automatic reconnect).
- Expired licence (isolated synthetic licence row, no rule change): status `Expired`, `isReadOnly=true`; reports
  preview/export and dashboard returned 200; renewal request returned 201; employee/device writes and remote unlock
  returned 402; no `device.unlock` audit row and no door-state change. Ingestion/calculation policy remains
  `AllowPassiveIngestion=true` (covered by existing unit tests) and reporting/renewal remain allowed.

## 4. Dashboard aggregation

Sprint C's `pageSize=100` was a client-side workaround, so KPIs and the seven-day trend undercounted beyond 100 rows.
A server-side aggregate endpoint was added: `GET /api/v1/attendance/dashboard?from=&to=` returns per-day totals and
per-department totals computed in PostgreSQL, with every day in the window zero-filled. The dashboard now consumes
this endpoint; the old paged calls are gone.

**Regression test:** `SprintDDashboardTests` seeds 150 summaries (30 absent, 30 late, 30 incomplete, 30 half-day,
30 present) and asserts total 150, present 90, late 30, absent 30, early departure 30, incomplete 30, department
90/150, plus a 7-day window containing the data day. PASS.

## 5. Restored credential recovery

Automated drill (`SprintDCredentialRecoveryTests`), using synthetic credentials only:

1. Device created with AES-GCM credentials from the production protector.
2. Real `pg_dump` custom-format backup of the source database.
3. Restored into a separate database with `createdb`/`pg_restore`.
4. Key copied into a protected recovery directory (directory 700, key 600).
5. Restored device loaded and decrypted with the production `DeviceCredentialResolver`; username, password and
   communication key equal the originals.
6. Wrong key fails closed.
7. Missing key fails closed; the preserved recovery key is unchanged (a locally generated key cannot decrypt).
8. Key file/directory permission assertions.
9. Plaintext absent from stored ciphertext, device config, audit details and API responses/logs (API log scan).

**Customer procedure:** documented in `docs/installation-guide.md` and the Installation Guide PDF: preserve the
32-byte key separately from the database backup, restore it with owner-only permissions, never regenerate it over
existing ciphertext, and re-enter credentials only if the key is irrecoverable.

## 6. macOS launcher

**Path:** `/Users/macbookpro/Desktop/attendenceoffline/scripts/run-macos.command`
**URL used for the verified run:** `http://127.0.0.1:5001` (configured port 5000 was occupied by the macOS AirTunes
service, so the launcher selected the next free port). Default configuration URL is `http://127.0.0.1:5000`.

Verified end to end: .NET 8 SDK detection (installed SDK preferred; `/tmp/dotnet-sdk` accepted only as a warned
development fallback), PostgreSQL readiness, protected `.config/launcher.env` (mode 600, generated with a random JWT
key if absent), database creation/migrations, Release API and Worker startup, SPA serving, browser open, health
check, automatic restart after a killed API, graceful SIGTERM shutdown of both services and port-conflict fallback.
No JWT secret, database password, test credential or private key is embedded in the script. The launcher is labelled
in code and documentation as a development/demo tool, not the Windows customer installer.

## 7. Customer PDF manuals

Generated from local HTML templates, print CSS and Chrome print-to-PDF (no ReportLab/Pandoc):

| File | Size | Pages |
|---|---|---|
| `release/customer/Quick-Start-Guide.pdf` | 1,378,799 bytes (1.38 MB) | 17 |
| `release/customer/User-Manual.pdf` | 1,894,812 bytes (1.89 MB) | 27 |
| `release/customer/Installation-Guide.pdf` | 286,023 bytes (0.29 MB) | 18 |
| `release/customer/Hardware-Compatibility.pdf` | 203,745 bytes (0.20 MB) | 11 |

All have `%PDF-` signatures, non-empty content, navy/slate/white covers, contents pages, page numbers, section
breaks, real application screenshots from `docs/screenshots/`, and an explicit statement that the Windows installer
has not been compiled or verified. Sources: `docs/customer-pdf/` and
`frontend/scripts/generate-customer-pdfs.mjs`.

## 8. Fresh regression

| Check | Result |
|---|---|
| Backend Release build | PASS — 0 warnings, 0 errors |
| Frontend TypeScript (`tsc --noEmit`) | PASS — 0 errors |
| Frontend production build | PASS |
| Unit tests | PASS 83/83 |
| PostgreSQL/API integration tests | PASS 33/33 |
| Sprint C browser suite | PASS 34/34 |
| Sprint D browser suite | PASS 7/7 |
| Credential recovery regression | PASS (in integration suite) |
| Dashboard aggregation regression | PASS (in integration suite) |
| Responsive viewports | PASS 4/4 (1440×900, 1280×800, 768×1024, 390×844) |
| Offline localhost-only login/dashboard | PASS |
| Windows publications | STALE — not rebuilt (Sprint E) |

Console errors in the browser suites: 2 expected (a static 404 and the deliberate invalid-login 401).

## 9. Remaining defects and limits

- Windows publications are stale; the Windows installer executable has not been compiled or verified.
- No physical Hikvision verification; ZKTeco remains unsupported (SDK absent).
- Access-schedule template authoring and biometric enrolment over ISAPI are not implemented.
- Leave records do not exist; approved leave is never inferred.
- The verified Mac run used the temporary `/tmp/dotnet-sdk` fallback (with a warning); install a permanent .NET 8 SDK
  before relying on double-click launches.
- Customer PDF screenshots show the synthetic test administrator label used during verification.
- Single-host deployment only; no clustering or scale-out.

## 10. Evidence

`docs/e2e-results.json` (combined Sprint C + Sprint D browser results), `docs/e2e-results-sprint-d.json`,
`docs/screenshots/17`–`22`, `release/customer/pdf-build-report.json`, `release/customer/*.pdf`,
`tests/AttendanceSystem.IntegrationTests/Postgres/SprintDDashboardTests.cs`,
`SprintDCredentialRecoveryTests.cs`, and the launcher/config files described above.

**Release decision:** pilot/software scope only. Not production-ready; no claim of Windows or hardware readiness.
