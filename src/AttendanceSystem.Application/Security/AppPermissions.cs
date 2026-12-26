using System.Text.Json;

namespace AttendanceSystem.Application.Security;

public sealed record PermissionDefinition(string Id, string Group, string Label, string Description);

/// <summary>
/// Single authoritative permission catalog for the two-role (admin/user) authorization model.
/// Admin is implicit-all; Users receive only persisted, explicitly assigned permissions.
/// </summary>
public static class AppPermissions
{
    public const string DashboardView = "dashboard.view";

    public const string EmployeesView = "employees.view";
    public const string EmployeesCreate = "employees.create";
    public const string EmployeesEdit = "employees.edit";
    public const string EmployeesDelete = "employees.delete";
    public const string EmployeesCredentials = "employees.credentials";

    public const string DepartmentsView = "departments.view";
    public const string DepartmentsCreate = "departments.create";
    public const string DepartmentsEdit = "departments.edit";
    public const string DepartmentsDelete = "departments.delete";

    public const string ShiftsView = "shifts.view";
    public const string ShiftsCreate = "shifts.create";
    public const string ShiftsEdit = "shifts.edit";
    public const string ShiftsDelete = "shifts.delete";

    public const string PunchPoliciesView = "punch-policies.view";
    public const string PunchPoliciesManage = "punch-policies.manage";
    public const string HolidayCalendarsView = "holiday-calendars.view";
    public const string HolidayCalendarsManage = "holiday-calendars.manage";

    public const string AttendanceDailyView = "attendance.daily.view";
    public const string AttendanceMonthlyView = "attendance.monthly.view";
    public const string AttendanceRawView = "attendance.raw.view";
    public const string AttendanceQuarantineView = "attendance.quarantine.view";
    public const string AttendanceQuarantineManage = "attendance.quarantine.manage";
    public const string AttendanceRecompute = "attendance.recompute";
    public const string AttendanceSnapshotsView = "attendance.snapshots.view";
    public const string LiveView = "live.view";

    public const string DevicesView = "devices.view";
    public const string DevicesSync = "devices.sync";
    public const string DevicesDiscovery = "devices.discovery";
    public const string DevicesMapping = "devices.mapping";

    public const string ReportsView = "reports.view";
    public const string ReportsExport = "reports.export";

    public const string NotificationsView = "notifications.view";

    public static readonly IReadOnlyList<PermissionDefinition> Catalog =
    [
        new(DashboardView, "dashboard", "View dashboard", "View operational attendance, workforce and device summary metrics."),

        new(EmployeesView, "workforce", "View employees", "View the employee directory, details and profile photos."),
        new(EmployeesCreate, "workforce", "Create employees", "Add employee records."),
        new(EmployeesEdit, "workforce", "Edit employees", "Edit employee records, assignment and profile photos."),
        new(EmployeesDelete, "workforce", "Delete employees", "Deactivate or delete employee records."),
        new(EmployeesCredentials, "workforce", "Manage employee credentials", "Add, remove and enroll employee access credentials."),

        new(DepartmentsView, "workforce", "View departments", "View departments."),
        new(DepartmentsCreate, "workforce", "Create departments", "Create departments."),
        new(DepartmentsEdit, "workforce", "Edit departments", "Edit, activate or deactivate departments."),
        new(DepartmentsDelete, "workforce", "Delete departments", "Delete departments that have no employees."),

        new(ShiftsView, "workforce", "View shifts", "View shifts and their timings."),
        new(ShiftsCreate, "workforce", "Create shifts", "Create shifts."),
        new(ShiftsEdit, "workforce", "Edit shifts", "Edit shift timings and rules."),
        new(ShiftsDelete, "workforce", "Delete shifts", "Delete shifts that have no employees."),

        new(PunchPoliciesView, "workforce", "View punch policies", "View punch policies."),
        new(PunchPoliciesManage, "workforce", "Manage punch policies", "Create, edit, delete or set the default punch policy."),
        new(HolidayCalendarsView, "workforce", "View holiday calendars", "View holiday calendars."),
        new(HolidayCalendarsManage, "workforce", "Manage holiday calendars", "Create, edit, delete holiday calendars and holidays."),

        new(AttendanceDailyView, "attendance", "View daily attendance", "View daily attendance, summaries and employee calendars."),
        new(AttendanceMonthlyView, "attendance", "View monthly attendance", "View monthly attendance summaries."),
        new(AttendanceRawView, "attendance", "View raw punches", "View raw attendance punches and punch history."),
        new(AttendanceQuarantineView, "attendance", "View quarantine", "View unmatched/quarantined device events."),
        new(AttendanceQuarantineManage, "attendance", "Manage quarantine", "Map and reprocess quarantined events."),
        new(AttendanceRecompute, "attendance", "Recompute attendance", "Execute attendance recalculation for a date range."),
        new(AttendanceSnapshotsView, "attendance", "View event snapshots", "View authorized device-captured attendance event images."),
        new(LiveView, "attendance", "View live monitoring", "View live attendance/access events and supporting live lists."),

        new(DevicesView, "devices", "View devices", "View the device fleet, health, sync history and device details."),
        new(DevicesSync, "devices", "Synchronize devices", "Start, cancel and schedule device synchronization."),
        new(DevicesDiscovery, "devices", "Network discovery", "View interfaces and run bounded discovery, identification and authentication checks."),
        new(DevicesMapping, "devices", "Employee-device mapping", "Save local device user ID to employee mappings."),

        new(ReportsView, "reports", "View reports", "Preview reports and use report filters."),
        new(ReportsExport, "reports", "Export reports", "Download report exports (XLSX/PDF); requires View reports."),

        new(NotificationsView, "notifications", "View operational notifications", "View and mark operational device and synchronization notifications.")
    ];

