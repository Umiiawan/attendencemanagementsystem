# Third-party notices

Attendance System includes the following third-party components. Their licenses remain in force; the
proprietary [LICENSE](LICENSE) does not restrict rights granted by these licenses. Full license texts are available in the corresponding package distributions or from the upstream projects.
Windows builds collect available verbatim notices from resolved NuGet/npm packages and published runtime
components into Docs/DependencyNotices; the inventory records packages without bundled notice files.
This collection does not resolve missing upstream or PostgreSQL third-party DLL notices.

## Application and services (.NET 8)

| Component | License | Project |
|---|---|---|
| .NET 8 runtime / ASP.NET Core / EF Core | Windows runtime: .NET Library License; source and library packages: MIT | https://github.com/dotnet/aspnetcore |
| Npgsql.EntityFrameworkCore.PostgreSQL / Npgsql | PostgreSQL License | https://github.com/npgsql/efcore.pg |
| Serilog, Serilog.AspNetCore, Serilog.Settings.Configuration, Serilog.Sinks.Console, Serilog.Sinks.File | Apache-2.0 | https://serilog.net |
| Swashbuckle.AspNetCore | BSD-3-Clause | https://github.com/domaindrivendev/Swashbuckle.AspNetCore |
| AspNetCore.HealthChecks.NpgSql | Apache-2.0 | https://github.com/Xabaril/AspNetCore.Diagnostics.HealthChecks |
| System.CommandLine | MIT | https://github.com/dotnet/command-line-api |
| Microsoft.AspNetCore.Authentication.JwtBearer | MIT | https://github.com/dotnet/aspnetcore |
| SkiaSharp / SkiaSharp.NativeAssets.Win32 / SkiaSharp.NativeAssets.macOS / SkiaSharp.NativeAssets.Linux.NoDependencies | MIT | https://github.com/mono/SkiaSharp |

## Frontend

| Component | License | Project |
|---|---|---|
| React, React DOM | MIT | https://react.dev |
| React Router | MIT | https://reactrouter.com |
| TanStack Query | MIT | https://tanstack.com/query |
| axios | MIT | https://axios-http.com |
| lucide-react | ISC | https://lucide.dev |
| Microsoft SignalR client | MIT | https://github.com/dotnet/aspnetcore |
| Vite | MIT | https://vitejs.dev |
| TypeScript | Apache-2.0 | https://www.typescriptlang.org |
| Tailwind CSS | MIT | https://tailwindcss.com |

## Development and test tooling (not distributed to customers)

| Component | License | Project |
|---|---|---|
| xUnit.net | Apache-2.0 | https://xunit.net |
| Testcontainers for .NET | MIT | https://dotnet.testcontainers.org |
| SSH.NET (transitive test dependency, pinned above the vulnerable 2023.0.0 version) | MIT | https://github.com/sshnet/SSH.NET |
| Playwright | Apache-2.0 | https://playwright.dev |
| Google Chrome (test PDF printing only) | Chrome proprietary license | https://www.google.com/chrome |

## Database

The Windows installer bundles the official PostgreSQL 16.16 Windows x64 binaries (trimmed to `pgsql/bin`,
`pgsql/lib` and `pgsql/share`) under the PostgreSQL License. Source:
https://www.postgresql.org/about/licence/

```
PostgreSQL Database Management System
(formerly known as Postgres, then as Postgres95)

Portions Copyright (c) 1996-2026, PostgreSQL Global Development Group
Portions Copyright (c) 1994, The Regents of the University of California

Permission to use, copy, modify, and distribute this software and its documentation for any purpose, without fee,
and without a written agreement is hereby granted, provided that the above copyright notice and this paragraph and
the following two paragraphs appear in all copies.

IN NO EVENT SHALL THE UNIVERSITY OF CALIFORNIA BE LIABLE TO ANY PARTY FOR DIRECT, INDIRECT, SPECIAL, INCIDENTAL, OR
CONSEQUENTIAL DAMAGES, INCLUDING LOST PROFITS, ARISING OUT OF THE USE OF THIS SOFTWARE AND ITS DOCUMENTATION, EVEN IF
THE UNIVERSITY OF CALIFORNIA HAS BEEN ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

THE UNIVERSITY OF CALIFORNIA SPECIFICALLY DISCLAIMS ANY WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE. THE SOFTWARE PROVIDED HEREUNDER IS ON AN "AS IS"
BASIS, AND THE UNIVERSITY OF CALIFORNIA HAS NO OBLIGATIONS TO PROVIDE MAINTENANCE, SUPPORT, UPDATES, ENHANCEMENTS, OR
MODIFICATIONS.
```

## Microsoft Visual C++ runtime

The installer also bundles the official Microsoft Visual C++ 2015-2022 Redistributable (x64) bootstrapper for the
PostgreSQL runtime, under Microsoft's redistributable terms:
https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist

The redistributable is installed offline as part of the PostgreSQL component. It is not modified.

## Installer compiler

Inno Setup 6 is used to compile the installer; its existing copyright notices are retained.
Exact compiler version and applicable terms must be confirmed before distribution: https://jrsoftware.org/

## Vendor-only tooling

`AttendanceSystem.VendorTool` (including the graphical console) is proprietary vendor tooling and is **not**
part of the customer distribution or installer. It must not be copied into a customer deployment.
