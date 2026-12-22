# Known limitations

## Verification status

- Windows installer **1.2.0** source, offline payloads (PostgreSQL 16.16) and the GitHub Actions build/acceptance workflow are prepared.
  The installer executable was **not compiled or executed in this macOS build environment**. The workflow includes
  fresh install, repair/upgrade, pre-upgrade backup, default localhost vs explicit LAN authorization, controlled
  interrupted-configuration recovery and uninstall data-preservation tests, but those tests have **not run here**.
- Windows runtime, clean installation, reboot persistence, repair, upgrade and uninstall remain **BLOCKED** until
  the Windows Server runner and clean Windows 10/11 desktop acceptance runs exist. A GitHub Windows Server runner is
  not a substitute for a Windows 10/11 desktop test. Do not claim production readiness before then.
- The checkout has verified the backend, PostgreSQL, browser workflows and licensing on macOS. Those results do not
  prove Windows runtime behavior.

## Hardware

- **Hikvision:** ISAPI code-level implementation is present (device information, paginated events, employee/card
  sync, door status and confirmed door operations). No physical Hikvision device has been verified in this project.
  Firmware behavior, access-schedule template authoring, fingerprint/face enrolment and physical door control remain
  **unverified**.
- **ZKTeco:** read-only TCP/IP attendance pull is implemented (port 4370) and tested against a simulated device only.
  No physical ZKTeco model is verified. Firmware must support the buffered attendance-read commands; employee/card
  writes, enrollment, door control and ADMS are not implemented. Device user IDs must match employee codes or records
  are quarantined.
- No physical door command has been executed against real hardware. Do not perform physical door commands without
  explicit owner/customer authorization and a safe test plan.
- Network device credentials are encrypted at rest, but physical device compatibility cannot be inferred from
  code-level tests.

## Licensing and offline security

- The subscription is six calendar months. The default grace period is seven days and is retained unless the owner
  explicitly changes it.
- The owner activation credential is reusable. Use a long unique passphrase (24-72 UTF-8 bytes) and rotate it if
  exposure is suspected. Only a salted BCrypt hash is stored.
- On an offline, customer-controlled machine, a local administrator can modify the database, configuration, hash
  file or system clock, restore an older backup or delete local state. Clock rollback is detected and fails closed,
  but absolute tamper prevention is not possible without online attestation or trusted hardware. No hidden remote
  access, remote kill switch or mandatory internet connection is included.
- Existing RSA-signed licenses remain valid. The later of the signed license and owner subscription is effective.
- The activation and login rate limiters are in-memory and reset when the API restarts.

## Deployment

- Single-host deployment only; clustering and load balancing are not supported.
- The API/Worker services use `NT AUTHORITY\LocalService` where possible with a LocalSystem fallback. If a custom
  service account is used, it needs read access to the protected configuration, owner hash and device-credential key,
  plus read/modify access to ProgramData image and backup directories.
- PostgreSQL listens on localhost only. The API binds `127.0.0.1` by default; LAN browsers require the explicit
  installer LAN/firewall task. The database port must not be exposed.
- The installer chooses a free API port (starting at 5000) and a free PostgreSQL port (starting at 5432). The actual
  URL is written to the Start Menu and desktop shortcut.
- The installer preserves `C:\ProgramData\AttendanceSystem` on uninstall. Deleting it intentionally removes the
  database, subscription, configuration, secrets, logs and backups.

## Reports and devices

- Attendance reports require valid date ranges and data processed by the daily finalizer.
- Hikvision physical synchronization and door operations are not verified.
- Leave records are not implemented.

## Screenshots and test data

- Screenshots and PDFs may show synthetic test administrator labels and demo company names from the verification
  environment. No test credential, test license or private signing key is included in the customer package.
