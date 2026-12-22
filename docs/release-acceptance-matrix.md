# Release acceptance matrix

> **H08.1 update (22 December 2026):** the installer candidate is now prepared against PostgreSQL **16.16** and
> installer version **1.2.0**. Historical Sprint G/E rows below refer to the prior 16.10/1.1.0 payload and must not be
> used as current evidence. Windows execution remains BLOCKED until H08.2 acceptance.


Status: PASS = implemented and verified by an executed check; FAIL = implemented incompletely or verification
failed; BLOCKED = cannot be executed in this environment; NOT IMPLEMENTED = no code exists.

## Sprint G — Windows one-click installer and final release engineering (8 December 2026)

| # | Gate | Status | Evidence |
|---|---|---|---|
| G1 | Sprint D RSA-only expiry test updated | PASS | Separate RSA-only and owner-subscription expiry scenarios with 402/report/door assertions |
| G2 | Sprint C/D/E/F browser suites re-run | PASS | C 34/34, D 8/8, E 3/3, F 20/20 (65/65) |
| G3 | Fresh unit + PostgreSQL integration tests | PASS | 83/83 and 47/47 on a fresh database |
| G4 | Fresh Windows x64 publication | PASS | API 112 MB, Worker 108 MB, Setup 107 MB, frontend 608 KB, 8 migrations |
| G5 | Offline PostgreSQL/VC++ payload | PASS | 41 MB PG 16.10 zip + 24 MB VC++ runtime, hashes verified |
| G6 | Offline installer source | PASS (source) | Inno Setup, install/uninstall PowerShell, build script, GitHub Actions |
| G7 | Installer executable compiled | BLOCKED | No Windows/Inno Setup in the macOS environment |
| G8 | Windows clean install/activation/signup/login/employee/reports | BLOCKED | No Windows runtime |
| G9 | Windows restart/reboot/LAN/repair/upgrade/uninstall | BLOCKED | No Windows runtime |
| G10 | Customer package with installer | PARTIAL | Staging folder with PDFs/docs/checksums; installer intentionally absent |
| G11 | Hardware acceptance | BLOCKED | No physical Hikvision/ZKTeco; no door commands attempted |

**Sprint G decision:** regression, publication, offline payload and installer source are complete. The actual
installer executable and Windows acceptance remain BLOCKED; no production-readiness claim is made.

## Sprint F — owner-controlled activation and renewal (8 December 2026)

| # | Required check | Status | Evidence |
|---|---|---|---|
| F1 | Fresh installation activation | PASS | Browser: `/onboarding`, owner credential, six-month subscription row |
| F2 | Incorrect master credential rejection | PASS | Browser + API: 400, no subscription, `license.activation-failed` audit |
| F3 | Correct master credential acceptance | PASS | Browser + API: 200, active subscription, BCrypt hash only |
| F4 | Signup blocked before activation | PASS | API 409 "Activate the six-month subscription"; integration test |
| F5 | One-time administrator signup | PASS | Browser + API; second signup 409 permanently closed; concurrent test creates one admin |
| F6 | Normal active-license login | PASS | Browser dashboard; login response `license.status = Active` |
| F7 | Expired-license login and renewal redirect | PASS | Browser: login → `/renew`, heading "Subscription Expired" |
| F8 | Fifteen-day warning | PASS | Browser: 10 days shown, 16 days no warning; integration test |
| F9 | Grace-period behaviour | PASS | Browser: grace banner, dismiss, management continues; backend allows a write; expired write returns 402 |
| F10 | Successful six-month renewal | PASS | Browser + PostgreSQL: expiry from renewal date, renewal event and audit |
| F11 | Automatic dashboard redirection | PASS | Browser: success message then `/` dashboard without re-login |
| F12 | Early renewal | PASS | Browser + integration: extends from existing expiry |
| F13 | Duplicate renewal protection | PASS | Browser/API replay same request id; one extension; concurrent test |
| F14 | Existing data preservation | PASS | Employee, attendance, settings, admin and password hash unchanged |
| F15 | Restart persistence | PASS | API restart + migration re-run; same expiry and active login |
| F16 | Clock rollback protection | PASS | Browser + integration: `ClockRollback`, renewal refused |
| F17 | Credential redaction | PASS | No credential in API responses, logs, DB tables or DOM; masked input |
| F18 | Rate limiting | PASS | 6 attempts → 429; `license.activation-failed` rate-limited audit |
| F19 | Existing RSA license compatibility | PASS | Browser import of previously signed `.lic`; integration test |
| F20 | Owner credential provisioning | PASS (source) | Interactive `owner-credential set|verify|path`; hash file mode 600; no plaintext |
| F21 | Windows installer executable | BLOCKED | Source updated; Windows + Inno Setup required |
| F22 | Browser screenshots | PASS | `docs/screenshots/f01`–`f10` |
| F23 | Customer manuals | PASS | Four PDFs regenerated (22/30/18/11 pages) |
| F24 | Commercial license documentation | PASS | `docs/commercial-license.md` rewritten incl. security limitations |
| F25 | No development credentials/keys shipped | PASS (source) | Installer/build guards; only BCrypt hash staged, no `.lic` or private key |

