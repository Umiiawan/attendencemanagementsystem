# H08.1 physical device acceptance checklist

Physical hardware is **not** verified by H08.1. The compatibility matrix remains the source of truth:
`docs/h074-compatibility-matrix.md` and `docs/hardware-compatibility.md`.

## Supported code-level protocols

- **ZKTeco TCP** (port 4370, read-only attendance pull; 16-byte and 40-byte records only; numeric/communication key as implemented).
- **Hikvision ISAPI** (Digest/Basic HTTP/HTTPS; implemented attendance/access/door paths; firmware behavior not verified).

## Explicitly not advertised

ZKTeco PUSH/ADMS, Hikvision SADP, generic HTTP, CSV/XLSX device integration, Dahua, Anviz, Suprema, universal
biometric compatibility, and machine-captured attendance snapshots. Employee profile-photo display is independent
of machine snapshot support and is implemented separately.

## Acceptance steps (per model/firmware)

- [ ] Record manufacturer, model, serial, firmware, network settings and time zone.
- [ ] Verify TCP/ISAPI reachability from the installed Windows host only on the intended LAN.
- [ ] Configure credentials using protected application configuration; verify they are never returned in APIs or logs.
- [ ] Verify initial sync, history range, partial/unavailable history, duplicate suppression and safe quarantine behavior.
- [ ] Verify 16-byte and 40-byte ZKTeco records where the firmware exposes them; confirm unsupported sizes are rejected, not guessed.
- [ ] Verify Hikvision event pagination, time normalization, identity mapping and door/status behavior only where supported.
- [ ] Verify invalid credentials, device offline/reconnect, IP change, identity mismatch and disabled-device behavior.
- [ ] Confirm no employee/card/door writes, enrollment, PUSH or snapshot capabilities are claimed unless source and evidence prove them.
- [ ] Save raw sanitized protocol evidence, logs, database screenshots and the exact deployed installer SHA-256.
- [ ] Repeat on the customer’s exact Windows version and hardware; do not generalize from a runner or another firmware.

Machine snapshots remain an explicit **BLOCKED** capability until a source implementation and physical evidence exist.
