# ATTENDANCE MANAGEMENT SYSTEM
## Professional AI Development Prompt Series

**Technology Stack**
- Backend: .NET 8, ASP.NET Core Web API
- Frontend: React 18, TypeScript, Vite, Tailwind CSS
- Database: PostgreSQL, EF Core
- Real-time: SignalR
- Authentication: JWT
- Device Integration: ZKTeco SDK (stub), Hikvision (real HTTP)
- Background Processing: .NET Worker Service
- Licensing: RSA 2048, SHA256, PSS

---

# GLOBAL INSTRUCTIONS
### Paste this before every development prompt

You are working on an existing enterprise-grade Attendance Management System.

Follow these engineering rules:

1. Inspect the existing project structure before making changes.
2. Follow Clean Architecture and existing naming conventions.
3. Never recreate existing files unnecessarily.
4. Never delete existing functionality without explicit approval.
5. Keep business logic inside Application services, not controllers.
6. Use dependency injection throughout the application.
7. Use async/await for database and network operations.
8. Use proper validation, error handling and structured logging.
9. Follow SOLID principles.
10. Never use `any` in TypeScript.
11. Never hardcode credentials, JWT secrets or private keys.
12. Implement only the functionality requested in the current prompt.
13. Do not introduce unrelated features.
14. Write clean, maintainable, production-oriented code.
15. After implementation, run relevant builds and tests.
16. Report modified files, completed functionality and remaining issues.
17. If something is missing from previous development steps, report it instead of inventing an implementation.

**Important device rules:**
- Do NOT implement the actual ZKTeco SDK. Keep it as a stub because the user will add the vendor DLL later.
- Hikvision TestConnectionAsync must be a real HTTP implementation that works without additional SDK installation.

---

# PHASE 1 — API FOUNDATION

## PROMPT 01 — API Project Configuration

Create and configure the ASP.NET Core Web API project.

Files:
- AttendanceSystem.Api.csproj
- Program.cs
- appsettings.json
- appsettings.Development.json

Requirements:
- Target .NET 8.
- Configure Serilog.
- Configure controllers.
- Configure Swagger.
- Configure dependency injection.
- Configure PostgreSQL connection.
- Configure compression.
- Configure health checks.
- Configure CORS using configuration.
- Configure application environment.
- Listen on 0.0.0.0 for LAN access.

Rules:
- Swagger only in Development.
- Never hardcode production credentials.
- Do not implement controllers yet.

Deliverable: A successfully building and runnable API project.

## PROMPT 02 — Dependency Injection Registration

Implement centralized dependency registration.

Files:
- Extensions/ServiceCollectionExtensions.cs
- Existing Application and Infrastructure registration files.

Requirements:
- Register Application services.
- Register Infrastructure services.
- Register DAL services.
- Register repositories.
- Register device integrations.
- Register licensing services.
- Register attendance services.
- Register background dependencies where appropriate.

Rules:
- Use scoped, singleton and transient lifetimes correctly.
- Avoid duplicate registrations.
- Follow existing Clean Architecture boundaries.

Deliverable: A centralized and maintainable DI configuration.

## PROMPT 03 — JWT Authentication

Files:
- Extensions/AuthExtensions.cs
- Relevant authentication configuration.

Requirements:
- Implement JWT Bearer authentication.
- Configure issuer, audience and signing key.
- Configure token expiration.
- Add role-based authorization.
- Support SignalR authentication through query-string access_token for the relevant hub paths.
- Configure authentication and authorization middleware.

Security:
- Never log JWT tokens.
- Never expose signing keys.
- Validate token issuer, audience and signature.

Deliverable: Working JWT authentication configuration.

## PROMPT 04 — API Middleware

Create:

- Middleware/ExceptionHandlingMiddleware.cs
- Middleware/RequestLoggingMiddleware.cs

Requirements:

Exception middleware:
- Catch unhandled exceptions.
- Return RFC 7807 ProblemDetails.
- Include appropriate HTTP status codes.
- Log exception details.
- Never expose internal stack traces in production.

