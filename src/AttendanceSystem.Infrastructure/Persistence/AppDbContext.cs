using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IAppDbContext
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AppDevice> Devices => Set<AppDevice>();
    public DbSet<AppDoor> Doors => Set<AppDoor>();
    public DbSet<AppAuditLog> AuditLogs => Set<AppAuditLog>();
    public DbSet<AppEmployee> Employees => Set<AppEmployee>();
    public DbSet<AppDepartment> Departments => Set<AppDepartment>();
    public DbSet<AppShift> Shifts => Set<AppShift>();
    public DbSet<AppAccessLevel> AccessLevels => Set<AppAccessLevel>();
    public DbSet<AppEmployeeCredential> EmployeeCredentials => Set<AppEmployeeCredential>();
    public DbSet<AppEmployeeDoorOverride> EmployeeDoorOverrides => Set<AppEmployeeDoorOverride>();
    public DbSet<AppAccessLevelDoor> AccessLevelDoors => Set<AppAccessLevelDoor>();
    public DbSet<AppAttendanceLog> AttendanceLogs => Set<AppAttendanceLog>();
    public DbSet<AppPunchPolicy> PunchPolicies => Set<AppPunchPolicy>();
    public DbSet<AppAttendanceSummary> AttendanceSummaries => Set<AppAttendanceSummary>();
    public DbSet<AppAttendancePunchPair> AttendancePunchPairs => Set<AppAttendancePunchPair>();
    public DbSet<AppDoorEvent> DoorEvents => Set<AppDoorEvent>();
    public DbSet<AppTimeZone> TimeZones => Set<AppTimeZone>();
    public DbSet<AppTimeZoneSchedule> TimeZoneSchedules => Set<AppTimeZoneSchedule>();
    public DbSet<AppHolidayCalendar> HolidayCalendars => Set<AppHolidayCalendar>();
    public DbSet<AppHoliday> Holidays => Set<AppHoliday>();
    public DbSet<AppLicense> Licenses => Set<AppLicense>();
    public DbSet<AppSubscription> Subscriptions => Set<AppSubscription>();
    public DbSet<AppSubscriptionEvent> SubscriptionEvents => Set<AppSubscriptionEvent>();
    public DbSet<AppRenewalRequest> RenewalRequests => Set<AppRenewalRequest>();
    public DbSet<AppOutboxEvent> OutboxEvents => Set<AppOutboxEvent>();
    public DbSet<AppInstallationState> InstallationStates => Set<AppInstallationState>();
    public DbSet<AppSetting> Settings => Set<AppSetting>();
    public DbSet<AppUnmatchedDeviceEvent> UnmatchedDeviceEvents => Set<AppUnmatchedDeviceEvent>();
    public DbSet<AppEmployeeDeviceSync> EmployeeDeviceSyncs => Set<AppEmployeeDeviceSync>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var user = modelBuilder.Entity<AppUser>();
        user.ToTable("users");
        user.HasKey(x => x.Id);
        user.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        user.Property(x => x.Username).HasColumnName("username").HasMaxLength(50).IsRequired();
        user.HasIndex(x => x.Username).IsUnique();
        user.Property(x => x.PasswordHash).HasColumnName("password_hash").IsRequired();
        user.Property(x => x.Role).HasColumnName("role").HasMaxLength(20).IsRequired();
        user.Property(x => x.FullName).HasColumnName("full_name").HasMaxLength(100);
        user.Property(x => x.IsActive).HasColumnName("is_active").HasDefaultValue(true);
        user.Property(x => x.LastLoginAt).HasColumnName("last_login_at").HasColumnType("timestamp with time zone");
        user.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        user.Property(x => x.TokenVersion).HasColumnName("token_version").HasDefaultValue(1);

        var device = modelBuilder.Entity<AppDevice>();
        device.ToTable("devices");
        device.HasKey(x => x.Id);
        device.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        device.Property(x => x.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        device.Property(x => x.Brand).HasColumnName("brand").HasMaxLength(50).IsRequired();
        device.Property(x => x.Model).HasColumnName("model").HasMaxLength(50);
        device.Property(x => x.SerialNumber).HasColumnName("serial_number").HasMaxLength(100);
        device.Property(x => x.IpAddress).HasColumnName("ip_address").HasMaxLength(253).IsRequired();
        device.Property(x => x.Port).HasColumnName("port").IsRequired();
        device.Property(x => x.Protocol).HasColumnName("protocol").HasMaxLength(30).IsRequired();
        device.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("offline");
        device.Property(x => x.LastSeenAt).HasColumnName("last_seen_at").HasColumnType("timestamp with time zone");
        device.Property(x => x.LastSyncAt).HasColumnName("last_sync_at").HasColumnType("timestamp with time zone");
        device.Property(x => x.ConfigJson).HasColumnName("config_json").HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb");
        device.Property(x => x.SyncCursor).HasColumnName("sync_cursor").HasMaxLength(200);
        device.HasIndex(x => new { x.IpAddress, x.Port }).IsUnique();
        device.Property(x => x.IsEnabled).HasColumnName("is_enabled").HasDefaultValue(true);
        device.Property(x => x.TimeZone).HasColumnName("time_zone").HasMaxLength(100);
        device.Property(x => x.TimeoutSeconds).HasColumnName("timeout_seconds").HasDefaultValue(5);
        device.Property(x => x.SyncIntervalSeconds).HasColumnName("sync_interval_seconds").HasDefaultValue(30);
        device.Property(x => x.Capabilities).HasColumnName("capabilities").HasMaxLength(400);
        device.Property(x => x.CredentialsEncrypted).HasColumnName("credentials_encrypted");
        device.Property(x => x.CredentialsUpdatedAt).HasColumnName("credentials_updated_at").HasColumnType("timestamp with time zone");
        device.Property(x => x.LastConnectedAt).HasColumnName("last_connected_at");
        device.Property(x => x.LastAttemptAt).HasColumnName("last_attempt_at").HasColumnType("timestamp with time zone");
        device.Property(x => x.ConsecutiveFailures).HasColumnName("consecutive_failures").HasDefaultValue(0);
        device.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at").HasColumnType("timestamp with time zone");
        device.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(1000);
        device.Property(x => x.LastErrorCode).HasColumnName("last_error_code").HasMaxLength(40);

        var door = modelBuilder.Entity<AppDoor>();
        door.ToTable("doors");
        door.HasKey(x => x.Id);
        door.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        door.Property(x => x.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        door.Property(x => x.LockType).HasColumnName("lock_type").HasMaxLength(20).HasDefaultValue("fail_secure");
        door.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("locked");

        var doorDevice = modelBuilder.Entity<AppDoorDevice>();
        doorDevice.ToTable("door_devices");
        doorDevice.HasKey(x => new { x.DoorId, x.DeviceId });
        doorDevice.Property(x => x.DoorId).HasColumnName("door_id");
        doorDevice.Property(x => x.DeviceId).HasColumnName("device_id");
        doorDevice.Property(x => x.Direction).HasColumnName("direction").HasMaxLength(10).HasDefaultValue("both");
        doorDevice.HasOne(x => x.Door)
            .WithMany(x => x.DeviceLinks)
            .HasForeignKey(x => x.DoorId)
            .OnDelete(DeleteBehavior.Cascade);
        doorDevice.HasOne<AppDevice>()
            .WithMany()
            .HasForeignKey(x => x.DeviceId)
            .OnDelete(DeleteBehavior.Cascade);

        var auditLog = modelBuilder.Entity<AppAuditLog>();
        auditLog.ToTable("audit_logs");
        auditLog.HasKey(x => x.Id);
        auditLog.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        auditLog.Property(x => x.UserId).HasColumnName("user_id");
        auditLog.Property(x => x.Action).HasColumnName("action").HasMaxLength(100).IsRequired();
        auditLog.Property(x => x.EntityType).HasColumnName("entity_type").HasMaxLength(50);
        auditLog.Property(x => x.EntityId).HasColumnName("entity_id");
        auditLog.Property(x => x.DetailsJson).HasColumnName("details").HasColumnType("jsonb");
        auditLog.Property(x => x.IpAddress).HasColumnName("ip_address").HasMaxLength(45);
        auditLog.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        auditLog.HasIndex(x => x.CreatedAt).HasDatabaseName("idx_audit_time");

        var department = modelBuilder.Entity<AppDepartment>();
        department.ToTable("departments");
        department.HasKey(x => x.Id);
        department.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        department.Property(x => x.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        department.HasIndex(x => x.Name).IsUnique();
        department.Property(x => x.IsActive).HasColumnName("is_active").HasDefaultValue(true);
        department.Property(x => x.DefaultPunchPolicyId).HasColumnName("default_punch_policy_id");
        department.HasOne(x => x.DefaultPunchPolicy).WithMany().HasForeignKey(x => x.DefaultPunchPolicyId).OnDelete(DeleteBehavior.SetNull);

        var shift = modelBuilder.Entity<AppShift>();
        shift.ToTable("shifts");
        shift.HasKey(x => x.Id);
        shift.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        shift.Property(x => x.Name).HasColumnName("name").HasMaxLength(50).IsRequired();
        shift.Property(x => x.StartTime).HasColumnName("start_time").HasColumnType("time");
        shift.Property(x => x.EndTime).HasColumnName("end_time").HasColumnType("time");
        shift.Property(x => x.GraceMinutes).HasColumnName("grace_minutes").HasDefaultValue(0);
        shift.Property(x => x.WorkingDays).HasColumnName("working_days").HasMaxLength(20);
        shift.Property(x => x.HolidayCalendarId).HasColumnName("holiday_calendar_id");
        shift.Property(x => x.BreakMinutes).HasColumnName("break_minutes").HasDefaultValue(0);
        shift.Property(x => x.HalfDayThresholdMinutes).HasColumnName("half_day_threshold_minutes").HasDefaultValue(0);
        shift.Property(x => x.IsActive).HasColumnName("is_active").HasDefaultValue(true);
        shift.HasIndex(x => x.Name).IsUnique();
        shift.HasOne(x => x.HolidayCalendar).WithMany().HasForeignKey(x => x.HolidayCalendarId).OnDelete(DeleteBehavior.SetNull);

        var accessLevel = modelBuilder.Entity<AppAccessLevel>();
        accessLevel.ToTable("access_levels");
        accessLevel.HasKey(x => x.Id);
        accessLevel.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        accessLevel.Property(x => x.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        accessLevel.Property(x => x.TimeZoneId).HasColumnName("time_zone_id");
        accessLevel.Property(x => x.Description).HasColumnName("description");
        accessLevel.HasOne<AppTimeZone>().WithMany().HasForeignKey(x => x.TimeZoneId).OnDelete(DeleteBehavior.SetNull);
        accessLevel.HasIndex(x => x.Name).IsUnique();

        var employee = modelBuilder.Entity<AppEmployee>();
        employee.ToTable("employees");
        employee.HasKey(x => x.Id);
        employee.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        employee.Property(x => x.EmpCode).HasColumnName("emp_code").HasMaxLength(50).IsRequired();
        employee.HasIndex(x => x.EmpCode).IsUnique();
        employee.Property(x => x.FullName).HasColumnName("full_name").HasMaxLength(100).IsRequired();
        employee.Property(x => x.DepartmentId).HasColumnName("department_id");
        employee.Property(x => x.ShiftId).HasColumnName("shift_id");
        employee.Property(x => x.AccessLevelId).HasColumnName("access_level_id");
        employee.Property(x => x.PunchPolicyId).HasColumnName("punch_policy_id");
        employee.HasOne(x => x.PunchPolicy).WithMany().HasForeignKey(x => x.PunchPolicyId).OnDelete(DeleteBehavior.SetNull);
        employee.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("active");
        employee.Property(x => x.JoinedAt).HasColumnName("joined_at").HasColumnType("date");
        employee.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        employee.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        employee.HasOne(x => x.Shift).WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
        employee.HasOne(x => x.AccessLevel).WithMany().HasForeignKey(x => x.AccessLevelId).OnDelete(DeleteBehavior.Restrict);

        var credential = modelBuilder.Entity<AppEmployeeCredential>();
        credential.ToTable("employee_credentials");
        credential.HasKey(x => x.Id);
        credential.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        credential.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        credential.Property(x => x.DeviceId).HasColumnName("device_id").IsRequired();
        credential.Property(x => x.CredentialType).HasColumnName("credential_type").HasMaxLength(20).IsRequired();
        credential.Property(x => x.TemplateRef).HasColumnName("template_ref");
        credential.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("pending");
        credential.Property(x => x.EnrolledAt).HasColumnName("enrolled_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        credential.HasIndex(x => new { x.EmployeeId, x.DeviceId, x.CredentialType }).IsUnique();
        credential.HasOne<AppEmployee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        credential.HasOne<AppDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);

        var employeeOverride = modelBuilder.Entity<AppEmployeeDoorOverride>();
        employeeOverride.ToTable("employee_door_overrides");
        employeeOverride.HasKey(x => x.Id);
        employeeOverride.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        employeeOverride.Property(x => x.EmployeeId).HasColumnName("employee_id").IsRequired();
        employeeOverride.Property(x => x.DoorId).HasColumnName("door_id").IsRequired();
        employeeOverride.Property(x => x.Allowed).HasColumnName("allowed").IsRequired();
        employeeOverride.Property(x => x.ValidFrom).HasColumnName("valid_from").HasColumnType("timestamp with time zone");
        employeeOverride.Property(x => x.ValidTo).HasColumnName("valid_to").HasColumnType("timestamp with time zone");
        employeeOverride.Property(x => x.Reason).HasColumnName("reason");
        employeeOverride.HasOne<AppEmployee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        employeeOverride.HasOne<AppDoor>().WithMany().HasForeignKey(x => x.DoorId).OnDelete(DeleteBehavior.Cascade);

        var accessLevelDoor = modelBuilder.Entity<AppAccessLevelDoor>();
        accessLevelDoor.ToTable("access_level_doors");
        accessLevelDoor.HasKey(x => new { x.AccessLevelId, x.DoorId });
        accessLevelDoor.Property(x => x.AccessLevelId).HasColumnName("access_level_id");
        accessLevelDoor.Property(x => x.DoorId).HasColumnName("door_id");
        accessLevelDoor.HasOne<AppAccessLevel>().WithMany().HasForeignKey(x => x.AccessLevelId).OnDelete(DeleteBehavior.Cascade);
        accessLevelDoor.HasOne<AppDoor>().WithMany().HasForeignKey(x => x.DoorId).OnDelete(DeleteBehavior.Cascade);

        var policy = modelBuilder.Entity<AppPunchPolicy>();
        policy.ToTable("punch_policies"); policy.HasKey(x => x.Id); policy.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        policy.Property(x => x.Name).HasColumnName("name").HasMaxLength(100).IsRequired(); policy.Property(x => x.Type).HasColumnName("type").HasMaxLength(20).IsRequired();
        policy.Property(x => x.DuplicateWindowSec).HasColumnName("duplicate_window_sec").HasDefaultValue(60); policy.Property(x => x.MaxPunchesPerDay).HasColumnName("max_punches_per_day");
        policy.Property(x => x.IncompleteHandling).HasColumnName("incomplete_handling").HasMaxLength(30).HasDefaultValue("mark_incomplete");
        policy.Property(x => x.BreakDeductionMin).HasColumnName("break_deduction_min").HasDefaultValue(0); policy.Property(x => x.IsDefault).HasColumnName("is_default").HasDefaultValue(false);
        var log = modelBuilder.Entity<AppAttendanceLog>();
        log.ToTable("attendance_logs"); log.HasKey(x => x.Id); log.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        log.Property(x => x.EmployeeId).HasColumnName("employee_id"); log.Property(x => x.DeviceId).HasColumnName("device_id"); log.Property(x => x.DoorId).HasColumnName("door_id");
        log.Property(x => x.PunchTime).HasColumnName("punch_time").HasColumnType("timestamp with time zone").IsRequired(); log.Property(x => x.VerificationType).HasColumnName("verification_type").HasMaxLength(20);
        log.Property(x => x.Direction).HasColumnName("direction").HasMaxLength(10).HasDefaultValue("unknown"); log.Property(x => x.IsProcessed).HasColumnName("is_processed").HasDefaultValue(false);
        log.Property(x => x.RawPayload).HasColumnName("raw_payload").HasColumnType("jsonb"); log.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        log.Property(x => x.EventKey).HasColumnName("event_key").HasMaxLength(64);
        log.HasIndex(x => new { x.EmployeeId, x.PunchTime }).HasDatabaseName("idx_att_logs_emp_time"); log.HasIndex(x => x.PunchTime).HasDatabaseName("idx_att_logs_time");
        log.HasIndex(x => new { x.DeviceId, x.EventKey }).IsUnique().HasFilter("event_key IS NOT NULL").HasDatabaseName("idx_att_logs_device_event");
        log.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.SetNull); log.HasOne<AppDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.SetNull); log.HasOne<AppDoor>().WithMany().HasForeignKey(x => x.DoorId).OnDelete(DeleteBehavior.SetNull);
        var summary = modelBuilder.Entity<AppAttendanceSummary>();
        summary.ToTable("attendance_summaries"); summary.HasKey(x => x.Id); summary.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd(); summary.Property(x => x.EmployeeId).HasColumnName("employee_id");
        summary.Property(x => x.Date).HasColumnName("date").HasColumnType("date"); summary.Property(x => x.PolicyId).HasColumnName("policy_id"); summary.Property(x => x.FirstIn).HasColumnName("first_in").HasColumnType("timestamp with time zone");
        summary.Property(x => x.LastOut).HasColumnName("last_out").HasColumnType("timestamp with time zone"); summary.Property(x => x.TotalWorkMinutes).HasColumnName("total_work_minutes").HasDefaultValue(0);
        summary.Property(x => x.TotalBreakMinutes).HasColumnName("total_break_minutes").HasDefaultValue(0); summary.Property(x => x.LateMinutes).HasColumnName("late_minutes").HasDefaultValue(0);
        summary.Property(x => x.EarlyOutMinutes).HasColumnName("early_out_minutes").HasDefaultValue(0); summary.Property(x => x.OvertimeMinutes).HasColumnName("overtime_minutes").HasDefaultValue(0);
        summary.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("present"); summary.Property(x => x.ComputedAt).HasColumnName("computed_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        summary.HasIndex(x => new { x.EmployeeId, x.Date }).IsUnique(); summary.HasIndex(x => x.Date).HasDatabaseName("idx_att_sum_date");
        summary.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade); summary.HasOne<AppPunchPolicy>().WithMany().HasForeignKey(x => x.PolicyId).OnDelete(DeleteBehavior.SetNull);
        var pair = modelBuilder.Entity<AppAttendancePunchPair>(); pair.ToTable("attendance_punch_pairs"); pair.HasKey(x => x.Id); pair.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        pair.Property(x => x.SummaryId).HasColumnName("summary_id"); pair.Property(x => x.PairIndex).HasColumnName("pair_index"); pair.Property(x => x.InTime).HasColumnName("in_time").HasColumnType("timestamp with time zone");
        pair.Property(x => x.OutTime).HasColumnName("out_time").HasColumnType("timestamp with time zone"); pair.Property(x => x.DurationMinutes).HasColumnName("duration_minutes"); pair.Property(x => x.IsBreak).HasColumnName("is_break").HasDefaultValue(false);
        pair.HasOne<AppAttendanceSummary>().WithMany().HasForeignKey(x => x.SummaryId).OnDelete(DeleteBehavior.Cascade);
        pair.HasIndex(x => x.SummaryId).HasDatabaseName("idx_att_pairs_summary");
        var doorEvent = modelBuilder.Entity<AppDoorEvent>();
        doorEvent.ToTable("door_events"); doorEvent.HasKey(x => x.Id); doorEvent.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        doorEvent.Property(x => x.EmployeeId).HasColumnName("employee_id"); doorEvent.Property(x => x.DoorId).HasColumnName("door_id"); doorEvent.Property(x => x.DeviceId).HasColumnName("device_id");
        doorEvent.Property(x => x.EventTime).HasColumnName("event_time").HasColumnType("timestamp with time zone").IsRequired(); doorEvent.Property(x => x.Result).HasColumnName("result").HasMaxLength(20).IsRequired();
        doorEvent.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(100); doorEvent.HasIndex(x => x.EventTime).HasDatabaseName("idx_door_events_time");
        doorEvent.HasOne<AppEmployee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.SetNull);
        doorEvent.HasOne<AppDoor>().WithMany().HasForeignKey(x => x.DoorId).OnDelete(DeleteBehavior.SetNull);
        doorEvent.HasOne<AppDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.SetNull);
        doorEvent.Property(x => x.AcknowledgedAt).HasColumnName("acknowledged_at").HasColumnType("timestamp with time zone");
        doorEvent.Property(x => x.AcknowledgedBy).HasColumnName("acknowledged_by");
        doorEvent.HasOne<AppUser>().WithMany().HasForeignKey(x => x.AcknowledgedBy).OnDelete(DeleteBehavior.SetNull);
        doorEvent.Property(x => x.Direction).HasColumnName("direction").HasMaxLength(10);
        doorEvent.Property(x => x.VendorEventId).HasColumnName("vendor_event_id").HasMaxLength(200);
        doorEvent.Property(x => x.EventKey).HasColumnName("event_key").HasMaxLength(64);
        doorEvent.Property(x => x.RawPayload).HasColumnName("raw_payload").HasColumnType("jsonb");
        doorEvent.Property(x => x.ResolutionNotes).HasColumnName("resolution_notes").HasMaxLength(1000);
        doorEvent.HasIndex(x => new { x.DeviceId, x.EventKey }).IsUnique().HasFilter("event_key IS NOT NULL").HasDatabaseName("idx_door_events_device_event");

        var employeeDeviceSync = modelBuilder.Entity<AppEmployeeDeviceSync>();
        employeeDeviceSync.ToTable("employee_device_sync");
        employeeDeviceSync.HasKey(x => x.Id);
        employeeDeviceSync.Property(x => x.Id).HasColumnName("id");
        employeeDeviceSync.Property(x => x.EmployeeId).HasColumnName("employee_id");
        employeeDeviceSync.Property(x => x.DeviceId).HasColumnName("device_id");
        employeeDeviceSync.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("pending");
        employeeDeviceSync.Property(x => x.LastAttemptAt).HasColumnName("last_attempt_at").HasColumnType("timestamp with time zone");
        employeeDeviceSync.Property(x => x.LastSuccessAt).HasColumnName("last_success_at").HasColumnType("timestamp with time zone");
        employeeDeviceSync.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(1000);
        employeeDeviceSync.Property(x => x.LastErrorCode).HasColumnName("last_error_code").HasMaxLength(40);
        employeeDeviceSync.Property(x => x.DeviceUserId).HasColumnName("device_user_id").HasMaxLength(100);
        employeeDeviceSync.Property(x => x.CredentialsSyncedAt).HasColumnName("credentials_synced_at").HasColumnType("timestamp with time zone");
        employeeDeviceSync.HasIndex(x => new { x.EmployeeId, x.DeviceId }).IsUnique();
        employeeDeviceSync.HasOne<AppEmployee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        employeeDeviceSync.HasOne<AppDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);

        var tz = modelBuilder.Entity<AppTimeZone>(); tz.ToTable("time_zones"); tz.HasKey(x => x.Id); tz.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        tz.Property(x => x.Name).HasColumnName("name").HasMaxLength(100).IsRequired(); tz.Property(x => x.HolidayCalendarId).HasColumnName("holiday_calendar_id"); tz.Property(x => x.Is24_7).HasColumnName("is_24_7").HasDefaultValue(false);
        tz.HasOne<AppHolidayCalendar>().WithMany().HasForeignKey(x => x.HolidayCalendarId).OnDelete(DeleteBehavior.SetNull);
        var schedule = modelBuilder.Entity<AppTimeZoneSchedule>(); schedule.ToTable("time_zone_schedules"); schedule.HasKey(x => x.Id); schedule.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
        schedule.Property(x => x.TimeZoneId).HasColumnName("time_zone_id"); schedule.Property(x => x.DayOfWeek).HasColumnName("day_of_week"); schedule.Property(x => x.StartTime).HasColumnName("start_time").HasColumnType("time"); schedule.Property(x => x.EndTime).HasColumnName("end_time").HasColumnType("time");
        schedule.HasOne<AppTimeZone>().WithMany().HasForeignKey(x => x.TimeZoneId).OnDelete(DeleteBehavior.Cascade);
        var calendar = modelBuilder.Entity<AppHolidayCalendar>(); calendar.ToTable("holiday_calendars"); calendar.HasKey(x => x.Id); calendar.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd(); calendar.Property(x => x.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        var holiday = modelBuilder.Entity<AppHoliday>(); holiday.ToTable("holidays"); holiday.HasKey(x => x.Id); holiday.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd(); holiday.Property(x => x.CalendarId).HasColumnName("calendar_id"); holiday.Property(x => x.Date).HasColumnName("date").HasColumnType("date"); holiday.Property(x => x.Name).HasColumnName("name").HasMaxLength(100).IsRequired(); holiday.HasIndex(x => new { x.CalendarId, x.Date }).IsUnique(); holiday.HasOne<AppHolidayCalendar>().WithMany().HasForeignKey(x => x.CalendarId).OnDelete(DeleteBehavior.Cascade);
        var license = modelBuilder.Entity<AppLicense>(); license.ToTable("licenses"); license.HasKey(x => x.Id); license.Property(x => x.Id).HasColumnName("id"); license.Property(x => x.Hwid).HasColumnName("hwid").HasMaxLength(255).IsRequired(); license.Property(x => x.IssuedAt).HasColumnName("issued_at").HasColumnType("timestamp with time zone"); license.Property(x => x.ValidityStart).HasColumnName("validity_start").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()"); license.Property(x => x.ProductName).HasColumnName("product_name").HasMaxLength(100).HasDefaultValue(""); license.Property(x => x.ExpiresAt).HasColumnName("expires_at").HasColumnType("timestamp with time zone"); license.Property(x => x.GraceDays).HasColumnName("grace_days").HasDefaultValue(0); license.Property(x => x.CustomerName).HasColumnName("customer_name").HasMaxLength(100).HasDefaultValue(""); license.Property(x => x.CustomerEmail).HasColumnName("customer_email").HasMaxLength(254).HasDefaultValue(""); license.Property(x => x.KeyId).HasColumnName("key_id").HasMaxLength(100).HasDefaultValue(""); license.Property(x => x.Features).HasColumnName("features").HasColumnType("jsonb"); license.Property(x => x.Signature).HasColumnName("signature").IsRequired(); license.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("active"); license.Property(x => x.ActivatedAt).HasColumnName("activated_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        var renewal = modelBuilder.Entity<AppRenewalRequest>(); renewal.ToTable("renewal_requests"); renewal.HasKey(x => x.Id); renewal.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd(); renewal.Property(x => x.Hwid).HasColumnName("hwid").HasMaxLength(255).IsRequired(); renewal.Property(x => x.RequestedAt).HasColumnName("requested_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()"); renewal.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("pending"); renewal.Property(x => x.LicenseId).HasColumnName("license_id"); renewal.Property(x => x.CustomerName).HasColumnName("customer_name").HasMaxLength(100); renewal.Property(x => x.Notes).HasColumnName("notes"); renewal.HasOne<AppLicense>().WithMany().HasForeignKey(x => x.LicenseId).OnDelete(DeleteBehavior.SetNull);

        var subscription = modelBuilder.Entity<AppSubscription>();
        subscription.ToTable("subscriptions");
        subscription.HasKey(x => x.Id);
        subscription.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        subscription.Property(x => x.ActivatedAt).HasColumnName("activated_at").HasColumnType("timestamp with time zone");
        subscription.Property(x => x.ExpiresAt).HasColumnName("expires_at").HasColumnType("timestamp with time zone");
        subscription.Property(x => x.LastRenewedAt).HasColumnName("last_renewed_at").HasColumnType("timestamp with time zone");
        subscription.Property(x => x.RenewalCount).HasColumnName("renewal_count").HasDefaultValue(0);
        subscription.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");

        var subscriptionEvent = modelBuilder.Entity<AppSubscriptionEvent>();
        subscriptionEvent.ToTable("subscription_events");
        subscriptionEvent.HasKey(x => x.RequestId);
        subscriptionEvent.Property(x => x.RequestId).HasColumnName("request_id").ValueGeneratedNever();
        subscriptionEvent.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(20).IsRequired();
        subscriptionEvent.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
        subscriptionEvent.Property(x => x.PreviousExpiresAt).HasColumnName("previous_expires_at").HasColumnType("timestamp with time zone");
        subscriptionEvent.Property(x => x.NewExpiresAt).HasColumnName("new_expires_at").HasColumnType("timestamp with time zone");
        subscriptionEvent.Property(x => x.ActorUserId).HasColumnName("actor_user_id");
        subscriptionEvent.Property(x => x.IpAddress).HasColumnName("ip_address").HasMaxLength(45);
        subscriptionEvent.HasIndex(x => x.CreatedAt).HasDatabaseName("idx_subscription_events_time");

        var outbox = modelBuilder.Entity<AppOutboxEvent>();
        outbox.ToTable("event_outbox"); outbox.HasKey(x => x.Id); outbox.Property(x => x.Id).HasColumnName("id");
        outbox.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(100).IsRequired();
        outbox.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
        outbox.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        outbox.Property(x => x.ProcessedAt).HasColumnName("processed_at").HasColumnType("timestamp with time zone");
        outbox.Property(x => x.RetryCount).HasColumnName("retry_count").HasDefaultValue(0);
        outbox.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("pending");
        outbox.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        outbox.Property(x => x.LastError).HasColumnName("last_error");
        outbox.HasIndex(x => new { x.Status, x.NextAttemptAt, x.CreatedAt }).HasDatabaseName("idx_event_outbox_pending");

        var installation = modelBuilder.Entity<AppInstallationState>();
        installation.ToTable("installation_state"); installation.HasKey(x => x.Id);
        installation.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        installation.Property(x => x.BootstrapCompletedAt).HasColumnName("bootstrap_completed_at").HasColumnType("timestamp with time zone");
        installation.Property(x => x.LastObservedUtc).HasColumnName("last_observed_utc").HasColumnType("timestamp with time zone");

        var setting = modelBuilder.Entity<AppSetting>();
        setting.ToTable("app_settings");
        setting.HasKey(x => x.Key);
        setting.Property(x => x.Key).HasColumnName("key").HasMaxLength(100);
        setting.Property(x => x.Value).HasColumnName("value").HasColumnType("text").IsRequired();
        setting.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
        setting.Property(x => x.UpdatedBy).HasColumnName("updated_by");

        var unmatched = modelBuilder.Entity<AppUnmatchedDeviceEvent>();
        unmatched.ToTable("unmatched_device_events");
        unmatched.HasKey(x => x.Id);
        unmatched.Property(x => x.Id).HasColumnName("id");
        unmatched.Property(x => x.DeviceId).HasColumnName("device_id");
        unmatched.Property(x => x.EventKey).HasColumnName("event_key").HasMaxLength(64).IsRequired();
        unmatched.Property(x => x.EmployeeCode).HasColumnName("employee_code").HasMaxLength(50).IsRequired();
        unmatched.Property(x => x.PunchTime).HasColumnName("punch_time").HasColumnType("timestamp with time zone").IsRequired();
        unmatched.Property(x => x.VerificationType).HasColumnName("verification_type").HasMaxLength(20);
        unmatched.Property(x => x.Direction).HasColumnName("direction").HasMaxLength(10);
        unmatched.Property(x => x.DoorId).HasColumnName("door_id");
        unmatched.Property(x => x.RawPayload).HasColumnName("raw_payload").HasColumnType("jsonb");
        unmatched.Property(x => x.ReceivedAt).HasColumnName("received_at").HasColumnType("timestamp with time zone");
        unmatched.Property(x => x.ResolvedAt).HasColumnName("resolved_at").HasColumnType("timestamp with time zone");
        unmatched.Property(x => x.ResolvedEmployeeId).HasColumnName("resolved_employee_id");
        unmatched.HasIndex(x => new { x.DeviceId, x.EventKey }).IsUnique().HasDatabaseName("idx_unmatched_device_event");
        unmatched.HasIndex(x => x.ResolvedAt).HasDatabaseName("idx_unmatched_pending");
        unmatched.HasOne<AppDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        unmatched.HasOne<AppEmployee>().WithMany().HasForeignKey(x => x.ResolvedEmployeeId).OnDelete(DeleteBehavior.SetNull);
    }
}
