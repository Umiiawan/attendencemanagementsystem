# 🎯 Master Prompt — Chunked for AI Agent

Neeche **Chunk 0** (ek dafa dena) aur phir **Chunk 1 se 19 tak** — har chunk alag, simple, focused. Aap inko order mein paste karte jayein, har chunk complete hone ke baad review karein, phir next paste karein.

---

## 📋 How to Use (Aapke Liye)

1. **Chunk 0** — session ke shuru mein ek dafa paste karein (context set karta hai)
2. **Chunk 1** — paste karein, agent code de, aap review karein
3. **Chunk 2** — paste karein, review, aage badhein
4. Same order mein **Chunk 19** tak
5. Agar agent galat kare — **usi chunk ko dobara paste karein** feedback ke saath
6. Order na todein — har chunk pichle chunk par depend karta hai

---

## ═══════════════════════════════════════
## CHUNK 0 — MASTER CONTEXT
## ═══════════════════════════════════════
> **Ye sirf ek dafa paste karna hai** — session ke shuru mein

```
You are building an offline LAN-based Attendance & Access Control System.

TECH STACK (do not deviate):
- .NET 8, C# 12, nullable enabled, file-scoped namespaces
- PostgreSQL 16 + EF Core 8 (Npgsql)
- ASP.NET Core Web API + SignalR
- C# Worker Service (Windows Service)
- React + Vite + TypeScript (later chunks)
- JWT auth, BCrypt password hashing
- RSA-signed offline license (6-month expiry, HWID-bound)

SOLUTION STRUCTURE:
- src/AttendanceSystem.Domain — entities only
- src/AttendanceSystem.Application — interfaces, DTOs, business logic
- src/AttendanceSystem.Infrastructure — EF Core, service impls, licensing
- src/AttendanceSystem.DAL — device abstraction (multi-brand)
- src/AttendanceSystem.Api — REST + SignalR
- src/AttendanceSystem.Worker — background services
- tools/AttendanceSystem.VendorTool — license CLI (never shipped)
- tests/ — unit + integration

GLOBAL RULES:
1. Produce ONLY files asked in current chunk — no extras
2. async/await everywhere, CancellationToken on all public async methods
3. DB enums stored as strings (HasConversion<string>())
4. No TODO comments unless chunk says "stub"
5. File-scoped namespaces, sorted usings (System first)
6. Naming: PascalCase classes/methods, camelCase locals, _camelCase private fields
7. Use DateTime (UTC) for timestamps, DateOnly for dates, TimeOnly for times
8. If unclear → pick best-practice default and note in summary

RESPONSE FORMAT (every chunk):
## Files being created:
- path1
- path2

## File: path1
```[language]
[code]
```

## File: path2
```[language]
[code]
```

## Summary:
2-3 lines. What was done. Any assumptions made.

Paste Chunk 1 when ready. Do NOT start building until Chunk 1 is pasted.
```

---

## ═══════════════════════════════════════
## CHUNK 1 — Domain Enums
## ═══════════════════════════════════════

```
Create the Domain layer ENUMS only.

Files:
- src/AttendanceSystem.Domain/Enums/UserRole.cs         → Admin, Hr, Guard
- src/AttendanceSystem.Domain/Enums/DeviceStatus.cs     → Online, Offline, Error
- src/AttendanceSystem.Domain/Enums/DoorStatus.cs       → Locked, Unlocked, Forced, HeldOpen
- src/AttendanceSystem.Domain/Enums/CredentialType.cs   → Face, Fingerprint, Card, Pin
- src/AttendanceSystem.Domain/Enums/PunchPolicyType.cs  → TwoPunch, FourPunch, Infinite
- src/AttendanceSystem.Domain/Enums/IncompleteHandling.cs → MarkIncomplete, UseShiftEnd, TreatAbsent
- src/AttendanceSystem.Domain/Enums/AttendanceStatus.cs → Present, Absent, Incomplete, Leave, Holiday, Late, HalfDay
- src/AttendanceSystem.Domain/Enums/DoorEventResult.cs  → Granted, Denied, Forced, HeldOpen, EmergencyUnlock
- src/AttendanceSystem.Domain/Enums/LicenseStatus.cs    → Active, Expired, Revoked, Grace
- src/AttendanceSystem.Domain/Enums/VerificationType.cs → Face, Fingerprint, Card, Pin, Unknown

Rules:
- Plain C# enums, PascalCase values
- No attributes
- No [Flags] anywhere
```

---

## ═══════════════════════════════════════
## CHUNK 2 — Domain BaseEntity + Simple Entities
## ═══════════════════════════════════════

```
Create BaseEntity and simple domain entities. No navigation properties yet.

Files:
- src/AttendanceSystem.Domain/Common/BaseEntity.cs
  → Guid Id (default Guid.NewGuid())
  → DateTime CreatedAt (UTC)

- src/AttendanceSystem.Domain/Entities/User.cs
  → Username (string, required, unique)
  → PasswordHash (string)
  → Role (UserRole)
  → FullName (string?)
  → IsActive (bool, default true)
  → LastLoginAt (DateTime?)

- src/AttendanceSystem.Domain/Entities/Department.cs
  → Name (string, unique)

- src/AttendanceSystem.Domain/Entities/Shift.cs
  → Name (string)
  → StartTime (TimeOnly)
  → EndTime (TimeOnly)
  → GraceMinutes (int, default 0)

- src/AttendanceSystem.Domain/Entities/HolidayCalendar.cs
  → Name (string)

- src/AttendanceSystem.Domain/Entities/Holiday.cs
  → CalendarId (Guid)
  → Date (DateOnly)
  → Name (string)

- src/AttendanceSystem.Domain/Entities/SystemSetting.cs
  → Key (string, PK override)
  → ValueJson (string — stored as jsonb later)
  → UpdatedAt (DateTime)

Rules:
- Inherit BaseEntity (except SystemSetting — its PK is Key, not Id)
- No navigation properties
- All properties init-only unless clearly mutable
```

---

## ═══════════════════════════════════════
## CHUNK 3 — Domain Complex Entities
## ═══════════════════════════════════════

