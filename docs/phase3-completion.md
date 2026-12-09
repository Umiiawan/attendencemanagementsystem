# Phase 3 completion — enterprise frontend and API integration

## Delivered

- **Design system**: PageHeader/Breadcrumbs, KPI cards, DataTable + Pagination + Toolbar, StatusBadge, Select/Textarea/Checkbox/Switch/Field, ConfirmDialog (reason + confirmation), Tabs, Drawer, EmptyState/ErrorState/Skeleton/Tooltip/Spinner. Focus-visible styles and reduced-motion-friendly transitions; no external fonts or CDNs.
- **Shell**: grouped collapsible sidebar (Overview, Workforce, Access control, Analytics, Administration), mobile drawer, breadcrumbs, server health chip, license chip, live clock, alarm bell, profile menu with logout, role-filtered navigation and route guards.
- **Session**: token expiry timer, 401 redirect without loops, 402 handled by the existing restricted-mode banner and query invalidation.
- **Pages delivered/rewritten**: login, dashboard, live monitoring, employees (+ drawer: profile, credentials, overrides, attendance, device sync), departments, shifts, punch policies, holiday calendars, doors (confirm + reason), overrides, alarms (ack/resolve), users, settings, diagnostics. Existing attendance, reports, audit, access levels, time zones and license pages kept working with their real endpoints; employee flow updated to the Phase 2 contracts.
- **Realtime**: dashboard and live monitor subscribe to the three hubs with reconnect handling and query invalidation; no fabricated events.
- **Safety**: door and device actions require `confirm: true` and a reason, show pending state, surface per-operation results, and never issue physical commands from tests.

## Verification (executed)

- `tsc -p tsconfig.json --noEmit` → 0 errors.
- `npm run build` → success (Vite 5.4.21); only the standard >500 kB chunk advisory.
- `dotnet build AttendanceSystem.sln` → 0 warnings, 0 errors.
- Unit tests 65/65 passed; isolated PostgreSQL tests 8/8 passed (no backend regressions).
- Browser automation: **not available in this environment**, so no browser test claims are made.

## Known gaps

1. Device page: tabbed configuration/credentials/capabilities/diagnostics panel is not implemented; the page lists devices and supports test + confirmed manual sync.
2. Attendance page: daily view only; monthly aggregation and the quarantine list/reprocess UI are missing (APIs exist and are documented).
3. Access levels: employee application still uses ID entry rather than a picker; access-level time-zone selector is not wired.
4. License: renewal requests are recorded but there is no downloadable request file endpoint; import works.
5. Reports page retains a stale footer sentence about previews; filtering supports date range, department and employee only (backend contract).
6. No alarm severity field exists in the backend; the UI shows alarm type and state.
7. No frontend unit/e2e tests were added.

## Same-origin production hosting

Serve `frontend/dist` from the same origin as the API (IIS static site with SPA fallback to `index.html`, or API static files). `VITE_API_BASE_URL=/api/v1` and empty `VITE_WS_BASE_URL` are correct for same-origin; never embed `localhost`. WebSockets must be enabled at the reverse proxy for `/ws/*`.

## Phase 4 installer handoff (non-technical Windows customer)

One setup executable must: install the .NET 8 Hosting Bundle, PostgreSQL (or connect to an existing instance), copy API/Worker/Setup and the frontend build, create the database, run `AttendanceSystem.Setup migrate` and `configure-defaults`, prompt for the administrator name/username/password (never a default password), create the Windows Worker service, configure IIS site + app pool + WebSockets + HTTPS certificate, set environment variables (connection string, JWT key, license public key, device key path) through a protected mechanism, apply ACLs to the `secrets` directory, open only required firewall ports, verify `/health` and the SPA, and print the license HWID. No terminal, Node.js, Docker or manual database work may be required. The UI must never ask the customer for server secrets.
