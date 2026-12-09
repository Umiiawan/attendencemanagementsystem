namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppAccessLevel
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid? TimeZoneId { get; set; }
    public string? Description { get; set; }
}
