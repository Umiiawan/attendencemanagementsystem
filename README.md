# Attendance Management System

An on-premises attendance and door access platform built around ASP.NET Core, PostgreSQL, React, and device integrations. It provides authenticated APIs and dashboards for employees, attendance, doors, devices, licensing, and audit history.

## Architecture

- `src/AttendanceSystem.Api`: ASP.NET Core Web API, JWT authentication, license enforcement, REST endpoints, health check, and SignalR hubs.
- `src/AttendanceSystem.Application`: application contracts, DTOs, and service abstractions.
- `src/AttendanceSystem.Infrastructure`: EF Core persistence, application services, licensing, reporting, and punch processing.
- `src/AttendanceSystem.DAL`: device driver abstractions and integrations.
- `src/AttendanceSystem.Realtime`: SignalR hub contracts.
- `src/AttendanceSystem.Worker`: Windows Worker Service for device synchronization, attendance finalization, license monitoring, and backups.
- `frontend`: React 18, TypeScript, Vite, and Tailwind dashboard.
- `tools/AttendanceSystem.VendorTool`: vendor-only RSA-PSS commercial license console/CLI (never shipped to customers).
- `tests`: unit and API integration tests.

## Technology stack

.NET 8, ASP.NET Core Web API, EF Core, PostgreSQL, SignalR, JWT, Serilog, React 18, TypeScript 5, Vite 5, Tailwind CSS 3, TanStack Query, and Zustand.

## Prerequisites

- .NET 8 SDK
- Node.js 20 or newer and npm
- PostgreSQL 15 or newer
- `pg_dump` on the Worker host for automated backups
- Docker Desktop only if using the local PostgreSQL/pgAdmin Compose services
- Windows Server for production Windows Service deployment

## Quick start

0. Use the .NET 8 SDK pinned by `global.json`; the solution file is `AttendanceSystem.sln`.
1. Start a local PostgreSQL instance or run `docker compose up -d postgres pgadmin`.
2. Create an empty development database, set `ConnectionStrings__Default`, apply the included EF Core migrations with `dotnet run --project tools/AttendanceSystem.Setup -- migrate`, then run `... -- configure-defaults` to seed the installation time zone, default punch policy, shift and department. The migration command intentionally refuses to adopt a non-empty database without migration history; back it up and perform a reviewed baseline before upgrading a legacy installation. See [MIGRATIONS.md](MIGRATIONS.md).
3. Set API configuration with user secrets or environment variables:

   ```sh
   cd src/AttendanceSystem.Api
   dotnet user-secrets set 'ConnectionStrings:Default' 'Host=localhost;Port=5432;Database=attendance;Username=attendance;Password=YOUR_LOCAL_PASSWORD'
   dotnet user-secrets set 'Jwt:Key' 'REPLACE_WITH_A_RANDOM_SECRET_AT_LEAST_32_BYTES'
   dotnet user-secrets set 'License:PublicKeyPem' '-----BEGIN PUBLIC KEY-----...'
   dotnet run
   ```

   The API listens on `http://localhost:5000`; Swagger is enabled only in Development. Health is available at `/health`.
4. In another terminal:

   ```sh
   cd frontend
   cp .env.example .env
   npm ci
   npm run dev
   ```

   Vite serves the UI and proxies `/api` and `/ws` to the API on port 5000.
5. Configure the Worker using the same database connection and public license key, then run `dotnet run --project src/AttendanceSystem.Worker` for local worker development.

## Database configuration

The API, Worker, and Setup CLI require `ConnectionStrings:Default`. Set it through environment variables such as `ConnectionStrings__Default`, a secret manager, or local user secrets. Do not commit passwords. Apply schema changes explicitly with the Setup CLI; API and Worker startup do not mutate the database.

After migration, create the first administrator from the browser onboarding screen. The software owner activates the
six-month subscription there with the confidential owner credential, then the one-time administrator signup and
company setup follow. The legacy protected `admin-bootstrap` workflow remains for repair/offline recovery and is
documented in [MIGRATIONS.md](MIGRATIONS.md).

## Development and verification

