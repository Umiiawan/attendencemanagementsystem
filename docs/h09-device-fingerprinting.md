# H09 — Device Fingerprinting & Protocol Identification

## Pipeline

```
Network candidate
  → Evidence collection (observed)
  → Manufacturer hint (observed/inferred, MAC OUI — optional)
  → Protocol detection attempt (read-only handshake)
  → Safe protocol verification (validated response)
  → Authentication requirement
  → Capability evaluation
  → Administrator review
```

The pipeline reuses the existing device adapter registry (`IDeviceDriverFactory` → `ZKTecoDriver`,
`HikvisionDriver`). No second adapter architecture was introduced.

## Evidence model

Every `DeviceEvidence` carries:

- `key` — e.g. `mac`, `open-port-4370`, `protocol-zkteco`.
- `source` — `neighbor`, `tcp-probe`, `zkteco`, `hikvision-isapi`, `identify-request`.
- `kind` — `Observed`, `Inferred`, or `Verified`.
- `value` — non-secret, sanitized value.
- `observedAt` — timestamp.

Observed ≠ verified. An open port and a MAC hint are never treated as protocol verification.

## Classification states

`NetworkCandidate`, `IdentificationPending`, `ManufacturerSuspected`, `PossibleBiometricDevice`,
`ProtocolSuspected`, `ProtocolVerified`, `AuthenticationRequired`, `AuthenticationFailed`,
`CompatibleAttendanceDevice`, `UnsupportedProtocol`, `IdentificationInconclusive`,
`UnreachableDevice`.

## Deterministic rules

| Evidence | State | Confidence |
|---|---|---|
| Validated protocol handshake + attendance adapter capability supported | `ProtocolVerified` | High |
| Validated protocol handshake, no attendance capability | `ProtocolVerified` | High |
| Device requires credentials/communication key | `AuthenticationRequired` | Medium |
| Biometric-relevant port open (4370/37777) but no validated handshake | `PossibleBiometricDevice` | Low |
| Generic/unknown HTTP or other service, handshake rejected | `UnsupportedProtocol` | Low |
| MAC manufacturer hint only | `ManufacturerSuspected` | Low |
| No evidence beyond reachability | `NetworkCandidate` | Low |
| No probed port responded | `UnreachableDevice` | Low |

High confidence means the protocol handshake was validated; it **does not** automatically imply
attendance compatibility; adapter capability alone is not device-specific retrieval evidence.

## MAC OUI

No manufacturer database is bundled: redistribution licensing is unverified. A documented local
import mechanism is provided via the `IMacOuiProvider` seam; the default `NullMacOuiProvider`
returns `null` (no hint) rather than fabricating a manufacturer. MAC OUI remains a hint only.

## Limits

Identification is only invoked on **validated** destinations: private/link-local IPv4 inside the
selected interface's subnet. No public ranges, no loopback, no credential guessing.

## API

`POST /api/v1/devices/discovery/identify` (AdminOnly) accepts
`{ address, interfaceId, observedOpenPorts, macAddress }`, re-validates the destination, and returns
the fingerprint. `state`, `confidence`, and evidence `kind` are serialized as strings (not enum
numbers) so clients do not depend on numeric ordering.

## Offline MAC OUI

`LocalMacOuiProvider` supports an administrator-controlled local database import
(`POST /api/v1/devices/discovery/oui`, validated CSV, max 5 MB, local only). It accepts IEEE-style
`Registry,Assignment,Organization` rows (MA-L 24-bit, MA-M 28-bit, MA-S 36-bit) and simple
`prefix,vendor` rows, performs longest-prefix matching, and returns `null` for unknown or locally
administered (randomized) MACs. No database is bundled; no network lookup is performed. Results are
manufacturer hints, never protocol verification.

## Stable device identity foundation

`StableDeviceIdentity` provides deterministic identity evidence: a key only when a verified serial
and manufacturer namespace exist (serials are not assumed globally unique), plus a matcher that
classifies pairs as `Exact`, `Strong`, `Weak`, `Ambiguous`, `Conflict`, or `NoMatch`. IP addresses
alone are never sufficient to merge devices; MAC+interface is supporting evidence; conflicting
serial namespaces or protocols are `Conflict`. It does not mutate registered device addresses.

## Rate limiting and caching

`IdentificationGuard` enforces: per-destination limit (8/min), per-administrator limit (20/min), a
global concurrency cap (2), and a short-lived bounded evidence cache (2 min, 512 entries). Cached
identical requests return immediately; exceeded limits return HTTP 429 with `Retry-After`.

## Protocol verification evidence

Simulated transport fixtures (not physical hardware tests) exercise the real ZKTeco TCP framing and
the real Hikvision HTTP/XML path: valid handshakes, authentication-required, generic HTTP/XML,
malformed XML, XXE rejection, redirect non-following, and timeout.

The authentication-verification fixtures additionally cover: ZKTeco valid key → success, rejected
key → failure; Hikvision Basic credentials → success through a real HTTP challenge, rejected
credentials → failure.

## Dedicated authentication workflow

When identification returns `AuthenticationRequired`, the UI offers **Authenticate**. The dialog is
protocol-specific: ZKTeco asks only for the communication key; Hikvision asks for username/password.
`POST /api/v1/devices/discovery/authenticate` re-validates the destination, uses a server-chosen
port (the observed candidate port), applies the identification rate limits, and performs a read-only
verification using only the supplied credentials. It never guesses defaults, never persists or
caches credentials, and returns no credentials. Registration still uses the existing authorized
device workflow (where credentials are stored encrypted).

## Identification progress

The identify request returns an honest operation-level `stage` (`Requested`, `CollectingEvidence`,
`ProtocolVerification`, `AuthenticationRequired`, `EvaluatingCapabilities`, `Completed`, `Incomplete`,
`Cancelled`, `Failed`). Internal stages are not streamed; while the request is in flight the UI shows
an in-progress state, and the final stage comes from the backend. No timer-based fake progress is used.

## Compatibility semantics

A validated protocol handshake yields `ProtocolVerified` (High confidence). It does **not** yield
`CompatibleAttendanceDevice`: attendance retrieval is not verified on the device. The capability list
reports `attendance-retrieval:adapter-supported` (an adapter capability), not device-verified
retrieval. The UI keeps network reachability, protocol verification, authentication, attendance
retrieval and physical acceptance as distinct, separately-labelled states.
