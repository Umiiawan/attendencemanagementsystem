using AttendanceSystem.Application.DTOs.Devices;

namespace AttendanceSystem.DAL;

/// <summary>A normalized access event produced by a driver, before persistence.</summary>
public sealed record DeviceAccessEvent(
    string EmployeeCode,
    DateTimeOffset EventTime,
    string Result,
    string? Reason,
    int? DoorIndex,
    string? VendorEventId,
    string? RawPayload);

public sealed record DeviceEventPullResult(bool Succeeded, string Message, IReadOnlyList<DeviceAccessEvent> Events,
    DeviceErrorCode Code = DeviceErrorCode.None, bool IsSupported = true);

public sealed record DevicePunch(string EmployeeCode, DateTimeOffset PunchTime, string VerificationType = "unknown",
    string Direction = "unknown", Guid? DoorId = null, string? RawPayload = null, string? VendorEventId = null);

public sealed record DevicePunchPullResult(bool Succeeded, string Message, IReadOnlyList<DevicePunch> Punches,
    bool IsSupported = true, DeviceErrorCode Code = DeviceErrorCode.None);