```
Create domain entities with foreign keys and navigation properties.

Files:
- src/AttendanceSystem.Domain/Entities/Device.cs
  → Name, Brand, Model (string?), SerialNumber (string?), IpAddress, Port (int), Protocol
  → Status (DeviceStatus), LastSeenAt (DateTime?), ConfigJson (string)
  → Navigation: ICollection<DoorDevice> DoorDevices

- src/AttendanceSystem.Domain/Entities/Door.cs
  → Name, LockType (string — "fail_safe"|"fail_secure"), Status (DoorStatus)
  → Navigation: ICollection<DoorDevice> DoorDevices

- src/AttendanceSystem.Domain/Entities/DoorDevice.cs
  → DoorId (Guid), DeviceId (Guid), Direction (string — "in"|"out"|"both")
  → Composite PK: (DoorId, DeviceId)
  → Navigation: Door, Device

- src/AttendanceSystem.Domain/Entities/TimeZone.cs
  → Name (string), HolidayCalendarId (Guid?), Is24x7 (bool)
  → Navigation: ICollection<TimeZoneSchedule> Schedules, HolidayCalendar?

- src/AttendanceSystem.Domain/Entities/TimeZoneSchedule.cs
  → TimeZoneId (Guid), DayOfWeek (int 0-6), StartTime (TimeOnly), EndTime (TimeOnly)
  → Navigation: TimeZone

- src/AttendanceSystem.Domain/Entities/AccessLevel.cs
  → Name, TimeZoneId (Guid?), Description (string?)
  → Navigation: ICollection<AccessLevelDoor> Doors, TimeZone?

- src/AttendanceSystem.Domain/Entities/AccessLevelDoor.cs
  → AccessLevelId (Guid), DoorId (Guid)
  → Composite PK
  → Navigation: AccessLevel, Door

- src/AttendanceSystem.Domain/Entities/Employee.cs
  → EmpCode (string, unique), FullName, DepartmentId (Guid?), ShiftId (Guid?),
    AccessLevelId (Guid?), Status (string — "active"|"inactive"|"on_leave"), JoinedAt (DateOnly?)
  → Navigation: Department?, Shift?, AccessLevel?,
    ICollection<EmployeeCredential>, ICollection<EmployeeDoorOverride>

- src/AttendanceSystem.Domain/Entities/EmployeeCredential.cs
  → EmployeeId, DeviceId, CredentialType, TemplateRef (string?), Status (string),
    EnrolledAt (DateTime)
  → Navigation: Employee, Device

- src/AttendanceSystem.Domain/Entities/EmployeeDoorOverride.cs
  → EmployeeId, DoorId, Allowed (bool), ValidFrom (DateTime?), ValidTo (DateTime?), Reason (string?)
  → Navigation: Employee, Door

Rules:
- Nullable navigation for optional FKs
- Collection navigation initialized to new List<T>()
- No back-references from Door to DoorDevice unless needed (avoid)
```

---

## ═══════════════════════════════════════
## CHUNK 4 — Domain Attendance + License Entities
## ═══════════════════════════════════════

```
Create attendance, policy, event, license, and audit entities.

Files:
- src/AttendanceSystem.Domain/Entities/PunchPolicy.cs
  → Name (string)
  → Type (PunchPolicyType)
  → DuplicateWindowSec (int, default 60)
  → MaxPunchesPerDay (int?)
  → IncompleteHandling (IncompleteHandling enum)
  → BreakDeductionMin (int, default 0)
  → IsDefault (bool)

- src/AttendanceSystem.Domain/Entities/AttendanceLog.cs
  → EmployeeId, DeviceId, DoorId (Guid?)
  → PunchTime (DateTime UTC), VerificationType (VerificationType)
  → Direction (string — "in"|"out"|"unknown")
  → IsProcessed (bool), RawPayload (string?)
  → Navigation: Employee?, Device?, Door?

- src/AttendanceSystem.Domain/Entities/AttendanceSummary.cs
  → EmployeeId, Date (DateOnly), PolicyId
  → FirstIn (DateTime?), LastOut (DateTime?)
  → TotalWorkMinutes, TotalBreakMinutes, LateMinutes, EarlyOutMinutes, OvertimeMinutes (int)
  → Status (AttendanceStatus), ComputedAt (DateTime)
  → Navigation: Employee, Policy, ICollection<AttendancePunchPair> Pairs

- src/AttendanceSystem.Domain/Entities/AttendancePunchPair.cs
  → SummaryId (Guid), PairIndex (int)
  → InTime (DateTime), OutTime (DateTime?), DurationMinutes (int?), IsBreak (bool)
  → Navigation: Summary

- src/AttendanceSystem.Domain/Entities/DoorEvent.cs
  → EmployeeId (Guid?), DoorId, DeviceId
  → EventTime (DateTime UTC), Result (DoorEventResult), Reason (string?)
  → Navigation: Employee?, Door, Device

- src/AttendanceSystem.Domain/Entities/License.cs
  → Hwid (string), IssuedAt, ExpiresAt (DateTime)
  → FeaturesJson (string), Signature (string), Status (LicenseStatus)
  → ActivatedAt (DateTime)

- src/AttendanceSystem.Domain/Entities/RenewalRequest.cs
  → Hwid, RequestedAt (DateTime), Status (string), LicenseId (Guid?)

- src/AttendanceSystem.Domain/Entities/AuditLog.cs
  → UserId (Guid?), Action (string), EntityType (string?), EntityId (Guid?)
  → DetailsJson (string?), IpAddress (string?)
  → Navigation: User?
```

---

## ═══════════════════════════════════════
## CHUNK 5 — Application Layer Foundations
## ═══════════════════════════════════════

```
Create Application layer basics: abstractions and common types.

Files:
- src/AttendanceSystem.Application/Common/Result.cs
  → Generic Result<T> with Success/Failure pattern
  → IsSuccess, Value, Error, static Ok(), Fail()

- src/AttendanceSystem.Application/Common/PagedResult.cs
  → Items (IReadOnlyList<T>), Total, Page, PageSize

- src/AttendanceSystem.Application/Abstractions/IAppDbContext.cs
  → DbSet<T> for ALL entities
  → Task<int> SaveChangesAsync(CancellationToken)

- src/AttendanceSystem.Application/Abstractions/ICurrentUserService.cs
  → Guid? UserId, string? Username, UserRole? Role, bool IsAuthenticated

- src/AttendanceSystem.Application/Abstractions/IDateTime.cs
  → DateTime UtcNow { get; }

- src/AttendanceSystem.Application/Abstractions/IPasswordHasher.cs
  → string Hash(string password)
  → bool Verify(string password, string hash)

- src/AttendanceSystem.Application/DependencyInjection.cs
  → AddApplication() extension — registers validators (empty for now, just method stub)

Rules:
- IAppDbContext exposes DbSet<T> for: Users, Employees, Departments, Shifts, Devices, Doors,
  DoorDevices, TimeZones, TimeZoneSchedules, HolidayCalendars, Holidays, AccessLevels,
  AccessLevelDoors, EmployeeCredentials, EmployeeDoorOverrides, PunchPolicies, AttendanceLogs,
  AttendanceSummaries, AttendancePunchPairs, DoorEvents, Licenses, RenewalRequests,
  AuditLogs, SystemSettings
- No implementations in this chunk
```

---

## ═══════════════════════════════════════
## CHUNK 6 — Application DTOs
## ═══════════════════════════════════════

