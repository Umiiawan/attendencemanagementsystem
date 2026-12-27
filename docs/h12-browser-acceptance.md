# H12.3 — Browser regression and acceptance
Date: 2026-12-26. Branch: `feature/smart-device-discovery`. Status: **PARTIAL / runtime blocked**. No software product changes, no source-test changes, no live database/accounts/devices touched.

## Evidence and execution
- Security evidence verified independently: current H12.2B fingerprint matches; corrected test 1/1, consolidated targeted integration 24/24, actual WebSocket 1/1; advisory logs zero reported vulnerabilities. H12.1 baseline remains historically PASS; focused H12.2 remediation evidence preserved. See security ledger for two deferred Medium risks, acceptance pending.
- Existing managed Chrome launch previously failed SIGABRT/EPERM before page load (TASK_STATE H11; `.config/logs/h11-visual.log`). PostgreSQL/loopback runtime is also sandbox blocked. No duplicate blocked checks. **H12.3 actual browser suites executed 0, passed 0, failed 0; all browser results pending.** Prior H11 visual results do not establish current browser acceptance.
- Existing `scripts/verify-browser-regression.sh` clones live `attendance_dev` (may copy employee/device/license data) and kills all listeners on fixed ports. It is not safe under this authorization. No use of that launcher.
- Local runner: `cd ~/Desktop/attendenceoffline && /bin/bash .config/h123/run.sh`. Requires existing pinned .NET 8, built API/setup/frontend, Playwright Core, Chrome, local Docker (postgres:16-alpine), psql, htpasswd. Bash and JS syntax checks PASS; runner itself has not been runtime-tested. Uses exact source fingerprint, protected timestamped logs, untouched existing visual fixture staged under ignored directory (screenshots there), fresh random-password disposable PostgreSQL verified by nonce and absence of attendance_dev, loopback random API port with PID check, isolated content/storage/config and generated synthetic credentials. Disables automatic discovery before host startup and never invokes physical probing. Only owned process/container cleaned up. A failed visual launch halts further launches; matching successful visual results can be reused. Logs: `.config/logs/h12/h123-local.*/{results.txt,visual.log,onboarding.log,live-rbac.log,api.log}`.
- Runner scope: unchanged `h11-visual.mjs` (mocked backend only), added isolated onboarding and revoke/denied media checks (`.config/h123/bootstrap.mjs`), unchanged `h117d-live-rbac.mjs` using actual synthetic accounts and API. Count explicit PASS lines separately from suite exit codes; aggregate counts cannot imply full coverage. All pending runtime. No real tokens or credentials printed.

## Acceptance matrix (planned coverage, not passing results)
| Area | Evidence/checks planned | Remaining acceptance |
|---|---|---|
| Login/logout/expiration, onboarding | Real onboarding, signup/company setup, account-wide logout and stale-token rejection, visual login | UI logout/session expiration and negative onboarding/activation/renewal flows |
| Admin/User dashboards, notifications | Visual dashboard/date trend, notification drawer/focus, live Admin/User UI and menus | Live monitoring/notifications data, console errors beyond current assertions |
| Employees/photos, departments, shifts, attendance, punch policies | Visual employee/department filter, daily/monthly view; existing backend role/photo/attendance tests preserved | Actual CRUD, photo lifecycle, department/shift/policy management, punch calculations and worker live browser |
| Holiday calendars | Visual calendar/list, CRUD dialog/focus | Actual API workflow |
| Discovery, devices, diagnostics, Control Center | Visual discovery empty state, fleet sync history, notification list | Actual synthetic fixture discovery, diagnostics, management, no physical device contact |
| Reports and exports | Visual preview, User denied export buttons; real RBAC API/UI | Real permitted exports/content and denied actual media objects (backend evidence preserved) |
| Users/permissions/settings/license/renewal | Visual dialogs and renewal UI; real RBAC licensing and scoped User; onboarding | Real permission assignment/revocation UI, renewal/expired read-only browser workflows |
| Branding, UI and accessibility | AAA logo, desktop/mobile, collapsed sidebar, theme persistence, nav active state, dialogs, calendar/list/focus, no page errors and mobile document overflow, synthetic screenshots | Visual review red/black/white, breadcrumbs/version, all modules responsive, form validation, loading/error states, broader keyboard and console/resource checks, offline assets |
| Browser security | Real Admin licensing/User denial/direct routes, report control permissions, stale token endpoint rejection, denied photo/snapshot endpoint on synthetic IDs | Actual authorized photo and snapshot bytes, permission/account revocation browser behavior, unauthorized response payload audit; no claim from mocked fixture |

