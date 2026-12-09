# Security review

| Control | Status | Notes |
|---|---|---|
| JWT signing key | Pass | Startup fails if missing or shorter than 32 bytes; HMAC-SHA256 only; configurable expiry |
| Token invalidation | Implemented | `users.token_version` claim validated per request; bumped on password reset, deactivation and role change |
| Role enforcement | Pass | Policies on every controller; role guards on all frontend routes |
| Login rate limiting | Implemented | 5 failures per username+IP / 15 minutes → HTTP 429 (in-memory; documented limit) |
| Password hashing | Pass | BCrypt; 12+ character policy with upper/lower/number/symbol |
| Last administrator | Pass | Server-side guard, tested |
| Sensitive responses | Pass | No password hashes, device credentials, owner credential material or biometric data in any DTO |
| Audit logging | Partial | User, door, device, license, subscription, access-level, settings and alarm actions audited; read requests are not |
| Security headers | Implemented | CSP, X-Frame-Options, nosniff, Referrer-Policy, Permissions-Policy, HSTS on HTTPS |
| CORS | Pass | Deny-all unless explicitly configured, exact origins only |
| HTTPS | Supported | Kestrel certificate or reverse proxy; HTTP redirect opt-in |
| Device credentials | Pass | AES-256-GCM at rest, owner-only key file, write-only API |
| Door control | Pass | Role + `confirm:true` + reason + licence + capability + 5 s anti-repeat + audit; legacy device route now gated |
| File uploads | Pass | License import limited to 1 MB and JSON envelope; report filenames generated server-side |
| Device-network requests | Partial | ISAPI calls use validated host/port and timeouts; no SSRF allowlist yet (documented) |
| Clock rollback | Pass | Persisted monotonic timestamp; read-only on rollback; activation/renewal refused |
| Owner activation credential | Pass | Owner-provisioned, 24–72 UTF-8 bytes (longer rejected because BCrypt truncates at 72); only a salted BCrypt hash (cost 12) in a protected file; read per verification; no plaintext in source, bundle, API responses, logs, audit details or PostgreSQL |
| Masked credential input | Pass | `type=password`, autocomplete off; API request type overrides `ToString` to redact; no request-body logging |
| Failed activation audit | Pass | Invalid and rate-limited attempts audited with request id/reason only; verified in browser and PostgreSQL tests |
| Activation rate limiting | Pass | 5 failures per client/15 minutes → 429; separate per-user renewal key; in-memory brake |
| First administrator signup | Pass | Requires active/grace subscription, loopback only by default, advisory-lock serialized, permanently closed after any administrator row exists |
| Subscription state | Pass | Atomic transaction + advisory lock; idempotent request id; renewal timestamp and audit event stored |
| Subscription persistence | Pass | PostgreSQL tables; survives restart, migration re-run, upgrade, repair and backup/restore |
| RSA license compatibility | Pass | Existing signed licenses remain valid and import is still administrator-only with signature/HWID/term checks |

## Known residual risks

- Login limiter and owner activation limiter reset on restart and are per process; they are brute-force brakes, not a
  distributed lockout. BCrypt cost 12 is the primary cost for offline guessing.
- Token revocation checks add one database lookup per authenticated request.
- Schema lacks CHECK constraints for status strings.
- Worker licence enforcement blocks management sync but passive ingestion continues by policy.
- Diagnostics expose infrastructure details to administrators only.
- **Offline customer-controlled environment:** a local administrator can stop services, modify the database or hash
  file, alter the system clock, restore an older backup or delete all installation state. Clock rollback is detected
  and activation/renewal fail closed, but absolute tamper prevention is not possible without online attestation or
  trusted hardware. A reusable owner credential has a wider exposure window than one-time per-customer files; use a
  long unique passphrase and rotate it if exposure is suspected. See
  [commercial-license.md](commercial-license.md#security-limitations-in-an-offline-customer-controlled-environment).
- The owner credential hash is a verifier, not a plaintext secret, but it should still be protected: possession
  permits an offline brute-force attempt.
- The installer executable, clean Windows installation, Windows reboot and physical hardware remain unverified in
  this environment.
