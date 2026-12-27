namespace AttendanceSystem.Application.Abstractions;

public interface IDeviceNetworkPolicy
{
    DeviceNetworkDecision Validate(string host);
}

public sealed record DeviceNetworkDecision(bool Allowed, string Message, string? PinnedAddress = null);