## Deferred existing browser suites (environment/harness isolation blockers, not product failures)
- `h074-regression.mjs`, `h09-{discovery,auth,fingerprinting,incomplete,verified}.mjs`, `h094-dahua.mjs` use real interfaces and some manual scan/private device addresses. Need isolated virtual network with synthetic device fixtures only; no run on active LAN.
- `sprint-d/e/f.mjs` use hard-coded restart scripts/ports, fixed databases, and broad listener termination; F also uses a fixed owner hash path. Require parameterized disposable server lifecycle, separate synthetic databases, per-run keys/vendor fixtures and no global listener kills. Existing original assertions must remain intact.
- `sprint-a/c.mjs`, `phase6.mjs`, `h074-worker-attendance.mjs` need isolated API/worker and fixture endpoint audit, seed contract and per-suite state reset; sprint-a uses fixed origin. Debug/capture scripts are not regression suites. Source-only `*.test.mjs` previously passed where relevant; no unaffected repetition.
- Full browser regression cannot be declared complete with the safe subset. Complete remaining harness isolation and execute under a dedicated synthetic-only virtual network/runtime; classify observed failures only after actual results. H12.4+ not started.

## H12.3A — local visual interruption (2026-12-26)
`.config/logs/h12/h123-local.IJ1e04ZW/visual.log`: local Chrome launched and AAA desktop branding passed; collapsed sidebar width Boolean assertion failed, aborting subsequent suites. Actual failed numeric width not captured. Intended widths 248/68px and 200ms transition verified in source and built CSS. Timing suspected, not confirmed; canonical test now waits for settled width and logs numeric diagnostics without changing layout or weakening assertions. Syntax PASS; local runtime pending with regenerated runner integrity stamp. All later browser checks remain unverified.

## H12.3B — visual accepted; live browser continuation
Visual **14/14 PASS** in .config/logs/h12/h123-local.32HKaVUf/visual.log; local measurements confirm 68px collapsed / 248px expanded and active transition at initial measurement. Onboarding 3 PASS; media assertion incorrectly expected denial for dashboard.view, which explicitly authorizes employee-photo reads. API logs confirm GetPhoto action and missing-employee 404. Snapshot check not reached in failed run. Canonical corrected fixture tests an actual synthetic PNG using Admin/dashboard User 200 and separate restricted User 403, snapshot endpoint missing-resource Admin 404 vs User 403. Runtime pending. Protected visual-resume manifest verified; skip visual, recreate disposable DB and synthetic onboarding state to resume failed suite then live RBAC. Three prior onboarding passes preserved as evidence, not a resumable database. No full browser PASS yet.

## H12.3C — remaining legacy regression (2026-12-26)
**Existing accepted checks: 24/24** (visual 14/14 from 32HKaVUf; onboarding 6/6 and live RBAC 4/4 in .config/logs/h12/h123-local.RDqv0LlI, exits 0). Verified staged test identity, protected evidence and unchanged current source fingerprint. No repeat.

| Remaining suites | Status / isolation adaptation |
|---|---|
| sprint-a, sprint-c, phase6 | Staged; protected env origin and fresh DB per suite, local-only device addresses inside network-less container. |
| sprint-d | Staged; exact owned API PID restart replaces fixed-port termination; synthetic keypair/generated signed license imported through real API. |
| h074-regression | Staged; generated image, synthetic data, controlled empty interface and private fixture IP instead of real LAN. |
| h074-worker-attendance | Staged; independently started Worker and fixture ZKTeco protocol server, real API, synthetic employee/photo, original browser live-update and DB dedupe/outbox/status checks. |
| h09-discovery/auth/fingerprinting/incomplete/verified, h094-dahua | Staged; fixture IPv4 and no-IPv4 interfaces in dedicated no-external-network namespace, not physical LAN; original protocol/scan assertions preserved. |
| sprint-e | Deferred: old anonymous public/license/request and old signed-license activation flow no longer match H12 security contract. Needs authenticated vendor request and revised legacy import/expiry flow; no weakening security. |
| sprint-f | Deferred: post-bootstrap anonymous activation/limiter expectations conflict with Admin-required guard; fixed restart/reset and signed legacy file require targeted isolated licensing fixture/contract work. |

