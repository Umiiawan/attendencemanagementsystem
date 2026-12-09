namespace AttendanceSystem.Application.DTOs.Employees;

public sealed record EmployeeDeviceSyncStatus(Guid DeviceId, bool Succeeded, string Message, bool IsSupported);

public sealed record EmployeeSyncResult(
    Guid EmployeeId,
    bool Succeeded,
    IReadOnlyList<EmployeeDeviceSyncStatus> Devices);
