# Windows Server Deployment

This guide deploys the API and Worker natively on Windows Server. Keep the API and Worker binaries on a protected server; device drivers may require local Windows networking or vendor SDK files.

## 1. PostgreSQL installation

1. Install a supported PostgreSQL server and PostgreSQL client tools on the database/Worker hosts.
2. Create a dedicated database and least-privilege application login. Restrict PostgreSQL listener and `pg_hba.conf` to the API/Worker hosts.
3. Apply schema with the published Setup CLI: `AttendanceSystem.Setup.exe migrate`. For a new database, this applies the checked-in EF Core migrations. The CLI refuses to migrate an existing non-empty database with no migration history; take a backup and complete a reviewed schema baseline before upgrading legacy data. See [MIGRATIONS.md](MIGRATIONS.md).
4. Confirm `pg_isready` and `pg_dump` are available to the Worker service account.

## 2. API deployment

1. Publish the API on a trusted build machine: `dotnet publish src/AttendanceSystem.Api/AttendanceSystem.Api.csproj -c Release -o publish/api`.
2. Copy the publish output to a restricted directory, such as `C:\\AttendanceSystem\\Api`.
3. Configure environment variables in the hosting service/IIS application pool environment or a protected configuration provider:

   - `ConnectionStrings__Default`
   - `Jwt__Issuer`
   - `Jwt__Audience`
   - `Jwt__Key` (random secret, at least 32 bytes)
   - `Jwt__ExpiryMinutes`
   - `License__PublicKeyPem` (vendor public key only)
   - `License__HardwareId` only when using a managed hardware identifier override
   - `Cors__AllowedOrigins__0` (exact UI origin)
   - `ASPNETCORE_ENVIRONMENT=Production`
   - `ASPNETCORE_URLS=http://127.0.0.1:5000` when IIS is the reverse proxy

   Use a secret store or protected machine-level environment; do not put credentials in source control or public web roots.
4. For direct LAN hosting without IIS, bind to a private interface/approved LAN address. The API defaults to `http://0.0.0.0:5000`; terminate TLS at a trusted reverse proxy or configure a properly protected HTTPS endpoint. Do not expose plain HTTP to untrusted networks.

## 3. IIS and HTTPS

1. Install the ASP.NET Core Hosting Bundle matching .NET 8 and enable IIS WebSocket Protocol.
2. Create an IIS site/application pool with a dedicated identity and no unnecessary write permissions.
3. Configure IIS as a reverse proxy to the API on localhost port 5000 (ARR/URL Rewrite, if used). Preserve `/api/*`, `/health`, and `/ws/*`; enable WebSocket proxying for SignalR.
4. Bind a trusted certificate to HTTPS. Redirect HTTP to HTTPS, configure modern TLS, and forward the original scheme/host headers through the trusted proxy.
5. Restrict inbound firewall rules to approved client subnets on HTTPS. If direct API hosting is intentionally used, allow only the configured API port from the LAN.

## 4. Windows Worker Service

1. Publish the worker: `dotnet publish src/AttendanceSystem.Worker/AttendanceSystem.Worker.csproj -c Release -o publish/worker`.
2. Install the output under `C:\\AttendanceSystem\\Worker` and configure the service account with database access, device network access, log/backup directory permissions, and PostgreSQL client tools on `PATH`.
3. Set `ConnectionStrings__Default`, `License__PublicKeyPem`, and any Worker options as machine/service environment variables. Worker options include device sync seconds, license check minutes, finalization cron, backup cron/directory, and backup retention days.
4. Register the service from an elevated PowerShell prompt:

   ```powershell
   New-Service -Name AttendanceSystemWorker -DisplayName "Attendance System Worker" -BinaryPathName "C:\AttendanceSystem\Worker\AttendanceSystem.Worker.exe" -StartupType Automatic
   Start-Service AttendanceSystemWorker
   Get-Service AttendanceSystemWorker
   ```

5. Configure service recovery actions and monitor the Windows Event Log and application log directory. The Worker currently writes structured logs to its configured Serilog sinks. An example repeat-safe install/upgrade sequence is in [`deployment/Install-AttendanceSystem.ps1`](deployment/Install-AttendanceSystem.ps1).

## 5. Firewall and LAN access

Allow only the required flows: user LAN to HTTPS/IIS, API/Worker hosts to PostgreSQL, API/Worker hosts to attendance devices, and Worker to any remote backup target. Avoid broad inbound rules. Device and PostgreSQL ports depend on the local deployment configuration.

## 6. Production checks

- Confirm `/health` reports PostgreSQL ready and HTTPS works from an approved client.
- Confirm the production API has no Swagger UI, valid JWT signing configuration, and exact CORS origins.
- Import a vendor-issued license and verify status before opening write operations.
- Check IIS WebSocket handling and all three hub routes.
- Confirm service identity, device connectivity, scheduled jobs, and backup restore procedure.
- See [`BACKUP_RECOVERY.md`](BACKUP_RECOVERY.md) for backup validation and recovery steps.