Request logging:
- Log HTTP method.
- Log request path.
- Log response status.
- Log request duration.

Deliverable: Centralized API error handling and request logging.

## PROMPT 05 — License Guard Middleware

File:
- Middleware/LicenseGuardMiddleware.cs

Requirements:
- Read current license status.
- Store LicenseStatus in HttpContext.Items["LicenseStatus"].
- Restrict write requests when IsReadOnly is true.
- Restrict POST, PUT, PATCH and DELETE.
- Return HTTP 402 Payment Required.
- Response format:

{
  "error": "LICENSE_EXPIRED",
  "message": "License has expired",
  "daysRemaining": 0
}

Whitelisted routes:
- /api/v1/license/*
- /api/v1/auth/login
- /api/v1/reports/export
- /api/v1/devices/*/pull-logs

Deliverable: Working license enforcement middleware.

---

# PHASE 2 — AUTHENTICATION & DEVICE APIs

## PROMPT 06 — Authentication Controller

File:
- Controllers/AuthController.cs

Endpoints:
- POST /api/v1/auth/login
- GET /api/v1/auth/me
- POST /api/v1/auth/change-password

Requirements:
- Login must be anonymous.
- Other endpoints require authentication.
- Delegate authentication to Application services.
- Return appropriate status codes.
- Validate request DTOs.
- Never return password hashes.

Deliverable: Fully working authentication endpoints.

## PROMPT 07 — Devices Controller: Read Operations

File:
- Controllers/DevicesController.cs

Endpoints:
- GET /api/v1/devices
- GET /api/v1/devices/{id}

List filters:
- page
- pageSize
- brand
- status
- search

Requirements:
- Pagination.
- Filtering.
- Search.
- DTO mapping.
- Proper NotFound handling.
- Authorization.

Deliverable: Device listing and detail APIs.

## PROMPT 08 — Devices Controller: Management Operations

File:
- Controllers/DevicesController.cs

Endpoints:
- POST /api/v1/devices
- PUT /api/v1/devices/{id}
- DELETE /api/v1/devices/{id}

Requirements:
- Admin-only access.
- Request validation.
- Duplicate device handling.
- Proper database operations through services.
- Consistent API responses.

Deliverable: Complete device CRUD operations.

## PROMPT 09 — Device Connection Operations

File:
- Controllers/DevicesController.cs

Endpoints:
- POST /api/v1/devices/{id}/test-connection
- POST /api/v1/devices/{id}/sync
- POST /api/v1/devices/{id}/unlock

Unlock request:
- doorIndex
- seconds

Requirements:
- Delegate operations to device services.
- Return meaningful connection results.
- Handle timeout and connection failures.
- Validate unlock duration.
- Log device operations.

Important:
- Do not implement actual ZKTeco SDK functionality.
- Hikvision connection testing must use real HTTP.

Deliverable: Device operation endpoints.

---

# PHASE 3 — DOOR MANAGEMENT

## PROMPT 10 — Doors CRUD API

File:
- Controllers/DoorsController.cs

Endpoints:
- GET /api/v1/doors
- GET /api/v1/doors/{id}
- POST /api/v1/doors
- PUT /api/v1/doors/{id}
- DELETE /api/v1/doors/{id}

Requirements:
- Admin-only management operations.
- Read access for authorized users.
- DTO validation.
- Proper error handling.
- Service-based business logic.

Deliverable: Door management API.

## PROMPT 11 — Door Device Linking

File:
- Controllers/DoorsController.cs

Endpoints:
- POST /api/v1/doors/{id}/devices
- DELETE /api/v1/doors/{id}/devices/{deviceId}

Requirements:
- Link devices to doors.
- Prevent duplicate relationships.
- Validate door and device existence.
- Handle relationship removal safely.

Deliverable: Door-device relationship management.

## PROMPT 12 — Door Access Operations

File:
- Controllers/DoorsController.cs

Endpoints:
- GET /api/v1/doors/{id}/status
- POST /api/v1/doors/{id}/unlock
- POST /api/v1/doors/{id}/lock
- POST /api/v1/doors/unlock-all

