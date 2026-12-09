# Sprint C — browser and system verification

## Harness defect and fix
The earlier employee Edit timeout was a **test-harness locator defect**, not a product defect: `getByRole('button',
{name:'Edit'}).first()` resolved an element that was not the intended row action, and the click never completed.
Row-scoped locators (`getByRole('row').filter({hasText:...}).getByRole('button',{name:'Edit'})`) click successfully;
the Edit dialog opens. The suite now uses row-scoped locators, per-scenario contexts, per-scenario timeouts,
unique suffixes and failure screenshots.

## Product defects found and fixed
1. **Dashboard attendance KPIs always failed with HTTP 400** — the dashboard requested
   `/attendance/daily?pageSize=200` while the API caps `pageSize` at 100. Every dashboard load produced eight 400s
   (326 in one run). Fixed to `pageSize=100`; console errors dropped from 118 to 2 (one 404 asset, one expected 401
   from the invalid-login test).
2. **Quarantine mapping modal was unreachable** — the modal JSX was appended after the component's `return`, so the
   "Map employee" button changed state but nothing rendered. Moved inside the returned tree; the mapping, save and
   idempotent repeat now work end-to-end.

## Scenario results (34 independent scenarios)
- PASS: 32 (auth login/invalid/logout/protected route; employee create/edit/deactivate/search; department, shift,
  punch policy, holiday calendar; populated daily and monthly attendance, calendar, department filter; quarantine
  mapping + repeat; device create/tabs/redaction, credential update, diagnostics failure, sync status;
  access-level picker assignment, time zones, overrides; alarm acknowledge + resolve; reports preview + XLSX + PDF,
  monthly export; users, settings, diagnostics, licence renewal download; SPA refresh, SignalR negotiate,
  responsive 4 viewports, offline localhost-only).
- FAIL: 2 — employee deactivate assertion used a Node-scoped suffix inside the browser (harness bug, fix identified);
  setup wizard did not advance from company to time zone (settings PUT 200, no `/setup/progress` request recorded;
  wizard step advancement remains an open defect).
- BLOCKED: 0. NOT RUN: licence-restricted mode toggle, role-restricted views (no non-admin fixture), device editing
  (no edit control in the device drawer).
- Console errors: 2 (404 static asset; 401 from the deliberate invalid-login scenario).

## Responsive
1440×900, 1280×800, 768×1024 and 390×844 over dashboard, employees, attendance, devices and reports:
no horizontal overflow (>4 px) at any size. Mobile dashboard screenshot captured.

## Offline
Route interception allowed only the local origin; login and dashboard completed with **zero external requests**.
This verifies browser-level offline behaviour, not backend/worker network isolation.

## Restored credential decryption
**NOT RUN** (sprint budget exhausted). Sprint A's directory-permission fix remains code-reviewed only; wrong-key and
missing-key paths are untested.

## Screenshots (real)
docs/screenshots/: 01-login-dashboard.png, 02-employees.png, 03-attendance-daily.png, 04-attendance-monthly.png,
05-attendance-calendar.png, 06-quarantine.png, 07-quarantine-map.png, 08-devices.png, 09-device-details.png,
10-access-levels.png, 11-employee-picker.png, 12-reports.png, 13-diagnostics.png, 14-license.png, 15-setup.png,
16-mobile-dashboard.png, plus fail-*.png captures.

## Remaining defects
Wizard step advancement; device edit UI missing; deactivate assertion harness bug; licence-restricted mode,
role restrictions and credential recovery drill unverified.