```
Create all DTOs (request/response models) in Application layer.

Folders and files:

src/AttendanceSystem.Application/DTOs/Auth/
- LoginRequest.cs        → Username, Password
- LoginResponse.cs       → Token, ExpiresAt, UserDto
- UserDto.cs             → Id, Username, Role, FullName
- ChangePasswordRequest.cs → OldPassword, NewPassword

src/AttendanceSystem.Application/DTOs/Devices/
- DeviceDto.cs           → Id, Name, Brand, Model, IpAddress, Port, Protocol, Status, LastSeenAt
- CreateDeviceRequest.cs → Name, Brand, Model, IpAddress, Port, Protocol, DoorId?
- UpdateDeviceRequest.cs → same as create minus DoorId

src/AttendanceSystem.Application/DTOs/Doors/
- DoorDto.cs             → Id, Name, LockType, Status, DeviceIds
- CreateDoorRequest.cs   → Name, LockType
- LinkDeviceRequest.cs   → DeviceId, Direction

src/AttendanceSystem.Application/DTOs/Employees/
- EmployeeDto.cs         → Id, EmpCode, FullName, DepartmentName, ShiftName, AccessLevelName, Status
- CreateEmployeeRequest.cs → EmpCode, FullName, DepartmentId?, ShiftId?, AccessLevelId?
- UpdateEmployeeRequest.cs → same minus EmpCode
- AddCredentialRequest.cs → DeviceId, CredentialType

src/AttendanceSystem.Application/DTOs/Attendance/
- AttendanceLogDto.cs    → Id, EmployeeCode, EmployeeName, PunchTime, VerificationType, DeviceName
- AttendanceSummaryDto.cs → EmpCode, Name, Date, FirstIn, LastOut, TotalWorkMinutes, Status, LateMinutes
- PunchPairDto.cs        → PairIndex, InTime, OutTime, DurationMinutes, IsBreak
- DayDetailDto.cs        → SummaryDto + List<PunchPairDto> + List<AttendanceLogDto>
- RecomputeRequest.cs    → From (DateOnly), To (DateOnly), EmployeeId?

src/AttendanceSystem.Application/DTOs/License/
- LicenseStatusDto.cs    → Status, CustomerName, ExpiresAt, DaysRemaining, Features (dict), Message
- ImportLicenseRequest.cs → FileContent (byte[])

src/AttendanceSystem.Application/DTOs/Common/
- ExportRequest.cs       → Format ("excel"|"pdf"), plus query filters as JsonElement

Rules:
- Records for immutable DTOs (recommended)
- Only primitive types + other DTOs
- No navigation properties
- Use DateOnly, TimeOnly where appropriate
```

---

## ═══════════════════════════════════════
## CHUNK 7 — Application Service Interfaces
## ═══════════════════════════════════════

```
Create service interfaces (contracts only, no implementation).

Files under src/AttendanceSystem.Application/Services/:

- IAuthService.cs
  → Task<Result<LoginResponse>> LoginAsync(LoginRequest, CancellationToken)
  → Task<Result<UserDto>> GetCurrentUserAsync(CancellationToken)
  → Task<Result> ChangePasswordAsync(ChangePasswordRequest, CancellationToken)

- IDeviceService.cs
  → Task<PagedResult<DeviceDto>> ListAsync(page, pageSize, filter, ct)
  → Task<Result<DeviceDto>> GetAsync(Guid id, ct)
  → Task<Result<DeviceDto>> CreateAsync(CreateDeviceRequest, ct)
  → Task<Result<DeviceDto>> UpdateAsync(Guid id, UpdateDeviceRequest, ct)
  → Task<Result> DeleteAsync(Guid id, ct)
  → Task<Result<bool>> TestConnectionAsync(Guid id, ct)
  → Task<Result> SyncAsync(Guid id, ct)
  → Task<Result> UnlockDoorAsync(Guid id, int doorIndex, int seconds, ct)

- IDoorService.cs
  → ListAsync, GetAsync, CreateAsync, UpdateAsync, DeleteAsync, LinkDeviceAsync,
    UnlinkDeviceAsync, UnlockAsync, LockAsync, UnlockAllAsync, GetStatusAsync

- IEmployeeService.cs
  → ListAsync, GetAsync, CreateAsync, UpdateAsync, DeleteAsync,
    AssignAccessLevelAsync, AddCredentialAsync, RemoveCredentialAsync,
    EnrollOnDeviceAsync, AddOverrideAsync, RemoveOverrideAsync, SyncAsync

- IAttendanceService.cs
  → ListDailyAsync(DateOnly date, filters, ct) → PagedResult<AttendanceSummaryDto>
  → GetDayDetailAsync(Guid employeeId, DateOnly date, ct) → DayDetailDto
  → RecomputeAsync(RecomputeRequest, ct) → int (count processed)
  → ListRawLogsAsync(filters, ct) → PagedResult<AttendanceLogDto>

- IReportService.cs
  → Task<byte[]> GenerateExcelAsync(reportType, filters, ct)
  → Task<byte[]> GeneratePdfAsync(reportType, filters, ct)
  → Task<object> GetReportDataAsync(reportType, filters, ct)

- IAuditService.cs
  → Task LogAsync(string action, string? entityType, Guid? entityId, object? details, ct)
  → Task<PagedResult<AuditLogDto>> ListAsync(filters, ct)

- ILicenseService.cs
  → Task<LicenseStatusDto> GetStatusAsync(ct)
  → Task<string> GetHwidAsync(ct)
  → Task<Result> ImportAsync(byte[] licenseFile, ct)
  → Task<byte[]> GenerateRenewalRequestAsync(string customerName, string? notes, ct)

Rules:
- Pure interfaces, no implementations
- All methods async with CancellationToken
- Return Result<T> for operations that can fail
- No dependency on EF Core types
```

---

## ═══════════════════════════════════════
## CHUNK 8 — Punch Processing Engine
## ═══════════════════════════════════════

```
Copy the PunchProcessor from the approved design. This is critical logic.

Files:
- src/AttendanceSystem.Application/PunchProcessing/IPunchProcessor.cs
- src/AttendanceSystem.Application/PunchProcessing/Models.cs
  → PunchPairResult, AttendanceSummaryResult
- src/AttendanceSystem.Application/PunchProcessing/PunchProcessor.cs

Implementation requirements (from approved design):
- ProcessDayAsync(Guid employeeId, DateOnly date, CancellationToken)
- ProcessRangeAsync(DateOnly from, DateOnly to, Guid? employeeId, CancellationToken)
- StoreAndProcessAsync(Guid deviceId, IReadOnlyList<PunchRecord> punches, CancellationToken)

Key logic (reproduce exactly):
- ComputeWindow: pre-30min buffer, post-3h buffer around shift (handles night shift)
- FilterDuplicates: window from policy.DuplicateWindowSec
- ComputePairs: switch on policy type
  - TwoPunch: first IN, last OUT
  - FourPunch: IN, BreakStart, BreakEnd, OUT (fallback to TwoPunch if < 4 punches)
  - Infinite: alternating IN/OUT pairs, last odd punch = incomplete
- IncompleteHandling: use_shift_end | treat_absent | mark_incomplete
- ComputeShiftMetrics: late, early out, overtime
- UpsertAsync: idempotent, replaces pairs each run, marks punches as processed

Note: PunchRecord type comes from DAL — reference Application→DAL is NOT allowed.
Define a local DTO: src/AttendanceSystem.Application/PunchProcessing/IncomingPunch.cs
  → EmpCode, PunchTime, VerificationType (string), Direction (string?), RawPayload
Use IncomingPunch instead of DAL.PunchRecord to avoid circular dependency.

Rules:
- Full implementation, no stubs
- Use TimeZoneInfo.Local for timezone conversion
- Handle empty punch list → status=absent
```

