# H08.1 remaining release blockers (not waived)

H07.4 was **PARTIAL**. H08.1 prepares the installer candidate but does not close these gates. Each must be
executed and evidenced before customer delivery.

| # | Blocker | Current status | Evidence needed |
|---|---|---|---|
| 1 | SignalR reconnect browser verification | OPEN | Browser test that tears down/restarts connectivity and confirms authoritative refresh. |
| 2 | Duplicate prevention in the browser UI | OPEN | Browser/UI test showing duplicate delivery produces no duplicate visible row. |
| 3 | Multi-user notification read isolation | OPEN (API tests exist) | Two browser users marking/reading the same notification independently. |
| 4 | Manual discovery cancellation | OPEN | Browser/API test starting and cancelling a long scan without uncontrolled network scanning. |
| 5 | Actual license activation and renewal submission | OPEN (screens and API tests exist) | End-to-end owner activation, renewal, expired-read-only and report-access workflow. |
| 6 | Grace-period and expiry behavior | OPEN | Time-controlled integration fixture across warning, grace, expiry and clock rollback. |
| 7 | Partial synchronization batches | OPEN | Worker/device fixture returning a truncated/partial batch; no data loss or duplicate claim without evidence. |
| 8 | Multiple simultaneous devices | OPEN | Two controlled device fixtures processed concurrently through Worker/API. |
| 9 | Invalid device credentials | OPEN (unit/route tests exist) | Worker/device fixture rejection, bounded retry and notification. |
| 10 | Database interruption | OPEN | Worker/DB interruption and recovery test. |
| 11 | Disabled-device behavior | OPEN | API/Worker test confirming disabled devices are not synchronized. |
| 12 | Device identity mismatch | OPEN | Worker fixture mismatch and safe quarantine/notification. |
| 13 | Device IP changes | OPEN | Reconfigured address without duplicate/incorrect identity attribution. |
| 14 | Unmatched attendance quarantine | OPEN | Worker fixture with unknown employee code; quarantine and later resolution. |
| 15 | Unavailable historical records | OPEN | Device fixture with history unavailable/partial; explicit gap handling. |
| 16 | Backup archive traversal and size-limit tests | OPEN (implementation checks exist) | Automated negative tests for traversal, missing/mismatched manifest and oversized entries. |
| 17 | Interrupted restore | OPEN | Automated interruption and verified recovery. |
| 18 | Missing image fallback | OPEN | Automated restore with missing photo/snapshot files and UI fallback. |
| 19 | Original supported database upgrade | OPEN (8→10 populated baseline tested) | Upgrade from the actual originally shipped database version/installation. |
| 20 | Physical device validation | OPEN | ZKTeco TCP and Hikvision ISAPI acceptance with model/firmware evidence. |
| 21 | Windows runtime and installer acceptance | OPEN — H08.2.4 implementation complete locally; Windows acceptance rerun pending | Full `windows-installer` workflow must pass: non-destructive service lifecycle, fresh install, services, health, default localhost/LAN opt-in, repair/upgrade, failed-backup service preservation, recovery and uninstall checks. |

## H08.2.4 installer lifecycle note

H08.2.4 implements the non-destructive service lifecycle, service baseline/failure-state diagnostics, effective
configuration preservation, validated missing-configuration recovery, and stronger Windows acceptance assertions.
These changes are **not yet Windows-verified**. The mandatory `windows-installer.yml` workflow must pass on the
final commit before blocker 21 can be closed or the approved customer artifact can be published. macOS parser,
integrity, build, publish or mock evidence does not substitute for Windows Service Control Manager and Inno Setup
execution.

New H08.1 packaging work (pre-upgrade DB backup, ProgramData image/backup paths, default loopback binding, manifest,
and updated PostgreSQL payload) must itself pass the Windows acceptance workflow. None of the open items above is
converted to PASS by macOS cross-publishing or static inspection.
