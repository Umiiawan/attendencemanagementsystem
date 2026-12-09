# Vendor license tool (private — never ship to customers)

The signing private key and this tool must remain inside the vendor organisation. The customer installation only
receives the public key (`License:PublicKeyPem`).

## 1. Generate the signing keypair (once)

```
dotnet run --project tools/AttendanceSystem.VendorTool -- gen-keys --private private.pem --public public.pem
```

Back up `private.pem` offline. The tool refuses to overwrite it without `--force`.

## 2. Issue a first license (six months by default)

```
dotnet run --project tools/AttendanceSystem.VendorTool -- create \
  --hwid <64-hex HWID from the customer login page> \
  --customer "Customer name" --email admin@customer.example \
  --months 6 --grace-days 7 --out customer.lic --private private.pem
```

## 3. Issue a renewal from the customer request file

The customer downloads `renewal-request-<hwid>-<date>.json` from the License page.
```
dotnet run --project tools/AttendanceSystem.VendorTool -- renew \
  --request renewal-request-ab12cd34-20260101.json \
  --months 6 --grace-days 7 --out customer-renewal.lic --private private.pem
```

## 4. Verify before sending

```
dotnet run --project tools/AttendanceSystem.VendorTool -- verify --license customer.lic --public public.pem
```

Send only the `.lic` file and the public key to the customer. Never send `private.pem`.