**Sprint F decision:** owner activation, one-time onboarding, login, expiry, renewal and persistence pass in the
executed environment. The Windows installer executable and Windows runtime remain blocked, and absolute tamper
prevention on a customer-controlled offline machine is not claimed.

## Sprint E — commercial licensing and vendor control (8 December 2026)

| # | Gate | Status | Evidence |
|---|---|---|---|
| E1 | Proprietary commercial license | PASS | `LICENSE`, third-party notices, commercial guide |
| E2 | Six-month signed license fields | PASS | License ID, customer, product, HWID, issue/validity/expiry, grace, RSA-PSS |
| E3 | Unactivated login activation screen | PASS | Browser: HWID/copy, request download, import, vendor contacts |
| E4 | Offline activation without active license | PASS | Activation import with administrator credentials; no license required |
| E5 | Activation abuse protection | PASS | Per-IP rate limit (429), login throttle, admin-only import (403 for HR) |
| E6 | Active expiry display / 15-day warning | PASS | 16 days no warning; 10 days warning with remaining days |
| E7 | Seven-day grace and expired restricted mode | PASS | Grace open; expired read-only; reports/renewal remain available |
| E8 | Wrong-machine / invalid-signature / duplicate rejection | PASS | Browser + integration; active license not replaced |
| E9 | Successful renewal and restart persistence | PASS | New six-month file imported; Active after API restart |
| E10 | Clock rollback protection | PASS | `ClockRollback`, read-only, fail-closed |
| E11 | Vendor GUI (macOS) | PASS | Browser console: issue, renew from request, history search/export, copy, mode-600 key |
| E12 | Vendor CLI fallback | PASS | `create`, `renew`, `verify`, `gen-keys`, `gui` |
| E13 | Installer integration (source) | PASS (source only) | Unactivated start, admin bootstrap, public key/branding, vendor/private-key/.lic exclusion, license preservation |
| E14 | Installer executable / clean Windows install | BLOCKED | Not compiled on macOS; Windows host required |
| E15 | Customer manuals updated | PASS | Four PDFs regenerated (19/28/18/11 pages) |
| E16 | No private key in customer distribution | PASS (source) | Build script rejects private-key material; vendor tool not published |
| E17 | Physical hardware / ZKTeco | BLOCKED | Unchanged from Sprint D |

**Sprint E decision:** licensing software scope passes. The installer executable and Windows runtime remain blocked,
so there is no production-readiness claim.

## Sprint D — final status (7 December 2026)

Executed on macOS with PostgreSQL 16, .NET 8, Chrome/Playwright Core and isolated databases.

| # | Gate | Status | Evidence |
|---|---|---|---|
| D1 | Backend Release build | PASS | 0 warnings, 0 errors |
| D2 | Frontend TypeScript check | PASS | `tsc --noEmit`, 0 errors |
| D3 | Frontend production build | PASS | Vite build success |
| D4 | Unit tests | PASS | 83/83 |
| D5 | PostgreSQL/API integration tests | PASS | 33/33 (includes Testcontainers API suite) |
| D6 | Sprint C browser suite | PASS | 34/34, 2 expected console errors |
| D7 | Sprint D browser suite | PASS | 7/7 |
| D8 | Setup wizard nine steps | PASS | Browser + PostgreSQL; refresh and API-restart resume |
| D9 | Device editing UI | PASS | Browser + PostgreSQL; ciphertext unchanged with blank credentials |
| D10 | Dashboard aggregation >100 rows | PASS | Server-side aggregate; 150-row regression |
| D11 | Restored credential recovery | PASS | Real dump/restore; production resolver; wrong/missing key fail closed |
| D12 | Expired licence restrictions | PASS | Reports/renewal allowed; management and door writes 402; no door change |
| D13 | Role restrictions (HR/guard) | PASS | UI hidden controls and API 403 |
| D14 | SignalR connect + reconnect | PASS | Live → interruption → Live after API restart |
| D15 | Responsive layouts | PASS | 4 viewports, no horizontal overflow |
| D16 | Offline localhost-only run | PASS | No external requests |
| D17 | macOS launcher | PASS | `scripts/run-macos.command`, health/SPA/API/Worker/restart/shutdown/port fallback |
| D18 | Customer PDF manuals | PASS | 4 PDFs: 17, 27, 18 and 11 pages; `%PDF-` verified; real screenshots |
| D19 | Windows installer executable | BLOCKED | Not compiled or verified (Sprint F) |
| D20 | Windows runtime / clean install | BLOCKED | No Windows host |
| D21 | Physical Hikvision verification | BLOCKED | No device available |
| D22 | ZKTeco support | PARTIAL | Read-only TCP pull implemented and simulated tests pass; physical acceptance, employee sync and door control blocked |
| D23 | Access-schedule authoring | NOT IMPLEMENTED | Capability flag informational only |
| D24 | Biometric enrolment over ISAPI | NOT IMPLEMENTED | Enrol device-side; no templates stored |
| D25 | Leave records | NOT IMPLEMENTED | Approved leave never inferred |
| D26 | Windows publications | FAIL/STALE | Not rebuilt; keep marked stale until Sprint F |

