# 🏗️ Complete Solution Scaffold — Production-Ready

Yeh poora .NET solution structure hai. AI agent isse seedha `dotnet new` ke zariye generate kar sakta hai, ya aap manually copy kar sakte hain.

---

## 1. Directory Tree

```
AttendanceSystem/
├── AttendanceSystem.sln
├── .gitignore
├── .editorconfig
├── Directory.Build.props
├── Directory.Packages.props
├── README.md
├── docker-compose.yml
│
├── src/
│   ├── AttendanceSystem.Domain/
│   │   ├── AttendanceSystem.Domain.csproj
│   │   ├── Entities/
│   │   │   ├── User.cs
│   │   │   ├── Employee.cs
│   │   │   ├── Department.cs
│   │   │   ├── Shift.cs
│   │   │   ├── Device.cs
│   │   │   ├── Door.cs
│   │   │   ├── DoorDevice.cs
│   │   │   ├── TimeZone.cs
│   │   │   ├── TimeZoneSchedule.cs
│   │   │   ├── HolidayCalendar.cs
│   │   │   ├── Holiday.cs
│   │   │   ├── AccessLevel.cs
│   │   │   ├── AccessLevelDoor.cs
│   │   │   ├── EmployeeCredential.cs
│   │   │   ├── EmployeeDoorOverride.cs
│   │   │   ├── PunchPolicy.cs
│   │   │   ├── AttendanceLog.cs
│   │   │   ├── AttendanceSummary.cs
│   │   │   ├── AttendancePunchPair.cs
│   │   │   ├── DoorEvent.cs
│   │   │   ├── License.cs
│   │   │   ├── RenewalRequest.cs
│   │   │   ├── AuditLog.cs
│   │   │   └── SystemSetting.cs
│   │   ├── Enums/
│   │   │   ├── UserRole.cs
│   │   │   ├── DeviceStatus.cs
│   │   │   ├── DoorStatus.cs
│   │   │   ├── CredentialType.cs
│   │   │   ├── PunchPolicyType.cs
│   │   │   ├── IncompleteHandling.cs
│   │   │   ├── AttendanceStatus.cs
│   │   │   ├── DoorEventResult.cs
│   │   │   └── LicenseStatus.cs
│   │   └── Common/
│   │       └── BaseEntity.cs
│   │
│   ├── AttendanceSystem.Application/
│   │   ├── AttendanceSystem.Application.csproj
│   │   ├── Common/
│   │   │   ├── Result.cs
│   │   │   └── PagedResult.cs
│   │   ├── Abstractions/
│   │   │   ├── IAppDbContext.cs
│   │   │   ├── ICurrentUserService.cs
│   │   │   ├── IDateTime.cs
│   │   │   └── IPasswordHasher.cs
│   │   ├── DTOs/
│   │   │   ├── Auth/
│   │   │   ├── Devices/
│   │   │   ├── Doors/
│   │   │   ├── Employees/
│   │   │   ├── Attendance/
│   │   │   ├── Reports/
│   │   │   └── License/
│   │   ├── Services/                (interfaces)
│   │   │   ├── IAuthService.cs
│   │   │   ├── IDeviceService.cs
│   │   │   ├── IDoorService.cs
│   │   │   ├── IEmployeeService.cs
│   │   │   ├── IAttendanceService.cs
│   │   │   ├── IReportService.cs
│   │   │   ├── ILicenseService.cs
│   │   │   └── IAuditService.cs
│   │   └── PunchProcessing/         (from previous message)
│   │       ├── IPunchProcessor.cs
│   │       ├── Models.cs
│   │       └── PunchProcessor.cs
│   │
│   ├── AttendanceSystem.Infrastructure/
│   │   ├── AttendanceSystem.Infrastructure.csproj
│   │   ├── Persistence/
│   │   │   ├── AppDbContext.cs
│   │   │   ├── Configurations/       (EF Core entity configs)
│   │   │   ├── Migrations/          (auto-generated)
│   │   │   └── Seed/
│   │   │       └── DbSeeder.cs
│   │   ├── Services/                 (implementations)
│   │   │   ├── AuthService.cs
│   │   │   ├── DeviceService.cs
│   │   │   ├── DoorService.cs
│   │   │   ├── EmployeeService.cs
│   │   │   ├── AttendanceService.cs
│   │   │   ├── ReportService.cs
│   │   │   ├── AuditService.cs
│   │   │   └── CurrentUserService.cs
│   │   ├── Licensing/
│   │   │   ├── HwidProvider.cs
│   │   │   ├── ClockGuard.cs
│   │   │   └── LicenseValidator.cs
│   │   └── DependencyInjection.cs
│   │
│   ├── AttendanceSystem.DAL/         (Device Abstraction Layer)
│   │   ├── AttendanceSystem.DAL.csproj
│   │   ├── Models/
│   │   │   └── Common.cs            (DeviceInfo, DeviceUser, PunchRecord, etc.)
│   │   ├── IDeviceDriver.cs
│   │   ├── Base/
│   │   │   └── DeviceDriverBase.cs
│   │   ├── Drivers/
│   │   │   ├── ZKTecoDriver.cs
│   │   │   ├── HikvisionDriver.cs
│   │   │   └── (SupremaDriver.cs future)
│   │   ├── DeviceDriverFactory.cs
│   │   ├── DeviceConnectionManager.cs
│   │   └── DependencyInjection.cs
│   │
│   ├── AttendanceSystem.Api/
│   │   ├── AttendanceSystem.Api.csproj
│   │   ├── Program.cs
│   │   ├── appsettings.json
│   │   ├── appsettings.Development.json
│   │   ├── Controllers/
│   │   │   ├── AuthController.cs
│   │   │   ├── DevicesController.cs
│   │   │   ├── DoorsController.cs
│   │   │   ├── EmployeesController.cs
│   │   │   ├── AttendanceController.cs
│   │   │   ├── ReportsController.cs
│   │   │   ├── LicenseController.cs
│   │   │   ├── AccessLevelsController.cs
│   │   │   ├── TimeZonesController.cs
│   │   │   └── AuditController.cs
│   │   ├── Middleware/
│   │   │   ├── ExceptionHandlingMiddleware.cs
│   │   │   ├── LicenseGuardMiddleware.cs
│   │   │   └── RequestLoggingMiddleware.cs
│   │   ├── Hubs/
│   │   │   ├── AttendanceHub.cs
│   │   │   ├── DoorEventsHub.cs
│   │   │   └── DeviceStatusHub.cs
│   │   └── Extensions/
│   │       └── WebApplicationExtensions.cs
│   │
│   └── AttendanceSystem.Worker/      (Background service)
│       ├── AttendanceSystem.Worker.csproj
│       ├── Program.cs
│       ├── appsettings.json
│       ├── Workers/
│       │   ├── DeviceSyncWorker.cs
│       │   ├── DailyFinalizerWorker.cs
│       │   ├── LicenseMonitorWorker.cs
│       │   └── BackupWorker.cs
│       └── DependencyInjection.cs
│
├── tools/
│   └── AttendanceSystem.VendorTool/   (NOT shipped — vendor only)
│       ├── AttendanceSystem.VendorTool.csproj
│       └── Program.cs
│
└── tests/
    ├── AttendanceSystem.UnitTests/
    │   ├── AttendanceSystem.UnitTests.csproj
    │   ├── PunchProcessing/
    │   │   └── PunchProcessorTests.cs
    │   ├── Licensing/
    │   │   └── LicenseValidatorTests.cs
    │   └── Services/
    │       └── EmployeeServiceTests.cs
    └── AttendanceSystem.IntegrationTests/
        ├── AttendanceSystem.IntegrationTests.csproj
        └── Api/
            └── DevicesApiTests.cs
```

