# Hardware compatibility matrix

## Exact support statement for this release

- **Supported in software (code-level, mocked transport tests only):** Hikvision ISAPI connection/info, paginated
  attendance and access events, employee/card synchronization, door status, and explicitly confirmed door commands.
- **Unsupported:** ZKTeco. The vendor Windows SDK/COM component is absent; the driver reports `MissingSdk` on Windows
  and `UnsupportedPlatform` elsewhere. Do not offer ZKTeco compatibility.
- **Unverified:** physical Hikvision devices and firmware, physical door control, access-schedule template
  authoring, fingerprint/face enrolment, and ZKTeco hardware. No physical door command was executed in this build.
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

## ZKTeco (zkemkeeper / PullSDK)

| Capability | Status |
|---|---|
| Everything | **SDK / Platform** |

The driver returns `MissingSdk` on Windows and `UnsupportedPlatform` elsewhere; it never reports success. Required for
phase 4 on Windows: vendor redistributable, `zkemkeeper.dll` (COM, 32-bit) registered with `regsvr32`, matching x86
build or 64-bit SDK build, service account permission to COM launch, device communication password configured. Vendor
redistribution rights must be confirmed before bundling.

## Supported brands

`hikvision`, `hikvision-isapi`, `zkteco`, `zkteco-sdk` (factory normalizes aliases). Any other brand throws
`NotSupportedException` → API `422` with `UNSUPPORTED_BRAND`.

## Phase 5 status

- Hikvision driver unchanged since Phase 4; digest authentication, pagination, vendor event identity and
  timestamp normalisation are covered by mocked transport tests. Physical firmware verification: **not performed**.
- ZKTeco remains **SDK/Platform blocked**; the adapter reports `MissingSdk` on Windows without the vendor COM
  component and `UnsupportedPlatform` elsewhere. Required files: `zkemkeeper.dll` (x86, registered with
  `regsvr32`), matching bitness build, communication password configuration, redistribution rights confirmation.
- Device destinations are now restricted to local networks by default; public addresses require an explicit
  administrator opt-in (`Devices:AllowPublicAddresses`), hostnames require `Devices:AllowedHostnames`.