```sh
DOTNET_CLI_HOME=/tmp/dotnet-home dotnet build src/AttendanceSystem.Api/AttendanceSystem.Api.csproj
DOTNET_CLI_HOME=/tmp/dotnet-home dotnet build src/AttendanceSystem.Worker/AttendanceSystem.Worker.csproj
DOTNET_CLI_HOME=/tmp/dotnet-home dotnet test tests/AttendanceSystem.UnitTests/AttendanceSystem.UnitTests.csproj
npm --prefix frontend run build
```

The API and Worker share application and infrastructure services. Keep domain decisions in application services. ZKTeco remains a stub until its vendor SDK is supplied. Hikvision connection tests use HTTP and do not require a vendor SDK.

## Licensing

Attendance System is proprietary commercial software under [LICENSE](LICENSE); third-party notices are in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The subscription is six calendar months with a seven-day grace
period by default. The software owner activates and renews it with a confidential, reusable credential verified
against a BCrypt hash file; the credential is never stored in source, the frontend, logs, API responses or the
database. See [docs/commercial-license.md](docs/commercial-license.md) for the owner provisioning procedure, the
first-installation flow, renewal behaviour and the documented offline security limitations.

The owner provisions the hash interactively:

```sh
AttendanceSystem.Setup.exe owner-credential set
```

Previously issued signed `.lic` files remain supported: configure the vendor public key as `License:PublicKeyPem`
and import the file as an administrator. A valid signed license and an owner subscription coexist; the later expiry
is effective. Keep the signing private key out of the customer deployment. See
[`tools/AttendanceSystem.VendorTool/README.md`](tools/AttendanceSystem.VendorTool/README.md) for legacy key
generation and issuance.

## Frontend setup

Copy `frontend/.env.example` to `.env`. `VITE_API_BASE_URL` defaults to `/api/v1` and `VITE_WS_BASE_URL` defaults to the current origin. Never place secrets in Vite variables; Vite values are bundled into browser code.

## Windows offline installer

The offline installer source is complete: self-contained Windows x64 API/Worker/Setup, compiled frontend, all eight
migrations, bundled PostgreSQL 16.10 x64 and VC++ runtime, automatic database creation/migrations, generated
protected credentials, automatic PostgreSQL/API/Worker services, firewall option, automatic browser launch, owner
activation, upgrade preservation and uninstall data preservation. See
[docs/installation-guide.md](docs/installation-guide.md) and [installer/README.md](installer/README.md).

The executable was **not compiled in this macOS environment**. Build it on Windows with Inno Setup 6 or run the
Windows GitHub Actions workflow; the exact owner credential and build procedure, payload hashes and Windows
acceptance checklist are in [docs/windows-installer-build.md](docs/windows-installer-build.md).

## Troubleshooting

- **API exits at startup:** configure `ConnectionStrings:Default` and a JWT key of at least 32 bytes.
- **Database health check fails:** check PostgreSQL reachability, database name, and account permissions.
- **Browser requests are blocked:** set `Cors:AllowedOrigins` to the exact trusted UI origins; the default policy denies cross-origin requests.
- **SignalR fails behind IIS:** enable WebSocket Protocol and proxy `/ws/*` with WebSocket support.
- **Subscription is read-only:** verify the subscription expiry or legacy license HWID/expiry; an expired
  subscription is renewed by the software owner on `/renew` with the owner activation credential.
- **Owner activation says "not configured":** provision the BCrypt hash with
  `AttendanceSystem.Setup.exe owner-credential set` or set `License:OwnerCredentialHashPath`.
- **Backups are skipped:** install PostgreSQL client tools on the Worker host and ensure `pg_dump` is on its `PATH`.
- **Device operations fail:** verify network reachability and device credentials/settings; the ZKTeco driver is intentionally a stub.

## Release documentation

See [`DEPLOYMENT.md`](DEPLOYMENT.md) for Windows Server hosting and [`BACKUP_RECOVERY.md`](BACKUP_RECOVERY.md) for restore procedures. Development database and pgAdmin services are described in `docker-compose.yml`; the API and Worker run natively for device compatibility.
