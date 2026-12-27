# Commercial license and subscription

Attendance System is proprietary commercial software licensed under [LICENSE](../LICENSE), not an open-source
license. Third-party components remain under their own licenses; see [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md).

Two activation paths are supported:

1. **Owner-controlled activation (primary).** The software owner personally enters a confidential, reusable
   activation credential during the first installation and at each six-month renewal. The credential is verified
   against a salted BCrypt hash stored in a protected local file.
2. **Signed RSA license (existing installations).** Previously issued `.lic` files and the vendor signing tool
   continue to work. A valid signed license and an owner subscription coexist; the later expiry is effective.

No batch license generation is required for renewals and no separate vendor application is needed for routine
renewal.

## Term

The subscription is **six calendar months**. The default grace period is **seven days** and is preserved unless the
owner explicitly sets `License:GraceDays` to `0`. A signed license additionally contains its own grace period,
customer details, product name, validity start, machine hardware ID, feature limits and an RSA-PSS SHA-256
signature. All verification is offline.

## Owner-controlled activation credential

The credential is:

- chosen and entered by the software owner, never generated or defaulted by the application;
- at least 24 and at most 72 UTF-8 bytes (BCrypt only considers 72 bytes, so longer values are rejected rather than
  silently truncated; a long passphrase is recommended);
- stored **only** as a salted BCrypt hash (work factor 12) in a protected local file;
- never written to source code, the frontend bundle, API responses, application logs, audit details or PostgreSQL;
- accepted only through masked password inputs and interactive prompts.

### Provisioning procedure (software owner only)

On the machine where the owner prepares the deployment, using the vendor/owner Setup build (the customer Setup tool omits this command):

```powershell
# Interactive only. The value cannot be passed as an argument.
AttendanceSystem.Setup.exe owner-credential set
# Optional checks:
AttendanceSystem.Setup.exe owner-credential verify
AttendanceSystem.Setup.exe owner-credential path
```

The command prompts twice, compares the entries, requires the minimum length, and writes the hash. The default
location is:

- Windows: `%ProgramData%\AttendanceSystem\secrets\owner-credential.hash`
- macOS/Linux: `~/.config/attendance-system/owner-credential.hash`

Override it with `License:OwnerCredentialHashPath` or the environment variable
`License__OwnerCredentialHashPath`. On non-Windows systems the file is written with mode `600`. On Windows the
installer-created `secrets` directory is restricted to SYSTEM and Administrators.

The hash file is not a plaintext secret, but it is still sensitive: an attacker who obtains it can only attempt an
offline brute-force against the BCrypt cost. Use a long, unique passphrase.

### Installer integration

The Windows build script accepts the already-created hash, never a plaintext credential:

```powershell
$env:OWNER_CREDENTIAL_HASH_PATH = 'C:\secure\owner-credential.hash'
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```

The script rejects a missing file or a value that is not a BCrypt hash, copies it to the installer payload, and
Inno Setup installs it into `{commonappdata}\AttendanceSystem\secrets` with restrictive permissions. The credential
is **not** placed in the application folder or `wwwroot`, and no installer shortcut exposes the provisioning
command to customers. If the hash is absent, activation fails closed with a clear message while signed-license
import remains available.

### Credential rotation and reuse

The same credential is reused for activation and every renewal. To rotate it, run `owner-credential set` again on
the server; the hash is read on every verification, so no restart is required. Rotation does not reset or shorten
an existing subscription.

The credential is reusable by design. Its security therefore depends on the owner keeping it confidential, choosing
a strong value, and not entering it on untrusted machines.

## First installation flow

```
Windows installation
        ↓
License activation (owner enters the credential)
        ↓
One-time administrator signup (local server only)
        ↓
Company setup (company name + installation time zone)
        ↓
Dashboard
```

- The activation screen at `/onboarding` shows the product, machine ID, six-month term and configured provider
  contacts.
- The backend creates the subscription only after the credential is verified. Administrator signup is refused until
  the subscription is active or in grace.
- Signup is accepted only from the server itself (loopback) unless `License:AllowRemoteSignup` is deliberately
  enabled. Concurrent bootstrap requests are serialized with a PostgreSQL advisory lock.
- Any administrator row, active or inactive, permanently closes public signup. The endpoint then returns `409`.

## Normal login