Runner .config/h123/legacy/run.sh builds a curated, local Docker image using matching installed frontend dist/Playwright Core and pinned Linux .NET SDK/Playwright image; may need dependency/image downloads at build time. No live source settings, database, credentials, keys, screenshots or device data included. Runtime containers have network none, isolated private veth interfaces, no external/default route, no published ports, no privileged flag, only per-suite protected output bind mount, generated PostgreSQL DB and synthetic account/key/image; startup discovery disabled. NET_ADMIN applies solely to disposable container network namespace for virtual interfaces. Only harness-owned labeled containers and exact API PID restart; no host listener kills. Host guard, exact source and prior visual/evidence validators, 12 staged Node syntax checks, Bash/Python syntax and curated context checks PASS. Runtime image build, namespace preflight and all 12 browser suites pending local execution; shared startup/browser blockers stop further attempts. Resume validates exact image and suite evidence hashes; failed/skipped checks not marked complete. Local results .config/logs/h12/h123c-local.*/; passed markers .config/logs/h12/h123c-passed-*/. Pending suite count 14 (12 staged, 2 deferred); 0 new runtime suites passed. Simulated protocol verification never physical hardware acceptance.

## H12.3D — image resolution
The original missing MCR dotnet/sdk:8.0.134 tag is the confirmed local build blocker. Official registry lists the replacement ARM64 Noble base SDK 8.0.425-noble-arm64v8 and matching Playwright v1.66.1-noble-arm64; exact SDK 8.0.134 Linux ARM64 is published by Microsoft and is installed separately by the official dotnet-install script. Build assertions prevent selecting a newer SDK from latestFeature and require matching ARM64 Chromium/Playwright. Registry DNS is unavailable in managed sandbox; local build/runtime remains pending, not PASS. All 24 previous browser checks remain accepted, virtual network isolation and disposable DB guards unchanged. No new legacy execution.

## H12.3E — preflight diagnostics (2026-12-26)
The isolated Linux ARM64 image built successfully; old preflight had no output and was removed before its Docker state was recorded. Silent pre-isolation checks can exit without diagnostics; exact cause unconfirmed, no guard weakening justified. Host runner now records create/attach errors, preflight-only trace, initial identity/interfaces/default routes and evidence permissions, Docker logs/state and actual container status before owned cleanup. Full staged build-context digest matches prior build; image label and native ARM64 verified by local runner before reuse, with no automatic rebuild. Bash syntax, simulated startup failure and silent-container-exit diagnostics PASS, all 24 previously accepted checks preserved. Instrumented local runtime still required; no new browser execution.

## H12.3F — meaningfully strict network isolation
Confirmed preflight exit 2 was the sysfs exact-list assertion (bonding_masters control entry and kernel tunnel names alongside lo), not a demonstrated external-network route. Guard now uses netlink JSON for actual interfaces, link kinds, flags/operstate, address and route records across all IPv4/IPv6 tables; permits only verified inert down/addressless/unconfigured tunnel links, loopback, and after setup the exact peer veth interfaces/controlled addresses/routes. Rejects unsafe, unexpected or incomplete observations; no weakening of network-none/nonprivileged container restrictions. Initial/fixture observations saved in protected logs. 14 unit guard cases PASS, actual container not rerun. Verified original image build context and prepared narrow derived two-file COPY overlay; no unchanged SDK/browser/dependency rebuild. All 24 accepted checks remain valid; 12 adapted suites and 2 deferred remain pending.

## H12.3G — consolidated legacy runtime failures
Evidence: .config/logs/h12/h123c-local.TocoDyOd/; preflight PASS, 12/12 launched with exit 1. Prior 24 browser PASS remain baseline evidence; no partially successful legacy suite promoted to PASS.

