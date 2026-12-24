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

## Physical verification

Pending. No physical hardware (ZKTeco K50, AM-branded terminal, Hikvision terminal) has been
tested. All automated tests use simulated providers and protocol fixtures, never real networks.