1. The backend authenticates the username and password first.
2. It verifies the subscription and returns a license summary with the session.
3. Active → dashboard. Expired or clock rollback → the authenticated user is sent to the renewal screen.
4. Beginning 15 days before expiry, the dashboard shows a renewal reminder.
5. During grace the user may dismiss the notice and continue. After grace, the backend rejects management writes
   and remote door commands with `402` and the UI moves to the renewal screen.

The activation credential is **not** requested during ordinary login.

## Renewal

- The owner enters the same credential on the renewal screen after signing in.
- Expired subscription: six calendar months from the renewal date.
- Early renewal: six calendar months from the existing expiry date.
- The subscription and the renewal event are written in one PostgreSQL transaction under an advisory lock.
- The client generates an idempotency request id. Replaying the same submission returns the stored result and never
  extends the term twice.
- The renewal timestamp, actor, IP, previous expiry and new expiry are recorded. A `license.subscription-renewed`
  audit event is written.
- License permissions are read per request from the database, so the authenticated session immediately sees the new
  state. The screen then opens the dashboard automatically without another login.
- All accounts, passwords, attendance, reports, device configuration and company settings are preserved.

## Lifecycle

| State | Behaviour |
|---|---|
| Active | Normal operation; expiry date and remaining days shown. |
| Warning (≤15 days) | Renewal notice on the dashboard and License page. |
| Grace (≤7 days after expiry by default) | Normal management continues; the notice can be dismissed for the session. |
| Expired | Restricted mode: management writes and remote door commands rejected; reports, backups, historical attendance, renewal and passive ingestion remain available. |
| Clock rollback | Treated as restricted until the server clock is corrected. |

No physical door state changes automatically because a subscription expires. There is no remote kill switch, hidden
remote access or mandatory internet connection.

## Persistence and clock protection

- The subscription lives in PostgreSQL (`subscriptions` and `subscription_events`), never in a reinstall-time file
  or the installer. It survives application restart, Windows reboot, software upgrade, repair installation and
  backup/restore of the database.
- Re-running migrations or upgrading the application does not reset the period.
- `installation_state.last_observed_utc` records the greatest observed time. If the clock moves backwards by more
  than five minutes, status becomes `ClockRollback` and write operations are restricted until corrected.
- Activation and renewal are refused while clock rollback is detected.

## Legacy signed RSA licenses

- Existing `licenses` rows and previously issued valid `.lic` files remain supported.
- A valid signed license for the machine is accepted even if no owner subscription exists.
- Signed-file import remains administrator-only and verifies signature, machine binding, product, term and dates.
- When both exist, the later expiry is effective. Importing a signed license does not delete the owner subscription.
- New installations do not need a vendor-signed file. The public key is only required for legacy imports.

## Security limitations in an offline, customer-controlled environment

This is an honest description of what cannot be guaranteed:

- A local administrator controls the machine. They can stop the service, edit the database or hash file, change the
  system clock, restore an older backup, or delete the installation state. The application detects ordinary clock
  rollback and fails closed, but it cannot prove that a determined local administrator has not tampered with the
  server, the database or its own binaries.
- Deleting all local state and reinstalling can remove the recorded period. The installer and upgrade path are
  designed not to do this silently, but absolute prevention is impossible on hardware controlled by the customer.
- A reusable credential creates a larger exposure window than a one-time per-customer file. Use a long unique
  passphrase, restrict access to the owner's machine, and rotate the credential if it may have been exposed.
- The customer Setup tool is built without the `owner-credential set/verify/path` command; only the owner/vendor
  Setup tool provisions the hash. A local administrator can still replace the hash file or database directly, which is
  part of the offline limitation below.
- Offline verification cannot detect a credential leaked on another installation, revoked after delivery, or
  reused without authorisation.
- Stronger guarantees require online activation/attestation, a hardware security module or a trusted
  tamper-resistant device; none is required or implemented here. No hidden remote access or mandatory internet
  connectivity is introduced.

## Configuration

```json
{
  "License": {
    "PublicKeyPem": "<optional vendor public key for legacy imports>",
    "ProductName": "Attendance System",
    "WarningDays": 15,
    "GraceDays": 7,
    "OwnerCredentialHashPath": "",
    "AllowRemoteSignup": false
  },
  "Vendor": {
    "ProviderName": "<software provider>",
    "SupportEmail": "<support email>",
    "SupportPhone": "<support phone>",
    "WhatsApp": "<WhatsApp number>",
    "Website": "<website>",
    "RenewalInstructions": "<renewal instructions>"
  }
}
```