---

## ═══════════════════════════════════════
## CHUNK 9 — Infrastructure Persistence
## ═══════════════════════════════════════

```
Create EF Core persistence layer.

Files:
- src/AttendanceSystem.Infrastructure/Persistence/AppDbContext.cs
  → Inherit DbContext, implement IAppDbContext
  → DbSet<T> for all 24 entities
  → OnModelCreating applies all IEntityTypeConfiguration via reflection

- src/AttendanceSystem.Infrastructure/Persistence/Configurations/*.cs
  → One configuration class PER entity (24 files)
  → Key points:
    * All enums → HasConversion<string>()
    * JSON columns → HasColumnType("jsonb") (ConfigJson, FeaturesJson, DetailsJson, ValueJson)
    * String length limits (IpAddress=45, Signature=text, Hwid=255, etc.)
    * Unique indexes: User.Username, Employee.EmpCode, Department.Name,
      AttendanceSummary(EmployeeId, Date)
    * Performance indexes: AttendanceLog(EmployeeId, PunchTime),
      AttendanceLog(IsProcessed) WHERE IsProcessed=false (filtered),
      DoorEvent(EventTime), AuditLog(CreatedAt)
    * Composite PK: DoorDevice, AccessLevelDoor
    * Cascade: AttendancePunchPair from Summary, DoorDevice from Door/Device
    * Restrict: AttendanceLog.EmployeeId (no delete cascade — audit trail safe)

- src/AttendanceSystem.Infrastructure/Persistence/DesignTimeDbContextFactory.cs
  → IDesignTimeDbContextFactory<AppDbContext> for EF migrations

- src/AttendanceSystem.Infrastructure/Persistence/Seed/DbSeeder.cs
  → SeedAsync(IServiceProvider)
  → Insert:
    * 3 users: admin/Admin@123, hr/Hr@123, guard/Guard@123 (BCrypt hashed)
    * 1 default PunchPolicy (Infinite)
    * 1 default Shift (09:00-18:00, grace 15)
    * 1 system setting: "system.timezone" = "Asia/Karachi"

Rules:
- Idempotent: if data exists, skip
- No direct DbContext construction — use scope from IServiceProvider
- Connection string from IConfiguration
```

---

## ═══════════════════════════════════════
## CHUNK 10 — Infrastructure Services Part 1 (Auth + User)
## ═══════════════════════════════════════

```
Create auth and user services.

Files:
- src/AttendanceSystem.Infrastructure/Services/BcryptPasswordHasher.cs
  → Implements IPasswordHasher using BCrypt.Net

- src/AttendanceSystem.Infrastructure/Services/CurrentUserService.cs
  → Implements ICurrentUserService using IHttpContextAccessor
  → Reads userId, username, role from JWT claims

- src/AttendanceSystem.Infrastructure/Services/AuthService.cs
  → Implements IAuthService
  → LoginAsync: validate username/password, generate JWT (HS256), 8-hour expiry,
    update LastLoginAt, return token + user DTO
  → GetCurrentUserAsync: read from ICurrentUserService
  → ChangePasswordAsync: verify old, hash new
  → Use IConfiguration for JWT settings (Issuer, Audience, Key, ExpiryMinutes)

- src/AttendanceSystem.Infrastructure/Services/AuditService.cs
  → Implements IAuditService
  → LogAsync: insert AuditLog record
  → ListAsync: paged, filtered by user/action/date range

Rules:
- JWT claims: sub (userId), name (username), role (role), jti (new Guid)
- Password minimum 8 chars (validate in ChangePassword)
- Username not case-sensitive for login
- Log failures in ILogger
```

---

## ═══════════════════════════════════════
## CHUNK 11 — Infrastructure Services Part 2 (Employee + Device + Door)
## ═══════════════════════════════════════

```
Create employee, device, and door service implementations.

Files:
- src/AttendanceSystem.Infrastructure/Services/EmployeeService.cs
- src/AttendanceSystem.Infrastructure/Services/DeviceService.cs
- src/AttendanceSystem.Infrastructure/Services/DoorService.cs

Key requirements:

EmployeeService:
- ListAsync: join Department, Shift, AccessLevel for display names
- CreateAsync: validate EmpCode unique (case-insensitive)
- AssignAccessLevelAsync: update FK, mark for device sync
- AddCredentialAsync: insert EmployeeCredential record with status="pending"
- EnrollOnDeviceAsync: STUB — return Result.Fail("Device enrollment not yet wired; use pull from device")
- SyncAsync: STUB — return Result.Ok() for now (DAL integration in later chunk)

DeviceService:
- All CRUD
- TestConnectionAsync: STUB → return Result.Fail("DAL not yet wired")
- SyncAsync: STUB → return Result.Fail("DAL not yet wired")
- UnlockDoorAsync: STUB → return Result.Fail("DAL not yet wired")

DoorService:
- All CRUD
- LinkDeviceAsync: insert DoorDevice junction, validate direction
- UnlockAllAsync: iterate doors, call Unlock (STUB for now)
- GetStatusAsync: return current status from DB

Rules:
- Use IAppDbContext (no direct DbContext)
- Mapster for entity→DTO mapping (define inline .Adapt<T>())
- All date/times UTC
- Use IAuditService for write operations
- Do NOT reference DAL yet (will wire in Chunk 16)
- Use NotImplementedException only if interface REQUIRES it; prefer Result.Fail for stubs
```

---

## ═══════════════════════════════════════
## CHUNK 12 — Infrastructure Services Part 3 (Attendance + Reports)
## ═══════════════════════════════════════

```
Create attendance and report services.

Files:
- src/AttendanceSystem.Infrastructure/Services/AttendanceService.cs
- src/AttendanceSystem.Infrastructure/Services/ReportService.cs

AttendanceService:
- ListDailyAsync: query AttendanceSummary with joins, filter by date + optional
  dept/status/employee search, paginated
- GetDayDetailAsync: load Summary + Pairs + raw AttendanceLogs for the day
- RecomputeAsync: call IPunchProcessor.ProcessRangeAsync(from, to, employeeId)
- ListRawLogsAsync: query AttendanceLog with date range + device/employee filter

ReportService:
- GenerateExcelAsync(reportType, filters): use ClosedXML
  Supported types: "daily", "monthly", "late", "absent", "overtime", "access-log", "denied"
  Return byte[] of .xlsx
- GeneratePdfAsync(reportType, filters): use QuestPDF
  Same report types, A4 portrait, header with company name, footer with page numbers
- GetReportDataAsync: returns anonymous object with rows for preview

Rules:
- Files named: attendance-{type}-{date}.xlsx / .pdf
- Include company name from system setting
- Excel: bold headers, auto-fit columns, freeze first row
- PDF: title, date range, table, summary footer
- For denied access report: query DoorEvent where Result=Denied
```

---

## ═══════════════════════════════════════
## CHUNK 13 — Infrastructure Licensing
## ═══════════════════════════════════════

