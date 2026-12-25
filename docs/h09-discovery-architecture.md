# H09 — Universal Biometric Device Discovery Architecture

## Purpose

Discover reachable biometric terminals on authorized local networks without requiring a
photograph, a visible manufacturer logo, a known IP address, or a preselected protocol.
Discovery gathers **evidence**; it never proves protocol compatibility on its own. Protocol
fingerprinting and verification belong to H09.3.

## Layered pipeline

The `BoundedNetworkDiscovery` provider runs one layered pass per scan:

1. **Enumerate eligible interfaces** — `INetworkInterfaceMonitor.GetActiveInterfaces()` returns
   only operational interfaces. `NetworkDiagnosticsController` and the discovery engine filter to
   Ethernet/Wi-Fi; loopback, VPN, Docker, virtual and tunnel interfaces are excluded from
   automatic scope collection unless explicitly authorized.
2. **Calculate authorized scopes** — private (RFC1918) and IPv4 link-local subnets only. Public
   and multicast addresses are rejected. A `/8`, `/12` or `/16` is bounded to at most 256 host
   addresses. Link-local scans never walk the full `169.254.0.0/16`; they stay on the current `/24`.
3. **Collect passive candidates** — `INeighborTableProvider` reads the OS ARP/neighbor table
   (`ip -4 neigh` on Linux, `arp -a` on macOS/Windows) through argument-array process invocation
   (never a shell). Permission failures and unavailable commands degrade to an empty result.
   Stale ARP entries are evidence of presence, not proof of current connectivity.
4. **Prioritize previously registered devices** — `IKnownDeviceAddressProvider` supplies the IPv4
   addresses of registered devices; they are probed first and reported as
   `KnownRegisteredDevice`/`UnreachableKnownDevice`.
5. **Bounded active discovery** — multi-port TCP probing (see below) with a single global budget.
6. **Collect evidence** — open ports, TCP outcomes, MAC, neighbor source.
7. **Deduplicate** — one candidate per address; richer evidence (registered > neighbor > subnet
   probe) wins.
8. **Publish** — the coordinator exposes `GetScanResults()`; `BackgroundDiscoveryService` persists
   scan state and emits approval notifications for possible biometric candidates.

## Port probe registry

TCP ports probed (as discovery hints, never as proof): **4370, 80, 443, 8000, 8080, 37777**.

Each probe returns a `ProbeOutcome`: `Connected`, `Refused`, `TimedOut`,
`NetworkUnreachable`, `HostUnreachable`, `Cancelled`, or `Unknown`. A port is a hint only — an
open `4370` does not prove a ZKTeco protocol, an open `80` does not prove Hikvision ISAPI.

## Scan safety limits

| Limit | Value |
|---|---|
| Unique candidate addresses per scan | 256 |
| Concurrent probes | 16 |
| Total probes (addresses × ports) | bounded by 256 × port count |
| Per-probe timeout | 800 ms |
| Overall scan deadline | 60 s |
| Network-change debounce | 3 s |
| Default background interval | 60 s |

No overlapping automatic scans (the coordinator holds a single scan lock). No automatic public-IP
scanning. No unknown-device auto-registration. Known devices, fresh neighbor entries and protocol
hints are probed before generic subnet probing.

## Candidate model

Each `NetworkCandidate` exposes: IP address, MAC (when available), interface name/id, subnet,
evidence sources, observed open ports, protocol hints, reachability
(`Reachable`/`Unreachable`/`Unknown`), first/last observed time, verification state, and a
suggested next action.

Candidate states:

- `UnverifiedNetworkDevice` — unverified network candidate.
- `UnverifiedBiometricCandidate` — possible biometric candidate (e.g. port 4370/37777 open).
- `KnownRegisteredDevice` — previously registered and reachable.
- `UnreachableKnownDevice` — previously registered but not reachable on a probed port.
- `IdentificationPending` — reserved for H09.3 protocol identification.

## Fingerprinting integration (H09.3)

Discovery output (candidates with open ports and hints) feeds the fingerprinting pipeline described
in `docs/h09-device-fingerprinting.md`. Protocol verification reuses the existing ZKTeco/Hikvision
drivers; it never infers compatibility from an open port or MAC OUI alone.

## Operating-system support

| OS | Interfaces | Neighbor/ARP |
|---|---|---|
| Windows x64 (customer) | Ethernet + Wi-Fi | `arp -a` |
| macOS (development) | Ethernet + Wi-Fi | `arp -a` |
| Linux (tests) | Ethernet + Wi-Fi | `ip -4 neigh` |

Windows direct Ethernet with APIPA (`169.254.0.0/16`) is supported on a bounded `/24` scope.
A device on an unknown subnet cannot always be discovered; the page reports incomplete coverage
rather than claiming success. Automatic IP/routing/firewall changes are out of scope (H09.5).

## Incomplete scans

If the scan deadline (60 s) or cancellation interrupts probing, the candidates found so far are
preserved and the scan state is reported as `Incomplete` (never `Completed`). A completed scan is
the only state that claims the planned probes all ran.

## Standards-based discovery providers (H09.3.1)

- **mDNS** (RFC 6762/6763), **SSDP** (UPnP M-SEARCH) and **ONVIF WS-Discovery** (SOAP Probe) run
  per authorized interface after the bounded TCP batch. Each is interface-bound (source address)
  and contributes candidates with protocol-hint evidence only.
- They share the overall scan deadline (65 s) and a 16-call concurrency cap. Each has a short
  per-protocol timeout (1.2–1.4 s) and bounded response counts and sizes.
- Response source addresses are validated as private/link-local within the scanned interface
  subnet. Advertised LOCATION and XAddrs are never fetched by discovery.
- Provider results merge into the candidate table, deduplicated by (address, interface).
- A test-only hook `ATTENDANCE_DISCOVERY_PROBE_DELAY_MS` (default 0) makes cancellation deterministic
  in browser tests; it is never set in production.

## H09.4 extension

`IProtocolIdentificationProvider` supplies adapter registration brand/transport and evidence-bound port; existing `IDeviceDriver`/factory and `DeviceCapability` provide capability-aware dispatch. The shared bounded HTTP client serves Hikvision ISAPI and Dahua CGI. No second discovery engine, credential store, event processor or checkpoint infrastructure was introduced. Access events are distinct from attendance punches; unsupported writes, snapshots, push and SDK-only protocols are never successful placeholders. Multiport verification only attempts observed ports (HTTPS preferred), and authorization plus observed-port intersection are revalidated before authentication/registration. The existing synchronization service handles supported streams and retains the cursor when a supported stream fails.
