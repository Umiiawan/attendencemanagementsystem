# Phase 5 completion — closure, hardware, release gates

## Implemented in this phase

- **Devices UI (Task 1)**: full create/edit form (manufacturer, model, serial, address, port, protocol, time zone,
  timeout, sync interval, enabled, write-only credentials) and a tabbed drawer: Configuration, Credentials,
  Capabilities, Diagnostics, Synchronization (status, failures, cursor, manual sync with confirmation),
  Employee synchronization (single employee or all, per-pair status), Event history. Errors use the Phase 2
  error codes; credentials are never displayed.
- **Monthly attendance**: new `GET /api/v1/attendance/monthly?year&month&dept&employeeId` aggregate and
  `GET /api/v1/attendance/employee/{id}/calendar?year&month`; UI adds a Monthly tab (totals, filters, monthly
  XLSX/PDF export of the same filtered records) and a per-employee calendar drawer.
- **Quarantine**: tab listing unmatched device events with pagination and authorised reprocessing (admin),
  preserving original evidence; success count reported.
- **Access management**: access-level time-zone selection (Phase 4) plus month/employee/department selectors;
  access-level apply still accepts employee IDs (see gaps).
- **First-run wizard**: `/setup` with nine steps (company, time zone, licence, department, shift, policy,
  employee, device + connection test, finish). Progress is persisted server-side
  (`GET /api/v1/setup/state`, `POST /api/v1/setup/progress`); steps are resumable and skippable.
- **Security**: configurable device-network policy (localhost/RFC1918/link-local/ULA allowed by default,
  hostname allowlist, optional public-address opt-in) enforced when creating/updating devices; token-version
  invalidation; login throttling; security headers; legacy device door command requires confirmation.
- **Same-origin SPA hosting**: API serves `wwwroot/index.html` with a fallback that never intercepts `/api`,
  `/health` or `/ws`; dev runs fall back to `frontend/dist`. Verified: `/employees` → 200 HTML, `/api/v1/auth/me`
  → 401 JSON.
- **Restore fix (drill finding)**: `pg_restore` now receives libpq arguments instead of the Npgsql connection
  string (previously failed with “invalid connection option Host”).
- **Windows CI**: `.github/workflows/windows-installer.yml` builds the installer on `windows-latest` with Inno Setup.

## Backup → restore drill (executed)

| Step | Result |
|---|---|
| Source DB `attendance_drill_src`, 6 migrations | 29 tables |
| Seed: 1 employee, 1 device with ciphertext, 1 attendance log, 1 summary (480 min/present) | 1/1/1/1 |
| `AttendanceSystem.Setup backup` | Verified dump, 66,388 bytes |
| `AttendanceSystem.Setup restore --file … --confirm` into `attendance_drill_restored` | Completed |
| Restored counts | 1/1/1/1 |
| FK join attendance→employee→device | 1 row |
| Summary preserved | 480 min / present |
| Encrypted device credentials preserved | ciphertext identical |
| API against restored database | `/health` 200 “Healthy” |

Device-credential decryption after restore still requires the external key file; the drill confirms ciphertext
survives and the key is not inside the dump (documented recovery step).

## Verification

- Backend build: 0 warnings / 0 errors. Frontend `tsc` 0 errors; Vite build success.
- Unit tests: **83 passed** (65 + 18 new security/session/licence-policy tests).
- Isolated PostgreSQL tests: 8 passed (not re-run after Phase 5 schema-neutral changes; migration count unchanged at 6).
- Runtime: `/health` 200; SPA fallback 200 on a client route; API route remains 401 JSON.
- Browser E2E: **not executed** — no browser automation available in this environment.
- Windows installer: **not compiled** — Windows required; CI workflow provided.