```
Create offline license validation.

Files:
- src/AttendanceSystem.Infrastructure/Licensing/HwidProvider.cs
  → GetHwid() static method
  → SHA256 of (MAC + VolumeSerial + ProcessorId) → hex lowercase
  → Use System.Management for CPU ID (Windows only; wrap in try/catch)

- src/AttendanceSystem.Infrastructure/Licensing/ClockGuard.cs
  → Constructor: (string baseDir)
  → CheckAndUpdateAsync() → (bool tampered, DateTime lastSeen)
  → HMAC-SHA256 signed file .sysmon.dat
  → 5-minute tolerance for clock skew
  → Embedded HMAC key (base64 constant — note it's defense-in-depth only)

- src/AttendanceSystem.Infrastructure/Licensing/LicenseValidator.cs
  → Constructor: (string licensePath, ClockGuard clockGuard, ILogger)
  → CheckAsync() → LicenseCheckResult { Status, Payload, Message, DaysRemaining, IsReadOnly }
  → LoadAndVerify(): parse JSON, verify RSA-PSS-SHA256 signature
  → Public key embedded as const string "PUBLIC_KEY_PEM_PLACEHOLDER"
  → Checks in order: clock tamper → file exists → signature → HWID → expiry
  → Grace period from payload (default 7 days)
  → 15-day warning before expiry

- src/AttendanceSystem.Infrastructure/Licensing/LicenseService.cs
  → Implements ILicenseService
  → GetStatusAsync: return LicenseValidator.CheckAsync() mapped to DTO + customer info
  → GetHwidAsync: HwidProvider.GetHwid()
  → ImportAsync: write bytes to licensePath, validate, save License entity to DB
  → GenerateRenewalRequestAsync: JSON { hwid, currentLicenseId, requestedAt, customerName, notes }

- src/AttendanceSystem.Infrastructure/Licensing/LicenseCheckResult.cs
  → Record with Status, Payload, Message, DaysRemaining, IsReadOnly

- src/AttendanceSystem.Infrastructure/Licensing/LicensePayload.cs
  → Record matching JSON structure from PRD

Rules:
- Never throw on license file issues — return status
- Log all license check failures
- Public key PEM as const — user will replace placeholder
```

---

## ═══════════════════════════════════════
## CHUNK 14 — Infrastructure DI + DAL Models
## ═══════════════════════════════════════

```
Create Infrastructure DependencyInjection and start DAL layer.

Files:

Infrastructure:
- src/AttendanceSystem.Infrastructure/DependencyInjection.cs
  → AddInfrastructure(IServiceCollection, IConfiguration)
  → Register AppDbContext (Npgsql, use connection string "Default")
  → Register all services scoped
  → Register ClockGuard singleton
  → Register LicenseValidator singleton
  → Register IPasswordHasher as BcryptPasswordHasher

DAL:
- src/AttendanceSystem.DAL/Models/Common.cs
  → Records: DeviceInfo, DeviceUser, PunchRecord, AccessRule, DoorEventRecord
  → Enums: DalVerificationType, DalDoorEventResult (to avoid Application dependency)
  → Class: DeviceConnection { IpAddress, Port, Protocol, Username?, Password?, ExtraConfig }

- src/AttendanceSystem.DAL/IDeviceDriver.cs
  → Full interface from approved design (TestConnectionAsync, ConnectAsync, DisconnectAsync,
    GetInfoAsync, PullUsersAsync, PushUserAsync, DeleteUserAsync, StartEnrollmentAsync,
    PullPunchesAsync, ClearPunchesAsync, PushAccessRulesAsync, PullDoorEventsAsync,
    UnlockDoorAsync, LockDoorAsync, events PunchReceived, DoorEventReceived)

Rules:
- DAL must NOT reference Application or Infrastructure (only Domain)
- DAL has no knowledge of DB, licensing, etc.
```

---

## ═══════════════════════════════════════
## CHUNK 15 — DAL Drivers & Factory
## ═══════════════════════════════════════

```
Create device drivers (ZKTeco, Hikvision) and factory.

Files:
- src/AttendanceSystem.DAL/Base/DeviceDriverBase.cs
  → Abstract base implementing IDeviceDriver
  → Virtual UnlockDoor/LockDoor that throw NotSupportedException
  → EnsureConnected() helper
  → IAsyncDisposable

- src/AttendanceSystem.DAL/Drivers/ZKTecoDriver.cs
  → Extends DeviceDriverBase
  → All methods: throw NotImplementedException with message "ZKTeco SDK not linked — see libs/zkteco/"
  → Add commented placeholder for zkemkeeper SDK usage
  → brand = "zkteco"

- src/AttendanceSystem.DAL/Drivers/HikvisionDriver.cs
  → Extends DeviceDriverBase
  → TestConnectionAsync: actual HTTP GET /ISAPI/System/deviceInfo (Basic auth)
  → All other methods: throw NotImplementedException
  → brand = "hikvision"

- src/AttendanceSystem.DAL/DeviceDriverFactory.cs
  → IDeviceDriverFactory interface + implementation
  → Create(brand) switch: "zkteco" → ZKTecoDriver, "hikvision" → HikvisionDriver
  → Throws NotSupportedException for unknown brand

- src/AttendanceSystem.DAL/DeviceConnectionManager.cs
  → ConcurrentDictionary<Guid, IDeviceDriver> for active connections
  → GetOrConnectAsync(deviceId, brand, DeviceConnection, ct)
  → DisconnectAsync(deviceId)
  → IAsyncDisposable

- src/AttendanceSystem.DAL/DependencyInjection.cs
  → AddDal(IServiceCollection, IConfiguration)
  → Register IDeviceDriverFactory singleton
  → Register DeviceConnectionManager singleton

Rules:
- Do NOT try to fix ZKTeco SDK — stub only, user adds DLL later
- Hikvision TestConnectionAsync should be real (HTTP works out of box)
```

---

## ═══════════════════════════════════════
## CHUNK 16 — API Bootstrap
## ═══════════════════════════════════════

```
Create API project bootstrap files.

Files:
- src/AttendanceSystem.Api/Program.cs
  → Full setup: Serilog, DI for all layers, controllers, Swagger,
    SignalR, JWT auth, CORS (from config), compression,
    health checks, middleware pipeline, SignalR hubs map,
    auto-migrate in Development

- src/AttendanceSystem.Api/appsettings.json
  → ConnectionStrings.Default, Jwt (Issuer/Audience/Key placeholder/ExpiryMinutes=480),
    License (FilePath, PublicKeyPath, WarnDays, DefaultGraceDays),
    Cors.AllowedOrigins, Serilog config, AllowedHosts="*"

- src/AttendanceSystem.Api/appsettings.Development.json
  → Development overrides

- src/AttendanceSystem.Api/Extensions/AuthExtensions.cs
  → AddJwtAuth with SignalR query-string token support

- src/AttendanceSystem.Api/Extensions/WebApplicationExtensions.cs
  → UseApiPipeline() helper if needed

- src/AttendanceSystem.Api/Middleware/ExceptionHandlingMiddleware.cs
  → Catch unhandled exceptions, return RFC 7807 ProblemDetails

- src/AttendanceSystem.Api/Middleware/RequestLoggingMiddleware.cs
  → Log method, path, status, duration

- src/AttendanceSystem.Api/Middleware/LicenseGuardMiddleware.cs
  → Whitelist: /api/v1/license/*, /api/v1/auth/login, /api/v1/reports/export,
    /api/v1/devices/*/pull-logs (data safety)
  → If license.IsReadOnly and request is write (POST/PUT/DELETE/PATCH) → 402 Payment Required
  → Body: { error: "LICENSE_EXPIRED", message, daysRemaining }
  → Store LicenseStatus in HttpContext.Items["LicenseStatus"]

Rules:
- Listen on 0.0.0.0 (LAN accessible) — set in launchSettings or UseUrls
- Swagger only in Development
- Migrate + seed only in Development
```