**Sprint D release decision:** pilot/software scope only. D1–D18 pass; D19–D26 remain open or blocked. Not
production-ready.

## Historical matrix (Phase 5)



| # | Gate | Status | Evidence |
|---|---|---|---|
| 1 | Device configuration UI | PASS | Form + 7-tab drawer compiled; `tsc`/build pass; no browser E2E |
| 2 | Monthly attendance UI | PASS | New aggregate/calendar endpoints; Monthly tab + export; build pass |
| 3 | Quarantine UI | PASS | Tab + reprocess action; build pass |
| 4 | Employee/access selectors | FAIL | Access-level time-zone and employee filters added; access-level *apply* still uses employee IDs |
| 5 | First-run wizard | PASS | `/setup` with persisted progress endpoints; build pass |
| 6 | ZKTeco real integration | PARTIAL | TCP pull code-complete; physical hardware unverified |
| 7 | Hikvision integration | PASS | ISAPI driver + mocked transport tests; firmware not physically tested |
| 8 | Physical hardware verification | BLOCKED | No device available |
| 9 | Browser E2E tests | BLOCKED | No Playwright/browser automation; not installed |
| 10 | Windows publication | BLOCKED | Not attempted on macOS; CI workflow provided |
| 11 | Installer executable | BLOCKED | Requires Windows + Inno Setup; source/script complete |
| 12 | Clean Windows installation | BLOCKED | No Windows host |
| 13 | Backup and restore drill | PASS | Executed: 66,388-byte verified dump, restore, counts/FK/summary/ciphertext, API health on restored DB |
| 14 | Licensing regression tests | FAIL | Signature/HWID/expired/grace/clock/policy covered; “invalid replacement preserves active licence” has no dedicated test |
| 15 | Customer PDF manuals | BLOCKED | No PDF generator available; Markdown guides produced |
| 16 | macOS launcher execution | BLOCKED | Launcher not run end-to-end (API/Worker startup verified separately) |
| 17 | Offline runtime verification | BLOCKED | No external assets in build and same-origin verified; network-disabled run not performed |

## Release decision (Phase 5, historical)

Superseded by the Sprint D matrix above. Not production-ready.

## Phase 6 re-evaluation (executed evidence)

| Gate | Status |
|---|---|
| 1 Backend build | PASS (0/0) |
| 2 Frontend build | PASS |
| 3 Unit tests | PASS 83/83 |
| 4 PostgreSQL integration tests | IMPLEMENTED_UNVERIFIED (not re-executed in Phase 6) |
| 5 Employee management | FAIL (browser create flow incomplete) |
| 6 Attendance engine | IMPLEMENTED_UNVERIFIED |
| 7 Monthly attendance | IMPLEMENTED_UNVERIFIED |
| 8 Quarantine mapping | FAIL (no employee-mapping workflow; reprocess exists) |
| 9 Device management | IMPLEMENTED_UNVERIFIED (UI built; browser flow not completed) |
| 10 Access-level assignment | FAIL (ID-based) |
| 11 First-run wizard | IMPLEMENTED_UNVERIFIED |
| 12 Browser E2E | FAIL (partial: 5 flows verified) |
| 13 Responsive layouts | FAIL (mobile viewport not reached in automation) |
| 14 Offline operation | BLOCKED (no network-disabled run) |
| 15 Mac launcher | BLOCKED |
| 16 Windows publication | PASS |
| 17 Installer executable | BLOCKED |
| 18 Clean Windows installation | BLOCKED |
| 19 Upgrade/uninstall preservation | BLOCKED |
| 20 Licence activation/renewal | IMPLEMENTED_UNVERIFIED |
| 21 Invalid replacement protection | FAIL (not regression-tested) |
| 22 Backup/restore | PASS (Phase 5 drill) |
| 23 Restored credential decryption | FAIL (not executed) |
| 24 Hikvision physical | BLOCKED |
| 25 ZKTeco | PARTIAL (pull; hardware unverified) |
| 26 PDF manuals | BLOCKED |
| 27 Security review | PASS (documented) |
| 28 Release artifact verification | FAIL (installer/PDFs missing) |