Authorization:
- Admin and Guard for individual unlock/lock.
- Admin only for unlock-all.

Requirements:
- Validate device connectivity.
- Delegate hardware operations to services.
- Record audit information.
- Handle device failures safely.

Deliverable: Door access management API.

---

# PHASE 4 — EMPLOYEES & ATTENDANCE

## PROMPT 13 — Employee Read APIs

File:
- Controllers/EmployeesController.cs

Endpoints:
- GET /api/v1/employees
- GET /api/v1/employees/{id}

Filters:
- page
- pageSize
- dept
- status
- accessLevel
- search

Requirements:
- Pagination.
- Filtering.
- Search.
- Employee detail DTO.
- Efficient database queries.

Deliverable: Employee listing and detail APIs.

## PROMPT 14 — Employee CRUD APIs

File:
- Controllers/EmployeesController.cs

Endpoints:
- POST /api/v1/employees
- PUT /api/v1/employees/{id}
- DELETE /api/v1/employees/{id}

Authorization:
- Admin and HR for create/update.
- Admin for delete.

Requirements:
- Validate employee information.
- Prevent duplicate employee codes.
- Handle related records safely.
- Maintain audit history.

Deliverable: Employee management functionality.

## PROMPT 15 — Employee Credentials

File:
- Controllers/EmployeesController.cs

Endpoints:
- POST /api/v1/employees/{id}/credentials
- DELETE /api/v1/employees/{id}/credentials/{cid}
- POST /api/v1/employees/{id}/credentials/{cid}/enroll

Requirements:
- Add credentials.
- Remove credentials.
- Enroll credentials on supported devices.
- Validate employee and device relationships.
- Handle hardware failures.
- Keep actual ZKTeco SDK integration stubbed.

Deliverable: Employee credential management.

## PROMPT 16 — Employee Access & Synchronization

File:
- Controllers/EmployeesController.cs

Endpoints:
- POST /api/v1/employees/{id}/access-level
- POST /api/v1/employees/{id}/overrides
- DELETE /api/v1/employees/{id}/overrides/{oid}
- POST /api/v1/employees/{id}/sync

Requirements:
- Assign access levels.
- Create employee-specific overrides.
- Remove overrides.
- Synchronize employee access information with devices.
- Record operations in audit logs.

Deliverable: Employee access control APIs.

## PROMPT 17 — Attendance API

File:
- Controllers/AttendanceController.cs

Endpoints:
- GET /api/v1/attendance/daily
- GET /api/v1/attendance/summaries/{employeeId}/{date}
- GET /api/v1/attendance/logs

Filters:
- date
- dept
- status
- employeeId
- deviceId

Requirements:
- Return daily attendance.
- Return individual employee summaries.
- Return raw attendance logs.
- Support filtering and pagination.
- Use Application services.

Deliverable: Attendance query APIs.

## PROMPT 18 — Attendance Recompute API

File:
- Controllers/AttendanceController.cs

Endpoint:
- POST /api/v1/attendance/recompute

Request:
- from
- to
- employeeId (optional)

Requirements:
- Recompute attendance for selected date range.
- Support individual employee recomputation.
- Validate date range.
- Use existing PunchProcessor.
- Avoid duplicate or inconsistent attendance records.
- Log recomputation operations.

Deliverable: Attendance recalculation functionality.

---

# PHASE 5 — REPORTS & ACCESS CONTROL

## PROMPT 19 — Reporting API

File:
- Controllers/ReportsController.cs

Endpoint:
- GET /api/v1/reports/{type}

Filters:
- from
- to
- dept
- employeeId
- format

Supported report types:
- daily
- monthly
- late
- absent
- overtime
- access-log
- denied-access
- movement

Formats:
- XLSX
- PDF

Requirements:
- Correct Content-Type.
- Content-Disposition.
- Meaningful file names.
- Proper date filtering.
- Report export remains available under expired license.

Deliverable: Working reporting API.

## PROMPT 20 — Access Levels API

