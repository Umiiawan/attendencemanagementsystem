namespace AttendanceSystem.Application.Security;

/// <summary>Named ASP.NET Core authorization policies used by controller and hub attributes.</summary>
public static class PermissionPolicies
{
    public const string DashboardView = "Perm:" + AppPermissions.DashboardView;

    public const string EmployeesView = "Perm:" + AppPermissions.EmployeesView;
    public const string EmployeesCreate = "Perm:" + AppPermissions.EmployeesCreate;
    public const string EmployeesEdit = "Perm:" + AppPermissions.EmployeesEdit;
    public const string EmployeesDelete = "Perm:" + AppPermissions.EmployeesDelete;
    public const string EmployeesCredentials = "Perm:" + AppPermissions.EmployeesCredentials;

    public const string DepartmentsView = "Perm:" + AppPermissions.DepartmentsView;
    public const string DepartmentsCreate = "Perm:" + AppPermissions.DepartmentsCreate;
    public const string DepartmentsEdit = "Perm:" + AppPermissions.DepartmentsEdit;
    public const string DepartmentsDelete = "Perm:" + AppPermissions.DepartmentsDelete;

    public const string ShiftsView = "Perm:" + AppPermissions.ShiftsView;
    public const string ShiftsCreate = "Perm:" + AppPermissions.ShiftsCreate;
    public const string ShiftsEdit = "Perm:" + AppPermissions.ShiftsEdit;
    public const string ShiftsDelete = "Perm:" + AppPermissions.ShiftsDelete;

    public const string PunchPoliciesView = "Perm:" + AppPermissions.PunchPoliciesView;
    public const string PunchPoliciesManage = "Perm:" + AppPermissions.PunchPoliciesManage;
    public const string HolidayCalendarsView = "Perm:" + AppPermissions.HolidayCalendarsView;
    public const string HolidayCalendarsManage = "Perm:" + AppPermissions.HolidayCalendarsManage;

    public const string AttendanceDailyView = "Perm:" + AppPermissions.AttendanceDailyView;
    public const string AttendanceMonthlyView = "Perm:" + AppPermissions.AttendanceMonthlyView;
    public const string AttendanceRawView = "Perm:" + AppPermissions.AttendanceRawView;
    public const string AttendanceQuarantineView = "Perm:" + AppPermissions.AttendanceQuarantineView;
    public const string AttendanceQuarantineManage = "Perm:" + AppPermissions.AttendanceQuarantineManage;
    public const string AttendanceRecompute = "Perm:" + AppPermissions.AttendanceRecompute;
    public const string AttendanceSnapshotsView = "Perm:" + AppPermissions.AttendanceSnapshotsView;
    public const string LiveView = "Perm:" + AppPermissions.LiveView;

    public const string DevicesView = "Perm:" + AppPermissions.DevicesView;
    public const string DevicesSync = "Perm:" + AppPermissions.DevicesSync;
    public const string DevicesDiscovery = "Perm:" + AppPermissions.DevicesDiscovery;
    public const string DevicesMapping = "Perm:" + AppPermissions.DevicesMapping;

    public const string ReportsView = "Perm:" + AppPermissions.ReportsView;
    public const string ReportsExport = "Perm:" + AppPermissions.ReportsExport;

    public const string NotificationsView = "Perm:" + AppPermissions.NotificationsView;

    public const string AttendanceLogsView = "PermAny:attendance.raw.view|live.view";
    public const string DeviceRead = "PermAny:devices.view|devices.sync|devices.discovery|devices.mapping|live.view|employees.credentials";
    public const string DoorRead = "PermAny:live.view";
    public const string DoorEventsRead = "PermAny:live.view";
    public const string EmployeePhotoRead = "PermAny:employees.view|employees.edit|attendance.daily.view|attendance.monthly.view|attendance.raw.view|attendance.quarantine.view|live.view|dashboard.view";
    public const string ReportsExportWithView = "PermAll:reports.view|reports.export";

    public static readonly IReadOnlyDictionary<string, string[]> AnyOfPolicies = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [AttendanceLogsView] = [AppPermissions.AttendanceRawView, AppPermissions.LiveView],
        [DeviceRead] = [AppPermissions.DevicesView, AppPermissions.DevicesSync, AppPermissions.DevicesDiscovery, AppPermissions.DevicesMapping, AppPermissions.LiveView, AppPermissions.EmployeesCredentials],
        [DoorRead] = [AppPermissions.LiveView],
        [DoorEventsRead] = [AppPermissions.LiveView],
        [EmployeePhotoRead] = [AppPermissions.EmployeesView, AppPermissions.EmployeesEdit, AppPermissions.AttendanceDailyView, AppPermissions.AttendanceMonthlyView, AppPermissions.AttendanceRawView, AppPermissions.AttendanceQuarantineView, AppPermissions.LiveView, AppPermissions.DashboardView]
    };

    public static readonly IReadOnlyDictionary<string, string[]> AllOfPolicies = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [ReportsExportWithView] = [AppPermissions.ReportsView, AppPermissions.ReportsExport]
    };
}