---

## ═══════════════════════════════════════
## CHUNK 17 — API Controllers Part 1 (Auth + Devices + Doors)
## ═══════════════════════════════════════

```
Create first batch of API controllers.

Files:
- src/AttendanceSystem.Api/Controllers/AuthController.cs
  → POST /api/v1/auth/login (anonymous)
  → GET  /api/v1/auth/me
  → POST /api/v1/auth/change-password

- src/AttendanceSystem.Api/Controllers/DevicesController.cs
  → GET    /api/v1/devices (query: page, pageSize, brand, status, search)
  → GET    /api/v1/devices/{id}
  → POST   /api/v1/devices           (Admin)
  → PUT    /api/v1/devices/{id}      (Admin)
  → DELETE /api/v1/devices/{id}      (Admin)
  → POST   /api/v1/devices/{id}/test-connection
  → POST   /api/v1/devices/{id}/sync
  → POST   /api/v1/devices/{id}/unlock (body: { doorIndex, seconds })

- src/AttendanceSystem.Api/Controllers/DoorsController.cs
  → GET    /api/v1/doors
  → GET    /api/v1/doors/{id}
  → POST   /api/v1/doors             (Admin)
  → PUT    /api/v1/doors/{id}        (Admin)
  → DELETE /api/v1/doors/{id}        (Admin)
  → POST   /api/v1/doors/{id}/devices   (LinkDevice)
  → DELETE /api/v1/doors/{id}/devices/{deviceId}
  → GET    /api/v1/doors/{id}/status
  → POST   /api/v1/doors/{id}/unlock   (Admin, Guard)
  → POST   /api/v1/doors/{id}/lock     (Admin, Guard)
  → POST   /api/v1/doors/unlock-all    (Admin only)

Rules:
- [ApiController] + [Route("api/v1/[controller]")] — but use explicit routes
- [Authorize] + [Authorize(Policy = "AdminOnly")] etc.
- Return IActionResult with Results.Ok/BadRequest/NotFound
- Map Result<T>.Fail → BadRequest with error message
- No business logic — delegate to services
```

---

## ═══════════════════════════════════════
## CHUNK 18 — API Controllers Part 2 (Employees + Attendance + Reports)
## ═══════════════════════════════════════

```
Create second batch of API controllers.

Files:
- src/AttendanceSystem.Api/Controllers/EmployeesController.cs
  → GET    /api/v1/employees (query: page, pageSize, dept, status, accessLevel, search)
  → GET    /api/v1/employees/{id}
  → POST   /api/v1/employees            (Admin, Hr)
  → PUT    /api/v1/employees/{id}       (Admin, Hr)
  → DELETE /api/v1/employees/{id}       (Admin)
  → POST   /api/v1/employees/{id}/credentials       (Admin, Hr)
  → DELETE /api/v1/employees/{id}/credentials/{cid} (Admin, Hr)
  → POST   /api/v1/employees/{id}/credentials/{cid}/enroll
  → POST   /api/v1/employees/{id}/access-level
  → POST   /api/v1/employees/{id}/overrides
  → DELETE /api/v1/employees/{id}/overrides/{oid}
  → POST   /api/v1/employees/{id}/sync

- src/AttendanceSystem.Api/Controllers/AttendanceController.cs
  → GET  /api/v1/attendance/daily (query: date, dept, status)
  → GET  /api/v1/attendance/summaries/{employeeId}/{date}
  → GET  /api/v1/attendance/logs (query: date, employeeId, deviceId)
  → POST /api/v1/attendance/recompute (body: { from, to, employeeId? })

- src/AttendanceSystem.Api/Controllers/ReportsController.cs
  → GET /api/v1/reports/{type} (query: from, to, dept, employeeId, format=xlsx|pdf)
  → Types: daily, monthly, late, absent, overtime, access-log, denied-access, movement
  → Set correct Content-Type and Content-Disposition on file response

Rules:
- Report export allowed even in expired license (per middleware whitelist)
- File download: use File(bytes, "application/vnd.openxmlformats...", fileName)
```

---

## ═══════════════════════════════════════
## CHUNK 19 — API Controllers Part 3 + SignalR Hubs
## ═══════════════════════════════════════

```
Create remaining controllers and all SignalR hubs.

Controllers:
- src/AttendanceSystem.Api/Controllers/AccessLevelsController.cs
  → Full CRUD + POST /{id}/doors, DELETE /{id}/doors/{doorId}, POST /{id}/apply

- src/AttendanceSystem.Api/Controllers/TimeZonesController.cs
  → Full CRUD + nested schedules CRUD

- src/AttendanceSystem.Api/Controllers/HolidayCalendarsController.cs
  → Full CRUD + nested holidays CRUD

- src/AttendanceSystem.Api/Controllers/PunchPoliciesController.cs
  → Full CRUD + POST /{id}/set-default

- src/AttendanceSystem.Api/Controllers/LicenseController.cs
  → GET  /api/v1/license/status
  → GET  /api/v1/license/hwid
  → POST /api/v1/license/import (multipart/form-data)
  → POST /api/v1/license/renewal-request (body: { customerName, notes })
  → GET  /api/v1/license/history

- src/AttendanceSystem.Api/Controllers/AuditController.cs
  → GET /api/v1/audit-logs (query: userId, action, from, to)

- src/AttendanceSystem.Api/Controllers/DoorEventsController.cs
  → GET /api/v1/door-events (query: doorId, employeeId, result, from, to)
  → GET /api/v1/door-events/alarms
  → POST /api/v1/door-events/alarms/{id}/ack

SignalR Hubs (src/AttendanceSystem.Api/Hubs/):
- AttendanceHub.cs → path "/ws/attendance"
  → Method: Subscribe(), Unsubscribe()
  → Server pushes: PunchReceived(AttendanceLogDto), SummaryUpdated(Guid employeeId, DateOnly date)

- DoorEventsHub.cs → path "/ws/doors"
  → Method: Subscribe(), Unsubscribe()
  → Server pushes: DoorEventReceived(DoorEventDto), AlarmRaised(AlarmDto), DoorStatusChanged(Guid doorId, string status)

- DeviceStatusHub.cs → path "/ws/devices"
  → Method: Subscribe()
  → Server pushes: DeviceStatusChanged(Guid deviceId, string status), DeviceError(Guid deviceId, string message)

Rules:
- Hubs use [Authorize] globally
- Groups: per-connection groups by role (admin/hr/guard)
- Do NOT wire push events yet (Worker will push in later chunk)
- Hubs are just receiver endpoints for now
```