File:
- Controllers/AccessLevelsController.cs

Requirements:
- Full CRUD.
- POST /{id}/doors
- DELETE /{id}/doors/{doorId}
- POST /{id}/apply

Features:
- Create access levels.
- Assign doors.
- Remove door relationships.
- Apply access levels to employees.
- Validate relationships.

Deliverable: Access level management.

## PROMPT 21 — Time Zones & Schedules API

File:
- Controllers/TimeZonesController.cs

Requirements:
- Full time-zone CRUD.
- Nested schedules CRUD.
- Validate schedule times.
- Validate overnight schedules.
- Support existing time-zone domain models.
- Use service-based business logic.

Deliverable: Time zone and schedule management.

## PROMPT 22 — Holiday & Punch Policy APIs

Files:
- Controllers/HolidayCalendarsController.cs
- Controllers/PunchPoliciesController.cs

Holiday calendar:
- Full CRUD.
- Nested holidays CRUD.

Punch policies:
- Full CRUD.
- POST /{id}/set-default.

Requirements:
- Validate holiday dates.
- Prevent invalid policy configurations.
- Maintain default policy rules.
- Use Application services.

Deliverable: Holiday and attendance policy APIs.

## PROMPT 23 — License API

File:
- Controllers/LicenseController.cs

Endpoints:
- GET /api/v1/license/status
- GET /api/v1/license/hwid
- POST /api/v1/license/import
- POST /api/v1/license/renewal-request
- GET /api/v1/license/history

Renewal request:
- customerName
- notes

Requirements:
- Support multipart license import.
- Validate uploaded license.
- Return hardware ID.
- Return license status.
- Record renewal requests.
- Return license history.

Deliverable: Complete license management API.

## PROMPT 24 — Audit & Door Events APIs

Files:
- Controllers/AuditController.cs
- Controllers/DoorEventsController.cs

Audit:
- GET /api/v1/audit-logs

Filters:
- userId
- action
- from
- to

Door events:
- GET /api/v1/door-events
- GET /api/v1/door-events/alarms
- POST /api/v1/door-events/alarms/{id}/ack

Filters:
- doorId
- employeeId
- result
- from
- to

Requirements:
- Filtering and pagination.
- Alarm acknowledgement.
- Proper authorization.
- Preserve audit history.

Deliverable: Audit and door-event APIs.

---

# PHASE 6 — SIGNALR & BACKGROUND WORKERS

## PROMPT 25 — SignalR Hubs

Create:

- Hubs/AttendanceHub.cs
- Hubs/DoorEventsHub.cs
- Hubs/DeviceStatusHub.cs

Paths:
- /ws/attendance
- /ws/doors
- /ws/devices

Attendance events:
- PunchReceived(AttendanceLogDto)
- SummaryUpdated(Guid employeeId, DateOnly date)

Door events:
- DoorEventReceived(DoorEventDto)
- AlarmRaised(AlarmDto)
- DoorStatusChanged(Guid doorId, string status)

Device events:
- DeviceStatusChanged(Guid deviceId, string status)
- DeviceError(Guid deviceId, string message)

Requirements:
- Authorized hubs.
- Subscribe and Unsubscribe methods where specified.
- Role-based groups: admin, hr, guard.
- Correct connection lifecycle handling.

Important:
- Create receiver endpoints only.
- Do not wire background push events yet.

Deliverable: SignalR hub infrastructure.

## PROMPT 26 — Worker Service Bootstrap

Create:
- AttendanceSystem.Worker/Program.cs
- AttendanceSystem.Worker/appsettings.json

Requirements:
- Host.CreateApplicationBuilder.
- UseWindowsService.
- Configure Serilog.
- Register Application services.
- Register Infrastructure services.
- Register DAL.
- Register four hosted services.

Worker configuration:
- Device sync interval.
- License monitoring interval.
- Daily finalization schedule.
- Backup schedule.
- Backup retention days.

Deliverable: Windows Worker Service foundation.

## PROMPT 27 — Device Sync Worker

File:
- Workers/DeviceSyncWorker.cs

