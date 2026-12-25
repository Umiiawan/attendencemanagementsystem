# H11 — professional UI transformation

## Design system
The existing React/Vite/Tailwind stack remains offline-first, with no external fonts, imagery, chart or animation dependencies. Shared canvas, surface, border, text, focus and semantic tokens support explicit persistent light/dark preference. The navy navigation/auth surface is intentionally stable in both themes. Shared page headings, compact metric cards, table scroll regions, filter controls, keyboard tabs, dialog/drawer focus restoration, notifications and print CSS apply across modules. Motion is short and reduced-motion-aware.

## Data integrity
- Dashboard filters apply to calculated attendance, department summaries and accepted punches on the selected day. Current device/door/alert health is independent of the historical date.
- Present includes late and half-day statuses per existing server aggregation; late is a separate overlapping series, not a stacked category. Attendance rate is present / calculated rows, not all registered employees. No summaries means unavailable, not zero. No approved leave source exists; leave is explicitly unavailable.
- Fleet donut uses full fleet endpoint with online, offline/degraded/auth-failed and other/disabled categories. Synchronization metrics use persisted fleet aggregates. Device images remain separately authorized event evidence. Access-only records stay separate.
- Employee directory filters and sorting execute before server pagination. Daily employee filter reaches the existing API. Raw attendance event snapshots reuse the protected media API; roles remain unchanged.
- Report filters use existing lookups and preserve advanced IDs and exports. Print only open report previews.

## Validation
Run inside frontend:
- `npm run build` (TypeScript and production build)
- `node --test e2e/h11-metrics.test.mjs` (pure data checks)
- `node e2e/h11-visual.mjs` (isolated Playwright fixture, routes all requests locally within browser; all mutation requests fail closed; no real auth, server, network device or database interaction). Screenshots target docs/screenshots/h11-synthetic. Those images are synthetic and not production or live integration proof.

Browser fixture launch was blocked by the restricted environment before page load; no screenshots or visual acceptance. Local API/worker restart and isolated PostgreSQL migration remain pending. H12 remains unapproved. Existing authentication/licensing/backup and vendor capability controls retained; full regression, physical hardware, visual accessibility review, print and performance measurement remain pending.

Final static verification: production frontend build passed (existing large chunk warning, 192.96 kB gzip JavaScript); all 4 pure metric tests passed; pinned integration/API compilation passed with zero warnings/errors (includes new employee sort regression assertions, not executed against PostgreSQL). The first build stalled; shared compilation disabled for the successful retry.
