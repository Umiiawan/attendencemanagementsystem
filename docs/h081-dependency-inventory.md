# H08.1 bundled dependency inventory

This is the shipping inventory for the Windows x64 installer candidate. Notices: `THIRD-PARTY-NOTICES.md`.
The installer does not download dependencies at customer install time.

## Runtime bundled by the installer

| Dependency | Version / form | Purpose | Redistribution / notice |
|---|---|---|---|
| .NET runtime and ASP.NET Core shared framework | .NET **8.0.34**, self-contained `win-x64` publish | API, Worker, Setup | MIT; runtime files are in the self-contained publish |
| Frontend production assets | React 18.3.1 / React Router DOM 7.18.8 / TypeScript 5.7.3 / Vite 5 built output in `Api\wwwroot` | Browser UI, same-origin | npm package notices; no Node runtime shipped |
| PostgreSQL | **16.16**, official EnterpriseDB Windows x64 binaries trimmed to `pgsql/bin`, `pgsql/lib`, `pgsql/share` | Database, `initdb`, `pg_ctl`, `pg_dump`, `pg_restore` | PostgreSQL License; see `installer/postgres/README.md` |
| Microsoft Visual C++ 2015-2022 x64 runtime | `VC_redist.x64.exe` (bundled offline) | VC++ native runtime dependencies | Microsoft redistributable terms |
| SkiaSharp | 2.88.8 | Image decode/validation/thumbnails | MIT; `libSkiaSharp.dll` from `SkiaSharp.NativeAssets.Win32` 2.88.8 |
| SkiaSharp.NativeAssets.Win32 | 2.88.8 | Windows native Skia library | MIT |
| SkiaSharp.NativeAssets.Linux.NoDependencies | 2.88.8 | Linux x64 CI/integration test native library; excluded from Windows publish | MIT |
| BCrypt.Net-Next | 4.0.3 | Password/owner verifier hashing | MIT-style package license; included in notices |
| Npgsql / EF Core PostgreSQL provider | 8.0.x / 8.0.10 | PostgreSQL access and migrations | PostgreSQL License / MIT; included in notices |
| Serilog packages | 8.x / 6.x | Logging | Apache-2.0 |
| Swashbuckle.AspNetCore | 6.9.0 | API documentation support | BSD-3-Clause |
| AspNetCore.HealthChecks.NpgSql | 8.0.2 | Health endpoint | Apache-2.0 |
| Microsoft.AspNetCore.Authentication.JwtBearer | 8.0.10 | JWT authentication | MIT |
| Microsoft.Extensions.Hosting.WindowsServices | 8.0.1 | Windows service hosting | MIT |
| Cronos | 0.11.1 | Cron scheduling | MIT |
| System.Management | 8.0.0 | Windows diagnostics | MIT |
| System.IdentityModel.Tokens.Jwt | 8.1.2 | Token handling | MIT |
| BCrypt / other transitive packages | resolved by NuGet lock at build | runtime | see `THIRD-PARTY-NOTICES.md` and package notices |

## Development/test-only (not shipped to customers)

Testcontainers, xUnit, SSH.NET (test-only pin ≥ 2026.0.1), Playwright/Chrome test tooling (`playwright-core` 1.66.1 now
declared in the frontend lock file), vendor/private license tooling and owner credential authoring commands are not part
of the customer publish. The customer Setup publish is
built with `CUSTOMER_BUILD` and excludes `owner-credential set/verify/path`.

Development dependency audit follow-up (separate task): the owner independently verified `npm audit --omit=dev`
reports 0 vulnerabilities, while the full `npm audit` reports 2 development-only advisories associated with
Vite/esbuild. Runtime/customer dependencies are not affected. Do not run `npm audit fix --force` as part of installer
work; schedule a controlled Vite/esbuild development-tooling upgrade separately.

## Offline and network guarantees

- No mandatory internet, Docker, Node.js, .NET SDK, external package manager, cloud database, AI service or image host at runtime.
- PostgreSQL listens on `127.0.0.1`; API defaults to `127.0.0.1`. LAN browser exposure requires the explicit installer task and a narrow Domain/Private firewall rule.
- No developer test fixtures, `.lic` files, private keys or plaintext owner credentials are published.
- Frontend npm audit (`npm audit --omit=dev`) reports 0 vulnerabilities after the React Router 7.18.8 security update; NuGet audit reports 0 vulnerable packages.

## Verification

`installer/build-installer.ps1` checks the PostgreSQL payload entries, `libSkiaSharp.dll`, frontend `index.html`,
required executable names, forbidden vendor/private material, and mutable-directory exclusion. Its generated
`build-manifest.json` records the exact PostgreSQL/VC++/SkiaSharp/artifact hashes for the Windows build.

## Local H08.1 packaging evidence (macOS cross-publish, not execution)

- Publish candidate: `release/h081/windows-publish/{api,worker,setup}`; API 127,945,902 bytes/373 files,
  Worker 124,147,912 bytes/362 files, Setup 123,491,584 bytes/348 files.
- Per-file checksums: `release/h081/windows-publish/SHA256SUMS.txt`.
- Preflight manifest: `release/h081/build-manifest.json`.
- Verified `libSkiaSharp.dll` in all three publishes, no development settings, no `.lic`, and no customer
  owner-credential command in the Setup binary. The Windows `.exe` artifacts cannot be executed on macOS.