Requirements:
- Default interval: 30 seconds.
- Find active devices.
- Connect through GetOrConnectAsync.
- Pull punches since last sync.
- Process punches using IPunchProcessor.StoreAndProcessAsync.
- Update LastSeenAt.
- Handle device errors without stopping the loop.
- Push attendance updates through SignalR.

Use PeriodicTimer.

Important:
- Keep ZKTeco SDK stubbed.
- Do not allow one device failure to stop synchronization for other devices.

Deliverable: Automated device synchronization.

## PROMPT 28 — Daily Finalizer & License Monitor

Files:
- Workers/DailyFinalizerWorker.cs
- Workers/LicenseMonitorWorker.cs

Daily finalizer:
- Default cron: 23:55.
- Process today's attendance for all active employees.
- Use ProcessRangeAsync(today, today).

License monitor:
- Check every hour.
- Detect expiration.
- Detect expiration within 15 days.
- Notify administrators through SignalR.
- Log warnings.

Use Cronos for cron scheduling.

Deliverable: Automated attendance finalization and license monitoring.

## PROMPT 29 — Backup Worker

File:
- Workers/BackupWorker.cs

Requirements:
- Default schedule: 23:00 daily.
- Use pg_dump through Process.Start.
- Store backups in backups/ directory.
- Configurable retention period.
- Default retention: 30 days.
- Delete expired backup files.
- Log file path and size.

Rules:
- Skip safely if pg_dump is unavailable.
- Never crash the worker.
- Avoid logging database passwords.
- Handle process exit codes and failures.

Deliverable: Automated PostgreSQL backups.

---

# PHASE 7 — LICENSE VENDOR TOOL

## PROMPT 30 — License Generation CLI

Location:
- tools/AttendanceSystem.VendorTool/

Files:
- Program.cs
- LicensePayload.cs
- LicenseSigner.cs

Commands:

gen-keys:
- Generate RSA 2048 keypair.
- Save private.pem.
- Save public.pem.

create:
- --hwid
- --customer
- --email
- --months
- --grace-days
- --out
- --tier

verify:
- --license
- --public

Requirements:
- Use System.CommandLine.
- Sign payload using SHA256 and RSA-PSS.
- Match client-side LicensePayload format exactly.
- Keep tool standalone.
- Never expose private key.

Deliverable: Working license generation and verification CLI.

## PROMPT 31 — License Security & Documentation

Files:
- tools/AttendanceSystem.VendorTool/README.md

Requirements:
- Document key generation.
- Document license creation.
- Document license verification.
- Add usage examples.
- Warn before overwriting private.pem.
- Require --force to overwrite existing private keys.
- Pretty-print license JSON.
- Never write private keys to stdout.

Security:
- Private signing key stays with vendor.
- Customer application receives only public key.

Deliverable: Documented and secure vendor licensing workflow.

---

# PHASE 8 — AUTOMATED TESTING

## PROMPT 32 — PunchProcessor Unit Tests

File:
- tests/AttendanceSystem.UnitTests/PunchProcessing/PunchProcessorTests.cs

Use:
- xUnit
- FluentAssertions
- Moq
- EF Core InMemory

Implement these test cases:

1. TwoPunch_NormalDay_ProducesOnePair
2. TwoPunch_OnlyIn_StatusIncomplete
3. TwoPunch_OnlyIn_UseShiftEnd_ProducesOut
4. Infinite_TenPunches_FivePairs
5. Infinite_OddPunches_LastPairIncomplete
6. Duplicate_Within60s_Filtered
7. FourPunch_FullDay_ThreeSegments
8. FourPunch_LessThan4_FallsBackToTwo
9. NightShift_CrossMidnight
10. LateArrival_CalculatesLateMinutes
11. EarlyOut_CalculatesEarlyMinutes
12. Overtime_CalculatesExtraMinutes

Requirements:
- Fresh database context per test.
- Seed Employee, Shift and PunchPolicy.
- Use AppDbContext through IAppDbContext.
- Assume UTC.
- No external dependencies.

