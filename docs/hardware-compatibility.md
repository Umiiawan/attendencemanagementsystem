# Hardware compatibility matrix

## Exact support statement for this release

- **Supported in software (code-level, simulated transport tests only):** Hikvision ISAPI connection/info, paginated
  attendance and access events, employee/card synchronization, door status, and explicitly confirmed door commands.
- **Supported in software (code-level, simulated TCP tests only):** ZKTeco TCP/IP connection, device information and
  read-only attendance pull using the public command set (no vendor SDK).
- **Unsupported in this build:** ZKTeco employee/card/door writes, enrollment, access-control events and ADMS push.
- **Unverified:** physical Hikvision or ZKTeco devices and firmware, physical door control, access-schedule template
  authoring, and fingerprint/face enrolment. No physical device command was executed in this build.
- **Not claimed:** any specific Hikvision model/firmware compatibility, vendor endorsement, or production go-live on
  hardware. Complete a written hardware acceptance plan with the customer before any physical door command.


Status legend: **Impl** = implemented in code; **Test** = automated test verified (mocked transport, not hardware);
**Phys** = verified against a physical device (none in this phase); **SDK** = requires vendor SDK; **Unsup** = not
implemented; **Platform** = blocked by operating system.

## Hikvision (ISAPI over HTTP/HTTPS)

| Capability | Status | Notes |
|---|---|---|
| Digest/Basic auth | Impl, Test | `CredentialCache` with Digest+Basic, auto-redirect off, TLS validation never disabled |
| Connection test | Impl, Test | `GET /ISAPI/System/deviceInfo`, 5 s default timeout |
| Device information | Impl, Test | XML parsed: manufacturer, model, serial, firmware, type, MAC |
| Capability detection | Impl (static) | Driver advertises its implemented set; firmware limits are discovered through failures, not assumed |
| Attendance events | Impl, Test | `POST /ISAPI/AccessControl/AcsEvent`, 30 per page, 30 000 cap, vendor `serialNo` kept |
| Access events | Impl, Test | granted/denied/forced/held/open/closed mapping; unknown vendor sub-types are skipped, never assumed granted |
| Device time zone | Impl, Test | Bare local times interpreted in `DeviceConnection.TimeZone` (default UTC); offset timestamps normalized to UTC |
| Employee sync | Impl, Test | `POST /ISAPI/AccessControl/UserInfo/Record`; firmware may reject multi-record payloads |
| Card credential | Impl, Test | `POST /ISAPI/AccessControl/CardInfo/Record` |
| PIN credential | Unsup | Not exposed by this driver |
| Fingerprint / face enrollment | Unsup | Enroll on the reader; templates are not stored by the application |
| Access schedule sync | Partial | Only the user record's door right; no RightPlan template authoring |
| Door control | Impl, Test | `PUT /ISAPI/AccessControl/RemoteControl/door/{index}` (open/close), response status parsed |
| Door status | Impl | `GET /ISAPI/AccessControl/Door/status` |
| Health | Impl | Connection + error codes; no vendor watchdog |

Required: ISAPI enabled, an account with remote-control rights for door operations, device time zone configured in the
application. Verified against documentation + mocked ISAPI responses only. **No firmware matrix can be claimed until
phase 4 physical testing.**

## ZKTeco (TCP/IP, port 4370)

| Capability | Status |
|---|---|
| Connection test / device info | Impl, Test (simulated TCP; name, serial, platform, MAC, firmware where returned) |
| Attendance pull | Impl, Test (buffered command 1503/1504; record sizes 16/40 only; other sizes are rejected as `IncompatibleFirmware`; 16-byte records use numeric user ID; 40-byte layout matches pyzk 0.9 `<H24sB4sB8s>`) |
| Communication key | Impl, Test (numeric key, CMD_AUTH handshake) |
| Employee/card synchronization | Unsup (explicit `UnsupportedOperation`; no command sent) |
| Door control/status, enrollment | Unsup (explicit; no command sent) |
| Access-control events | Unsup (attendance logs are not access events) |
| ADMS push | Unsup |

Requires firmware supporting the buffered attendance-read commands, TCP enabled on port 4370, and a numeric
communication key if configured. Records must carry the employee code as the device user ID; otherwise the existing
ingestion quarantines them. No vendor SDK, COM registration, or proprietary binary is required or redistributed.
No specific ZKTeco model or firmware version is claimed; physical hardware is **unverified**.

## Supported brands

`hikvision`, `hikvision-isapi`, `zkteco`, `zkteco-sdk` (factory normalizes aliases). Any other brand throws
`NotSupportedException` → API `422` with `UNSUPPORTED_BRAND`.

## Phase 5 status

- Hikvision driver unchanged since Phase 4; digest authentication, pagination, vendor event identity and
  timestamp normalisation are covered by mocked transport tests. Physical firmware verification: **not performed**.
- ZKTeco has a read-only TCP/IP pull driver tested against a simulated transport. Old firmware that lacks the
  buffered read commands is explicitly rejected rather than simulated. Employee/card/door writes, enrollment and
  ADMS are not implemented. Physical hardware remains unverified.
- Device destinations are now restricted to local networks by default; public addresses require an explicit
  administrator opt-in (`Devices:AllowPublicAddresses`), hostnames require both `Devices:AllowedHostnames` and an explicit local literal IP in `Devices:HostnamePins` (H12.7; no DNS lookup by device transports). Adapters documented as literal-IP-only retain that restriction.
