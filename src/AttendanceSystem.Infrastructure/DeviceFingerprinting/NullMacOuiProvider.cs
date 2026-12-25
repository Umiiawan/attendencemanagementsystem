namespace AttendanceSystem.Infrastructure.DeviceFingerprinting;

/// <summary>
/// Default offline MAC OUI lookup: no bundled database is shipped because redistribution licensing
/// is unverified. Returns null (no hint) rather than fabricating a manufacturer.
/// </summary>
public sealed class NullMacOuiProvider : AttendanceSystem.Application.DeviceFingerprinting.IMacOuiProvider
{
    public string? Lookup(string? macAddress) => null;
}
