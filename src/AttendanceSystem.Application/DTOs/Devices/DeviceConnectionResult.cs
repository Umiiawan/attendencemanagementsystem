namespace AttendanceSystem.Application.DTOs.Devices;

public sealed record DeviceConnectionResult(bool Connected, string Message, int? HttpStatusCode);