---

## 2. Root-Level Files

### `Directory.Build.props`

```xml
<Project>
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <LangVersion>12</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <WarningsNotAsErrors>CS1591</WarningsNotAsErrors>
    <GenerateDocumentationFile>false</GenerateDocumentationFile>
    <Authors>YourCompany</Authors>
    <Product>Attendance System</Product>
    <Version>1.0.0</Version>
  </PropertyGroup>
</Project>
```

### `Directory.Packages.props` (Central Package Management)

```xml
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>

  <ItemGroup Label="Entity Framework">
    <PackageVersion Include="Microsoft.EntityFrameworkCore" Version="8.0.10" />
    <PackageVersion Include="Microsoft.EntityFrameworkCore.Design" Version="8.0.10" />
    <PackageVersion Include="Microsoft.EntityFrameworkCore.Relational" Version="8.0.10" />
    <PackageVersion Include="Npgsql.EntityFrameworkCore.PostgreSQL" Version="8.0.10" />
  </ItemGroup>

  <ItemGroup Label="ASP.NET Core">
    <PackageVersion Include="Microsoft.AspNetCore.Authentication.JwtBearer" Version="8.0.10" />
    <PackageVersion Include="Microsoft.AspNetCore.OpenApi" Version="8.0.10" />
    <PackageVersion Include="Swashbuckle.AspNetCore" Version="6.9.0" />
  </ItemGroup>

  <ItemGroup Label="Validation & Mapping">
    <PackageVersion Include="FluentValidation.AspNetCore" Version="11.3.0" />
    <PackageVersion Include="FluentValidation.DependencyInjectionExtensions" Version="11.3.0" />
    <PackageVersion Include="Mapster" Version="7.4.0" />
  </ItemGroup>

  <ItemGroup Label="Auth & Security">
    <PackageVersion Include="BCrypt.Net-Next" Version="4.0.3" />
    <PackageVersion Include="System.IdentityModel.Tokens.Jwt" Version="8.1.2" />
  </ItemGroup>

  <ItemGroup Label="Device SDKs">
    <!-- ZKTeco COM interop — reference the DLL directly, not via NuGet -->
    <!-- <PackageReference Include="..." /> (see DAL csproj notes) -->
  </ItemGroup>

  <ItemGroup Label="Utilities">
    <PackageVersion Include="Serilog.AspNetCore" Version="8.0.3" />
    <PackageVersion Include="Serilog.Sinks.File" Version="6.0.0" />
    <PackageVersion Include="Serilog.Sinks.Console" Version="6.0.0" />
    <PackageVersion Include="ClosedXML" Version="0.104.2" />
    <PackageVersion Include="QuestPDF" Version="2024.10.3" />
    <PackageVersion Include="System.Management" Version="8.0.0" />
    <PackageVersion Include="Cronos" Version="0.8.4" />
  </ItemGroup>

  <ItemGroup Label="Testing">
    <PackageVersion Include="xunit" Version="2.9.2" />
    <PackageVersion Include="xunit.runner.visualstudio" Version="2.8.2" />
    <PackageVersion Include="Microsoft.NET.Test.Sdk" Version="17.11.1" />
    <PackageVersion Include="FluentAssertions" Version="6.12.1" />
    <PackageVersion Include="Moq" Version="4.20.72" />
    <PackageVersion Include="Microsoft.AspNetCore.Mvc.Testing" Version="8.0.10" />
    <PackageVersion Include="Testcontainers.PostgreSql" Version="3.10.0" />
  </ItemGroup>
</Project>
```