| Suites | Evidence / classification | Staged correction or blocker |
|---|---|---|
| Sprint A (7/9) | Daily GET 200; empty DataTable lacks header (test contract); repeated inline theme CSP violation (confirmed production UI defect) | Require HTTP success, response items and corresponding visible table/empty state; move identical boot JS to same-origin external file in isolated derived image; CSP unchanged. Canonical promotion pending runtime proof. |
| Sprint C (10/34) | stale Present/login/account selectors, duplicate calendar buttons, missing Seed Worker/data, repeated login 429 cascade (test/fixture defects) | Current selectors; exact synthetic Seed Worker, General department, shift, historical punches and recompute; reuse real authenticated session only in authenticated helper, clear on logout; no rate-limit change. Remaining mapping/report/settings/etc. contracts need runtime examination. |
| Sprint D (4/8) | stale assignment and device/dashboard locators; least-privilege login timeout (test/fixture or inconclusive) | Shared CSP overlay; exact remaining failures deferred pending representative gates. RSA/owner expiry and SignalR prior passes retained as partial evidence. |
| Phase6 (11 explicit PASS, 1 FAIL then abort) | old login heading, request-renewal button no longer matches actual vendor renewal action (test contract) | current heading and vendor renewal button, download assertion unchanged. |
| H074 regression (4 PASS then abort) | obsolete rounded-2xl spotlight class; later addressless fixture unavailable by API design (test contract) | current surface-card selector; select eligible isolated interface and explicitly assert addressless peer not exposed. |
| H074 worker (0 PASS) | device fixture replies with checksum zero; worker rejects InvalidResponse (fixture defect) | compute exact protocol checksum, retain actual event/Face/device/outbox/dedupe/status assertions. |
| H09 auth, fingerprinting, verified, H094 Dahua | controlled candidate is selected source IP, intentionally excluded by discovery (fixture defect) | separate .11 candidate on exact same-namespace veth peer, .10 remains selected source; network none and guard validates both. |
| H09 discovery | addressless interface intentionally filtered by CanDiscover (test contract) | assert exclusion, select eligible .10, retain empty-scan/cancel assertions. |
| H09 incomplete | Completed rather than Incomplete; fast isolated network did not reproduce deadline (fixture/environment limitation) | pending deterministic timeout fixture; do not relax expected status. |
| Sprint E/F (not launched) | fixed host DB names, vendor server and legacy restart/onboarding assumptions | defer until isolated signed-license/vendor and owner workflows can be reproduced safely. |

Protected staged overlay deliberately leaves canonical input fingerprint unchanged. No production fix claimed shipped, no physical device acceptance claimed. Static checks: .config/logs/h12/h123g-static.E1jWi3YP/ (16 guard tests, 4 checksum vectors, syntax and 24 evidence hash validation). Targeted default three suites: sprint-a, h074-worker-attendance, h09-auth. After success, pass explicit remaining suite names to the same resumable runner. Existing image verified by full context digest and label/architecture; new overlay only COPY, no dependency rebuild. All 14 remaining legacy suites remain unaccepted. No H12.4.

## H12.3H — stabilization checkpoint
Latest protected evidence .config/logs/h12/h123c-local.S29mHQW6/: Sprint A 9/9 PASS, including daily attendance and no console errors; exit 0, suite-complete marker hashes, exact runtime image and network-none/nonprivileged settings verified. Previous visual/onboarding/RBAC 24/24 retained (33 accepted total). H09 Auth four successful observations retained only as partial evidence. H074 Worker timeout 60s (h074-worker-attendance.mjs:33:57, Fixture Worker heading); worker.log repeated InvalidResponse “Set the device time zone before importing attendance.” H09 Auth timeout 20s (h09-auth.mjs:134:66, “Authentication verified (read-only).”); API log POST authenticate 200, response outcome not established. Both exit 1. No assertions weakened or further runtime attempts.

Canonical source now loads exact validated synchronous external theme-init.js; no CSP policy changes. Isolated Vite build in .config/logs/h12/h123h-checkpoint.xCmgbq7d/dist matches every one of 13 files in previously validated image artifact. Original frontend/dist intentionally retained for historical acceptance hashes and cached harness; next deployment must build canonical source. Protected checkpoint validates canonical source snapshot and prior evidence; historical context digest, derived image identity and Sprint A marker preserved (byte/mode-equivalent overlay, marker migration static PASS). No new browser execution or claim of current full-suite acceptance. Remaining 11 adapted suites plus Sprint E/F = 13 outstanding; see PLAN.md for future acceptance planning. H12.3 PARTIAL.