Deliverable: Isolated PunchProcessor unit tests.

## PROMPT 33 — Test Review & Verification

Review all unit tests.

Requirements:
- Run dotnet test.
- Verify all 12 scenarios.
- Fix implementation defects where justified.
- Do not weaken assertions to make tests pass.
- Check night-shift calculations.
- Check incomplete punch handling.
- Check duplicate filtering.
- Check overtime and early-out calculations.

Deliverable: Verified attendance processing test suite.

---

# PHASE 9 — FRONTEND FOUNDATION

## PROMPT 34 — React Frontend Scaffold

Create frontend/ alongside src/.

Technology:
- React 18
- TypeScript 5
- Vite 5
- Tailwind CSS 3
- React Router 6
- TanStack React Query
- Axios
- SignalR
- Zustand
- Lucide React

Create:
- package.json
- vite.config.ts
- tsconfig.json
- tsconfig.node.json
- tailwind.config.ts
- postcss.config.js
- index.html
- .env.example

Requirements:
- Configure /api and /ws proxies to localhost:5000.
- Configure strict TypeScript.
- Configure API base URL.
- Use clean project organization.

Deliverable: Working frontend scaffold.

## PROMPT 35 — Frontend Authentication & Application Shell

Create:

- src/main.tsx
- src/App.tsx
- src/lib/api.ts
- src/lib/auth.ts
- src/lib/signalr.ts
- src/components/Layout/AppShell.tsx
- src/components/Layout/Sidebar.tsx
- src/components/Layout/TopBar.tsx

Requirements:
- QueryClientProvider.
- BrowserRouter.
- Zustand authentication state.
- JWT localStorage persistence.
- Axios JWT interceptor.
- 401 redirect to login.
- Protected routes.
- Role-based navigation.
- SignalR connection factory.

Design:
- Premium enterprise dashboard.
- Collapsible sidebar.
- Modern top navigation.
- Responsive layout.
- Consistent spacing and typography.

Deliverable: Functional frontend shell and authentication foundation.

---

# PHASE 10 — FRONTEND MODULES

## PROMPT 36 — Login & Shared UI Components

Create:
- pages/LoginPage.tsx
- components/ui/Button.tsx
- components/ui/Input.tsx
- components/ui/Card.tsx
- components/ui/Modal.tsx
- components/ui/Badge.tsx
- components/ui/Toast.tsx

Requirements:
- Fully working login.
- Connect to POST /api/v1/auth/login.
- Display validation errors.
- Display loading states.
- Persist authentication.
- Redirect authenticated users.

Design direction:
- Premium SaaS interface.
- Professional enterprise styling.
- Clean forms.
- Accessible controls.
- Responsive layouts.

Deliverable: Complete login experience and reusable UI components.

## PROMPT 37 — Dashboard UI

File:
- pages/DashboardPage.tsx

Requirements:
- Devices online.
- Total doors.
- Total employees.
- Present employees.
- Absent employees.
- Live attendance punches.
- Door status.
- Active alarms.
- License expiration banner.

Real-time:
- Connect to /ws/attendance.
- Connect to /ws/doors.
- Display live updates.

Design:
- Modern analytics dashboard.
- Professional KPI cards.
- Clear information hierarchy.
- Clean data visualization.
- Responsive layout.
- Meaningful loading, empty and error states.

Deliverable: Fully functional dashboard.

## PROMPT 38 — Device Management UI

Create:
- features/devices/hooks/useDevices.ts
- features/devices/components/DeviceCard.tsx
- features/devices/components/AddDeviceModal.tsx
- features/devices/DevicesPage.tsx
- features/devices/types.ts

Features:
- List devices.
- Add devices.
- Edit devices.
- Delete devices.
- Test connection.
- Synchronize devices.
- Unlock doors where supported.

Requirements:
- React Query.
- API integration.
- Search and filtering.
- Loading and error states.
- Toast notifications.

Deliverable: Complete device management interface.

## PROMPT 39 — Employee Management UI

