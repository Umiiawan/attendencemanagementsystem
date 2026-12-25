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
    string? RawPayload)
{
    public bool SkipDoorMapping { get; init; }
}

public sealed record DeviceEventPullResult(bool Succeeded, string Message, IReadOnlyList<DeviceAccessEvent> Events,
    DeviceErrorCode Code = DeviceErrorCode.None, bool IsSupported = true)
{
    // For middleware streams, a fully consumed server receipt-time window (not the physical event time).
    public DateTimeOffset? NextCursor { get; init; }
}

public sealed record DevicePunch(string EmployeeCode, DateTimeOffset PunchTime, string VerificationType = "unknown",
    string Direction = "unknown", Guid? DoorId = null, string? RawPayload = null, string? VendorEventId = null)
{
    public string? EventPictureUrl { get; init; }
}

public sealed record DevicePunchPullResult(bool Succeeded, string Message, IReadOnlyList<DevicePunch> Punches,
    bool IsSupported = true, DeviceErrorCode Code = DeviceErrorCode.None);