    public static readonly string[] All = Catalog.Select(x => x.Id).ToArray();

    private static readonly Dictionary<string, PermissionDefinition> ById = Catalog.ToDictionary(x => x.Id, StringComparer.Ordinal);
    private static readonly HashSet<string> Known = new(All, StringComparer.Ordinal);

    public static bool IsKnown(string? permission) => permission is not null && Known.Contains(permission);

    public static string PolicyName(string permission) => $"Perm:{permission}";

    public static string GroupName(string permission) => $"perm:{permission}";

    /// <summary>Stored permissions are untrusted input; unknown values are ignored rather than granted.</summary>
    public static string[] ParseStored(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            var values = JsonSerializer.Deserialize<string[]>(json);
            return Normalize(values);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string Serialize(IEnumerable<string>? permissions)
        => JsonSerializer.Serialize(Normalize(permissions));

    /// <summary>Returns distinct known permissions in catalog order.</summary>
    public static string[] Normalize(IEnumerable<string>? permissions)
    {
        var requested = new HashSet<string>((permissions ?? []).Where(IsKnown), StringComparer.Ordinal);
        return All.Where(requested.Contains).ToArray();
    }

    public static string[] Unknown(IEnumerable<string>? permissions)
        => (permissions ?? []).Where(x => !IsKnown(x)).Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>Legacy roles are mapped to User with explicit permissions; no legacy role becomes Admin.</summary>
    public static string[] LegacyRolePermissions(string? legacyRole)
    {
        var role = legacyRole?.Trim().ToLowerInvariant();
        return role switch
        {
            "hr" =>
            [
                DashboardView,
                EmployeesView, EmployeesCreate, EmployeesEdit, EmployeesCredentials,
                DepartmentsView, ShiftsView, PunchPoliciesView, HolidayCalendarsView,
                AttendanceDailyView, AttendanceMonthlyView, AttendanceRawView, AttendanceQuarantineView,
                AttendanceSnapshotsView, LiveView,
                ReportsView, ReportsExport,
                NotificationsView
            ],
            "guard" =>
            [
                DashboardView, LiveView,
                AttendanceDailyView, AttendanceMonthlyView, AttendanceRawView,
                DevicesView,
                ReportsView, ReportsExport,
                NotificationsView
            ],
            _ => []
        };
    }
}

public static class UserRoleNames
{
    public const string Admin = "admin";
    public const string User = "user";
    public static readonly string[] All = [Admin, User];
    public static bool IsAdmin(string? role) => string.Equals(role, Admin, StringComparison.OrdinalIgnoreCase);
}