### H12.4A live reporting observation — 2026-12-27
User confirmed macOS Chrome monthly UI/PDF and WPS Office XLSX show identical monthly totals (7 recorded, 2 present, 5 absent, 1 late, 81 work minutes, 24 overtime minutes). This does not close H12.3 browser acceptance: previously accepted 33 checks remain historical; 11 adapted suites and 2 licensing suites remain pending. No new browser execution by the agent. Live screenshots and reports stay local.

## H12.3I — current-source isolated remaining regression (2026-12-27)

**PARTIAL / Docker runtime blocked.** Prior 33 accepted explicit browser checks remain historical: visual 14, onboarding 6, RBAC 4, Sprint A 9. Reverified protected evidence hashes, exact Sprint A marker, visual log/result/fixture, previous 24 evidence contract, and 25 DR file hashes. Current dist differs (lazy routes/branding/report/licensing changes); do not relabel historical results as current source. No security or DR runtime repetition.

New runner `tests/h12-harness/browser/run.sh` verifies the exact accepted legacy browser image and current H12.7A runtime image; current frontend is built separately from historical dist, narrow local Docker overlay uses cached immutable runtime artifacts, existing curated browser test context and isolated synthetic per-suite DB/credentials, no external network or live device access. Checks exact historical context and guard-overlay digests. Full source/harness key, exact runtime image and per-suite hashed receipt protect resumption; only fully passed suites can resume, no skipped/failing check accepted. Run all 13 outstanding suites (Sprint C/D, Phase6, H074 regression/worker, H09 discovery/auth/fingerprinting/incomplete/verified, H094 Dahua, Sprint E/F) and a targeted current-source suite. Sprint A not repeated.

- H074 worker: explicitly set fixture device IANA timezone Asia/Karachi; retain live event/actual worker/dedupe/outbox/state assertions. H09 auth: exact current success dialog wording and successful actual HTTP outcome required; no weaker result/longer timeout. Sprint D: current explicit assignment/card/protocol/KPI selectors, RBAC users with explicit scoped permissions, current unauthorized route/account menu. H09 incomplete: controlled pause/resume of exact owned isolated API while real scan is pending, across existing deadline; original Incomplete and UI partial-results assertions retained, no production timeout changes. This tests scheduler interruption, not physical LAN acceptance.
- Sprint E/F staging migrates unsafe fixed host DB/process/key assumptions to fresh isolated DB, owned PID lifecycle, real vendor signed files, authenticated license status/request/import, anonymous/non-admin denial and pre/post-bootstrap limiter expectations. Legacy expiry simulations run before enrollment; after explicitly reviewed synthetic enrollment, actual owner renewal and tampered claim failure are checked in UI. Installer source guards retained. This staged migration is not yet runtime-proven.
- Current-source target: lazy protected pages, backup policy/restore notice, pinned/unpinned hostname registration, scoped Admin/User/photo access and direct route denial, responsive dashboard and revoked session; report PDF/XLSX and real worker/live observation remain in legacy suites. Actual production UI defect corrected: IntegrityInvalid now displays distinct owner recovery heading/warning and no ordinary renewal form. No changes to backend enforcement. Additional compatibility defects may be exposed by runtime.
- Static evidence `.config/logs/h12/h123i-static.M0EGzGNA/`: TypeScript PASS, isolated Vite build exit 0 (2.35s), source JS, Python and Bash syntax + staged exact-context validation PASS; git whitespace clean. Managed Docker preflight exit 2 at `.config/logs/h12/h123i-local.z5nD8Iyn`, no containers/suites launched. New browser runtime PASS 0; all 13 legacy suites and targeted current-source suite pending. Partial attempts retained. Exact Mac command: `cd ~/Desktop/attendenceoffline && /bin/bash tests/h12-harness/browser/run.sh`. Do not use legacy live-cloning launcher; do not start H13 or change live data/license/app.

## H12.3J — consolidated remaining browser recovery (2026-12-27)

