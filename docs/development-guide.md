# Development guide (macOS ARM64)

## Prerequisites

- .NET 8 SDK (any recent 8.0.x). `global.json` pins 8.0.428 with `latestFeature`.
- Node.js 20+, PostgreSQL 16 client and server tools.
- No Docker required.

## Run

```bash
export DOTNET_ROOT=/path/to/dotnet; export PATH="$DOTNET_ROOT:$PATH"
export ConnectionStrings__Default="Host=localhost;Port=5432;Database=attendance_dev;Username=<you>"
export Jwt__Key="$(openssl rand -base64 48)"
export License__PublicKeyPem="$(cat vendor/public.pem)"
dotnet run --project tools/AttendanceSystem.Setup -- migrate
dotnet run --project tools/AttendanceSystem.Setup -- configure-defaults
./scripts/run-macos.command
```

The launcher checks prerequisites, migrates, starts API and Worker, opens the browser and stops both on Ctrl+C.
ZKTeco remains unavailable on macOS by design.

## Test

```bash
dotnet test tests/AttendanceSystem.UnitTests/AttendanceSystem.UnitTests.csproj
ATTENDANCE_TEST_DB="Host=localhost;Port=5432;Database=attendance_phase4_test;Username=<you>" \
  dotnet test tests/AttendanceSystem.IntegrationTests/AttendanceSystem.IntegrationTests.csproj \
  --filter "FullyQualifiedName~Phase1PersistenceTests|FullyQualifiedName~Phase2PersistenceTests"
cd frontend && npm run build
```
