# H09 — Progress

## H09.1 (Discovery UI & Navigation Stabilization) — COMPLETE

- Device Control Center `Discover` and `Network` tabs now render the real discovery workflow
  (no more placeholder panels or circular navigation).
- Fixed the `NetworkDiagnosticsController` `DeviceAddress` JSON binding (was `IPAddress?`, every
  request 400'd) and recommended-address string serialization.
- Added browser tests (`frontend/e2e/h09-discovery.mjs`) and controller regression tests.
- Checkpoint commit: `feat: stabilize device discovery navigation and network diagnostics`.

## H09.2 (Intelligent Multi-Interface Network Discovery) — IN PROGRESS

Implemented:

- Multi-port TCP probe registry (4370, 80, 443, 8000, 8080, 37777) with `ProbeOutcome`
  classification (connected / refused / timeout / unreachable / cancelled).
- Layered pipeline: eligible interfaces → bounded scopes → passive neighbor/ARP evidence →
  registered-device prioritization → bounded active probing → dedup → candidate publishing.
- Cross-platform neighbor-table provider (`ip -4 neigh` / `arp -a`) with safe argument-array
  process invocation and graceful failure.
- Extended candidate model: MAC, open ports, evidence sources, protocol hints, reachability,
  subnet, first/last seen, suggested action, and candidate states
  (`KnownRegisteredDevice`, `UnreachableKnownDevice`, `IdentificationPending`).
- Scan safety limits: 256 addresses, 16 concurrent probes, 800 ms probe timeout, 60 s deadline,
  3 s network-change debounce, 60 s default interval, no overlap, no public scanning.
- Frontend: candidate table shows MAC, open ports, reachability, subnet and classification;
  filters for all / possible-biometric / registered / unreachable.
- Unit tests for scope, limits, probe outcomes, dedup, known-device prioritization, cancellation,
  concurrency, and neighbor-table parsing.

Deferred (documented in `docs/h09-protocol-support.md`):

- ZKTeco UDP/broadcast discovery, Hikvision SADP, mDNS, SSDP, ONVIF WS-Discovery — pending
  validated fixtures/documentation.
- Protocol identification and compatibility verification — H09.3.

Not started:

- H09.3 fingerprinting, H09.4 adapters, H09.5 network mutation, H09.6 wizard, H09.7 reconnect.

## H09.3 (Device Fingerprinting & Protocol Identification) — PARTIAL

Implemented:

- Deterministic evidence-based fingerprinting pipeline (`DeviceFingerprintingService`).
- Read-only ZKTeco TCP identification reusing `ZKTecoDriver` (no key guessing; auth-required
  reported separately).
- Read-only Hikvision ISAPI identification reusing `HikvisionDriver` (safe XML, no redirects,
  TLS validation preserved).
- Extended candidate/evidence model with sources and `Observed`/`Inferred`/`Verified` kinds.
- Identification API: `POST /api/v1/devices/discovery/identify` with destination validation,
  AdminOnly policy and a concurrency gate.
- Frontend: per-candidate **Identify** action and fingerprint display (state, confidence,
  manufacturer/model, protocol, auth requirement, next action).
- Offline MAC OUI seam (`IMacOuiProvider`); default returns null (no bundled DB).
- Unit + integration tests for classification, provider mapping, authorization and validation.
- Focused fingerprinting browser test (`frontend/e2e/h09-fingerprinting.mjs`) with a controlled
  local HTTP fixture producing a non-empty candidate; identification rejects it as unsupported,
  never verified.
- Scan deadlines now preserve partial candidates and report the scan as `Incomplete` instead of
  `Completed` (no false "exhaustive" claim).

Deferred:

- Hikvision SADP, ZKTeco UDP/broadcast discovery (proprietary, no validated wire fixtures).
- Automatic reconnection / address migration (H09.7).

## H09.3.1 (Fingerprinting Completion & Security Stabilization) — PARTIAL

Resolved:

- mDNS, SSDP and ONVIF WS-Discovery providers implemented and wired into DI + coordinator
  (interface-bound, bounded, source-validated, deduplicated, provider budget).
- Offline MAC OUI local import (`LocalMacOuiProvider`, MA-L/MA-M/MA-S, longest-prefix,
  locally-administered rejection); no bundled database, no network lookup.
- Stable identity foundation (`StableDeviceIdentity`) with deterministic matching; no address mutation.
- Identification rate limiting (per-destination, per-admin, global concurrency) + short-lived cache.
- Evidence panel, retry identification, export sanitized diagnostics, authentication requirement
  hint, capability/limitation display in the discovery UI.
- Simulated transport fixtures: ZKTeco TCP framing and Hikvision HTTP/XML (valid, invalid, auth,
  XXE, redirect, timeout).
- Discovery browser cancellation check is now deterministic (test-only probe delay); 10/10 checks.

Remaining:

- Proprietary providers deferred (documented blockers).
- Physical hardware acceptance pending.

## H09.3.2 (Final Fingerprinting Stabilization) — software scope complete

- Dedicated authentication workflow: `POST /api/v1/devices/discovery/authenticate` + protocol-specific
  UI dialog (ZKTeco key, Hikvision username/password), read-only verification, no credential
  persistence/caching/leakage, rate-limited, server-chosen port.
- Identification progress: honest operation-level `stage` (no fake timers); final stage returned.
- Compatibility semantics corrected: handshake → `ProtocolVerified`, never `CompatibleAttendanceDevice`;
  attendance retrieval is labelled adapter-supported, not device-verified.
- Security: server-observed evidence precedence, probe-delay restricted to `Testing`, OUI invalid
  import cannot destroy existing database.
- Fixture coverage extended: ZKTeco auth success/rejected; Hikvision Basic-auth success/rejected;
  existing invalid/XXE/redirect/timeout cases.
- Browser acceptance: 10 discovery + 10 fingerprinting + 8 authentication checks (28 total, no skip).

Remaining (accepted external limitations): proprietary SADP/ZKTeco-UDP discovery, bundled OUI DB,
physical hardware acceptance, final Windows installer acceptance.

## Physical verification

Pending. No physical hardware (ZKTeco K50, AM-branded terminal, Hikvision terminal) has been
tested. All automated tests use simulated providers and protocol fixtures, never real networks.

## H09 continuation (2026-12-25) — PARTIAL

- Reviewed and preserved the existing uncommitted H09.3.2 browser and hardware fixtures. Corrected authentication selection using the evidence of the challenged protocol (not the first attempted protocol), removed credential-bearing mutation caching, displayed API rate-limit feedback, shared destination rate limits across verification actions, disposed identification HTTP clients, and clarified incomplete results.
- Browser acceptance now fails instead of skipping missing fixture prerequisites; diagnostic download is checked after both valid and invalid credential submissions. The H09 test harness avoids killing unrelated processes.
- H09.4: preserved the existing ZKTeco/Hikvision factory aliases, consolidated dispatch and added explicit unsupported-vendor/OEM rejection tests. Exact approved adapter requirements/validated vendor SDKs and wire fixtures are not available; no new vendor compatibility is claimed.
- Pinned .NET 8.0.134 solution build and frontend production build passed; runtime and browser acceptance remain blocked by managed sandbox socket restrictions (VSTest and PostgreSQL). See TASK_STATE.md for final logs and next action. No physical verification.

## H09.4 reconstructed scope (2026-12-25) — PARTIAL

The user supplied the reconstructed acceptance checklist, superseding the earlier missing-scope note. A Dahua CGI access-record-only adapter is implemented and integrated into discovery, authentication, registration, capability display and durable synchronization. No door event is inferred to be an attendance punch. Shared HTTP transport preserves ZKTeco/Hikvision paths and fails closed on unexpected protocol data. Six other vendors/OEM remain deferred for documentation, SDK/licensing, model/firmware and protocol evidence. See the researched matrix and TASK_STATE.md for actual test results and blockers. Physical verification remains pending for every vendor.

### H09.5 — fleet management (implementation checkpoint)
User authorization superseded the earlier temporary restriction. See [H09.5 fleet management](h095-fleet-management.md) for implementation, limitations and focused verification. H09.3–H09.4.2 outstanding vendor and runtime acceptance remains in backlog. H10 is not authorized.
