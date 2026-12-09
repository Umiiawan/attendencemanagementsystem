# Phase 6 — final release engineering

## Executed in this phase

- **Browser E2E (first real execution)**: Playwright Core + installed Google Chrome against an isolated PostgreSQL
  database, real API, seeded administrator and active licence. Verified: login, dashboard, 11 direct SPA routes with
  refresh, department creation, shift creation. Console/network errors collected. Screenshots captured:
  `docs/screenshots/01-login.png`, `02-dashboard.png`, `03-employees-dashboard.png`, `04-employees.png`.
  Employee creation automation did not complete (no POST reached the API); recorded as an open investigation item.
- **Defects found and fixed by the browser pass**: `/door-events` and `/door-events/alarms` returned HTTP 500 on
  PostgreSQL (nullable-Guid join translation). EventQueryService rewritten to filter events then resolve
  employee/door/device names by lookup. Also fixed: SPA static assets 404 in development (static files now served
  from `frontend/dist` when `wwwroot` is absent) and `TimeOnly` binding rejects `HH:mm` (shift creation normalized
  to `HH:mm:ss`).
- **Windows x64 publication (executed from macOS)**: self-contained publish of API, Worker and Setup succeeded:
  `publish/win/api/AttendanceSystem.Api.exe`, `publish/win/worker/AttendanceSystem.Worker.exe`,
  `publish/win/setup/AttendanceSystem.Setup.exe`; the compiled SPA is included in `publish/win/api/wwwroot`.
  Sizes: api 112 MB, worker 108 MB, setup 108 MB. Publication is not Windows runtime verification.
- **Licence replacement**: existing suite covers tampered signature, wrong HWID, expired-with-grace and clock
  rollback imports; invalid imports are rejected before the active licence row is touched. A dedicated
  “invalid replacement preserves active licence” regression test was **not added** (recorded as a gap).
- **Windows installer**: Inno Setup source and CI workflow unchanged; executable not compiled (no Windows host).

## Blockers (unchanged)

Physical Hikvision/ZKTeco verification, clean Windows installation, installer compilation, browser coverage for the
remaining flows, PDF manuals, macOS launcher end-to-end run.