Do not invent contact details. Leave a field empty to hide it. Never configure a private signing key on a customer
server; the application has no support for one. `License:AllowRemoteSignup` must remain `false` unless a trusted
reverse proxy makes the loopback restriction inappropriate; enabling it weakens the remote-signup control.

## Verification evidence

- Unit and isolated PostgreSQL tests: `tests/AttendanceSystem.IntegrationTests/Postgres/SprintFOwnerSubscriptionTests.cs`
  (activation, wrong/correct credential, signup blocking and concurrency, warning/grace/expiry, clock rollback,
  expired login, early and expired renewal, duplicate replay, data preservation, RSA compatibility).
- Browser evidence and screenshots: `docs/e2e-results-sprint-f.json` and `docs/screenshots/f01`–`f10`.

## H12.7A — owner-enrolled licensing integrity (2026-12-27)

Existing valid installations keep legacy behavior until the software owner deliberately enables and enrolls integrity; no current license or database is changed by an upgrade alone. In integrity mode a versioned external HMAC-SHA-256 seal authenticates a deterministic SHA-256 commitment to every persisted license, owner subscription and subscription event, the machine hardware ID and a high-water clock. A separate random 256-bit integrity key and the seal live outside PostgreSQL. The signed RSA-PSS/SHA-256 license import path remains unchanged cryptographically; newly imported signed claims are sealed only after signature, machine, dates and field validation. Existing normalized rows do not contain the original signed payload bytes, so legacy enrollment requires owner reconciliation against authoritative licensing records, not automatic trust or a claim of re-verification of old signatures. No signing private key is embedded.

**Future authorized maintenance only (not run on the live installation):**

1. Back up the database and separately preserve the owner credential hash; stop/quiesce API and Worker after obtaining explicit authorization. Independently verify current subscription activation/expiry, renewals, signed license records and hardware identity against the owner's authoritative records; correct discrepancies through owner-approved procedures before enrollment.
2. Configure identical `License:IntegrityRequired=true`, `License:IntegrityKeyPath` and `License:IntegrityStatePath` for Setup, API and Worker. The default paths when required are `license-integrity/integrity.key` and `license-integrity/integrity.seal` under the directory containing the owner hash. Use a separately protected directory, not a backup directory, web root or DB-accessible location. Ensure API/Worker service can read key and atomically replace seal. Windows LocalService/System/Administrators ACLs must be verified; Unix directories owner-only.
3. Using the owner Setup build only, run interactive `license-integrity enroll --confirm-reviewed-claims`. The owner credential is masked, never passed via environment/argument. This writes an exclusive new integrity key and seal and a DB enrollment marker (existing schema, no migrations). Existing key/seal/marker prevent re-enrollment; no missing-key or tampered-state automatic reset. Customer build omits enrollment.
4. Separately protect a copy of the exact versioned key and **latest** seal, update only after authoritative successful activation/renewal, and verify protected deployment before starting services. Clock high-water updates at most once per minute, retains max observed time and existing five-minute tolerance. A missing, malformed, wrong-machine, unauthenticated or mismatched seal yields read-only IntegrityInvalid/ClockRollback, never an extension. Legitimate six-month renewal and seven-day default grace are unchanged. Admin-only endpoints and existing authorization are preserved.

The same-machine restore of claims matching the latest seal is supported. Restoring a database containing the enrollment marker without its configured seal fails closed even when the config is missing; restoring earlier backed-up subscription/event state after a later renewal also fails closed. **Do not restore an old seal to make an old database pass.** For an older backup whose claims differ, reconcile with the owner using separately preserved authoritative current licensing records/database state and current authenticated seal before resuming; automated reconciliation/rebinding is not implemented. For a replacement computer the backup recovery key permits data recovery, not license transfer: preserve the original machine binding and consult the owner for an authorized licensing transition. This is a deliberate remaining owner decision to prevent an implicit license extension or cloning. A machine identity based on available NIC/Windows identifiers can change after hardware/network changes; verify identity stability before enrollment.

The external file update and database transaction cannot be atomically committed across both resources. The PostgreSQL advisory lock serializes application status/import/renewal and external seal updates; an interrupted update may cause a mismatch and read-only recovery rather than silent re-trust. A privileged DB owner racing outside application locks, a malicious host owner able to edit config/code/keys/time or restore all external state, a counterfeit legacy baseline, and hostile backup/OS administrators are not fully mitigated. No claim of absolute offline anti-rollback or uncloneability. Explicit owner decision required before rollout; existing installation was not enrolled during H12.7A.