### `.gitignore`

```
bin/
obj/
*.user
*.suo
.vs/
.vscode/
*.db
*.db-shm
*.db-wal
appsettings.Local.json
license.lic
*.pfx
private.pem
public.pem
.sysmon.dat
logs/
publish/
```

### `.editorconfig` (short version)

```ini
root = true

[*]
charset = utf-8
end_of_line = lf
insert_final_newline = true
indent_style = space
indent_size = 4
trim_trailing_whitespace = true

[*.{json,yml,yaml}]
indent_size = 2

[*.cs]
csharp_style_namespace_declarations = file_scoped:suggestion
dotnet_sort_system_directives_first = true
```

### `docker-compose.yml`

```yaml
version: '3.9'

services:
  postgres:
    image: postgres:16-alpine
    container_name: attendance-postgres
    environment:
      POSTGRES_USER: attendance
      POSTGRES_PASSWORD: changeme_in_prod
      POSTGRES_DB: attendance
    ports:
      - "5432:5432"
    volumes:
      - pgdata:/var/lib/postgresql/data
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U attendance"]
      interval: 10s
      timeout: 5s
      retries: 5
    restart: unless-stopped

  pgadmin:
    image: dpage/pgadmin4:latest
    container_name: attendance-pgadmin
    environment:
      PGADMIN_DEFAULT_EMAIL: admin@local.dev
      PGADMIN_DEFAULT_PASSWORD: admin
    ports:
      - "5050:80"
    depends_on:
      - postgres
    restart: unless-stopped

volumes:
  pgdata:
```

---

## 3. Project Files (.csproj)

### `AttendanceSystem.Domain.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>AttendanceSystem.Domain</RootNamespace>
  </PropertyGroup>
</Project>
```

### `AttendanceSystem.Application.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>AttendanceSystem.Application</RootNamespace>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\AttendanceSystem.Domain\AttendanceSystem.Domain.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="FluentValidation.DependencyInjectionExtensions" />
    <PackageReference Include="Mapster" />
  </ItemGroup>
