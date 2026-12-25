# H09 — Security and Privacy

## Enforced controls

- **RBAC**: discovery, identification and settings endpoints require the `AdminOnly` policy.
- **Destination validation**: identification accepts only private/link-local IPv4 addresses inside
  the selected interface's authorized subnet. Public addresses, loopback, and addresses outside
  the subnet are rejected (`400`).
- **Interface scope**: probes bind to the interface's source address (`TcpClient` local endpoint).
- **Bounded work**: 256 addresses, 16 concurrent probes, 800 ms per-probe timeout, 60 s scan
  deadline, 3 s network-change debounce, 60 s background interval, no overlapping scans.
- **Identification concurrency gate**: at most 2 concurrent read-only identification requests;
  excess requests receive `429`.
- **No credential guessing**: no default passwords, no communication-key guessing, no
  brute-force. Discovery/identification never authenticates automatically.
- **Safe parsing**: Hikvision ISAPI XML uses `DtdProcessing.Prohibit`, `XmlResolver = null`, and
  a 2 MB document cap. JSON parsing is bounded.
- **No redirects to unauthorized destinations**: `AllowAutoRedirect = false`.
- **TLS validation preserved**: certificates are never globally bypassed.
- **No public-network scanning** and no internet dependency.
- **No external telemetry**: MAC addresses, serial numbers, employee records and network
  diagnostics are never uploaded.
- **Firewall/routing/DHCP/Wi-Fi**: never silently modified.

## Redaction

- Identification responses never include credentials, authentication headers, biometric
  templates or employee data.
- Evidence values are limited to non-secret metadata (port numbers, MAC, protocol, firmware).

## Identification rate limiting (H09.3.1)

- Per-destination: 8 identification starts per minute.
- Per-administrator: 20 identification starts per minute.
- Global concurrency: 2 simultaneous read-only identifications.
- Short-lived bounded evidence cache (2 minutes, 512 entries) deduplicates repeated identical
  requests without repeated handshakes.
- Limits return HTTP 429 with `Retry-After`; rate-limit state is bounded and pruned.
- Destinations are re-validated (private/link-local within the selected interface subnet) before
  any connection; client-provided manufacturer/protocol/capability claims are ignored. Server
  evidence (open ports and handshakes) is used.

## Discovery source validation

Standards-based discovery (mDNS/SSDP/ONVIF) validates each response source as a private or
link-local RFC1918 address inside the scanned interface's subnet before accepting it. Advertised
LOCATION and XAddrs are recorded as evidence and never fetched by discovery.

## Offline MAC database

The MAC OUI database is imported locally by an administrator (validated CSV, max 5 MB) and never
uploaded; lookups are offline and return a manufacturer hint only.

## H09.3.2 security hardening

- Identification prefers server-observed scan evidence (ports, MAC) over client-supplied values and
  ignores client-provided manufacturer/protocol/capability claims. The handshake port is server-chosen
  from the observed candidate, never an arbitrary client port.
- `ATTENDANCE_DISCOVERY_PROBE_DELAY_MS` is honored only when `ASPNETCORE_ENVIRONMENT` is `Testing`,
  so it cannot degrade production scanning.
- Authentication uses the same destination validation and rate limits; credentials are never
  persisted or cached and never appear in responses, logs or diagnostic exports.
- MAC OUI import rejects files with no valid entries **before** replacing the stored database, so an
  invalid import cannot destroy an existing valid database. The database is written atomically and
  loaded on startup (persists across restarts). Import is AdminOnly and local-only.

## Audit

Device registration and credential changes remain audited by the existing services; discovery
scan state is persisted by the existing `BackgroundDiscoveryService` flow.