---

## ═══════════════════════════════════════
## CHUNK 20 — Worker Service (Background)
## ═══════════════════════════════════════

```
Create Windows Service with 4 background workers.

Files:
- src/AttendanceSystem.Worker/Program.cs
  → Host.CreateApplicationBuilder with UseWindowsService
  → Register all layers (Application, Infrastructure, DAL)
  → Register 4 hosted services
  → Serilog from config

- src/AttendanceSystem.Worker/appsettings.json
  → ConnectionStrings, Worker section (intervals, crons), Serilog

- src/AttendanceSystem.Worker/Workers/DeviceSyncWorker.cs
  → Loop every N seconds (default 30)
  → For each active device: GetOrConnectAsync → PullPunchesAsync(since lastSync)
    → IPunchProcessor.StoreAndProcessAsync → Update LastSeenAt
  → On any error: log + continue (don't crash the loop)
  → Push SignalR events via IHubContext<AttendanceHub>

- src/AttendanceSystem.Worker/Workers/DailyFinalizerWorker.cs
  → Cron schedule (default 23:55 daily)
  → ProcessRangeAsync(today, today) for all active employees

- src/AttendanceSystem.Worker/Workers/LicenseMonitorWorker.cs
  → Every hour
  → Check license status
  → If expiring within 15 days or expired → push SignalR to admins
  → Log warning

- src/AttendanceSystem.Worker/Workers/BackupWorker.cs
  → Cron schedule (default 23:00 daily)
  → pg_dump command (via Process.Start) → save to backups/ folder
  → Retention: delete files older than N days (default 30)
  → Log file path + size

Rules:
- Each worker in try/catch inside loop — one crash doesn't kill others
- Use PeriodicTimer (net8) for interval loops
- Cron parsing: Cronos library
- Backup: skip if pg_dump not on PATH, log warning
```

---

## ═══════════════════════════════════════
## CHUNK 21 — Vendor Tool (License CLI)
## ═══════════════════════════════════════

```
Create vendor-side license generation CLI (NOT shipped to customer).

Files:
- tools/AttendanceSystem.VendorTool/Program.cs
  → System.CommandLine setup
  → Commands:
    * gen-keys [--private=<path>] [--public=<path>]
        → Generate RSA 2048 keypair, save PEM files
    * create --hwid=<hex> --customer=<name> --email=<email>
        --months=<6> [--grace-days=7] --out=<path> [--tier=professional]
        → Load private.pem, sign payload, write .lic file
    * verify --license=<path> --public=<path>
        → Verify signature without importing (for QA)

- tools/AttendanceSystem.VendorTool/LicensePayload.cs
  → Record matching the client-side format exactly

- tools/AttendanceSystem.VendorTool/LicenseSigner.cs
  → RSA.Create(2048), SignData(payloadBytes, SHA256, PSS)
  → Return license JSON (format/payload/signature/keyId)

- tools/AttendanceSystem.VendorTool/README.md
  → Usage examples

Rules:
- Private key NEVER written to stdout
- Warn if private.pem already exists (don't overwrite without --force)
- Output .lic file is pretty-printed JSON
- Do NOT reference Infrastructure (keep tool standalone)
```

---

## ═══════════════════════════════════════
## CHUNK 22 — Tests (PunchProcessor)
## ═══════════════════════════════════════

```
Create unit tests for the most critical component: PunchProcessor.

Files:
- tests/AttendanceSystem.UnitTests/PunchProcessing/PunchProcessorTests.cs

Test cases (use xUnit, FluentAssertions, Moq):

1. TwoPunch_NormalDay_ProducesOnePair
   - Shift 9-18, punches 09:00, 18:00
   - Assert: 1 pair, 540 min work, status Present

2. TwoPunch_OnlyIn_StatusIncomplete
   - Shift 9-18, punch 09:00 only, incomplete_handling=mark_incomplete
   - Assert: 1 pair with null OutTime, status Incomplete

3. TwoPunch_OnlyIn_UseShiftEnd_ProducesOut
   - Same as above but incomplete_handling=use_shift_end
   - Assert: OUT filled with shift end, status Present

4. Infinite_TenPunches_FivePairs
   - 09:00 through 18:00 hourly
   - Assert: 5 pairs, all 60 min, total 300 min

5. Infinite_OddPunches_LastPairIncomplete
   - 09:00, 10:00, 11:00
   - Assert: 2 pairs, 2nd has null OutTime, status Incomplete

6. Duplicate_Within60s_Filtered
   - 09:00:00, 09:00:30, 18:00 (window 60s)
   - Assert: only 2 punches used (09:00 and 18:00)

7. FourPunch_FullDay_ThreeSegments
   - 09:00, 13:00, 14:00, 18:00
   - Assert: 3 pairs (2 work + 1 break), break=60min

8. FourPunch_LessThan4_FallsBackToTwo
   - 09:00, 18:00
   - Assert: 1 pair, treated as two-punch

9. NightShift_CrossMidnight
   - Shift 22:00-06:00, punches 22:05 D, 06:05 D+1
   - Assert: 1 pair, 480 min, status Present

10. LateArrival_CalculatesLateMinutes
    - Shift 9-18, grace 15, punch 09:30 + 18:00
    - Assert: LateMinutes=30

11. EarlyOut_CalculatesEarlyMinutes
    - Shift 9-18, punch 09:00 + 17:00
    - Assert: EarlyOutMinutes=60

12. Overtime_CalculatesExtraMinutes
    - Shift 9-18, punch 08:00 + 20:00
    - Assert: OvertimeMinutes=180

Setup:
- Use EF Core InMemory provider (add package Microsoft.EntityFrameworkCore.InMemory)
- Seed one Employee + Shift + PunchPolicy in each test
- Use IAppDbContext via AppDbContext instance

Rules:
- No external dependencies
- Each test isolated (fresh context)
- TimeZone: assume UTC in tests (don't test TZ conversion edge cases yet)
```

---

## ═══════════════════════════════════════
## CHUNK 23 — Frontend Scaffold (React + Vite)
## ═══════════════════════════════════════