</Project>
```

### `AttendanceSystem.Infrastructure.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>AttendanceSystem.Infrastructure</RootNamespace>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\AttendanceSystem.Application\AttendanceSystem.Application.csproj" />
    <ProjectReference Include="..\AttendanceSystem.Domain\AttendanceSystem.Domain.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.EntityFrameworkCore" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Design">
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
      <PrivateAssets>all</PrivateAssets>
    </PackageReference>
    <PackageReference Include="Npgsql.EntityFrameworkCore.PostgreSQL" />
    <PackageReference Include="BCrypt.Net-Next" />
    <PackageReference Include="System.Management" />
  </ItemGroup>
</Project>
```

### `AttendanceSystem.DAL.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>AttendanceSystem.DAL</RootNamespace>
    <Platforms>x64</Platforms>          <!-- ZKTeco SDK is often 64-bit -->
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\AttendanceSystem.Domain\AttendanceSystem.Domain.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.Logging.Abstractions" Version="8.0.2" />
  </ItemGroup>

  <!-- ZKTeco official SDK — copy SDK DLL into ./libs/zkteco/ -->
  <!-- <ItemGroup>
    <Reference Include="zkemkeeper">
      <HintPath>..\..\libs\zkteco\zkemkeeper.dll</HintPath>
      <EmbedInteropTypes>false</EmbedInteropTypes>
    </Reference>
  </ItemGroup> -->
</Project>
```

### `AttendanceSystem.Api.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <RootNamespace>AttendanceSystem.Api</RootNamespace>
    <UserSecretsId>attendance-api-secrets</UserSecretsId>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\AttendanceSystem.Application\AttendanceSystem.Application.csproj" />
    <ProjectReference Include="..\AttendanceSystem.Infrastructure\AttendanceSystem.Infrastructure.csproj" />
    <ProjectReference Include="..\AttendanceSystem.DAL\AttendanceSystem.DAL.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.AspNetCore.Authentication.JwtBearer" />
    <PackageReference Include="Swashbuckle.AspNetCore" />
    <PackageReference Include="Serilog.AspNetCore" />
    <PackageReference Include="Serilog.Sinks.File" />
    <PackageReference Include="Serilog.Sinks.Console" />
    <PackageReference Include="ClosedXML" />
    <PackageReference Include="QuestPDF" />
    <PackageReference Include="FluentValidation.AspNetCore" />
  </ItemGroup>
</Project>
```

### `AttendanceSystem.Worker.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk.Worker">
  <PropertyGroup>
    <RootNamespace>AttendanceSystem.Worker</RootNamespace>
    <OutputType>Exe</OutputType>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\AttendanceSystem.Application\AttendanceSystem.Application.csproj" />
    <ProjectReference Include="..\AttendanceSystem.Infrastructure\AttendanceSystem.Infrastructure.csproj" />
    <ProjectReference Include="..\AttendanceSystem.DAL\AttendanceSystem.DAL.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.Hosting" Version="8.0.1" />
    <PackageReference Include="Microsoft.Extensions.Hosting.WindowsServices" Version="8.0.0" />
    <PackageReference Include="Serilog.AspNetCore" />
    <PackageReference Include="Serilog.Sinks.File" />
    <PackageReference Include="Serilog.Sinks.Console" />
    <PackageReference Include="Cronos" />
  </ItemGroup>
</Project>
```

### `AttendanceSystem.VendorTool.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>AttendanceSystem.VendorTool</RootNamespace>
    <OutputType>Exe</OutputType>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="System.CommandLine" Version="2.0.0-beta4.22272.1" />
  </ItemGroup>
</Project>
```

### `AttendanceSystem.UnitTests.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\..\src\AttendanceSystem.Application\AttendanceSystem.Application.csproj" />
    <ProjectReference Include="..\..\src\AttendanceSystem.Infrastructure\AttendanceSystem.Infrastructure.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" />
    <PackageReference Include="xunit" />
    <PackageReference Include="xunit.runner.visualstudio" />
    <PackageReference Include="FluentAssertions" />
    <PackageReference Include="Moq" />
  </ItemGroup>
</Project>
```

### `AttendanceSystem.IntegrationTests.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\..\src\AttendanceSystem.Api\AttendanceSystem.Api.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" />
    <PackageReference Include="xunit" />
    <PackageReference Include="xunit.runner.visualstudio" />
    <PackageReference Include="FluentAssertions" />
    <PackageReference Include="Microsoft.AspNetCore.Mvc.Testing" />
    <PackageReference Include="Testcontainers.PostgreSql" />
  </ItemGroup>
