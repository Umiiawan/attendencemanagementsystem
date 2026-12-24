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

## Protocol-specific discovery providers (deferred)

The following are **not implemented in H09.2**. They are documented as pending rather than faked:

| Provider | Status | Reason |
|---|---|---|
| ZKTeco broadcast/UDP discovery | Pending | No validated packet-format fixture; the sprint forbids guessed proprietary formats. TCP 4370 probing is used instead. |
| Hikvision SADP | Pending | Requires reliable SADP wire documentation and validated fixtures. |
| mDNS | Pending | No cross-platform mDNS library in the baseline; adding one is a separate decision. |
| SSDP | Pending | UDP multicast + XML parsing; deferred to keep the offline scope bounded. |
| ONVIF WS-Discovery | Pending | WS-Discovery + SOAP parsing; deferred. |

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