**PARTIAL.** Evidence `.config/logs/h12/h123i-local.nPkRAUCR`: H09 Auth 14, Fingerprinting 13, Incomplete 2, Sprint F 22 = **51 current-source explicit accepted checks**. Verified each receipt/image ID, all receipt file hashes, exit 0/no OOM, isolation, suite-complete, exact source key `a3a26ec5f9b6e0bd151dc15b02a46ba03f6af9bf930ff1235265253c928d68af`, original curated context and exact result lines. The earlier 33 checks remain historical (total 84 distinct accepted observations, not one full current regression). No successful suite repeated. Ten failing containers exited 1; partial passes within them are diagnostic only.

| Suite | Exact failure / classification | Targeted recovery |
|---|---|---|
| H074 worker | Worker imported one punch, browser showed employee but not Face; invalid synthetic fixture. Current decoder expects verification byte/status 15=face and direction/punch 0=in; old fixture had status 0 and punch 3 (password/in), generated UTC wall time for Asia/Karachi device. | Explicit fixture record Face/in and device-local reference time; scope UI assertion to spotlight; retain no-refresh, dedupe/outbox/device status and add stored verification/direction assertion. |
| Sprint C | Employee create/assign: unscoped General matched three elements; outdated locator. Other observed passes include daily/monthly, report PDF/XLSX and credentials. | Assert General in exact newly created employee row. |
| Sprint D | RBAC direct route correctly reached standalone unauthorized page, then tried nonexistent header account menu; outdated selector. | Use actual page's Sign out action; retain unauthorized status, API 403 and scoped Guard checks. |
| Phase 6 | Logout tried old named account and menuitem, caught errors; outdated selectors. | Current User account button and Sign out button, no swallowed click errors, require login redirect. |
| H074 regression | Photo preview exact label matched paragraph and definition; selector ambiguity. | Scope to metadata definition; scan completion uses unchanged 65s coordinator deadline plus polling latency, no production timeout increase. |
| H09 discovery | After toggling off/on, draft remains unsaved and Scan devices correctly disabled; invalid prerequisite. | Save actual UI policy, require PUT success, then scan; wait for exact Completed within existing coordinator bound plus polling latency. Retain empty result/diagnose/cancel assertions (SKIP still fails suite acceptance). |
| H09 verified | Two exact Protocol verified badges, strict-mode ambiguity. | Require both observed candidate/protocol verification badges and retain approval/persistence checks. |
| H094 Dahua | Auth dialog waited obsolete success wording; selector/assertion mismatch, HTTP outcome not independently established from 200 alone. | Same exact current dialog wording as accepted H09 Auth and require actual response succeeded for both positive submissions. Retain negative credentials/rate-limit/registration checks. |
| Sprint E | Vendor loopback server served attendance SPA assets from API working directory, vendor heading timeout; second scenario missing generated gui.lic is cascading fixture/environment failure. | Include exact project-owned vendor HTML only in isolated vendor server wwwroot, launch from vendor directory, verify HTTP root heading before browser. Existing RSA/vendor tests unchanged; remaining RSA flow not runtime-proven. |
| Current source | Pinned registration HTTP 201 then Node Fetch Response.ok() TypeError; assertion API misuse. | Use boolean Response.ok for all native Fetch calls; maintain denial, media, responsive, RBAC and revocation assertions. |

No confirmed production application defect established from these failures; targeted recovery is harness-only, no backend/frontend source change, no vendor protocol or security control change. Cached prior exact image `sha256:3c3256d2673189a0c40733469ad13c07e45e2d2a3278bf86212c6fe29065f3ca` is the sole recovery parent; overlay only changed failed-suite scripts, isolated runtime and vendor HTML; no frontend rebuild or dependency install. Old source key and accepted suite receipts unchanged. Separate recovery key and per-suite exact-image receipts; shared prior runner lock prevents concurrent execution, owner-tagged cleanup and protected diagnostics retained. No automatic skip of failed checks or acceptance for partial passes.

Static evidence `.config/logs/h12/h123j-static.8J3otRZS`: exact source/context verification, staged JS/Python/Bash syntax and offline wire byte/parser check PASS; git whitespace PASS. Managed Docker preflight `.config/logs/h12/h123j-local.wtep14nw` exit 2, no containers launched. **New recovery runtime PASS 0; all ten suites pending**, including any later failures not reached by prior attempts. Exact Mac command: `cd ~/Desktop/attendenceoffline && /bin/bash tests/h12-harness/browser-recovery/run.sh`. If cached image missing, restore exact image instead of silently rebuilding unrelated dependencies. Preserve all previous wider security/DR/physical/Windows gates. No live data/app/device, Git mutation or H13.

