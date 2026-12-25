# H09 — Protocol Discovery Support

This document records actual discovery-provider support and separates it from protocol
compatibility, authentication, and attendance synchronization.

## Active discovery provider (implemented)

| Provider | Status | Notes |
|---|---|---|
| `BoundedNetworkDiscovery` (multi-port TCP) | Implemented | Probes 4370, 80, 443, 8000, 8080, 37777. Produces candidates with open-port evidence and outcome classification. |

Ports are **hints only**:

| Port | Hint | Interpretation |
|---|---|---|
| 4370 | `zkteco-tcp` | Possible ZKTeco-compatible terminal — not verified. |
| 80 / 443 | `http` / `https` | Possible HTTP(S) device — not verified. |
| 8000 / 8080 | `http-alt` | Possible vendor HTTP service — not verified. |
| 37777 | `dahua-tcp` | Possible Dahua service — not verified. |

## Passive provider (implemented)

| Provider | Status | Notes |
|---|---|---|
| Neighbor/ARP table (`INeighborTableProvider`) | Implemented | IPv4 + MAC + state + interface association where available. |

## Protocol identification providers (H09.3 — implemented)

| Provider | Status | Notes |
|---|---|---|
| ZKTeco TCP identification | Implemented (fixtures) | Reuses `ZKTecoDriver` read-only handshake (port 4370). No communication-key guessing. |
| Hikvision ISAPI identification | Implemented (fixtures) | Reuses `HikvisionDriver` `GET /ISAPI/System/deviceInfo` (safe XML, no redirects, TLS validation). |

Identification is invoked only for validated private/link-local destinations inside the selected
interface's subnet, via `POST /api/v1/devices/discovery/identify`.

## Standards-based discovery providers (H09.3.1 — implemented)

| Provider | Status | Notes |
|---|---|---|
| mDNS / DNS-SD (RFC 6762/6763) | Implemented | Interface-bound link-local query; bounded DNS parsing with compression-pointer loop protection; A/PTR/SRV/TXT evidence. |
| SSDP / UPnP | Implemented | Interface-bound M-SEARCH; bounded response collection; USN/ST/SERVER/LOCATION evidence. LOCATION is never fetched. |
| ONVIF WS-Discovery | Implemented | Interface-bound SOAP Probe; ProbeMatches parsed with DTD prohibited; XAddrs recorded as evidence only and never fetched. |

All three providers are registered in DI, executed by `DiscoveryCoordinator` under a shared
deadline and a 16-call concurrency cap, validate the response source against the scanned interface
subnet, and participate in candidate deduplication and scan status.

## Vendor-specific discovery providers (deferred)

| Provider | Status | Reason |
|---|---|---|
| ZKTeco broadcast/UDP discovery | Deferred | No validated proprietary packet-format fixture; inventing formats is forbidden. TCP 4370 probing and the ZKTeco TCP handshake are used instead. |
| Hikvision SADP | Deferred | Requires reliable SADP wire documentation and validated fixtures that are not available offline. |

`IDiscoveryProvider` remains the extension point. A future provider must implement bounded
response collection, strict payload limits, safe parsing, cancellation, deduplication, and must
never change device configuration or guess credentials.

## What discovery does NOT prove

- An open port does not prove a manufacturer or a protocol.
- A MAC OUI does not prove an application protocol.
- An HTTP response does not prove Hikvision ISAPI.
- ONVIF compatibility does not prove attendance synchronization.
- A neighbor/ARP entry does not prove current connectivity.

Protocol identification and compatibility verification are H09.3. Attendance retrieval,
authentication, and incremental synchronization remain the responsibility of the existing device
adapters (ZKTeco TCP, Hikvision ISAPI) and are unchanged by H09.2.

## H09.4 — Dahua CGI (access records only)

- Uses the existing DAL factory, HTTP transport and fingerprinting-provider registry. Attempts only registry-approved observed HTTP(S) ports; port 37777 is a hint, not native SDK support. On standard 443 uses HTTPS; manually configured CGI HTTPS ports require explicit HTTPS selection.
- Documented CGI ASI3/6/7 family, metadata plus access-record endpoint probe required. Metadata commands derive from a manufacturer-authored IPC reference (see compatibility matrix); exact ASI firmware remains unverified. No vendor is identified from 401, port or OUI alone. Authentication selects protocol/port explicitly; credential-bearing requests are not cached.
- Read-only `recordFinder.cgi` with `AccessControlCardRec`, inclusive UTC seconds. Bounded complete-window splitting when counts exceed page size; saturated single-second and request/record/deadline budgets fail without partial success or cursor advancement. No employee writes, door control, attendance punches, push, or snapshots. Raw payload fields (potential passwords and identity/image details) are not stored or exported. TLS certificate checks remain enabled; no proxies, redirects, credential guessing or remote URLs.
- Shared sync service now honors advertised stream capabilities, stores access events via existing deduplication and commits the cursor only after all supported streams succeed. Access-only registration is labeled separately. Physical-model and firmware verification pending.
