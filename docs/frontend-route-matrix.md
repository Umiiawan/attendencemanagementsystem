# Frontend route matrix

All routes are same-origin SPA routes served by the frontend build; data calls use `VITE_API_BASE_URL` (default `/api/v1`) and SignalR uses same-origin `/ws/*`.

| Route | Roles | API integration | Status |
|---|---|---|---|
| `/login` | public | `POST /auth/login`, `GET /public/onboarding` | Complete: backend subscription check, expired redirect to `/renew`, redirect to `/onboarding` before the first administrator, collapsible legacy signed-license import |
| `/onboarding` | public (loopback for signup) | `GET /public/onboarding`, `POST /public/onboarding/activate`, `POST /public/onboarding/administrator`, `GET/PUT /settings` | Complete: owner activation → one-time administrator signup → company setup → dashboard |
| `/renew` | authenticated | `GET /license/status`, `GET /public/onboarding`, `POST /license/renew` | Complete: professional renewal screen, masked owner credential, success/failure, automatic dashboard redirect, permitted reports/attendance access, logout |
| `/` | admin, hr, guard | `/employees`, `/devices`, `/doors`, `/attendance/daily` (7-day trend), `/door-events/alarms`, `/attendance/logs`, `/license/status`, hubs | Complete, real data only; unavailable values are labelled |
| `/live` | all | hubs `/ws/attendance`, `/ws/doors`, `/ws/devices`; `/door-events`, `/attendance/logs` | Complete: live buffers, reconnect state, historical filters |
| `/employees` | admin, hr | `/employees`, `/departments`, `/shifts`, `/punch-policies`, `/access-levels`, credentials, overrides, `/attendance/logs`, device employee sync | Complete incl. drawer tabs |
| `/departments` | admin, hr | `/departments` CRUD + activate/deactivate | Complete |
| `/shifts` | admin, hr | `/shifts` CRUD, holiday calendar assignment | Complete |
| `/punch-policies` | admin, hr | `/punch-policies` CRUD + set default | Complete |
| `/holiday-calendars` | admin, hr | `/holiday-calendars` + holidays | Complete |
| `/attendance` | all | `/attendance/daily`, `/attendance/logs`, `/attendance/summaries/*`, `/attendance/recompute` | Daily view complete; monthly view and quarantine UI not implemented |
| `/devices` | admin, guard | Phase 2 device APIs (list/test/sync with confirm) | Functional list and operations; the tabbed configuration/credentials/diagnostics panel is **not** complete |
| `/doors` | admin, guard | `/doors`, confirm+reason unlock/lock | Complete for listed operations; device linking UI not implemented |
| `/access-levels` | admin, hr | `/access-levels` CRUD, door assign/remove, apply | Functional; employee picker still accepts IDs |
| `/time-zones` | admin | `/time-zones` + schedules | Functional |
| `/overrides` | admin, hr | `/employees/{id}/overrides` (list; add/remove via employee drawer) | Functional |
| `/alarms` | all | `/door-events/alarms`, ack (guard/admin), resolve (admin) | Complete |
| `/reports` | all | 8 report previews + XLSX/PDF export | Complete |
| `/audit` | admin | `/audit-logs` | Complete (existing page) |
| `/users` | admin | `/users` CRUD + reset password | Complete, last-admin error surfaced |
| `/settings` | admin | `GET/PUT /settings` | Complete, validated form; no server secrets |
| `/license` | admin | `/license/status|hwid|history|import|renew`, `/public/license` | Complete: owner subscription renewal link, legacy signed import, history and status |
| `/diagnostics` | admin | `/health`, `/license/status`, `/settings`, device sync status | Complete; unavailable values labelled |

## Role enforcement

Navigation is filtered per role and every non-public route is also wrapped in `RequireRole`, so direct URL access is blocked. The API remains the authority (401/402/403 responses are surfaced).
