# Sprint E — commercial licensing and vendor control

Completed: 8 December 2026. Extends the existing RSA-PSS offline licensing architecture; no licensing primitive was
replaced. Windows installer compilation remains blocked on a Windows build host, so installer changes are source-level
and unverified.

## 1. Commercial license and third-party notices

- Added [LICENSE](../LICENSE): proprietary commercial software license, six-calendar-month subscription, seven-day
  grace, restricted-mode terms, no resale/reverse engineering, third-party rights preserved.
- Added [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) covering .NET/ASP.NET/EF Core (MIT), Npgsql (PostgreSQL
  License), Serilog (Apache-2.0), Swashbuckle (BSD-3-Clause), React/React Router/TanStack/axios (MIT), lucide (ISC),
  Vite/Tailwind (MIT), TypeScript (Apache-2.0), xUnit/Playwright (Apache-2.0) and PostgreSQL.
- Added [docs/commercial-license.md](commercial-license.md) and copied the license, notices and commercial guide to
  `release/customer/`. The installer source includes them in `{app}\Docs`.
- No MIT license is applied to the proprietary application code.

## 2. Signed license content and storage

The signed payload now includes license ID, customer name/email, **product name**, hardware ID, issue date,
**validity start**, expiry, grace period, tier/features and RSA-PSS SHA-256 signature. `ProductName` and
`ValidityStart` are optional when reading older payloads for backward compatibility; every newly issued license
contains them.

- Migration `20261207191123_SprintECommercialLicense` adds `licenses.product_name` and `licenses.validity_start`
  with safe defaults. Applied to isolated PostgreSQL 16 databases.
- Vendor issuance is limited to **1–6 calendar months** (default/graphical console: 6). Customer import rejects a
  term longer than six months, validity start in the future, already-expired licenses, wrong machine, invalid
  signature, duplicate license ID and invalid customer data.
- License status now includes issued/validity/expiry dates, customer, product, grace days and warning days.
- Existing protections remain: RSA-PSS, hardware binding, expiry/grace enforcement, clock-rollback detection,
  protected storage, server-side middleware and worker enforcement.

## 3. Login activation experience

Added an activation panel to the login screen:

- unactivated: professional “Activation required” panel with machine hardware ID, **Copy Machine ID**,
  **Download License Request**, signed-file import and vendor contact details;
- import works **without an active license** but always requires administrator credentials; it is rate-limited per
  IP and uses the existing login throttle; non-admin credentials return 403;
- success and failure messages are explicit (signature, wrong machine, duplicate, expired, role);
- active: expiry date and remaining days; warnings begin 15 days before expiry; Grace and Expired states show
  prominent renewal notices and preserve the renewal/import workflow;
- anonymous endpoints: `GET /api/v1/public/license`, `POST /api/v1/public/license/request`,
  `POST /api/v1/public/license/import`. The license middleware whitelists this activation surface; all other
  management writes still follow the restricted-mode policy.

Vendor branding is configured under `Vendor:*` (provider, support email/phone, WhatsApp, website, renewal
instructions) and rendered on activation, warning, grace and expiry notices. Empty contact fields are hidden; no
contact details were invented. Product name and warning days are under `License:ProductName` and
`License:WarningDays` (15).

## 4. Vendor graphical console

`tools/AttendanceSystem.VendorTool` (never shipped to customers) now has a macOS-compatible local browser GUI while
keeping the CLI:

- customer/company, email, machine ID, product, six-month term, grace, tier, validity start;
- import customer request JSON and issue a renewal;
- display/save signed `.lic`, download, copy details;
- searchable local issuance history, CSV export;
- protected private key (`~/.attendance-vendor/private.pem`, mode 600; refuses group/other-readable keys) and
  mode-600 history; key content is never displayed;
- loopback-only server (`127.0.0.1:5077`), no internet dependency.

CLI `create`/`renew`/`verify` remain, with `--product` and `--valid-from` support; `renew` uses the request’s email
or `--email`. See `tools/AttendanceSystem.VendorTool/README.md`.

## 5. Installer source integration

Updated `installer/AttendanceSystem.iss` and `installer/build-installer.ps1`:

- application starts **unactivated**; no license/test account/shared password is bundled;
- **Create administrator** shortcut and post-install `admin-bootstrap` action;
- customer licensing config is generated at build time from `VENDOR_PUBLIC_KEY_PATH` (public key only) plus
  optional vendor branding/contact variables; private key material is rejected;
- build refuses to package the vendor tool, `vendor-private`, `private*.pem` or any `.lic` file;
- repair/upgrade preserves PostgreSQL data including the imported license (database lives outside `{app}`).

**Not verified:** the installer executable has not been compiled, and no clean Windows install/repair/upgrade was
executed. Windows publications remain stale.

## 6. Mandatory verification

| # | Check | Result | Evidence |
|---|---|---|---|
| 1 | First installation without a license | PASS | Isolated DB; login shows Activation required, HWID, request and vendor contacts |
| 2 | License request generation | PASS | Browser download; JSON includes HWID, company, email, product |
| 3 | Valid six-month license activation | PASS | Vendor GUI file imported; DB `product_name`, validity/expiry; 182 days |
| 4 | Wrong-machine rejection | PASS | Browser error “different hardware ID” |
| 5 | Invalid signature rejection | PASS | Browser error “signature”; integration test |
| 6 | Fifteen-day renewal warning | PASS | 16 days: no warning; 10 days: warning + day count |
| 7 | Seven-day grace period | PASS | `Grace`, management allowed, renewal notice |
| 8 | Expired restricted mode | PASS | Login available, `Read-only mode`, reports/renewal allowed, writes 402 (Sprint D) |
| 9 | Successful renewal | PASS | New six-month license imported; status Active |
| 10 | Persistence after restart | PASS | API restart, status Active |
| 11 | Clock rollback protection | PASS | `ClockRollback`, read-only; restored afterwards |
| 12 | Vendor-generated accepted | PASS | GUI-generated `.lic` imported by customer app |
| 13 | Login and activation browser workflows | PASS | 3/3 Sprint E scenarios |
| 14 | Installer excludes private keys/vendor tool | PASS (source) | Static assertions over `.iss` and build script |

Additional checks: non-admin import 403; activation request rate-limit returns 429; production 6-month cap test;
wrong signature/wrong machine do not replace an active license.

## 7. Fresh regression

- Backend Release build: 0 warnings, 0 errors.
- Frontend TypeScript: 0 errors; production build success.
- Unit tests: 83/83.
- Integration tests: 37/37 (includes four Sprint E licensing tests and 37 total).
- Browser: Sprint C 34/34, Sprint D 7/7, Sprint E 3/3 = 44/44; two expected console errors in Sprint C.
- Responsive 4/4 and offline localhost-only remain green.
- Four PDFs regenerated: Quick Start 19 pp/1,549,019 B; User Manual 28 pp/2,154,205 B; Installation 18 pp/288,327 B;
  Hardware Compatibility 11 pp/203,745 B.

## 8. Remaining defects / not claimed

- Windows installer executable not compiled; repair/upgrade preservation is implemented in source but unverified.
- No physical Hikvision/ZKTeco verification; ZKTeco remains unsupported.
- Access-schedule authoring and ISAPI biometric enrolment remain unimplemented.
- Vendor GUI is a local loopback tool, not a multi-user signing service; history is local to the vendor machine.
- Customer PDF screenshots include the synthetic test administrator label used during verification.
- No production-readiness claim.
