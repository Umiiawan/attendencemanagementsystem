# Offline deployment

## Network behaviour

- No runtime internet access is required: no CDN, fonts, scripts, telemetry or cloud APIs.
- The API binds `0.0.0.0:5000` by default; LAN clients use `http://<server-ip>:5000`.
- PostgreSQL listens on localhost only.
- SignalR uses `/ws/*` over the same origin; a reverse proxy must forward WebSockets.

## Same-origin hosting

The published API serves the compiled SPA from `wwwroot` with a fallback to `index.html` for client routes.
API (`/api/*`), health (`/health`) and realtime (`/ws/*`) routes are never rewritten. Frontend configuration uses
relative URLs (`VITE_API_BASE_URL=/api/v1`, empty `VITE_WS_BASE_URL`), so no build-time host is embedded.

## HTTPS

Kestrel can terminate TLS directly (`Https:CertificatePath`, `Https:CertificatePassword` environment variables) or
sit behind IIS/ARP. Enable `Https:Redirect=true` once a certificate is configured. HSTS is sent only on HTTPS.

## Firewall

Allow inbound TCP 5000 from the approved LAN subnet only. Do not expose PostgreSQL, and do not disable the firewall
or antivirus.

## Offline licensing

Activation status, owner-credential verification, subscription renewal and legacy signature validation all run
locally in PostgreSQL and on the server. The software owner enters the confidential activation credential during
first installation and each six-month renewal; only its salted BCrypt hash is stored, in a protected local file.
Previously issued signed `.lic` files can still be imported from the login page or License page, and the vendor
**public** key is the only signing material installed on the customer server.

No licensing operation contacts the internet, and there is no remote kill switch or hidden remote access. Expiry
never changes a physical door state automatically. The subscription survives restart, reboot, upgrade, repair and
database backup/restore. A local administrator can still tamper with the machine, clock, database or hash file, so
absolute protection is not claimed; see
[commercial-license.md](commercial-license.md#security-limitations-in-an-offline-customer-controlled-environment).
