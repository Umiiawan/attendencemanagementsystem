namespace AttendanceSystem.DAL;

public interface IDeviceDriverFactory
{
    IDeviceDriver Create(string brand);
    bool IsKnownBrand(string brand);
}