Create:
- features/employees/hooks/useEmployees.ts
- features/employees/components/EmployeeTable.tsx
- features/employees/components/AddEmployeeModal.tsx
- features/employees/components/EmployeeDetailDrawer.tsx
- features/employees/components/CredentialList.tsx
- features/employees/EmployeesPage.tsx
- features/employees/types.ts

Features:
- Employee listing.
- Employee creation.
- Employee editing.
- Employee details.
- Credential management.
- Enrollment.
- Access level assignment.

Requirements:
- React Query.
- Role-based actions.
- Search and filtering.
- Pagination.
- Responsive table.
- Toast notifications.

Deliverable: Complete employee management interface.

## PROMPT 40 — Attendance UI

Create:
- features/attendance/AttendancePage.tsx
- features/attendance/hooks/useAttendance.ts
- features/attendance/components/DayDetailDrawer.tsx
- features/attendance/components/RecomputeButton.tsx

Features:
- Daily attendance.
- Date selection.
- Department filter.
- Status filter.
- Employee attendance details.
- Attendance pairs.
- Raw punch records.
- Recompute attendance.

Requirements:
- Connect to attendance APIs.
- Display incomplete records.
- Show work duration.
- Show late and early-out information.
- Responsive design.

Deliverable: Complete attendance interface.

## PROMPT 41 — Reports UI

Create:
- features/reports/ReportsPage.tsx
- features/reports/components/ReportViewer.tsx
- features/reports/hooks/useReports.ts

Requirements:
- Daily report.
- Monthly report.
- Late report.
- Absent report.
- Overtime report.
- Access log.
- Denied access.
- Movement report.
- XLSX export.
- PDF export.

Design:
- Professional report cards.
- Date filters.
- Data tables.
- Export actions.
- Download progress and error handling.

Deliverable: Complete reporting interface.

## PROMPT 42 — License Management UI

Create:
- features/license/LicensePage.tsx
- features/license/components/ImportLicenseModal.tsx
- features/license/components/RenewalRequestModal.tsx
- features/license/components/RestrictedModeBanner.tsx
- features/license/hooks/useLicense.ts

Features:
- License status.
- Expiration information.
- Hardware ID.
- License import.
- Renewal request.
- License history.
- Restricted mode banner.

Requirements:
- Multipart upload.
- Display API validation errors.
- Handle HTTP 402 globally.
- Maintain accessible read-only functionality.

Deliverable: License management interface.

## PROMPT 43 — Access Control UI

Create:
- features/access-control/AccessLevelsPage.tsx
- features/access-control/TimeZonesPage.tsx
- features/access-control/DoorsPage.tsx
- features/access-control/components/AccessLevelEditorModal.tsx
- features/access-control/components/TimeZoneEditor.tsx
- features/access-control/hooks/useAccessLevels.ts
- features/access-control/hooks/useTimeZones.ts
- features/access-control/hooks/useDoors.ts

Features:
- Access level management.
- Door assignments.
- Time-zone management.
- Schedule configuration.
- Door operations.

Requirements:
- API integration.
- Role-based permissions.
- Validation.
- Loading and error states.

Deliverable: Complete access control interface.

## PROMPT 44 — Audit & Settings UI

Create:
- features/audit/AuditLogPage.tsx
- features/settings/SettingsPage.tsx
- features/settings/hooks/useSettings.ts

Audit features:
- User filter.
- Action filter.
- Date range.
- Audit history.

Settings:
- Existing supported application settings.
- Proper validation.
- Save and error states.

Deliverable: Audit and settings interfaces.

## PROMPT 45 — Frontend Integration & Quality Review

Perform a full frontend review.

Requirements:
- Verify all API endpoints.
- Verify authentication persistence.
- Verify protected routes.
- Verify role-based navigation.
- Verify SignalR reconnection behavior.
- Verify global HTTP 402 handling.
- Verify file downloads.
- Verify multipart uploads.
- Check responsive layouts.
- Check TypeScript strict mode.
- Run npm build.

Rules:
- Do not add new features.
- Do not use any.
- Fix existing integration errors.
- Avoid unnecessary dependencies.

