# Device configuration and credentials

## What an administrator configures

`POST/PUT /api/v1/devices` (AdminOnly): name, brand (`hikvision` | `zkteco`), model, serial number, IP **or hostname**,
port (1–65535), protocol (`tcp|udp|isapi|http|https|sdk`), device time zone (IANA or Windows id), connection timeout
(1–120 s), sync interval (1–3600 s), enabled flag. Creating or updating returns a `DeviceDto` that reports
`hasStoredCredentials` but **never** returns the username, password or communication key.

Credentials are written only through the device create/update body or
`PUT /api/v1/devices/{id}/credentials`:

```json
{ "username": "admin", "password": "...", "communicationKey": "..." }
```

Semantics: omitted field → keep stored value; empty string → clear. A `DeviceCredentialsDto` confirms which parts are
stored. Addresses are validated as IPv4/IPv6 or hostname, duplicates of IP+port are rejected (DB unique index).

## Encryption at rest

- AES-256-GCM, versioned payload (`1 | nonce | tag | cipher`), base64 in `devices.credentials_encrypted`.
- Installation key: 32 random bytes at `Security:DeviceCredentialKeyPath`, default
  `<contentRoot>/secrets/device-credentials.key`. Created once with owner-only permissions (0600 on Unix/macOS).
- The key is never stored in the database, logs, audit records or API responses. A lost key makes stored credentials
  unreadable **by design** (fail closed; re-enter credentials).
- Windows: the installer must apply an ACL restricting the key file and `secrets` directory to the service account
  (see Phase 4 requirements). DPAPI wrapping is not implemented, so protect the file with NTFS permissions.
- Legacy `devices.config_json` username/password is still read as a fallback for pre-Phase 2 rows; it is never written
  by the current API.

## Diagnostics and synchronization

- `GET /devices/{id}/diagnostics` → connection outcome, vendor error code, device info, capability list.
- `POST /devices/{id}/sync` requires `{ "confirm": true, "reason": "..." }`; returns stored punches, access events,
  quarantine count and cursor state. The same pass runs in the worker.
- `GET /devices/{id}/sync-status` → status, attempts, consecutive failures, next attempt, last error, cursor.
- `POST /devices/{id}/enabled` enables/disables polling. Disabled devices are skipped, never deleted.
- `DELETE /devices/{id}` is refused when the device has attendance or access-event history.

## Safety rules

- Never log credentials, connection strings or biometric data. Driver warnings log host/port and error class only.
- No door command is issued without role authorization, `confirm: true`, a reason, license allowance and a supported
  capability; repeated commands within 5 s are rejected.
- Rotate a device password by writing a new one; there is no read-back. Rotate the installation key only by re-entering
  all device credentials after replacing the key file.