## H12.3K — final discovery recovery (2026-12-27)

**PARTIAL.** Verified immutable H12.3J run `.config/logs/h12/h123j-local.40udaIJs`, source/recovery fingerprints, exact image, nine per-suite receipts, file digests, isolated exit 0/no OOM and explicit check counts:

| Suite | Accepted checks |
|---|---:|
| H074 worker attendance | 2 |
| Sprint C | 34 |
| Sprint D | 8 |
| Phase 6 | 20 |
| H074 regression | 14 |
| H09 verified protocol | 5 |
| H094 Dahua | 14 |
| Sprint E | 3 |
| Current-source compatibility | 7 |
| **Newly accepted** | **107** |

Prior H12.3I 51 current-source checks verified, plus 33 historical checks preserved: **158 current-source explicit observations + 33 historical = 191 accepted observations**, not a single full current-tree regression. No successful suite repeated. Current-source smoke and Sprint E/F are accepted for the recorded isolated contract; wider physical/Windows checks remain separate.

Only H09 discovery remains: eight intermediate passes are diagnostic, not accepted. Exact failure was the retired `Quick Actions` heading after returning to Overview; dashboard and diagnose HTTP responses were 200. Classification: obsolete assertion, no confirmed application defect. New harness-only overlay requires selected Overview, visible Fleet availability and Synchronization activity headings, and actual successful cancellation POST plus exact Cancelled result (no skip/catch). Preserves all ten check names and existing time bounds. No app source changed.

Original recovery key `19c98fe8755135c20a2683df4e1a2f417df42b36e1a7f83667702d052872b529`, image `sha256:a806f8e9f1e4cfef9b84ba17590225787c95be85b28cc497bb9d1e9f1be8d1b7` preserved. New separate overlay/receipt, shared lock, no dependency rebuild, exact parent, network-none synthetic DB, protected diagnostics. Static stage and syntax validation PASS: `.config/logs/h12/h123k-static.SKpqFgpA`. Managed Docker preflight blocked (exit 2): `.config/logs/h12/h123k-local.n6dDXBQv`; zero new accepted runtime checks. Cancellation runtime remains unverified. Run only:

```bash
cd ~/Desktop/attendenceoffline && /bin/bash tests/h12-harness/browser-final/run.sh
```

Require all ten explicit PASS lines and valid receipt before acceptance; preserve the other 191 observations regardless of outcome. If exact image is missing, restore it rather than silently rebuilding. No production interaction.

## H12.3 final acceptance — 2026-12-27

**PASS for the verified configured browser acceptance scope.** Final protected run `.config/logs/h12/h123k-local.XIBXf7lt` and exact receipt verified: final key `e0bc0b5a3b44d2e81137612a7f428d8b56be9c0dc8c4dd7ca024462ee32d1916`, image `sha256:ef28b7225c6f9a6348caeb874c2421a17d13f73cbdf79262ff853d2d774a2b1f`, all receipt file hashes, exit 0/no OOM, network-none/nonprivileged isolation. H09 discovery **10/10**, including successful Overview return and cancellation; no partial observations counted.

| Current-source configured suite | Accepted observations |
|---|---:|
| H09 Auth | 14 |
| H09 Fingerprinting | 13 |
| H09 Incomplete | 2 |
| Sprint F | 22 |
| H074 Worker attendance | 2 |
| Sprint C | 34 |
| Sprint D | 8 |
| Phase 6 | 20 |
| H074 regression | 14 |
| H09 verified protocol | 5 |
| H094 Dahua | 14 |
| Sprint E | 3 |
| Current-source compatibility | 7 |
| H09 discovery | 10 |
| **14/14 suites** | **168** |

Historical evidence reverified separately: visual 14, onboarding 6, RBAC 4, Sprint A 9 = **33**. Total **201 accepted observations** (168 current-source, 33 historical); no successful runtime tests repeated. Source/image/receipt verification retained across the three current-source runs, rather than treating them as a single new full regression. Supersedes all prior pending browser counts. Physical device acceptance, broader security/DR/performance and Windows deployment gates remain separate. No unrestricted production-readiness claim.