</Project>
```

---

## 4. AppSettings

### `src/AttendanceSystem.Api/appsettings.json`

```json
{
  "ConnectionStrings": {
    "Default": "Host=localhost;Port=5432;Database=attendance;Username=attendance;Password=changeme_in_prod"
  },
  "Jwt": {
    "Issuer": "AttendanceSystem",
    "Audience": "AttendanceSystem.UI",
    "Key": "REPLACE_WITH_32_BYTE_MINIMUM_SECRET_KEY_IN_USER_SECRETS",
    "ExpiryMinutes": 480
  },
  "License": {
    "FilePath": "license.lic",
    "PublicKeyPath": "public.pem",
    "WarnDaysBeforeExpiry": 15,
    "DefaultGraceDays": 7
  },
  "Cors": {
    "AllowedOrigins": [ "http://localhost:5173", "http://localhost:3000" ]
  },
  "Serilog": {
    "MinimumLevel": {
      "Default": "Information",
      "Override": {
        "Microsoft.EntityFrameworkCore": "Warning",
        "Microsoft.AspNetCore": "Warning"
      }
    },
    "WriteTo": [
      { "Name": "Console" },
      {
        "Name": "File",
        "Args": {
          "path": "logs/api-.log",
          "rollingInterval": "Day",
          "retainedFileCountLimit": 30
        }
      }
    ]
  },
  "AllowedHosts": "*"
}
```

### `src/AttendanceSystem.Worker/appsettings.json`

```json
{
  "ConnectionStrings": {
    "Default": "Host=localhost;Port=5432;Database=attendance;Username=attendance;Password=changeme_in_prod"
  },
  "Worker": {
    "DeviceSyncIntervalSeconds": 30,
    "DailyFinalizerCron": "55 23 * * *",
    "BackupCron": "0 23 * * *",
    "LicenseCheckIntervalMinutes": 60
  },
  "Serilog": {
    "MinimumLevel": { "Default": "Information" },
    "WriteTo": [
      { "Name": "Console" },
      {
        "Name": "File",
        "Args": {
          "path": "logs/worker-.log",
          "rollingInterval": "Day",
          "retainedFileCountLimit": 30
        }
      }
    ]
  }
}
```

---

## 5. Key Bootstrap Files

### `src/AttendanceSystem.Api/Program.cs`

```csharp
using AttendanceSystem.Api.Extensions;
using AttendanceSystem.Api.Hubs;
using AttendanceSystem.Api.Middleware;
using AttendanceSystem.Application;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Logging
builder.Host.UseSerilog((ctx, cfg) =>
    cfg.ReadFrom.Configuration(ctx.Configuration));

// Layers
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddDal(builder.Configuration);

// API
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddSignalR();
builder.Services.AddResponseCompression();

// Auth (JWT)
builder.Services.AddJwtAuth(builder.Configuration);

// CORS
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
     .AllowAnyHeader()
     .AllowAnyMethod()
     .AllowCredentials()));  // required for SignalR

// Health
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>();

var app = builder.Build();

// Pipeline
app.UseSerilogRequestLogging();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseMiddleware<RequestLoggingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors();
app.UseResponseCompression();
app.UseAuthentication();
app.UseAuthorization();

// License enforcement — after auth so we know the user, before controllers
app.UseMiddleware<LicenseGuardMiddleware>();

app.MapControllers();
app.MapHub<AttendanceHub>("/ws/attendance");
app.MapHub<DoorEventsHub>("/ws/doors");
app.MapHub<DeviceStatusHub>("/ws/devices");
app.MapHealthChecks("/health");

// Auto-migrate on startup (dev only)
if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    await DbSeeder.SeedAsync(scope.ServiceProvider);
}

app.Run();
```

### `src/AttendanceSystem.Worker/Program.cs`

```csharp
using AttendanceSystem.Application;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure;
using AttendanceSystem.Worker;
using AttendanceSystem.Worker.Workers;
using Serilog;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(o => o.ServiceName = "AttendanceSystem.Worker");

builder.Services.AddSerilog((sp, cfg) =>
    cfg.ReadFrom.Configuration(builder.Configuration));

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddDal(builder.Configuration);

builder.Services.AddHostedService<DeviceSyncWorker>();
builder.Services.AddHostedService<DailyFinalizerWorker>();
builder.Services.AddHostedService<LicenseMonitorWorker>();
builder.Services.AddHostedService<BackupWorker>();