Deliverable: Production-ready frontend build.

---

# PHASE 11 — DEPLOYMENT & RELEASE

## PROMPT 46 — Root Documentation

Create:
- README.md
- CHANGELOG.md

README must include:
- Project overview.
- Architecture.
- Technology stack.
- Prerequisites.
- Quick start.
- Database configuration.
- Development instructions.
- License setup.
- Frontend setup.
- Troubleshooting.

CHANGELOG:
- Version 1.0.0.
- Initial release.

Deliverable: Professional project documentation.

## PROMPT 47 — Windows Server Deployment

Create:
- DEPLOYMENT.md

Include:
- PostgreSQL installation.
- Database configuration.
- API deployment.
- IIS configuration.
- HTTPS setup.
- Windows Service registration.
- Worker deployment.
- Firewall rules.
- LAN access.
- Environment variables.
- Production logging.

Deliverable: Complete Windows Server deployment guide.

## PROMPT 48 — Backup & Recovery Documentation

Document:
- Automated backup configuration.
- pg_dump installation.
- Backup location.
- Retention configuration.
- Database restoration.
- Backup verification.
- Recovery procedures.
- License renewal for customers.

Deliverable: Backup and recovery documentation.

## PROMPT 49 — Docker Compose

Create:
- docker-compose.yml
- .gitignore

Docker Compose:
- PostgreSQL.
- pgAdmin.
- Persistent database volumes.
- Environment-based credentials.
- Health checks.

Important:
- API and Worker run natively for hardware SDK compatibility.

Gitignore:
- .NET build files.
- Node modules.
- Environment secrets.
- private.pem.
- license.lic.
- .sysmon.dat.
- Build artifacts.
- Backup files.

Deliverable: Development infrastructure configuration.

## PROMPT 50 — Integration Tests

File:
- tests/AttendanceSystem.IntegrationTests/Api/DevicesApiTests.cs

Use:
- xUnit.
- WebApplicationFactory.
- Testcontainers.PostgreSql.

Test scenarios:
1. Create device.
2. List devices.
3. Retrieve device.
4. Delete device.

Requirements:
- Real PostgreSQL test container.
- Isolated test database.
- Proper cleanup.
- No production database access.
- Verify HTTP response codes.

Deliverable: Device API integration test suite.

## PROMPT 51 — Final System Audit & Release Verification

Perform a complete system audit.

Backend:
- Run dotnet build.
- Run dotnet test.
- Verify API configuration.
- Verify dependency injection.
- Verify JWT.
- Verify middleware.
- Verify database migrations.
- Verify worker registration.
- Verify SignalR endpoints.

Frontend:
- Run npm build.
- Verify all routes.
- Verify API integration.
- Verify authentication.
- Verify responsive design.

Licensing:
- Verify license generation.
- Verify license import.
- Verify signature validation.
- Verify restricted mode.

Device integration:
- Confirm ZKTeco remains stubbed.
- Confirm Hikvision HTTP connection testing is real.

Security:
- Check secrets.
- Check authorization.
- Check sensitive logging.
- Check production error handling.

Final output:
1. Build status.
2. Test status.
3. Completed features.
4. Known issues.
5. Security concerns.
6. Deployment readiness.
7. Remaining manual tasks.

Do not claim production readiness if critical issues remain unresolved.

Deliverable: Final release verification report.

---

# DEVELOPMENT EXECUTION RULES

After each prompt:

1. Review generated code.
2. Run dotnet build or npm build as applicable.
3. Run relevant tests.
4. Fix errors before continuing.
5. Review modified files.
6. Commit the working changes to Git.
7. Move to the next prompt only after successful verification.

**Important:** These 51 prompts cover the material present in the supplied master-prompt sections 16–26. Earlier sections 0–15 must be retained as the foundation and executed before these prompts. Their missing specifications should not be invented.

**Final target:** A modular, maintainable, enterprise-grade Attendance Management System with biometric device integration, attendance processing, access control, real-time monitoring, reporting, licensing and deployment support.