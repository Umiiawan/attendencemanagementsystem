# Sprint B — functional defect closure

## Implemented

1. **Access-level employee selector** — new reusable `EmployeePicker` (search, name/code/department/current level/status,
   loading/empty/error, multi-select) and a rewritten Access Levels page: doors, time zone, employee counts and
   "Assign employees" now uses the picker instead of typed IDs. Assignments call `POST /access-levels/{id}/apply`.
2. **Quarantine identity mapping** — new `POST /api/v1/attendance/quarantine/{id}/map` (AdminOnly) plus
   `IPunchProcessor.MapQuarantinedEventAsync`: validates the event and an active employee, inserts the punch exactly once
   through the existing event-key dedupe, marks `ResolvedAt/ResolvedEmployeeId`, recomputes the day and audits
   `attendance.quarantine.map`. Repeated mapping returns `AlreadyMapped` without creating a second punch; mapping to a
   different employee is refused. Quarantine UI gains a per-row "Map employee" modal with the picker and result message.
3. **Expired-licence import guard** — an expired licence file (expiry + grace in the past) is now rejected before any
   write, so it cannot supersede an active licence.
4. **PostgreSQL regression suite** (`SprintBRegressionTests`, 6 tests): employee CRUD/filter/pagination with optional
   relations, device CRUD with encrypted credentials and DTO redaction, populated daily/monthly attendance totals and
   filters, quarantine mapping idempotency and duplicate prevention, access-level assignment persistence, and ten
   concurrent reads with per-request contexts.
5. **Licence replacement suite** (`SprintBLicenseTests`, 1 test covering 5 scenarios): invalid signature, wrong HWID and
   expired licence never replace the active licence; a valid renewal supersedes it; status survives a new
   context/service instance (restart). Test-only RSA keys are generated in memory.

## Fresh results

- Backend build: 0 warnings, 0 errors.
- Frontend `tsc`: 0 errors; Vite production build succeeded.
- Unit tests: **83/83**.
- PostgreSQL: **6/6** Sprint B + **1/1** licence replacement (+ 8 prior Phase 1/2 tests still green).
- API acceptance from Sprint A remains valid (employees/devices/daily/monthly 2xx, persistence verified).

## Not executed

- Restored-credential decryption drill (Sprint B task 4) — not run.
- Targeted browser scenarios for the access-level picker and quarantine mapping — not run.
- Windows publications remain stale.

## Files changed

`Application/DTOs/Attendance/AttendanceDtos.cs`, `Application/Services/{IPunchProcessor,IAttendanceService}.cs`,
`Infrastructure/Services/{PunchProcessor,AttendanceService}.cs`, `Infrastructure/Licensing/LicenseService.cs`,
`Api/Controllers/AttendanceController.cs`, `frontend/src/components/ui/EmployeePicker.tsx`,
`frontend/src/features/access-control/AccessLevelsPage.tsx`, `frontend/src/features/attendance/AttendancePage.tsx`,
`frontend/src/lib/types.ts`, plus the two new integration test files.