```
Create frontend project scaffold (no full pages yet).

Location: frontend/ (parallel to src/)

Files:
- frontend/package.json
  → React 18, TypeScript 5, Vite 5, TailwindCSS 3,
    @tanstack/react-query, react-router-dom 6,
    @microsoft/signalr, axios, lucide-react (icons), zustand (auth state)

- frontend/vite.config.ts
  → Proxy /api and /ws to http://localhost:5000

- frontend/tsconfig.json, tsconfig.node.json

- frontend/tailwind.config.ts
  → Content paths, extend colors (primary #2563eb, success, warning, danger),
    borderRadius

- frontend/postcss.config.js
- frontend/index.html
- frontend/.env.example    → VITE_API_BASE_URL=http://localhost:5000

- frontend/src/main.tsx
  → React root, QueryClientProvider, BrowserRouter

- frontend/src/App.tsx
  → Route definitions (placeholder pages)

- frontend/src/lib/api.ts
  → Axios instance with baseURL, JWT interceptor (reads token from localStorage),
    401 handler (redirect to /login)

- frontend/src/lib/signalr.ts
  → Connection factory for /ws/attendance, /ws/doors, /ws/devices

- frontend/src/lib/auth.ts
  → Zustand store: token, user, login(), logout(), isAuthenticated

- frontend/src/components/Layout/
  → AppShell.tsx (sidebar + topbar as per wireframe)
  → Sidebar.tsx (nav items with role-based visibility)
  → TopBar.tsx (user menu, notification bell, license badge)

- frontend/src/pages/
  → LoginPage.tsx (form, calls POST /auth/login)
  → DashboardPage.tsx (placeholder — will fill later)
  → DevicesPage.tsx (placeholder)
  → EmployeesPage.tsx (placeholder)
  → AttendancePage.tsx (placeholder)
  → ReportsPage.tsx (placeholder)
  → LicensePage.tsx (placeholder)
  → (8 more placeholder pages matching sidebar)

- frontend/src/components/ui/
  → Button.tsx, Input.tsx, Card.tsx, Modal.tsx, Badge.tsx, Toast.tsx
  (minimal, styled with Tailwind — build from scratch, no shadcn yet)

- frontend/src/pages/LoginPage.tsx
  → Full working login (this one is not placeholder — must work)

- frontend/README.md

Rules:
- Use React Router v6 with protected routes
- Login persists token in localStorage
- Placeholder pages: show page title + "Coming soon" text
- Do NOT build full dashboard yet (next chunk)
- Match wireframe layouts for AppShell/Sidebar/TopBar
```

---

## ═══════════════════════════════════════
## CHUNK 24 — Frontend: Dashboard + Devices + Employees
## ═══════════════════════════════════════

```
Build the first three full-feature pages.

Files:
- frontend/src/pages/DashboardPage.tsx
  → 5 stat cards (devices online, doors, employees, present, absent)
  → Live punches panel (SignalR /ws/attendance)
  → Door status panel (SignalR /ws/doors)
  → Active alarms panel
  → License banner if expiring

- frontend/src/features/devices/
  → hooks/useDevices.ts (React Query: list, create, update, delete, testConn, sync)
  → components/DeviceCard.tsx
  → components/AddDeviceModal.tsx
  → DevicesPage.tsx (full implementation)
  → types.ts

- frontend/src/features/employees/
  → hooks/useEmployees.ts
  → components/EmployeeTable.tsx
  → components/AddEmployeeModal.tsx
  → components/EmployeeDetailDrawer.tsx
  → components/CredentialList.tsx
  → EmployeesPage.tsx (full implementation)
  → types.ts

Rules:
- Use React Query for all API calls
- Loading states, error states, empty states
- Real-time: dashboard only (others poll every 30s for now)
- Toast on success/error
- Match wireframe designs closely
- TypeScript strict mode — no `any`
```

---

## ═══════════════════════════════════════
## CHUNK 25 — Frontend: Attendance + Reports + License + Access Control
## ═══════════════════════════════════════

```
Build remaining full-feature pages.

Files:
- frontend/src/features/attendance/
  → AttendancePage.tsx (daily list, date picker, filters)
  → hooks/useAttendance.ts
  → components/DayDetailDrawer.tsx (pairs + raw punches — from wireframe 6b)
  → components/RecomputeButton.tsx

- frontend/src/features/reports/
  → ReportsPage.tsx (grid of report cards from wireframe 7)
  → components/ReportViewer.tsx (dynamic table + export buttons)
  → hooks/useReports.ts

- frontend/src/features/license/
  → LicensePage.tsx (from wireframe 8)
  → components/ImportLicenseModal.tsx
  → components/RenewalRequestModal.tsx
  → components/RestrictedModeBanner.tsx
  → hooks/useLicense.ts

- frontend/src/features/access-control/
  → AccessLevelsPage.tsx
  → TimeZonesPage.tsx
  → DoorsPage.tsx
  → components/AccessLevelEditorModal.tsx
  → components/TimeZoneEditor.tsx
  → hooks/useAccessLevels.ts, useTimeZones.ts, useDoors.ts

- frontend/src/features/audit/
  → AuditLogPage.tsx (from wireframe 9)

- frontend/src/features/settings/
  → SettingsPage.tsx (from wireframe 10)
  → hooks/useSettings.ts

Rules:
- All pages match wireframes
- Real-time toasts everywhere
- License guard: when API returns 402 → show RestrictedModeBanner globally
- File downloads: use blob + URL.createObjectURL
- File uploads: FormData + multipart
```

---

## ═══════════════════════════════════════
## CHUNK 26 — Final Polish + Deployment Guide
## ═══════════════════════════════════════

```
Create final polish files.

Files:
- README.md (root)
  → Full project overview
  → Prerequisites, quick start
  → License setup instructions
  → Deployment (Windows Service, IIS / reverse proxy)
  → Troubleshooting section

- DEPLOYMENT.md
  → Step-by-step Windows Server deployment
  → Postgres installation
  → IIS setup with HTTPS
  → Windows Service registration for Worker
  → Firewall rules (LAN access)
  → Backup restoration procedure
  → License renewal procedure for end customer

- docker-compose.yml (root)
  → Postgres + pgAdmin only (API/Worker run natively for SDK compat)

- .gitignore (root)
  → Standard .NET + Node + secrets (private.pem, license.lic, .sysmon.dat)

- CHANGELOG.md
  → v1.0.0 initial release

- tests/AttendanceSystem.IntegrationTests/Api/DevicesApiTests.cs
  → 3-4 integration tests using WebApplicationFactory + Testcontainers.PostgreSql
  → Test: create device → list → get → delete

Rules:
- No new features — documentation and polish only
```

---

## 🎯 Aapke Liye Cheat Sheet

| Step | Chunk | Kya Milta Hai |
|---|---|---|
| 1 | **0** (once) | Context set |
| 2 | **1-2** | Domain enums + simple entities |
| 3 | **3-4** | Domain complex + attendance + license entities |
| 4 | **5-6** | Application abstractions + DTOs |
| 5 | **7** | Service interfaces |
| 6 | **8** | Punch Processing Engine (critical) |
| 7 | **9** | EF Core + first migration ready |
| 8 | **10-12** | All Infrastructure services |
| 9 | **13** | Licensing implementation |
| 10 | **14-15** | DAL (device abstraction) |
| 11 | **16** | API bootstrap |
| 12 | **17-19** | All API controllers + SignalR |
| 13 | **20** | Worker (background service) |
| 14 | **21** | Vendor tool (license generation) |
| 15 | **22** | Tests (PunchProcessor) |
| 16 | **23-25** | Frontend (React dashboard) |
| 17 | **26** | Deployment + polish |

**Har chunk ke baad:** code review karein, `dotnet build` chalayein, agar error ho to agent ko error paste karein aur fix karwayein — phir next chunk.

**Total: 27 chunks, ~2-3 hafte ka kaam** — daily 1-2 chunks karein to time milega test karne ka.

---
