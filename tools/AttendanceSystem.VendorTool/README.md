# Attendance System Vendor Tool (vendor-only)

This standalone .NET 8 tool issues RSA-PSS-signed commercial licenses and provides a local graphical console for
the software owner on macOS, Windows or Linux. **Never include this project, the private key or the vendor history
in a customer installer or customer source distribution.**

## Graphical console

```bash
dotnet run --project tools/AttendanceSystem.VendorTool -- gui
```

The console binds to `http://127.0.0.1:5077` and opens a local browser. Features:

- customer name, email, machine hardware ID, product name, six-month term and grace period;
- import a customer `.json` license request and generate a renewal;
- issue date, validity start and expiry displayed;
- download the signed `.lic` file;
- searchable local issuance history, CSV export and copy-details;
- protected signing-key status (content never displayed).

The private key defaults to `~/.attendance-vendor/private.pem` and must be mode `600` on Unix. The GUI refuses to
start if the key is group/other-readable. History is stored in the same protected directory. Override with
`--private`, `--public`, `--data` and `--port`.

## CLI fallback

```bash
# Generate an RSA keypair (refuses to replace an existing private key)
dotnet run --project tools/AttendanceSystem.VendorTool -- gen-keys --private private.pem --public public.pem

# Six-month commercial license
dotnet run --project tools/AttendanceSystem.VendorTool -- create \
  --hwid <64-hex-machine-id> --customer "Acme Pvt Ltd" --email admin@acme.example \
  --months 6 --grace-days 7 --tier commercial --product "Attendance System" \
  --out acme.lic --private private.pem

# Renew from the customer's downloaded request
dotnet run --project tools/AttendanceSystem.VendorTool -- renew \
  --request license-request.json --out acme-renewal.lic --private private.pem

# Verify
dotnet run --project tools/AttendanceSystem.VendorTool -- verify --license acme.lic --public public.pem
```

The signed payload contains a unique license ID, customer name/email, product name, machine hardware ID, issue
date, validity start, expiry date, grace period, feature limits and tier. The private key is never printed or
transmitted. Only the matching **public** key is installed in the customer application
(`License:PublicKeyPem`).

## Customer activation

The primary activation path is **owner-controlled**: the software owner provisions a confidential activation
credential, then enters it on the customer server's `/onboarding` page (and again at each six-month renewal). See
[../../docs/commercial-license.md](../../docs/commercial-license.md). Routine renewals do not use this vendor tool.

This RSA tool remains supported for **existing installations** that already hold a previously issued signed
`.lic` file. The customer imports it from the collapsible *Existing installation* section on the login page with
an administrator account. Import works offline and is rate-limited; the standard signed term is six calendar
months, renewal warnings begin 15 days before expiry and the grace period defaults to 7 days. A valid signed
license and an owner subscription coexist; the later expiry is effective.