var host = builder.Build();
await host.RunAsync();
```

### `src/AttendanceSystem.Infrastructure/DependencyInjection.cs`

```csharp
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.PunchProcessing;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Licensing;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AttendanceSystem.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, IConfiguration config)
    {
        services.AddDbContext<AppDbContext>(o =>
            o.UseNpgsql(config.GetConnectionString("Default"),
                b => b.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)));

        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IDeviceService, DeviceService>();
        services.AddScoped<IDoorService, DoorService>();
        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddScoped<IAttendanceService, AttendanceService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IPunchProcessor, PunchProcessor>();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();

        // License
        services.AddSingleton<ClockGuard>(sp =>
            new ClockGuard(AppContext.BaseDirectory));
        services.AddSingleton<LicenseValidator>(sp =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            var path = Path.Combine(AppContext.BaseDirectory,
                cfg["License:FilePath"] ?? "license.lic");
            return new LicenseValidator(
                path,
                sp.GetRequiredService<ClockGuard>(),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<LicenseValidator>>());
        });
        services.AddScoped<ILicenseService, LicenseService>();

        return services;
    }
}
```

### `src/AttendanceSystem.DAL/DependencyInjection.cs`

```csharp
using AttendanceSystem.DAL;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AttendanceSystem.DAL;

public static class DependencyInjection
{
    public static IServiceCollection AddDal(
        this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton<IDeviceDriverFactory, DeviceDriverFactory>();
        services.AddSingleton<DeviceConnectionManager>();
        return services;
    }
}
```

### `src/AttendanceSystem.Api/Extensions/AuthExtensions.cs`

```csharp
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace AttendanceSystem.Api.Extensions;

public static class AuthExtensions
{
    public static IServiceCollection AddJwtAuth(
        this IServiceCollection services, IConfiguration config)
    {
        var key = Encoding.UTF8.GetBytes(
            config["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key missing"));

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = config["Jwt:Issuer"],
                    ValidAudience = config["Jwt:Audience"],
                    IssuerSigningKey = new SymmetricSecurityKey(key),
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ClockSkew = TimeSpan.FromMinutes(1)
                };

                // SignalR: read token from query string
                o.Events = new JwtBearerEvents
                {
                    OnMessageReceived = ctx =>
                    {
                        var accessToken = ctx.Request.Query["access_token"];
                        var path = ctx.HttpContext.Request.Path;
                        if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/ws"))
                            ctx.Token = accessToken;
                        return Task.CompletedTask;
                    }
                };
            });

        services.AddAuthorization(o =>
        {
            o.AddPolicy("AdminOnly", p => p.RequireRole("admin"));
            o.AddPolicy("AdminOrHr", p => p.RequireRole("admin", "hr"));
            o.AddPolicy("AnyRole", p => p.RequireRole("admin", "hr", "guard"));
        });

        return services;
    }
}
```

---

## 6. Setup Commands (One-Time)

```bash
# 1. Clone / create directory
mkdir AttendanceSystem && cd AttendanceSystem

# 2. Create solution and projects
dotnet new sln -n AttendanceSystem

dotnet new classlib -n AttendanceSystem.Domain       -o src/AttendanceSystem.Domain
dotnet new classlib -n AttendanceSystem.Application  -o src/AttendanceSystem.Application
dotnet new classlib -n AttendanceSystem.Infrastructure -o src/AttendanceSystem.Infrastructure
dotnet new classlib -n AttendanceSystem.DAL          -o src/AttendanceSystem.DAL
dotnet new webapi   -n AttendanceSystem.Api          -o src/AttendanceSystem.Api
dotnet new worker   -n AttendanceSystem.Worker       -o src/AttendanceSystem.Worker
dotnet new console  -n AttendanceSystem.VendorTool   -o tools/AttendanceSystem.VendorTool

dotnet new xunit -n AttendanceSystem.UnitTests       -o tests/AttendanceSystem.UnitTests
dotnet new xunit -n AttendanceSystem.IntegrationTests -o tests/AttendanceSystem.IntegrationTests

