# H09 continuation — approved scope

Branch: `feature/smart-device-discovery`; preserve the existing uncommitted H09 implementation.

- H09.3: finish automatic fingerprinting and remaining browser/fixture acceptance for authentication, verified protocol, incomplete scan, rate limits, verified registration and credential-free diagnostic export; oversized Hikvision, malformed JSON and TLS certificate rejection fixtures (already present in existing uncommitted hardware tests). Preserve read-only verification, authorized destinations and honest capability semantics.
- H09.4: multi-vendor adapters, preserving ZKTeco and Hikvision. Prior conversation recovered target vendors: ZKTeco, Hikvision, Dahua, Anviz, Suprema, eSSL, Realtime, Nitgen and AM/OEM. The reconstructed acceptance checklist below is approved. The compatibility matrix distinguishes supported adapters from vendors without validated SDKs/protocols/model/firmware. No fabricated adapter or compatibility claim.
- Sources: user H09 continuation request, `docs/h09-progress.md`, `docs/h09-device-fingerprinting.md`, `docs/h09-device-compatibility-matrix.md`, `docs/h09-protocol-support.md`, `docs/h09-security-and-privacy.md`.
- Gates: targeted fixtures and H09 browser suites, solution build/full unit and integration tests, frontend type/build and existing regression scripts where runnable. Record external blockers rather than weaken gates. Physical hardware acceptance is separate; SADP/ZKTeco broadcast and OUI redistribution remain deferred per docs.

## Approved H09.4 reconstruction (2026-12-25)
The user's complete H09.4 prompt supersedes the scope-recovery limitation above. Research all nine named vendors, document model/firmware/platform/licensing/protocol and per-capability evidence, implement documented adapters in the existing DAL, integrate identification/registration and capability-aware synchronization and UI. Mandatory acceptance includes protocol/auth/error fixtures, supported/unsupported UI, normalization/dedup/checkpoints/recovery/quarantine, credential-safe exports, Windows/macOS build and full regression. No physical claims, proprietary distribution or cloud dependencies.

## H09.4.2 (user-approved)
Implement technically feasible documented local vendor adapters, explicit extension points for blocked SDKs, targeted fixtures and incremental compilation only. Full integration/browser/Windows/full regression deferred.

## H09.5 (explicitly approved 2026-12-25)
Supersedes the temporary H09.5 restriction. Extend the existing offline device center: actual fleet metrics, capability-aware operations, per-device scheduling, durable synchronization history and recovery, health diagnostics, persistent alerts, accessible responsive UI and credential-safe exports. Preserve H09.3–H09.4.2 and vendor/runtime backlog. Focused compilation, TypeScript and targeted tests only; full regression deferred. No commit/reset/merge/push or H10.

## H10 (explicitly approved 2026-12-25)
Supersedes H10 prohibition: secure development key rotation, reuse profile photos and notifications, capture only explicitly linked documented event images, local retention/RBAC, live timeline and focused compilation/tests. Full regression, browser and Windows publish deferred. No H11 or commit/reset/merge/push.

## H11 — active phase (explicitly approved 2026-12-25)
Premium enterprise UI/UX across existing shell, dashboard, workforce, attendance, device control, reports, settings and auth/licensing workflows. Retain existing API contracts, RBAC, licensing, evidence semantics and offline stack. Shared responsive light/dark tokens, accessible keyboard interactions, lightweight motion, factual data charts and isolated synthetic visual fixtures only. Focused build/tests, visual checks only when runtime is authorized and isolated migration prerequisites are satisfied. Full regression assigned to H12, not authorized yet. Preserve working tree; no commit/reset/merge/push.

## H11.1 — active runtime stabilization and visual acceptance (explicitly approved 2026-12-25)
Feature freeze: only confirmed runtime/visual defects, isolated fixture coverage and verification tooling. Preserve existing work. Back up local `attendance_dev` before migration, restore into a disposable local database, verify current migration history and preserved core rows, and apply only after successful rehearsal. Restart existing launcher with rotated development JWT and verify PostgreSQL/API/Worker/SPA and real development login/session. Existing browser-only synthetic demo must remain isolated and read-only; verify populated dashboard, workforce, attendance, fleet, sync history, notifications and reports without actual hardware, unsupported leave metrics or biometric evidence. Check light/dark, responsive, navigation, loading/empty/error, licensing and photo access; capture representative synthetic screenshots. Stop at sandbox/runtime blockers and supply exact authorized local steps; no full regression, H12, commit, reset, merge or push.

## H11.3 — active hardware connectivity hotfix (explicitly approved 2026-12-25)
Feature freeze. Fix interface authorization, actual IPv4 masks and multi-address subnet diagnostics, bounded authorized target selection, source binding, progress/cancellation/deadline and conservative settings polling. Focused regression/build/typecheck only; physical ZKTeco verification requires actual local evidence and operator credentials. No H12, device configuration changes, reset, commit, merge or push.

## H11.4 — active physical ZKTeco compatibility hotfix (explicitly approved 2026-12-25)
Feature freeze. Resolve Reason 7 and legacy wire encoding, bounded credential-aware TCP/UDP read-only verification, inferred registration prefill, focused regression and exact operator diagnostics. No device writes, actual hardware claims, H12, commit/reset/merge/push.

## H11.5 — active physical attendance retrieval and mapping hotfix (explicitly approved 2026-12-25)
Feature freeze. Correct documented ZKTeco TCP table transfer, fail-closed attendance parser, timezone and durable cursor handling, explicit administrator-authorized per-device identity mapping, idempotent historical replay and existing outbox delivery. Focused tests/build only; actual ZLM60_TFT punch, employee/time/persistence/live/dedupe require operator evidence. No device writes, database reset, commit/reset/merge/push or H12.

## H11.6 — active physical attendance ingestion and quarantine recovery (explicitly approved 2026-12-25)
Feature freeze. Inspect actual local evidence read-only where permitted; distinguish prior unresolved quarantine from imported duplicates, reuse exact scoped identity resolver and corrected metadata for authorized idempotent reprocessing, preserve original evidence and audit, verify focused tests/backend/frontend and document physical acceptance. No H12, reset, commit, merge or push.

## 2026-12-25 checkpoint — physical ZKTeco validation
Operator confirmed attendance retrieval, correct employee mapping, fingerprint check-in/check-out and working-hours calculation on the physical ZLM60_TFT (firmware 6.60). Local aggregate worker logs corroborate successful imports, quarantine recovery and repeat deduplication. Keep physical evidence distinct from independent database/browser verification. Complete controlled physical timestamp/direction comparison, live event delivery, restart/reconnect and multi-user/device isolation acceptance before release. Vendor-specific physical acceptance and the deferred full regression suite remain H12 work; H12 is not started. Checkpoint only on the feature branch; no merge or production release.
