# H07.4 device compatibility matrix

Status legend: **Impl** = implemented in source, **Test** = automated fixture/mock transport test,
**Phys** = verified against physical hardware (none in H07.4), **Unsup** = not implemented.

| Protocol / manufacturer | Implementation | Authentication | Attendance retrieval | Verification method | Snapshot | Historical recovery | Fixture verification | Physical verification | Known limitations |
|---|---|---|---|---|---|---|---|---|---|
| ZKTeco TCP (`tcp`, port 4370) | Impl | Numeric communication key (`CMD_AUTH`); no SDK | Buffered commands 1503/1504; 16-byte and 40-byte records | Status/punch mapping to in/out and password/fingerprint/card/face | Unsup | Cursor/since filtering supported; firmware must retain history | Impl, Test | Not performed | Read-only; no employee/card/door writes, enrollment, or access events. 16/40-byte formats only; 8-byte and other firmware formats are rejected with `IncompatibleFirmware` rather than guessed. |
| ZKTeco PUSH / ADMS | Unsup | Not applicable | Not implemented | — | Unsup | — | None | Not performed | No PUSH endpoint exists; do not describe as supported. |
| Hikvision ISAPI (`isapi`/`hikvision`) | Impl | HTTP Digest/Basic; TLS validation not disabled | ACS event pagination (`/ISAPI/AccessControl/AcsEvent`) | Driver maps ACS event fields; fixture coverage | Unsup | Paginated event retrieval; device retention dependent | Impl, Test | Not performed | No snapshot/picture retrieval; firmware behavior unverified. |
| Hikvision SADP | Unsup | — | — | — | Unsup | — | None | Not performed | No SADP discovery/configuration implementation. |
| Generic HTTP | Unsup | — | — | — | Unsup | — | None | Not performed | Protocol list no longer advertises generic HTTP. |
| CSV / XLSX import | Unsup | — | — | — | — | — | None | Not performed | No file-import endpoint or parser. |
| Dahua / Anviz / Suprema / other planned brands | Unsup | — | — | — | — | — | None | Not performed | Not claimed; `DeviceDriverFactory` rejects unknown brands. |

## ZKTeco record-format evidence

The 40-byte record layout used by `ZKTecoDriver` is:

`<uint16 uid><24-byte employee code><uint8 status><uint32 timestamp><uint8 punch><8-byte reserved>`

This matches the public pyzk 0.9 attendance parser (`unpack('<H24sB4sB8s', ...)`), independently fetched and inspected during H07.4. The prior unit-test failure was a fixture-time mismatch: the test filtered with `UtcNow - 2 days` against a fixed 2026-12-09 record. It was not a parser defect.

## Discovery provider classification

Automatic discovery currently has one production provider, `BoundedNetworkDiscovery`, which probes TCP port 80 on locally permitted private/link-local ranges and emits **UnverifiedNetworkDevice** candidates. An open port is never treated as a verified biometric device. No verified vendor discovery protocol (SADP/PUSH or otherwise) is implemented.