# 3. Add projects to solution
dotnet sln add (ls -r **/*.csproj | % { $_ })   # PowerShell: Get-ChildItem -Recurse *.csproj | % { dotnet sln add $_.FullName }
# Or explicitly:
dotnet sln add src/AttendanceSystem.Domain/AttendanceSystem.Domain.csproj
dotnet sln add src/AttendanceSystem.Application/AttendanceSystem.Application.csproj
dotnet sln add src/AttendanceSystem.Infrastructure/AttendanceSystem.Infrastructure.csproj
dotnet sln add src/AttendanceSystem.DAL/AttendanceSystem.DAL.csproj
dotnet sln add src/AttendanceSystem.Api/AttendanceSystem.Api.csproj
dotnet sln add src/AttendanceSystem.Worker/AttendanceSystem.Worker.csproj
dotnet sln add tools/AttendanceSystem.VendorTool/AttendanceSystem.VendorTool.csproj
dotnet sln add tests/AttendanceSystem.UnitTests/AttendanceSystem.UnitTests.csproj
dotnet sln add tests/AttendanceSystem.IntegrationTests/AttendanceSystem.IntegrationTests.csproj

# 4. Project references
dotnet add src/AttendanceSystem.Application reference src/AttendanceSystem.Domain
dotnet add src/AttendanceSystem.Infrastructure reference src/AttendanceSystem.Application src/AttendanceSystem.Domain
dotnet add src/AttendanceSystem.DAL reference src/AttendanceSystem.Domain
dotnet add src/AttendanceSystem.Api reference src/AttendanceSystem.Application src/AttendanceSystem.Infrastructure src/AttendanceSystem.DAL
dotnet add src/AttendanceSystem.Worker reference src/AttendanceSystem.Application src/AttendanceSystem.Infrastructure src/AttendanceSystem.DAL
dotnet add tests/AttendanceSystem.UnitTests reference src/AttendanceSystem.Application src/AttendanceSystem.Infrastructure
dotnet add tests/AttendanceSystem.IntegrationTests reference src/AttendanceSystem.Api

# 5. Restore + build
dotnet restore
dotnet build

# 6. Start Postgres
docker compose up -d

# 7. First migration
dotnet ef migrations add Initial \
  --project src/AttendanceSystem.Infrastructure \
  --startup-project src/AttendanceSystem.Api \
  --output-dir Persistence/Migrations

dotnet ef database update \
  --project src/AttendanceSystem.Infrastructure \
  --startup-project src/AttendanceSystem.Api

# 8. Set JWT key in user secrets (dev)
cd src/AttendanceSystem.Api
dotnet user-secrets set "Jwt:Key" "$(openssl rand -base64 32)"
cd ../..

# 9. Run
dotnet run --project src/AttendanceSystem.Api
# Swagger: http://localhost:5000/swagger

# In another terminal:
dotnet run --project src/AttendanceSystem.Worker
```

---

## 7. `README.md`

```markdown
# Attendance System

Offline LAN-based attendance and access control platform. Supports multi-brand
biometric devices, multi-door access control, and 6-month offline license.

## Architecture

- **Domain** — Entities and enums (no dependencies)
- **Application** — Business logic interfaces, DTOs, punch processing engine
- **Infrastructure** — EF Core persistence, service implementations, licensing
- **DAL** — Device Abstraction Layer (multi-brand driver architecture)
- **API** — REST + SignalR (real-time)
- **Worker** — Background services (device sync, daily finalize, backup, license monitor)
- **VendorTool** — License generation CLI (not shipped to customers)

## Prerequisites

- .NET 8 SDK
- Docker Desktop (for Postgres) — or Postgres 16 installed locally
- Windows (for ZKTeco SDK compatibility; Linux OK for API + Hikvision only)

## Quick Start

```bash
docker compose up -d
dotnet ef database update --project src/AttendanceSystem.Infrastructure --startup-project src/AttendanceSystem.Api
dotnet run --project src/AttendanceSystem.Api
```

Open http://localhost:5000/swagger

Default user (seeded in dev):
- **admin / Admin@123**
- **hr / Hr@123**
- **guard / Guard@123**

## License Setup (Vendor)

```bash
cd tools/AttendanceSystem.VendorTool
dotnet run -- gen-keys
# → private.pem (KEEP SAFE) + public.pem (copy to Api project)

dotnet run -- create --hwid=<customer-hwid> --customer="Acme" --email="a@b.pk" --months=6 --out=acme.lic
```

## Environment-specific config

- `appsettings.json` — prod defaults
- `appsettings.Development.json` — dev overrides
- `appsettings.Local.json` — gitignored, per-developer
- Secrets via `dotnet user-secrets` or env vars (`Jwt__Key`, `ConnectionStrings__Default`)

## Deployment (Windows)

1. `dotnet publish -c Release -r win-x64 --self-contained false`
2. Copy `src/AttendanceSystem.Api/bin/Release/net8.0/win-x64/publish/` to server
3. Copy `src/AttendanceSystem.Worker/...` publish to server
4. Register Worker as Windows Service: `sc create AttendanceSystem.Worker binPath="...\AttendanceSystem.Worker.exe"`
5. Configure IIS or use `dotnet AttendanceSystem.Api.dll` behind reverse proxy
6. Import license via dashboard

## Testing

```bash
dotnet test
```

## License

Proprietary — All rights reserved.
```

---

## 8. First Migration — Key Configurations

AI agent ko yeh EF Core configurations pehle banani chahiye (`Persistence/Configurations/`):

| Configuration | Important bits |
|---------------|----------------|
| `EmployeeConfiguration` | `EmpCode` unique, `Status` string enum, index on `Status` |
| `DeviceConfiguration` | `IpAddress` length 45, `ConfigJson` as `jsonb` |
| `AttendanceLogConfiguration` | Composite index `(EmployeeId, PunchTime)`, index on `IsProcessed` (partial where false) |
| `AttendanceSummaryConfiguration` | Unique `(EmployeeId, Date)`, index on `Date` |
| `AttendancePunchPairConfiguration` | FK cascade from `Summary`, `PairIndex` unique per summary |
| `DoorEventConfiguration` | Index on `(EventTime)` and `(Result)` |
| `LicenseConfiguration` | `Signature` as `text`, `Features` as `jsonb` |
| `TimeZoneScheduleConfiguration` | `DayOfWeek` as `smallint`, unique `(TimeZoneId, DayOfWeek, StartTime)` |
| `AuditLogConfiguration` | `Details` as `jsonb`, index on `CreatedAt` |
| `SystemSettingConfiguration` | `Value` as `jsonb`, `Key` as PK |

**Enum handling:** String conversion everywhere (`HasConversion<string>()`) — database readable, values stable.

**Npgsql JSONB:**
```csharp
builder.Property(x => x.ConfigJson).HasColumnType("jsonb");
```

---

## 9. Build Order (For AI Agent)

Yeh dependency order hai — agent is order mein banaega:

1. **Domain** — saare entities + enums (koi dependency nahi)
2. **Application** — `IAppDbContext`, DTOs, service interfaces, `PunchProcessor` (already done)
3. **Infrastructure — Persistence** — `AppDbContext`, configurations, seeder
4. **First migration** — `dotnet ef migrations add Initial`
5. **Infrastructure — Services** — stub implementations, `BcryptPasswordHasher`, `CurrentUserService`
6. **Infrastructure — Licensing** — HWID, ClockGuard, LicenseValidator
7. **DAL** — models, interfaces, base, factory, connection manager (already done)
8. **DAL — Drivers** — ZKTecoDriver, HikvisionDriver (stubs first)
9. **API — Program.cs, middleware** — bootstrap + auth + license guard
10. **API — Controllers** — Auth → Devices → Doors → Employees → Attendance → Reports → License → Audit
11. **API — SignalR Hubs** — Attendance, DoorEvents, DeviceStatus
12. **Worker** — 4 workers
13. **VendorTool** — gen-keys + create CLI
14. **Tests** — PunchProcessor first (highest value), then LicenseValidator
15. **Frontend** — separate repo/workspace (React + Vite), consumes API

---

## 10. What AI Agent Gets From This

✅ **Zero decisions** — folder structure, references, packages, DI, JWT setup, CORS, logging — sab ready  
✅ **No drift** — `Directory.Packages.props` central version management; koi version conflict nahi  
✅ **Testable** — `UnitTests` project ready with Moq/xUnit  
✅ **Production-ready dev loop** — `docker compose up` + `dotnet run` = working system  
✅ **License-safe** — `private.pem`, `license.lic`, `appsettings.Local.json` gitignored  
✅ **Windows service deployable** — Worker project with `UseWindowsService()`  
✅ **Future-proof** — DAL me naya brand add karne ke liye sirf naya driver class  

---

## 🎯 Ready to Build

Ab aapke paas **poora blueprint** hai:
- ✅ PRD
- ✅ Database schema
- ✅ API endpoints
- ✅ DAL skeleton
- ✅ License system
- ✅ Punch processing engine
- ✅ Dashboard wireframes
- ✅ **Solution scaffold (yeh message)**

